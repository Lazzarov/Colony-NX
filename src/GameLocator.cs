using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ColonyNX;

internal static class GameLocator
{
    private static string RegistryPath(string key, string value)
    {
        try { return Registry.GetValue(key,value,null) as string; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return null; }
    }

    private static bool LocalPath(string name) =>
        !string.IsNullOrWhiteSpace(name) && Path.IsPathFullyQualified(name) &&
        char.IsAsciiLetter(name[0]) && name[1] == ':' &&
        new DriveInfo(name[..3]).DriveType is DriveType.Fixed or DriveType.Removable;

    private static IEnumerable<string> Stores()
    {
        yield return RegistryPath(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath");
        yield return RegistryPath(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");
    }

    private static string[] Libraries(string store)
    {
        var index = new FileInfo(Path.Combine(store,"steamapps","libraryfolders.vdf"));
        if (!index.Exists || index.Length > (1<<20) || index.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return Array.Empty<string>();
        return File.ReadLines(index.FullName)
            .Select(line => Regex.Match(line, """^\s*"path"\s+"([^"]+)"\s*$""", RegexOptions.CultureInvariant))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value.Replace(@"\\",@"\"))
            .ToArray();
    }

    internal static string Find()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var store in Stores())
        {
            try
            {
                if (!LocalPath(store) || !Directory.Exists(store)) continue;
                foreach (string library in Libraries(store).Prepend(store))
                {
                    if (!LocalPath(library) || !seen.Add(library)) continue;
                    string path = Path.GetFullPath(Path.Combine(library,"steamapps","common","RimWorld"));
                    if (File.Exists(Path.Combine(path,"RimWorld.exe"))) return path;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { /* Manual folder selection remains available. */ }
        }
        return "";
    }

    internal static string NewArchive()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string known = RegistryPath(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
            "{374DE290-123F-4565-9164-39C4925E467B}");
        string fallback = Path.Combine(home,"Downloads");
        string folder = LocalPath(known) && Directory.Exists(known) ? known : Directory.Exists(fallback) ? fallback : home;
        string stem = Path.GetFileNameWithoutExtension(PackageBuilder.FileName);
        for (int i=0; i<10000; i++)
        {
            string file = Path.Combine(folder, i == 0 ? PackageBuilder.FileName : $"{stem} ({i}).zip");
            if (!Path.Exists(file)) return file;
        }
        return "";
    }
}
