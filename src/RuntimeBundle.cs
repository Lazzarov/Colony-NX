using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace ColonyNX;

internal sealed record PackFile(string Name, long Bytes, string Hash, string Kind,
    string Source = null, long InputBytes = 0, string InputHash = null)
{
    internal string Original => Source ?? Name;
    internal long SourceSize => InputBytes == 0 ? Bytes : InputBytes;
    internal string SourceHash => InputHash ?? Hash;
}

internal sealed class RuntimeBundle : IDisposable
{
    internal const string BundleHash = "cde87613f834a939059cb02f86a3679c5cb7ba4538bcd33fa9f050e27cf6ee74";
    internal const string Root = "switch/RimWorld-NX/";
    internal const string Data = Root + "34ba892-20261219T003234Z-game/";
    internal const string App = Root + "RimWorld.nro";
    internal const string Home = "RimWorld.nsp";
    internal const string Notice = Root + "licenses/nx-hbloader.txt";
    internal const string AppHash = "889cf5c5a52d1cfeb9a47a7e9e96388b2cc287dbf13e2241ca263c0119d6d6a7";
    internal const string HomeHash = "6c8390022e2bcfed384a3622c6928d0c3431b3279b40558671d17fde60a15706";
    internal const string LicenseHash = "db88a9c4d4d3148cbe397ca0acb7886e7aebcc8b984d4ce3b949e9caabdc7223";
    internal const string ExeHash = "05408d85f2650134eef5d9dda1dbd5567199960046b12e9b3a542c90800e1fc3";

    private readonly ZipArchive archive;
    internal readonly PackFile[] Files;
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
    internal static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }

    private static Stream CheckedStream()
    {
        var stream = typeof(RuntimeBundle).Assembly.GetManifestResourceStream("host.zip");
        if (stream == null) throw new InvalidDataException("Missing runtime");
        if (Hash(stream) != BundleHash)
        {
            stream.Dispose();
            throw new InvalidDataException("Invalid runtime checksum");
        }
        stream.Position = 0;
        return stream;
    }

    public RuntimeBundle()
    {
        archive = new ZipArchive(CheckedStream(), ZipArchiveMode.Read);
        try
        {
            Files = JsonSerializer.Deserialize<PackFile[]>(Read("files.json"));
            Require(Files is { Length: 1666 } && Files.Count(x => x.Kind == "runtime") == 173 &&
                Files.Count(x => x.Kind == "patch") == 7 && Files.Count(x => x.Kind == "copy") == 1486,
                "Invalid package manifest");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var expected = new HashSet<string>(StringComparer.Ordinal)
                { "port.bin", "home.bin", "files.json", "Nx.LaunchArt.dll", "nx-hbloader.txt" };
            foreach (var f in Files)
            {
                Require(names.Add(f.Name) && Safe(f.Name) && Safe(f.Original) && f.Bytes is > 0 and <= 300L << 20,
                    "Unexpected game path");
                if (f.Kind == "runtime")
                    Require(f.Name.EndsWith(".dll", StringComparison.Ordinal) && !f.Name.Contains('/') &&
                        expected.Add("managed/" + f.Name), "Invalid runtime entry");
            }
            Require(expected.Count == archive.Entries.Count && expected.SetEquals(archive.Entries.Select(e => e.FullName)),
                "Unexpected runtime component");
        }
        catch { archive.Dispose(); throw; }
    }

    private static bool Safe(string name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 200 && name.IndexOfAny(['\\',':','\0']) < 0 &&
        (!name.Contains('/') || name.StartsWith("Data/Core/", StringComparison.Ordinal) ||
        name.StartsWith("Rendering/", StringComparison.Ordinal)) &&
        name.Split('/').All(p => p.Length != 0 && p[0] != '.' && p.TrimEnd('.', ' ') == p);

    internal static void Export(string path)
    {
        using var source = CheckedStream();
        using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
    }

    internal Stream Open(string name) => (archive.GetEntry(name) ??
        throw new InvalidDataException("Missing component " + name)).Open();

    internal byte[] Read(string name)
    {
        var item = archive.GetEntry(name) ?? throw new InvalidDataException("Missing component " + name);
        Require(item.Length > 0 && item.Length < 32 << 20, "Runtime component length");
        using var stream = item.Open();
        var result = new byte[checked((int)item.Length)];
        stream.ReadExactly(result);
        return result;
    }

    public void Dispose() => archive.Dispose();
}
