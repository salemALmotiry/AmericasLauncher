// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

/// <summary>
/// Finds the progress a player could continue from when the runner they start has no saves yet (issue #1032). It only
/// looks: Shared saves does the sharing, after the player has confirmed it.
/// </summary>
internal static class SaveOffer
{
    /// <summary>A runner with its data folder, and the saves folder in it (null while it has none).</summary>
    internal sealed record Source(string Id, string Name, string Data, string? Saves);

    /// <summary>Continue in <paramref name="Into"/> from <paramref name="Best"/>, the furthest save of <paramref name="From"/>.</summary>
    internal sealed record Offer(SharedSaves.Runner From, SharedSaves.Runner Into, SaveScanner.SaveSlot Best);

    /// <summary>Null when there is nothing to offer, or when a folder cannot be read: the game then starts as usual.</summary>
    internal static Offer? Find(string id, IReadOnlyList<Source> sources)
    {
        if (sources.FirstOrDefault(s => Same(s.Id, id)) is not { } into || !Path.IsPathFullyQualified(into.Data)) return null;
        try { if (HasSaves(into.Data) || (into.Saves != null && HasSlots(into.Saves))) return null; }
        catch (Exception ex) when (IsFileError(ex)) { return null; }

        Offer? best = null;
        foreach (var source in sources)
        {
            if (source.Saves == null || Same(source.Id, into.Id) || Same(source.Data, into.Data)) continue;
            try
            {
                var from = new SharedSaves.Runner(source.Id, source.Name, source.Saves);
                // A runner that was never started has no saves folder: it will be made for the same title.
                var target = new SharedSaves.Runner(into.Id, into.Name, into.Saves ?? Path.Combine(into.Data, from.Title, "saves"));
                if (!Same(from.Title, target.Title) || !CanShare(from.Folder, from.Original) || !CanShare(target.Folder, target.Original)) continue;
                // Only a complete save that the other runner can read and will look for: else the game starts as usual.
                var slot = SaveScanner.ReadSlots(from.Folder)
                    .OrderByDescending(s => s.Progress).ThenByDescending(s => s.SavedAtUtc)
                    .FirstOrDefault(s => SaveLayout.IsShared(from.Folder, s) && SaveLayout.SameUser(into.Saves, s));
                if (slot == null) continue;
                if (best == null || (slot.Progress, slot.SavedAtUtc).CompareTo((best.Best.Progress, best.Best.SavedAtUtc)) > 0)
                    best = new Offer(from, target, slot);
            }
            catch (Exception ex) when (IsFileError(ex)) { /* this runner's saves cannot be read: look at the others */ }
        }
        return best;
    }

    /// <summary>Makes the saves folder and returns the folders that were not there before, the deepest first.</summary>
    internal static List<string> CreateFolder(string folder)
    {
        var created = new List<string>();
        for (var dir = folder; dir != null && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir)) created.Add(dir);
        Directory.CreateDirectory(folder);
        return created;
    }

    /// <summary>Takes back <see cref="CreateFolder"/>. A folder that got something in it meanwhile stays, and so do those above it.</summary>
    internal static void RemoveUnused(List<string> created)
    {
        try
        {
            foreach (var dir in created)
            {
                if (new DirectoryInfo(dir).LinkTarget != null) return;
                Directory.Delete(dir);   // never recursive
            }
        }
        catch (Exception ex) when (IsFileError(ex)) { /* an empty folder does no harm */ }
    }

    // Any slot counts, also one that cannot be read: it is the player's, so this runner is not new.
    private static bool HasSaves(string data) => Directory.Exists(data)
        && Directory.EnumerateDirectories(data).Select(title => Path.Combine(title, "saves")).Where(Directory.Exists)
            .Any(HasSlots);

    private static bool HasSlots(string saves) => Directory.EnumerateDirectories(saves, "SARC*", SearchOption.AllDirectories).Any();

    // Shared saves does not take a folder that is a link, or one whose private copy is still there.
    private static bool CanShare(string folder, string original) =>
        new DirectoryInfo(folder).LinkTarget == null && !Path.Exists(original);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
