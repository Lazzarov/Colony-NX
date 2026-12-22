using ColonyNX.Core;

namespace ColonyNX;

internal sealed record BuildResult(string OutputZip, bool HbmenuOnly, string? ProfileWarning);

internal static class BuildSession
{
    internal static BuildResult Run(string game, string output, BuildProfile profile, BuildProfileStore? store,
        IProgress<BuildProgress>? progress, CancellationToken token)
    {
        game = PackageBuilder.LocalFolder(game);
        output = Path.GetFullPath(output);
        string? warning = null;
        try { store?.ValidateTarget(game, output); }
        catch (Exception ex) when (store is { IsDefault: true } &&
            ex is IOException or UnauthorizedAccessException or InvalidDataException or BuildError)
        {
            warning = ex.Message;
            store = null;
        }
        var builder = new PackageBuilder(profile.Language == "ru", progress, token);
        var version = builder.Run(game, output);
        profile.GameDirectory = game;
        profile.OutputZip = output;
        profile.LastGame = version;
        profile.LastPortBuild = SupportedGame.Find(version)!.PortBuild;
        profile.LastPackageVersion = ReleaseInfo.Version;
        profile.LastBuildUtc = DateTimeOffset.UtcNow;
        try { store?.Save(profile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or BuildError)
        {
            return new(output, builder.HbmenuOnly, ex.Message);
        }
        return new(output, builder.HbmenuOnly, warning);
    }
}
