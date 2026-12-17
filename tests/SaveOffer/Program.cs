// SPDX-License-Identifier: GPL-2.0-only
using System.Buffers.Binary;
using System.Text;
using AmericasLauncher.Services;
using Source = AmericasLauncher.Services.SaveOffer.Source;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAILED: " + message);
    Console.WriteLine("Passed " + message);
}

static void Write(string saves, string container, string title, double progress, int minutes = 0)
{
    var folder = Directory.CreateDirectory(Path.Combine(saves, "user", "profile", container, "v1")).FullName;
    var header = new byte[296];
    BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16), 1796068800 + minutes * 60);
    BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)(progress * uint.MaxValue));
    Encoding.Unicode.GetBytes(title).CopyTo(header, 36);
    File.WriteAllBytes(Path.Combine(folder, "1"), header);
    File.WriteAllText(Path.Combine(folder, "0"), title);
}

var temp = Directory.CreateTempSubdirectory("launcher-save-offer-");
try
{
    Source Make(string id, string name, bool started = true, string title = "7952987A")
    {
        var data = Path.Combine(temp.FullName, id.Replace(':', '-'), "data");
        var saves = Path.Combine(data, title, "saves");
        if (started) Directory.CreateDirectory(saves);
        return new(id, name, data, started ? saves : null);
    }

    var vodka = Make("vodka", "Vodka");
    var darner = Make("nvidia", "Darner");
    var bogdy = Make("victory-bogdy", "VIctory - Bogdy", started: false);
    var empty = Make("revictory", "ReVIctory");
    var other = Make("other", "Other game", title: "22222222");
    Source[] all = [darner, vodka, bogdy, empty, other];

    Check(SaveOffer.Find("victory-bogdy", all) == null, "no offer while no runner has a save");
    Write(other.Saves!, "SARC0000", "Other game", 0.9);
    Check(SaveOffer.Find("revictory", all) == null, "a save of another title is not offered to a runner with its own title folder");
    Source[] sameGame = [darner, vodka, bogdy, empty];
    Write(darner.Saves!, "SARC0015", "Prologue", 0.008, minutes: 100);
    Write(vodka.Saves!, "SARC0000", "The Missing Link", 0.333);
    Write(vodka.Saves!, "SARC0015", "Ride or Die", 0.348, minutes: 10);

    var offer = SaveOffer.Find("victory-bogdy", sameGame);
    Check(offer is { From.Id: "vodka", Into.Id: "victory-bogdy", Best.Title: "Ride or Die" }, "the furthest save is offered, not the newest");
    Check(offer!.Into.Folder == Path.Combine(bogdy.Data, "7952987A", "saves") && !Directory.Exists(bogdy.Data),
        "a runner that was never started gets a folder for the same title, and looking does not make it");
    Check(SaveOffer.Find("revictory", sameGame)?.Into.Folder == empty.Saves, "an empty saves folder is used as it is");
    Check(SaveOffer.Find("nvidia", sameGame) == null && SaveOffer.Find("vodka", sameGame) == null, "a runner with its own saves is left alone");
    Check(SaveOffer.Find("custom", sameGame) == null, "a runner the launcher knows no saves of is left alone");
    Check(SaveOffer.Find("victory-bogdy", [vodka, bogdy with { Data = "not set" }]) == null, "a data folder that is not set");
    Check(SaveOffer.Find("rdna", [vodka, new("rdna", "Vodka-RDNA", vodka.Data, vodka.Saves)]) == null, "two runners with one data folder");

    var unreadable = Path.Combine(empty.Saves!, "user", "profile", "SARC0003");
    Directory.CreateDirectory(unreadable);
    Check(SaveOffer.Find("revictory", sameGame) == null, "a slot that cannot be read still counts as the player's own");
    Directory.Delete(Path.Combine(empty.Saves!, "user"), recursive: true);

    Directory.CreateDirectory(offer.From.Original);
    Check(SaveOffer.Find("victory-bogdy", sameGame)?.From.Id == "nvidia", "a runner Shared saves cannot use is passed over");
    Directory.Delete(offer.From.Original);

    // Cancel takes the new folders back, and nothing else.
    var made = SaveOffer.CreateFolder(offer.Into.Folder);
    Check(Directory.Exists(offer.Into.Folder) && made.Count == 4, "the missing folders are made");
    SaveOffer.RemoveUnused(made);
    Check(!Directory.Exists(Path.Combine(temp.FullName, "victory-bogdy")) && Directory.Exists(vodka.Saves), "cancel removes the folders that were made");
    made = SaveOffer.CreateFolder(offer.Into.Folder);
    var kept = Path.Combine(bogdy.Data, "settings.ini");
    File.WriteAllText(kept, "private");
    SaveOffer.RemoveUnused(made);
    Check(File.Exists(kept), "cancel keeps a folder that got a file meanwhile");
    Check(SaveOffer.CreateFolder(empty.Saves!).Count == 0, "a folder that was there is not taken back");

    // The offer is what Shared saves accepts.
    SaveOffer.CreateFolder(offer.Into.Folder);
    var before = SaveScanner.ContentHash(vodka.Saves!);
    var store = new SharedSaves(Path.Combine(temp.FullName, "shared-saves"));
    store.Enable([offer.From, offer.Into], offer.From);
    Check(SaveScanner.Scan(offer.Into.Folder).Title == "Ride or Die", "the new runner sees the progress");
    Check(SaveScanner.ContentHash(offer.From.Original) == before, "the starting runner's own saves are kept");
    Check(SaveOffer.Find("revictory", [vodka, empty]) == null, "shared folders are not offered again");
    store.Disable();
    Check(SaveScanner.ContentHash(vodka.Saves!) == before && !SaveScanner.Scan(offer.Into.Folder).HasSaves, "turning it off restores both");
}
finally { temp.Delete(recursive: true); }
Console.WriteLine("Save offer checks passed.");
