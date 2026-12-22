using System.Text.Json;

namespace ColonyNX.Core;

internal sealed record GameBuild(
    string Version, string AssemblyVersion, string ExecutableSha256, long ExecutableSize, string AssemblySha256,
    string PortBuild, int SourceFiles, int MethodCount, long PackageBytes, int IconOffset, int SplashOffset,
    int SplashCapacity, int TitleWidth, int TitleHeight)
{
    internal string Prefix => AssemblyVersion + "/";
    internal string Data => RuntimeBundle.Root + PortBuild + "/";
    internal bool Accepts(GameVersionSnapshot snapshot) =>
        Version == snapshot.Version && snapshot.ExecutableSize is > 0 and <= 256L << 20 &&
        (snapshot.AssemblySha256 != null
            ? AssemblySha256.Equals(snapshot.AssemblySha256, StringComparison.OrdinalIgnoreCase)
            : snapshot.ExecutableSize == ExecutableSize &&
              ExecutableSha256.Equals(snapshot.ExecutableSha256, StringComparison.OrdinalIgnoreCase));
}

public static class SupportedGame
{
    internal static IReadOnlyList<GameBuild> Builds { get; } = Load();
    public static string Version { get; } = string.Join(" or ", Builds.Select(b => b.Version));
    public static string ShortVersions { get; } = string.Join(" / ", Builds.Select(b => b.Version.Split(' ')[0]));

    private static GameBuild[] Load()
    {
        using var source = typeof(SupportedGame).Assembly.GetManifestResourceStream("GameBuilds.json")
            ?? throw new InvalidDataException("Missing game build list.");
        var builds = JsonSerializer.Deserialize<GameBuild[]>(source);
        if (builds is not { Length: > 0 } ||
            builds.Select(b => b.Version).Distinct().Count() != builds.Length ||
            builds.Select(b => b.PortBuild).Distinct().Count() != builds.Length ||
            builds.Any(b => !System.Version.TryParse(b.AssemblyVersion, out var v) || v.Revision < 0 ||
                b.Version != $"{v.ToString(3)} rev{v.Revision}" || b.SourceFiles < 7 || b.MethodCount < 1 ||
                b.PortBuild.Length is < 8 or > 90 || !b.PortBuild.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new InvalidDataException("Invalid game build list.");
        return builds;
    }

    internal static GameBuild? Find(GameVersionSnapshot snapshot) => Builds.SingleOrDefault(b => b.Accepts(snapshot));
    public static bool Matches(GameVersionSnapshot snapshot) => Find(snapshot) != null;
}
