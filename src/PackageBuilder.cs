using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

internal enum Step { Checking, Adapting, Artwork, Writing, Verifying, Done }
internal readonly record struct BuildProgress(Step Step, int Percent);
internal sealed class BuildError(string english, string russian) : Exception(english)
{
    internal string Russian { get; } = russian;
}

internal sealed class PackageBuilder(bool russian, IProgress<BuildProgress> progress, CancellationToken token)
{
    internal const string Version = "1.7.5021 rev1365";
    internal const string FileName = "Colony-NX-0.20.24-beta.2.zip";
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

    private static void Regular(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new BuildError("Choose the original folder. Links and junctions are not supported.",
                "Выберите исходную папку. Символические ссылки и точки соединения не поддерживаются.");
    }

    private static string LocalFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            throw new BuildError("Choose an existing folder.", "Выберите существующую папку.");
        var directory = new DirectoryInfo(Path.GetFullPath(path));
        if (directory.FullName.StartsWith(@"\\",StringComparison.Ordinal) ||
            new DriveInfo(directory.Root.FullName).DriveType == DriveType.Network)
            throw new BuildError("Use a folder on a local drive.", "Выберите папку на локальном диске.");
        for (var node=directory; node!=null; node=node.Parent) Regular(node.FullName);
        return Path.TrimEndingDirectorySeparator(directory.FullName);
    }

    private static string SourcePath(string game, string relative)
    {
        string path = game;
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path,part);
            if (!Path.Exists(path)) throw new BuildError($"Missing game file or folder — {relative}",
                $"В папке игры отсутствует файл или папка — {relative}");
            Regular(path);
        }
        return path;
    }

    private static FileStream OpenVerifiedInput(string game, string name, long size, string digest)
    {
        string path = SourcePath(game,name);
        var stream = File.OpenRead(path);
        try
        {
            if (stream.Length != size || Hash(stream) != digest)
                throw new BuildError($"The file {name} differs from the supported Windows build ({Version}). Verify the game files.",
                    $"Файл {name} отличается от версии для Windows {Version}. Проверьте целостность игры.");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private static void CheckVersion(string game)
    {
        if (!File.Exists(Path.Combine(game,"RimWorld.exe")) || !File.Exists(Path.Combine(game,"Version.txt")))
            throw new BuildError("Select the folder containing RimWorld.exe and Version.txt.",
                "Выберите папку, где лежат RimWorld.exe и Version.txt.");
        var version = SourcePath(game,"Version.txt");
        if (new FileInfo(version).Length > 80 || File.ReadAllText(version).Trim() != Version)
            throw new BuildError($"This beta requires RimWorld {Version} for Windows.",
                $"Для этой беты нужна RimWorld {Version} для Windows.");
        using var exe = OpenVerifiedInput(game,"RimWorld.exe",208384,ExeHash);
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
        string folder = LocalFolder(Path.GetDirectoryName(path));
        string rel = Path.GetRelativePath(game,folder);
        if (!Path.IsPathRooted(rel) && rel!=".." && !rel.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal))
            throw new BuildError("Save the ZIP outside the game folder.", "Сохраните ZIP за пределами папки игры.");
        return path;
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
            Report(Step.Checking,1+24*seen++/1493);
            using var source = OpenVerifiedInput(game,item.Original,item.SourceSize,item.SourceHash);
            // Isolate Cecil resolution from all unselected files, including mods.
            if (!item.Name.EndsWith(".dll",StringComparison.Ordinal)) continue;
            using var target = new FileStream(Path.Combine(inputs,item.Name),FileMode.CreateNew,FileAccess.Write);
            Copy(source,target);
        }
        // A self-contained, single-file Windows runtime has no framework DLLs
        // on disk. Resolve attribute types against the target runtime instead.
        foreach (var item in bundle.Files.Where(f => f.Kind == "runtime" && f.Name != "Nx.Game.dll"))
        {
            using var source = bundle.Open("managed/"+item.Name);
            using var target = new FileStream(Path.Combine(inputs,item.Name),FileMode.CreateNew,FileAccess.Write);
            Copy(source,target);
        }
        var adapter = bundle.Read("managed/Nx.Game.dll");
        Require(Hash(adapter) == bundle.Files.Single(f => f.Name == "Nx.Game.dll").Hash, "Platform adapter");
        using (var file = new FileStream(Path.Combine(outputs,"Nx.Game.dll"),FileMode.CreateNew,FileAccess.Write))
            file.Write(adapter);
        int index = 0;
        foreach (var item in bundle.Files.Where(f => f.Kind == "patch"))
        {
            Report(Step.Adapting,25+index++*3);
            var input = Path.Combine(inputs,item.Name);
            var output = Path.Combine(outputs,item.Name);
            GamePatch.Rewrite(input,output);
            if (item.Name == "Assembly-CSharp.dll")
                Require(GamePatch.AuditGameCode(input,output) == 90656,"Game method audit");
            using var patched = File.OpenRead(output);
            Require(patched.Length == item.Bytes && Hash(patched) == item.Hash, "Adapted file " + item.Name);
        }
    }

    private void Add(ZipArchive zip, string name, Stream source, long length, string hash)
    {
        token.ThrowIfCancellationRequested();
        expected.Add(name,(length,hash));
        var entry = zip.CreateEntry(name, name == Data+"Assets.zip" ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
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
        if (!HbmenuOnly) AddData(zip,Home,home,HomeHash);
        AddData(zip,App,app,Hash(app));
        AddData(zip,Notice,bundle.Read("nx-hbloader.txt"),LicenseHash);
        long written = 0, total = bundle.Files.Sum(f => f.Bytes);
        foreach (var f in bundle.Files)
        {
            Report(Step.Writing,54+(int)(31*written/total));
            using Stream source = f.Kind switch {
                "runtime" => bundle.Open("managed/"+f.Name),
                "patch" => File.OpenRead(Path.Combine(outputs,f.Name)),
                "copy" => File.OpenRead(SourcePath(game,f.Original)),
                _ => throw new InvalidDataException("Unknown source")
            };
            Add(zip,Data+f.Name,source,f.Bytes,f.Hash);
            written += f.Bytes;
        }
    }

    private void Verify(FileStream file)
    {
        Report(Step.Verifying,85);
        file.Flush(flushToDisk:true);
        file.Position = 0;
        using var zip = new ZipArchive(file,ZipArchiveMode.Read,leaveOpen:true);
        int count = HbmenuOnly ? 1668 : 1669;
        long total = expected.Values.Sum(file => file.size);
        Require(zip.Entries.Count==count && expected.Count==count &&
                expected.ContainsKey(Home)==!HbmenuOnly && (HbmenuOnly || total==466761648),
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

    internal void Run(string sourceFolder, string destination)
    {
        Report(Step.Checking,0);
        string game = LocalFolder(sourceFolder);
        CheckVersion(game);
        string output = ValidateOutput(game,destination);
        using var bundle = new RuntimeBundle();
        var staging = Directory.CreateTempSubdirectory("Colony-NX-");
        string partial = Path.Combine(Path.GetDirectoryName(output),".colony-"+Guid.NewGuid().ToString("N")+".partial");
        bool mine = false;
        try
        {
            var inputs = staging.CreateSubdirectory("source").FullName;
            var outputs = staging.CreateSubdirectory("adapted").FullName;
            Stage(bundle,game,inputs,outputs);
            using (var temp = new FileStream(partial,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                mine = true;
                Pack(bundle,temp,game,inputs,outputs);
                Verify(temp);
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial,output,overwrite:false);
            mine = false;
            progress?.Report(new BuildProgress(Step.Done,100));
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
