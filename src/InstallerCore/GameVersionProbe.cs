using System.Security.Cryptography;

namespace ColonyNX.Core;

public static class GameVersionProbe
{
    public static GameVersionSnapshot Read(string gameDirectory)
    {
        string root = PackageBuilder.LocalFolder(gameDirectory);
        string versionPath = Path.Combine(root, "Version.txt");
        string executablePath = Path.Combine(root, "RimWorld.exe");
        if (!File.Exists(executablePath) && (Directory.Exists(Path.Combine(root, "RimWorld.app")) ||
            root.EndsWith(".app", StringComparison.OrdinalIgnoreCase) || File.Exists(Path.Combine(root, "RimWorld.x86_64")) ||
            File.Exists(Path.Combine(root, "RimWorld"))))
            throw new BuildError("This is a native Mac or Linux installation. Choose the Windows game files, even when building on Mac or Linux.",
                "Выбрана версия игры для Mac или Linux. Для сборки на любой системе нужны файлы игры для Windows.");
        if (!File.Exists(versionPath) || !File.Exists(executablePath))
            throw new FileNotFoundException("Choose the folder containing RimWorld.exe and Version.txt.");
        PackageBuilder.Regular(versionPath);
        PackageBuilder.Regular(executablePath);
        using var versionStream = File.OpenRead(versionPath);
        if (versionStream.Length is 0 or > 256) throw new InvalidDataException("Invalid Version.txt length.");
        using var reader = new StreamReader(versionStream);
        string version = reader.ReadToEnd().Trim();
        if (version.Length is 0 or > 128 || version.Any(char.IsControl))
            throw new InvalidDataException("Version.txt is invalid.");
        using var executable = File.OpenRead(executablePath);
        if (executable.Length is 0 or > 256L << 20) throw new InvalidDataException("Unexpected RimWorld.exe size.");
        string hash = Convert.ToHexStringLower(SHA256.HashData(executable));
        string? assemblyHash = null;
        var assemblyPath = Path.Combine(root, "RimWorld.dll");
        if (File.Exists(assemblyPath))
        {
            PackageBuilder.Regular(assemblyPath);
            using var assembly = File.OpenRead(assemblyPath);
            if (assembly.Length is > 0 and <= 16L << 20)
                assemblyHash = Convert.ToHexStringLower(SHA256.HashData(assembly));
        }
        return new GameVersionSnapshot(version, hash, executable.Length, DateTimeOffset.UtcNow, assemblyHash);
    }

    public static GameUpdateResult Compare(BuildProfile profile, GameVersionSnapshot current)
    {
        var build = SupportedGame.Find(current);
        if (build == null)
            return new(GameUpdateState.Unsupported, current,
                $"This installation ({current.Version}) does not match RimWorld {SupportedGame.Version} for Windows. Keep your previous ZIP.");
        if (profile.LastGame is null)
            return new(GameUpdateState.Initial, current, "Compatible Windows game build.");
        if (SupportedGame.Find(profile.LastGame) != build)
            return new(GameUpdateState.NewBuildDetected, current, "RimWorld has changed since your last ZIP. Rebuild to use this version.");
        if (profile.LastPortBuild != build.PortBuild)
            return new(GameUpdateState.PortChanged, current, "The bundled port differs from your last ZIP. Rebuild to use this version.");
        return new(GameUpdateState.Unchanged, current, "The game and port match your last ZIP.");
    }
}
