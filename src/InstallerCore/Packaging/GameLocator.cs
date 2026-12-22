using Microsoft.Win32;

namespace ColonyNX;

internal static class GameLocator
{
    internal static string Find()
    {
        var candidates = Core.SteamGameLocator.FindCandidates();
        return candidates.FirstOrDefault(path => File.Exists(Path.Combine(path, "RimWorld.exe")))
            ?? candidates.FirstOrDefault() ?? "";
    }

    private static string Downloads()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
                if (Registry.GetValue(key, "{374DE290-123F-4565-9164-39C4925E467B}", null) is string path &&
                    Core.SteamGameLocator.LocalPath(path) && Directory.Exists(path))
                    return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string folder = Path.Combine(home, "Downloads");
        return Directory.Exists(folder) ? folder : home;
    }

    internal static string NewArchive(string? previous = null)
    {
        string? folder = Path.GetDirectoryName(previous);
        if (!Directory.Exists(folder)) folder = Downloads();
        string stem = Path.GetFileNameWithoutExtension(PackageBuilder.FileName);
        for (int i = 0; i < 10000; i++)
        {
            string file = Path.Combine(folder, i == 0 ? PackageBuilder.FileName : $"{stem} ({i}).zip");
            if (!Path.Exists(file)) return file;
        }
        return "";
    }
}
