using System.Text.Json;

namespace ColonyNX.Core;

public sealed class BuildProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public BuildProfileStore(string? filePath = null)
    {
        IsDefault = filePath == null;
        FilePath = Path.GetFullPath(filePath ?? DefaultPath());
    }

    public string FilePath { get; }
    internal bool IsDefault { get; }

    public BuildProfile Load()
    {
        try
        {
            if (!Readable()) return new BuildProfile();
            var profile = JsonSerializer.Deserialize<BuildProfile>(File.ReadAllText(FilePath), JsonOptions);
            return profile is null ? new BuildProfile() : Normalize(profile);
        }
        catch (JsonException)
        {
            return new BuildProfile();
        }
        catch (IOException)
        {
            return new BuildProfile();
        }
        catch (UnauthorizedAccessException)
        {
            return new BuildProfile();
        }
    }

    private bool Readable()
    {
        var file = new FileInfo(FilePath);
        return file.Exists && file.Length <= 65536 && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    internal void ValidateTarget(string game, string output)
    {
        var folder = Path.GetDirectoryName(FilePath)!;
        if (!SteamGameLocator.LocalPath(FilePath) || !FilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            FilePath.Equals(output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a local profile.json file.");
        if (!string.IsNullOrEmpty(game)) PackageBuilder.RequireOutsideGame(game, folder);
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            if (dir.Exists) PackageBuilder.Regular(dir.FullName);
        if (!Path.Exists(FilePath)) return;
        if (!Readable()) throw new InvalidDataException("Cannot replace this preferences file.");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(FilePath));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("gameDirectory", out _) &&
                document.RootElement.TryGetProperty("outputZip", out _)) return;
        }
        catch (JsonException) { }
        throw new InvalidDataException("Existing file is not a Colony-NX profile.");
    }

    public void Save(BuildProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var normalized = Normalize(profile);
        ValidateTarget(normalized.GameDirectory, normalized.OutputZip);
        string? directory = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrWhiteSpace(directory)) throw new InvalidDataException("Profile path has no directory.");
        Directory.CreateDirectory(directory);
        string temporary = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, normalized, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static string DefaultPath()
    {
        string root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : OperatingSystem.IsMacOS()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
                : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is string config && Path.IsPathFullyQualified(config)
                    ? config : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(root, "Colony-NX", "profile.json");
    }

    private static BuildProfile Normalize(BuildProfile profile)
    {
        profile.GameDirectory = NormalizePath(profile.GameDirectory);
        profile.OutputZip = NormalizePath(profile.OutputZip);
        profile.Language = profile.Language is "ru" ? "ru" : "en";
        profile.UpdateChannel = profile.UpdateChannel is "beta" ? "beta" : "stable";
        return profile;
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var value = path.Trim().Trim('"');
            return SteamGameLocator.LocalPath(value) ? Path.GetFullPath(value) : "";
        }
        catch (ArgumentException) { return ""; }
        catch (NotSupportedException) { return ""; }
    }
}
