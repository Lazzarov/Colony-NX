using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using ColonyNX.Core;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

internal enum Step { Checking, Adapting, Artwork, Writing, Verifying, Done }
internal readonly record struct BuildProgress(Step Step, int Percent);
internal sealed class BuildError(string english, string russian) : Exception(english)
{
    internal string Russian { get; } = russian;
}

internal sealed class PackageBuilder(bool russian, IProgress<BuildProgress>? progress, CancellationToken token)
{
    internal static string Version => SupportedGame.Version;
    internal static string FileName => $"Colony-NX-{ReleaseInfo.Version}.zip";
    private readonly Dictionary<string, (long size, string hash)> expected = new(StringComparer.Ordinal);
    private readonly byte[] buffer = new byte[128 * 1024];
    private int last = -1;
    internal bool HbmenuOnly { get; private set; }

    private void Report(Step step, int percent)
    {
        token.ThrowIfCancellationRequested();
        if (percent == last) return;
        last = percent;
        progress?.Report(new BuildProgress(step,percent));
    }

    internal static void Regular(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new BuildError("Choose the original folder. Links and junctions are not supported.",
                "Выберите исходную папку. Символические ссылки и точки соединения не поддерживаются.");
    }

    internal static string LocalFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !SteamGameLocator.LocalPath(Path.GetFullPath(path)) || !Directory.Exists(path))
            throw new BuildError("Choose an existing folder.", "Выберите существующую папку.");
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (directory.FullName.StartsWith(@"\\",StringComparison.Ordinal) ||
            new DriveInfo(directory.Root.FullName).DriveType == DriveType.Network)
            throw new BuildError("Use a folder on a local drive.", "Выберите папку на локальном диске.");
        for (var node=directory; node!=null; node=node.Parent) Regular(node.FullName);
        return Path.TrimEndingDirectorySeparator(directory.FullName);
    }

    // Steam's macOS depot stores the managed game files inside RimWorld.app.
    // Keep the path the user selected for preferences, while resolving the
    // bundle's Contents/MacOS directory for probing and packaging.
    internal static string SourceRoot(string path)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string app = root.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            ? root : Path.Combine(root, "RimWorld.app");
        string payload = Path.Combine(app, "Contents", "MacOS");
        return File.Exists(Path.Combine(payload, "Version.txt")) ? payload : root;
    }

    internal static string SourcePath(string game, string relative)
    {
        string path = SourceRoot(game);
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path,part);
            if (!Path.Exists(path)) throw new BuildError($"Missing game file or folder — {relative}",
                $"В папке игры отсутствует файл или папка — {relative}");
            Regular(path);
        }
        return path;
    }

    private static FileStream OpenVerifiedInput(string game, string name, long size, string digest, GameBuild build)
    {
        string path = SourcePath(game,name);
        var stream = File.OpenRead(path);
        try
        {
            if (stream.Length != size || Hash(stream) != digest)
                throw new BuildError($"The file {name} differs from the supported RimWorld build ({build.Version}). Verify the game files.",
                    $"Файл {name} отличается от поддерживаемой версии RimWorld {build.Version}. Проверьте целостность игры.");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal static int VerifySources(string game, CancellationToken token)
    {
        game = LocalFolder(game);
        using var bundle = new RuntimeBundle(CheckVersion(game));
        int count = 0;
        foreach (var item in bundle.Files)
        {
            token.ThrowIfCancellationRequested();
            if (item.Kind == "runtime") continue;
            using var stream = OpenVerifiedInput(game, item.Original, item.SourceSize, item.SourceHash, bundle.Build);
            count++;
        }
        return count;
    }

    private static GameVersionSnapshot CheckVersion(string game)
    {
        GameVersionSnapshot snapshot;
        try { snapshot = GameVersionProbe.Read(game); }
        catch (FileNotFoundException)
        {
            throw new BuildError("Select the Steam RimWorld folder or a folder containing RimWorld.exe and Version.txt.",
                "Выберите папку Steam RimWorld или папку с RimWorld.exe и Version.txt.");
        }
        catch (DirectoryNotFoundException)
        {
            throw new BuildError("Select the Steam RimWorld folder or a folder containing RimWorld.exe and Version.txt.",
                "Выберите папку Steam RimWorld или папку с RimWorld.exe и Version.txt.");
        }
        if (!SupportedGame.Matches(snapshot))
            throw new BuildError($"This beta requires the supported RimWorld files {SupportedGame.ShortVersions}.",
                $"Выберите поддерживаемые файлы RimWorld {SupportedGame.ShortVersions}.");
        return snapshot;
    }

    internal static void RequireOutsideGame(string game, string folder)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game));
        for (var node = new DirectoryInfo(folder); node != null; node = node.Parent)
            if (string.Equals(Path.TrimEndingDirectorySeparator(node.FullName), root, comparison))
                throw new BuildError("Save the ZIP and preferences outside the game folder.",
                    "Сохраните ZIP и настройки за пределами папки игры.");
    }

    internal static string ValidateOutput(string game, string destination)
    {
        var path = Path.GetFullPath(destination);
        if (!Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new BuildError("Choose a ZIP filename.", "Выберите имя файла с расширением .zip.");
        if (Path.Exists(path))
            throw new BuildError("That file already exists. Choose a new name.",
                "Файл уже существует. Выберите другое имя.");
        string folder = LocalFolder(Path.GetDirectoryName(path)!);
        RequireOutsideGame(game,folder);
        CheckSpace(folder);
        return path;
    }

    internal static long CheckSpace(string folder)
    {
        var drive = OperatingSystem.IsWindows() ? new DriveInfo(Path.GetPathRoot(folder)!) :
            DriveInfo.GetDrives().Where(d => (Path.GetFullPath(folder) + Path.DirectorySeparatorChar)
                .StartsWith(Path.TrimEndingDirectorySeparator(d.Name).TrimEnd('/') + "/", StringComparison.Ordinal))
            .MaxBy(d => d.Name.Length);
        long bytes = drive?.AvailableFreeSpace ?? -1;
        if (bytes is >= 0 and < 512L * 1024 * 1024)
            throw new BuildError("Free at least 512 MB on the output drive.", "Освободите не менее 512 МБ на диске для ZIP.");
        return bytes;
    }

    private void Copy(Stream input, Stream output)
    {
        int count;
        while ((count = input.Read(buffer,0,buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            output.Write(buffer,0,count);
        }
    }

    private void Stage(RuntimeBundle bundle, string game, string inputs, string outputs)
    {
        int seen = 0;
        foreach (var item in bundle.Files)
        {
            if (item.Kind == "runtime") continue;
            Report(Step.Checking,1+24*seen++/bundle.Build.SourceFiles);
            using var source = OpenVerifiedInput(game,item.Original,item.SourceSize,item.SourceHash,bundle.Build);
            if (!item.Name.EndsWith(".dll",StringComparison.Ordinal)) continue;
            using var target = new FileStream(Path.Combine(inputs,item.Name),FileMode.CreateNew,FileAccess.Write);
            Copy(source,target);
        }
        foreach (var item in bundle.Files.Where(f => f.Kind == "runtime" && f.Name != "Nx.Game.dll"))
        {
            using var source = bundle.Open("managed/"+item.Name);
            using var target = new FileStream(Path.Combine(inputs,item.Name),FileMode.CreateNew,FileAccess.Write);
            Copy(source,target);
        }
        var adapter = bundle.Read(bundle.Managed("Nx.Game.dll"));
        Require(Hash(adapter) == bundle.Files.Single(f => f.Name == "Nx.Game.dll").Hash, "Platform adapter");
        using (var file = new FileStream(Path.Combine(outputs,"Nx.Game.dll"),FileMode.CreateNew,FileAccess.Write))
            file.Write(adapter);
        int index = 0;
        foreach (var item in bundle.Files.Where(f => f.Kind == "patch"))
        {
            Report(Step.Adapting,25+index++*3);
            var input = Path.Combine(inputs,item.Name);
            var output = Path.Combine(outputs,item.Name);
            GamePatch.Rewrite(input,output,item.SourceHash,bundle.Build.AssemblyVersion);
            if (item.Name == "Assembly-CSharp.dll")
                Require(GamePatch.AuditGameCode(input,output) == bundle.Build.MethodCount,"Game method audit");
            using var patched = File.OpenRead(output);
            Require(patched.Length == item.Bytes && Hash(patched) == item.Hash, "Adapted file " + item.Name);
        }
    }

    private void Add(ZipArchive zip, string name, Stream source, long length, string hash)
    {
        token.ThrowIfCancellationRequested();
        expected.Add(name,(length,hash));
        var entry = zip.CreateEntry(name, name.EndsWith("/Assets.zip",StringComparison.Ordinal) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980,1,1,0,0,0,TimeSpan.Zero);
        using var output = entry.Open();
        Copy(source,output);
    }

    private void AddData(ZipArchive zip, string name, byte[] bytes, string digest)
    {
        using var source = new MemoryStream(bytes,false);
        Add(zip,name,source,bytes.Length,digest);
    }

    private void Pack(RuntimeBundle bundle, FileStream target, string game, string inputs, string outputs)
    {
        Report(Step.Artwork,46);
        var (home,app) = LaunchImages.Create(bundle,inputs,SourcePath(game,"Assets.zip"));
        Report(Step.Writing,50);
        using var zip = new ZipArchive(target,ZipArchiveMode.Create,leaveOpen:true);
        HbmenuOnly = home==null;
        if (home is not null) AddData(zip,Home,home,HomeHash);
        AddData(zip,App,app,Hash(app));
        AddData(zip,Notice,bundle.Read("nx-hbloader.txt"),LicenseHash);
        long written = 0, total = bundle.Files.Sum(f => f.Bytes);
        foreach (var f in bundle.Files)
        {
            Report(Step.Writing,54+(int)(31*written/total));
            using Stream source = f.Kind switch {
                "runtime" => bundle.Open(bundle.Managed(f.Name)),
                "patch" => File.OpenRead(Path.Combine(outputs,f.Name)),
                "copy" => File.OpenRead(SourcePath(game,f.Original)),
                _ => throw new InvalidDataException("Unknown source")
            };
            Add(zip,bundle.Build.Data+f.Name,source,f.Bytes,f.Hash);
            written += f.Bytes;
        }
    }

    private void Verify(FileStream file, RuntimeBundle bundle)
    {
        Report(Step.Verifying,85);
        file.Flush(flushToDisk:true);
        file.Position = 0;
        using var zip = new ZipArchive(file,ZipArchiveMode.Read,leaveOpen:true);
        int count = bundle.Files.Length + (HbmenuOnly ? 2 : 3);
        long total = expected.Values.Sum(file => file.size);
        Require(zip.Entries.Count==count && expected.Count==count &&
                expected.ContainsKey(Home)==!HbmenuOnly && (HbmenuOnly || total==bundle.Build.PackageBytes),
                "Wrong output layout");
        long read = 0;
        foreach (var item in zip.Entries)
        {
            Report(Step.Verifying,85+(int)(14*read/total));
            using var source = item.Open();
            Require(expected.Remove(item.FullName,out var pin) && item.Length == pin.size &&
                Hash(source) == pin.hash,"ZIP readback — "+item.FullName);
            read += item.Length;
        }
        Require(read==total && expected.Count==0, "Incomplete package");
    }

    internal GameVersionSnapshot Run(string sourceFolder, string destination)
    {
        Report(Step.Checking,0);
        string game = LocalFolder(sourceFolder);
        var version = CheckVersion(game);
        string output = ValidateOutput(game,destination);
        using var bundle = new RuntimeBundle(version);
        var staging = Directory.CreateTempSubdirectory("Colony-NX-");
        string partial = Path.Combine(Path.GetDirectoryName(output)!,".colony-"+Guid.NewGuid().ToString("N")+".partial");
        bool mine = false;
        try
        {
            var inputs = staging.CreateSubdirectory("source").FullName;
            var outputs = staging.CreateSubdirectory("adapted").FullName;
            using (var temp = new FileStream(partial,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                mine = true;
                Stage(bundle,game,inputs,outputs);
                Pack(bundle,temp,game,inputs,outputs);
                Verify(temp,bundle);
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial,output,overwrite:false);
            mine = false;
            progress?.Report(new BuildProgress(Step.Done,100));
            return version;
        }
        finally
        {
            if (mine) File.Delete(partial);
            staging.Delete(recursive:true);
        }
    }

    internal string ErrorText(Exception error)
    {
        Exception reason = error.GetBaseException();
        if (reason is BuildError expectedError) return russian ? expectedError.Russian : expectedError.Message;
        string intro = russian ? "Не удалось создать ZIP." : "Could not create the ZIP.";
        return intro+Environment.NewLine+reason.Message;
    }
}
