using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace ColonyNX.Core;

public static partial class SteamGameLocator
{
    public static IReadOnlyList<string> FindCandidates() => FindCandidates(StoreRoots());

    internal static bool LocalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        if (!OperatingSystem.IsWindows()) return !path.StartsWith("//", StringComparison.Ordinal);
        return char.IsAsciiLetter(path[0]) && path[1] == ':' &&
            new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;
    }

    internal static IReadOnlyList<string> FindCandidates(IEnumerable<string> roots)
    {
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var candidates = new List<string>();
        foreach (var store in roots)
        {
            try
            {
                if (!LocalPath(store) || !Directory.Exists(store)) continue;
                foreach (string library in Libraries(store).Prepend(store))
                {
                    if (!LocalPath(library)) continue;
                    string path = Path.GetFullPath(Path.Combine(library, "steamapps", "common", "RimWorld"));
                    if (!seen.Add(path)) continue;
                    if (File.Exists(Path.Combine(path, "RimWorld.exe")) ||
                        File.Exists(Path.Combine(path, "RimWorld.x86_64")) ||
                        File.Exists(Path.Combine(path, "RimWorld")) ||
                        Directory.Exists(Path.Combine(path, "RimWorld.app")))
                        candidates.Add(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return candidates;
    }

    private static string RegistryPath(string key, string name)
    {
        if (!OperatingSystem.IsWindows()) return "";
        try { return Registry.GetValue(key, name, null) as string ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return ""; }
    }

    private static IEnumerable<string> StoreRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            yield return RegistryPath(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath");
            yield return RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam");
        }
        else if (OperatingSystem.IsMacOS())
            yield return Path.Combine(home, "Library", "Application Support", "Steam");
        else
        {
            yield return Path.Combine(home, ".local", "share", "Steam");
            yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
            yield return Path.Combine(home, ".steam", "steam");
        }
    }

    [GeneratedRegex("""^\s*"path"\s+"([^"]+)"\s*$""", RegexOptions.CultureInvariant)]
    private static partial Regex LibraryPath();

    private static IEnumerable<string> Libraries(string store)
    {
        string index = Path.Combine(store, "steamapps", "libraryfolders.vdf");
        var file = new FileInfo(index);
        if (!file.Exists || file.Length > 1 << 20 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
        foreach (string line in File.ReadLines(index))
        {
            Match match = LibraryPath().Match(line);
            if (match.Success) yield return match.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal);
        }
    }
}
