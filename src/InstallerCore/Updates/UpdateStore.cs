using System.Security.Cryptography;
using System.Text.Json;

namespace ColonyNX.Core;

internal static class UpdateStore
{
    internal static string DefaultFolder => Path.Combine(Path.GetDirectoryName(BuildProfileStore.DefaultPath())!, "Updates");

    private static void CheckFolder(string folder)
    {
        if (!SteamGameLocator.LocalPath(folder)) throw new InvalidDataException("A local updates folder is required.");
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
            if (dir.Exists) PackageBuilder.Regular(dir.FullName);
    }

    private static bool Intact(string path, UpdatePackage package)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != package.Size || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        using var input = file.OpenRead();
        return RuntimeBundle.Hash(input) == package.Sha256;
    }

    internal static async Task<string> SaveAsync(Stream source, UpdatePackage asset, UpdateManifest manifest,
        string folder, IProgress<int>? progress, CancellationToken token)
    {
        CheckFolder(folder);
        Directory.CreateDirectory(folder);
        using var staging = new DownloadFolder(folder);
        string temporary = Path.Combine(staging.Path, asset.Name);
        var buffer = new byte[128 * 1024];
        int previous = -1;
        long total = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            buffer.Length, useAsync: true))
        {
            while (true)
            {
                int count = await source.ReadAsync(buffer, token).ConfigureAwait(false);
                if (count == 0) break;
                total += count;
                if (total > asset.Size) throw new InvalidDataException("Update download exceeded its signed size.");
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                int percent = (int)(total * 99 / asset.Size);
                if (percent != previous) progress?.Report(percent);
                previous = percent;
            }
            output.Flush(flushToDisk: true);
        }
        if (total != asset.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != asset.Sha256 ||
            !Intact(temporary, asset))
            throw new InvalidDataException("Update integrity check failed.");
        await File.WriteAllBytesAsync(Path.Combine(staging.Path, UpdateFeed.ManifestName),
            JsonSerializer.SerializeToUtf8Bytes(manifest, UpdateManifest.Json), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        string destination = Path.Combine(folder, $"{manifest.Version}-{asset.Platform}-{asset.Kind}");
        string package = Path.Combine(destination, asset.Name);
        if (Directory.Exists(destination))
        {
            CheckFolder(destination);
            if (!Intact(package, asset)) throw new IOException("An incomplete download already exists in " + destination);
        }
        else staging.Commit(destination);
        progress?.Report(100);
        return package;
    }

    internal static string? LatestVerified(string folder, string rid, string kind, string channel, byte[] key)
    {
        CheckFolder(folder);
        if (!Directory.Exists(folder)) return null;
        string? found = null;
        ReleaseNumber? best = null;
        foreach (var dir in Directory.EnumerateDirectories(folder, $"*-{rid}-{kind}").Take(256))
        {
            try
            {
                CheckFolder(dir);
                var metadata = new FileInfo(Path.Combine(dir, UpdateFeed.ManifestName));
                if (!metadata.Exists || metadata.Length > 32768 || metadata.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var entry = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllBytes(metadata.FullName), UpdateManifest.Json);
                if (entry == null || !entry.Valid(key) || (channel == "stable" && entry.Channel != channel) ||
                    Path.GetFileName(dir) != $"{entry.Version}-{rid}-{kind}" ||
                    ReleaseNumber.Parse(entry.Version) is not { } number ||
                    (best != null && number.CompareTo(best.Value) <= 0)) continue;
                var asset = entry.Select(rid, kind);
                var path = Path.Combine(dir, asset.Name);
                if (Intact(path, asset)) { found = path; best = number; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or BuildError) { }
        }
        return found;
    }

    private sealed class DownloadFolder : IDisposable
    {
        internal string Path { get; }
        private bool owns = true;

        internal DownloadFolder(string root)
        {
            Path = System.IO.Path.Combine(root, ".partial-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        internal void Commit(string destination)
        {
            Directory.Move(Path, destination);
            owns = false;
        }

        public void Dispose()
        {
            if (owns) Directory.Delete(Path, recursive: true);
        }
    }
}
