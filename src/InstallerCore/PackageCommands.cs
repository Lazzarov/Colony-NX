using System.Text.Json;
using System.Text.Json.Serialization;
using ColonyNX.Core;

namespace ColonyNX;

internal static class PackageCommands
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static int Run(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--version"]:
                    Console.WriteLine($"Colony-NX {ReleaseInfo.Version} ({ReleaseInfo.Platform}) • port {ReleaseInfo.PortVersion}");
                    return 0;
                case ["--help"] or ["-h"]:
                    Usage(Console.Out);
                    return 0;
                case ["locate"]:
                    foreach (string candidate in SteamGameLocator.FindCandidates()) Console.WriteLine(candidate);
                    return 0;
                case ["updates"] or ["updates", "beta" or "stable"] or ["updates", "beta" or "stable", "--download"]:
                    return Updates(args);
                case ["updates", "cached"]:
                    var channel = new BuildProfileStore().Load().UpdateChannel;
                    Write(new { download = UpdateStore.LatestVerified(UpdateStore.DefaultFolder,
                        ReleaseInfo.Platform, "cli", channel, UpdateManifest.PublicKey()) });
                    return 0;
                case ["probe", var path]:
                    Write(GameVersionProbe.Read(path));
                    return 0;
                case ["profile"] or ["profile", _]:
                    Write(Profile(args, 1).Load());
                    return 0;
                case ["check", _] or ["check", _, _]:
                    var result = GameVersionProbe.Compare(Profile(args, 2).Load(), GameVersionProbe.Read(args[1]));
                    var verified = result.CanBuild ? PackageBuilder.VerifySources(args[1], CancellationToken.None) : 0;
                    Write(new { result.State, result.Current, result.Message, result.CanBuild, VerifiedFiles = verified });
                    return result.CanBuild ? 0 : 3;
                case ["build", _, _] or ["build", _, _, _]:
                    return Build(args[1], args[2], Profile(args, 3));
                case ["rebuild"] or ["rebuild", _]:
                    var store = Profile(args, 1);
                    var profile = store.Load();
                    if (!profile.HasGameDirectory) throw new InvalidDataException("Build a ZIP before using rebuild.");
                    return Build(profile.GameDirectory, GameLocator.NewArchive(profile.OutputZip), store);
                case ["--build", var game, var target]:
                    return Build(game, target, null);
                case ["--export-runtime", var destination]:
                    RuntimeBundle.Export(destination);
                    return 0;
                default:
                    Usage(Console.Error);
                    return 2;
            }
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled or timed out.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        }
    }

    private static BuildProfileStore Profile(string[] args, int index) => new(args.Length > index ? args[index] : null);
    private static void Write<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonOptions));

    private static int Updates(string[] args)
    {
        string channel = args.Length > 1 ? args[1] : new BuildProfileStore().Load().UpdateChannel;
        using var cancel = new CancellationTokenSource();
        void Interrupt(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; cancel.Cancel(); }
        Console.CancelKeyPress += Interrupt;
        try
        {
            var client = new UpdateFeed();
            var offer = client.CheckAsync(channel, "cli", cancel.Token).GetAwaiter().GetResult();
            string? download = null;
            if (args.Length == 3 && offer != null)
                download = client.StageAsync(offer, channel, "cli", UpdateStore.DefaultFolder, null, cancel.Token)
                    .GetAwaiter().GetResult();
            Write(new { installed = ReleaseInfo.Version, channel, available = offer?.Version,
                signed = offer?.Manifest != null, portChanged = offer?.PortChanged,
                gameVersion = offer?.Manifest?.GameVersion, release = offer?.Page, download });
            return 0;
        }
        finally { Console.CancelKeyPress -= Interrupt; }
    }

    private sealed class ProgressReporter : IProgress<BuildProgress>
    {
        public void Report(BuildProgress progress)
        {
            if (progress.Percent % 5 == 0 || progress.Step == Step.Artwork)
                Console.Error.WriteLine($"{progress.Percent,3}%  {progress.Step}");
        }
    }

    private static int Build(string game, string output, BuildProfileStore? store)
    {
        using var cancel = new CancellationTokenSource();
        void Interrupt(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            cancel.Cancel();
        }
        Console.CancelKeyPress += Interrupt;
        try
        {
            var profile = store?.Load() ?? new BuildProfile();
            var result = BuildSession.Run(game, output, profile, store, new ProgressReporter(), cancel.Token);
            if (result.HbmenuOnly) Console.Error.WriteLine("The icon differs from the HOME version. This ZIP contains only the hbmenu application. Use Application Mode.");
            if (result.ProfileWarning != null) Console.Error.WriteLine("ZIP verified, preferences not saved: " + result.ProfileWarning);
            Write(result);
            return 0;
        }
        finally { Console.CancelKeyPress -= Interrupt; }
    }

    private static void Usage(TextWriter output)
    {
        output.WriteLine($"Colony-NX {ReleaseInfo.Version} • requires RimWorld {SupportedGame.Version} for Windows");
        output.WriteLine("  colony-nx locate | --version | --help");
        output.WriteLine("  colony-nx probe <game-folder>");
        output.WriteLine("  colony-nx check <game-folder> [profile.json]");
        output.WriteLine("  colony-nx build <game-folder> <new.zip> [profile.json]");
        output.WriteLine("  colony-nx rebuild [profile.json]");
        output.WriteLine("  colony-nx profile [profile.json]");
        output.WriteLine("  colony-nx updates [beta|stable [--download]]");
        output.WriteLine("  colony-nx updates cached");
        output.WriteLine("  colony-nx --build <game-folder> <new.zip>    (without saving preferences)");
        output.WriteLine("  colony-nx --export-runtime <new-host.zip>");
    }
}
