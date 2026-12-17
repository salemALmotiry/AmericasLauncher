// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

// Play on a runner without saves, while another runner has progress in the same game: ask once whether to continue
// from it (issue #1032). "Use the same saves" opens the Shared saves window with both runners chosen.
public partial class MainWindow
{
    /// <summary>
    /// Called right before a game starts. True: start it. False: the player closed a window without choosing, or the
    /// saves could not be shared. The game must not start then, because it would make a new save.
    /// </summary>
    private async Task<bool> OfferSharedSavesAsync(string key)
    {
        if (_choosingSharedSaves) return false;   // Play was clicked again while the saves are being switched
        // A shortcut (--play) must start the game without a question.
        if (StartedToPlay || _switchingSaves || _config.SharedSavesOfferDeclined.Contains(key)) return true;

        // Shared saves was set up before: the player knows it, and its own switch changes or resumes it. Only a first
        // try that failed is offered again: it leaves a record behind, but nothing was shared.
        var state = _sharedSaves.ReadAvailable();
        if ((state != null || Directory.Exists(_sharedSaves.Folder))
            && !(state is { Enabled: false, Busy: false } && _config.SharedSavesOfferFailed.Contains(key))) return true;
        // Darner's folder can be moved in the game (F1): its hint is the default place, not where its saves are.
        var sources = RunnerSaveSources().Select(s => new SaveOffer.Source(s.RunnerId!, s.Label,
            s.RunnerId == "nvidia" ? DarnerDataHome() ?? "" : s.Hint, s.Saves)).ToList();
        var miniXs = Path.Combine(MiniXsService.Dir, "data");
        sources.Add(new("minixs", "MiniXS", miniXs, FindSavesFolderIn(miniXs)));
        if (SaveOffer.Find(SaveRunnerId(key), sources) is not { } offer) return true;

        _choosingSharedSaves = true;
        try
        {
            switch (AskUseSameSaves(offer))
            {
                case null:
                    LogPlay(key, OfferClosed);
                    return false;
                case false:
                    _config.SharedSavesOfferDeclined.Add(key);
                    _config.SharedSavesOfferFailed.Remove(key);
                    _configService.Save(_config);
                    return true;
            }

            await WaitForSaveBackupAsync(key);
            if (SaveRestoreBlockedByGameOrBusy())
                throw new InvalidOperationException("Close the game and wait for save or folder operations to finish first.");

            // The Shared saves window lists only runners that have a saves folder.
            var created = SaveOffer.CreateFolder(offer.Into.Folder);
            var status = await GetSharedSavesAsync();
            if (ChooseSharedRunners(status, offer) is not { } choice)
            {
                SaveOffer.RemoveUnused(created);
                LogPlay(key, OfferClosed);
                return false;
            }
            await WaitForSaveBackupAsync(key);   // the timer can start one while the window is open
            await SetSharedSavesEnabledAsync(true, choice.Runners, choice.Start);
            if (_config.SharedSavesOfferFailed.Remove(key)) _configService.Save(_config);
            return true;
        }
        catch (Exception ex)
        {
            if (_sharedSaves.ReadAvailable() != null && !_config.SharedSavesOfferFailed.Contains(key))
            {
                _config.SharedSavesOfferFailed.Add(key);
                _configService.Save(_config);
            }
            LogPlay(key, "The game was not started: the saves could not be shared. " + ex.Message);
            LocBox.Show(ex.Message, "Shared saves", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        finally
        {
            _choosingSharedSaves = false;
            RefreshSharedSaveFolder();
            UpdateAutoSaveButtons();
        }
    }

    private const string OfferClosed = "The game was not started: you closed the window about the saves. Click Play to choose.";

    /// <summary>An automatic backup reads the saves for a moment, and they cannot be switched until it is done.</summary>
    private async Task WaitForSaveBackupAsync(string key)
    {
        if (!_saveBackupBusy) return;
        LogPlay(key, "Waiting for the save backup to finish...");
        while (_saveBackupBusy) await Task.Delay(100);
    }

    /// <summary>True: use the same saves. False: start new. Null: the window was closed.</summary>
    private bool? AskUseSameSaves(SaveOffer.Offer offer)
    {
        bool? answer = null;
        var win = NewDialog("Shared saves", 520, double.NaN);
        win.SizeToContent = SizeToContent.Height;
        win.ResizeMode = ResizeMode.NoResize;
        var details = Txt(offer.From.Name + " · " + SaveDetails(offer.Best), 13, "Text.Heading");
        details.Tag = "ProperName";
        details.FlowDirection = FlowDirection.LeftToRight;
        var same = SharedDialogButton("Use the same saves", primary: true);
        var fresh = SharedDialogButton("Start new");
        fresh.IsCancel = false;   // Esc closes the window, it does not start a new game
        same.Click += (_, _) => { answer = true; win.Close(); };
        fresh.Click += (_, _) => { answer = false; win.Close(); };
        win.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) win.Close(); };
        win.Content = DialogLayout(
        [
            Txt($"You have progress in {offer.From.Name}. Continue from it in {offer.Into.Name}?", 14, "Text.Heading"),
            details,
            Txt("Both runners then use one saves folder. Nothing changes until you turn it on in the next window.", 12),
            Txt("Start new does not ask again for this runner.", 12)
        ], fresh, same);
        win.ShowDialog();
        return answer;
    }
}
