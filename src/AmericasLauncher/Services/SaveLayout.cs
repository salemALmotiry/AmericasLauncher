// SPDX-License-Identifier: GPL-2.0-only
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace AmericasLauncher.Services;

/// <summary>
/// The layout the VIctory and Larp families of runners keep saves in (xgamesave.rs in their sources). The game writes
/// what is in the files; the runner only stores them, so a save in this layout can be read by each of them:
///   saves\&lt;user&gt;\&lt;service configuration&gt;\&lt;name&gt;~&lt;hash of the name&gt;\v&lt;N&gt;\{manifest, 0, 1, ...}
/// The manifest is a list of strings, each after its length (32 bit): the container's name, its display name and the
/// name of every file. Newer Larp builds also write "blobs", the number of files; older saves do not have it.
/// </summary>
internal static class SaveLayout
{
    private const int MaxManifest = 64 * 1024;

    /// <summary>True when this slot of <paramref name="saves"/> is complete and in the shared layout. The slot must carry its Identity.</summary>
    internal static bool IsShared(string saves, SaveScanner.SaveSlot slot)
    {
        var parts = Parts(slot);
        if (parts.Length != 5) return false;
        var version = Path.Combine(saves, Path.Combine(parts[..4]));
        var manifest = new FileInfo(Path.Combine(version, "manifest"));
        if (!manifest.Exists || manifest.Length > MaxManifest || Names(File.ReadAllBytes(manifest.FullName)) is not { } names) return false;
        var files = names.Count - 2;
        if (files < 1 || !parts[2].EndsWith("~" + Hash(names[0]), StringComparison.OrdinalIgnoreCase)) return false;
        for (var i = 0; i < files; i++)
            if (!File.Exists(Path.Combine(version, i.ToString()))) return false;
        var count = new FileInfo(Path.Combine(version, "blobs"));
        return !count.Exists || (count.Length == 4 && BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(count.FullName)) == files);
    }

    /// <summary>
    /// True when a runner that keeps its files in <paramref name="saves"/> looks for a slot under the same user and
    /// service configuration. A folder without any yet cannot say otherwise.
    /// </summary>
    internal static bool SameUser(string? saves, SaveScanner.SaveSlot slot)
    {
        if (saves == null || !Directory.Exists(saves)) return true;
        var profiles = Directory.EnumerateDirectories(saves).SelectMany(Directory.EnumerateDirectories)
            .Select(p => Path.GetRelativePath(saves, p)).ToList();
        return profiles.Count == 0 || profiles.Contains(Path.Combine(Parts(slot)[..2]), StringComparer.OrdinalIgnoreCase);
    }

    // Identity: the path of the slot's header inside the saves folder, then "|" and a hash.
    private static string[] Parts(SaveScanner.SaveSlot slot) => slot.Identity.Split('|')[0].Split(Path.DirectorySeparatorChar);

    private static List<string>? Names(ReadOnlySpan<byte> manifest)
    {
        var names = new List<string>();
        while (!manifest.IsEmpty)
        {
            if (manifest.Length < 4) return null;
            var length = BinaryPrimitives.ReadUInt32LittleEndian(manifest);
            manifest = manifest[4..];
            if (length > manifest.Length) return null;
            names.Add(Encoding.UTF8.GetString(manifest[..(int)length]));
            manifest = manifest[(int)length..];
        }
        return names.Count >= 2 ? names : null;
    }

    /// <summary>64-bit FNV-1a, as the runners name the container's folder.</summary>
    private static string Hash(string name)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(name)) hash = unchecked((hash ^ b) * 0x100000001b3UL);
        return hash.ToString("x16");
    }
}
