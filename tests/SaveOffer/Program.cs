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
    var hash = container.Aggregate(0xcbf29ce484222325UL, (h, c) => unchecked((h ^ c) * 0x100000001b3UL));
    var folder = Directory.CreateDirectory(Path.Combine(saves, "user", "profile", $"{container}~{hash:x16}", "v1")).FullName;
    File.WriteAllBytes(Path.Combine(folder, "manifest"), new[] { container, container, "Save Game Data", "Save Game Header" }
        .SelectMany(s => BitConverter.GetBytes(s.Length).Concat(Encoding.UTF8.GetBytes(s))).ToArray());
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

    var elsewhere = Path.Combine(temp.FullName, "moved", "data", "7952987A", "saves");
    Write(elsewhere, "SARC0000", "Own progress", 0.1);
    Check(SaveOffer.Find("revictory", [vodka, empty with { Saves = elsewhere }]) == null, "saves outside the data folder are found too");

    var unreadable = Path.Combine(empty.Saves!, "user", "profile", "SARC0003");
    Directory.CreateDirectory(unreadable);
    Check(SaveOffer.Find("revictory", sameGame) == null, "a slot that cannot be read still counts as the player's own");
    Directory.Delete(Path.Combine(empty.Saves!, "user"), recursive: true);

    Directory.CreateDirectory(offer.From.Original);
    Check(SaveOffer.Find("victory-bogdy", sameGame)?.From.Id == "nvidia", "a runner Shared saves cannot use is passed over");
    Directory.Delete(offer.From.Original);

    // The names real runners give the folders, and a save that is not complete.
    Check(Directory.Exists(Path.Combine(vodka.Saves!, "user", "profile", "SARC0015~f3ad35e1a05a7da0")), "the container name of a real save");
    void Only(string what, Action<string> change)
    {
        var one = Make("one-" + what.Replace(' ', '-'), "One");
        Write(one.Saves!, "SARC0015", "Ride or Die", 0.5);
        Check(SaveOffer.Find("revictory", [one, empty]) != null, "offered before: " + what);
        change(Path.Combine(one.Saves!, "user", "profile", "SARC0015~f3ad35e1a05a7da0", "v1"));
        Check(SaveOffer.Find("revictory", [one, empty]) == null, "not offered: " + what);
    }
    Only("no manifest", v => File.Delete(Path.Combine(v, "manifest")));
    Only("cut off manifest", v => File.WriteAllBytes(Path.Combine(v, "manifest"), File.ReadAllBytes(Path.Combine(v, "manifest"))[..20]));
    Only("missing data", v => File.Delete(Path.Combine(v, "0")));
    Only("wrong file count", v => File.WriteAllBytes(Path.Combine(v, "blobs"), BitConverter.GetBytes(3)));
    Only("another folder name", v => Directory.Move(Path.GetDirectoryName(v)!, Path.GetDirectoryName(v)!.Replace("~f3ad", "~0000")));
    var counted = Make("counted", "Counted");
    Write(counted.Saves!, "SARC0015", "Ride or Die", 0.5);
    File.WriteAllBytes(Path.Combine(counted.Saves!, "user", "profile", "SARC0015~f3ad35e1a05a7da0", "v1", "blobs"), BitConverter.GetBytes(2));
    Check(SaveOffer.Find("revictory", [counted, empty]) != null, "a Larp save with its file count is offered");
    Directory.CreateDirectory(Path.Combine(empty.Saves!, "another user", "profile"));
    Check(SaveOffer.Find("revictory", sameGame) == null, "not offered to a runner that keeps saves under another user");
    Directory.Delete(Path.Combine(empty.Saves!, "another user"), recursive: true);

    // Every runner with a saves folder of its own, from each to each: shared, seen, and put back.
    string[] ids = ["nvidia", "victory", "vodka", "vodka-rdna", "victory-bogdy", "revictory", "cnf:original", "cnf:community", "cnf:amd", "cnf:gimzzy", "minixs"];
    var pairs = 0;
    foreach (var a in ids)
        foreach (var b in ids.Where(b => b != a))
        {
            var place = Path.Combine(temp.FullName, "pairs", (++pairs).ToString());
            var source = new Source(a, a, Path.Combine(place, "a", "data"), Path.Combine(place, "a", "data", "7952987A", "saves"));
            Write(source.Saves!, "SARC0015", "Ride or Die", 0.348);
            var unchanged = SaveScanner.ContentHash(source.Saves!);
            var found = SaveOffer.Find(b, [source, new(b, b, Path.Combine(place, "b", "data"), null)]) ?? throw new Exception($"FAILED: no offer from {a} to {b}");
            SaveOffer.CreateFolder(found.Into.Folder);
            var group = new SharedSaves(Path.Combine(place, "shared-saves"));
            group.Enable([found.From, found.Into], found.From);
            if (SaveScanner.Scan(found.Into.Folder).Title != "Ride or Die") throw new Exception($"FAILED: {b} does not see the save of {a}");
            using (group.BeginPlay(b, b, () => found.Into.Folder))
            {
                try { group.BeginPlay(a, a, () => found.From.Folder)?.Dispose(); throw new Exception($"FAILED: {a} started while {b} plays"); }
                catch (IOException) { }
            }
            group.Disable();
            if (SaveScanner.ContentHash(source.Saves!) != unchanged) throw new Exception($"FAILED: the saves of {a} changed");
        }
    Check(pairs == 110, "each runner can continue from each other one, and not while the other plays");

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
