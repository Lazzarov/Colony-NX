using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ColonyNX.Core;

internal static class UpdateChecks
{
    private sealed class GitHub : HttpMessageHandler
    {
        public byte[] Catalog = [], Manifest = [], Package = [];
        public int Downloads;
        public bool WrongHost;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string url = request.RequestUri!.AbsoluteUri;
            byte[] data;
            if (url.StartsWith("https://api.github.com/repos/Lazzarov/Colony-NX/releases?", StringComparison.Ordinal))
                data = Catalog;
            else if (url.StartsWith(ReleaseInfo.Repository + "/releases/download/v", StringComparison.Ordinal))
            {
                if (url.EndsWith("/" + UpdateFeed.ManifestName, StringComparison.Ordinal)) data = Manifest;
                else { Downloads++; data = Package; }
            }
            else throw new Exception("Unexpected request");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = WrongHost ? new HttpRequestMessage(HttpMethod.Get, "https://example.org/") : request,
                Content = new ByteArrayContent(data)
            };
            return Task.FromResult(response);
        }
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }

    private static async Task Reject(Func<Task> action, string scenario)
    {
        try { await action(); }
        catch (Exception ex) when (ex is InvalidDataException or OperationCanceledException or JsonException or IOException) { return; }
        throw new Exception("Missing rejection: " + scenario);
    }

    internal static void VerifyRelease(string folder)
    {
        string path = Path.Combine(folder, UpdateFeed.ManifestName);
        var release = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllBytes(path), UpdateManifest.Json)!;
        Require(release.Valid(UpdateManifest.PublicKey()) && release.Version == ReleaseInfo.Version &&
            release.GameVersion == SupportedGame.Version && release.PortBuild == ReleaseInfo.PortBuild &&
            release.PortVersion == ReleaseInfo.PortVersion && release.Assets.Length == 10, "Invalid release signature");
        foreach (var item in release.Assets)
        {
            using var stream = File.OpenRead(Path.Combine(folder, item.Name));
            Require(stream.Length == item.Size && Convert.ToHexStringLower(SHA256.HashData(stream)) == item.Sha256, item.Name);
        }
        Console.WriteLine("Verified signed release, versions, all ten package sizes and checksums.");
    }

    internal static async Task Run()
    {
        var temp = Directory.CreateTempSubdirectory("colony-updates-");
        try { await Check(temp.FullName); }
        finally { temp.Delete(true); }
    }

    private static async Task Check(string root)
    {
        const string rid = "linux-x64";
        using var key = RSA.Create(2048);
        var publicKey = key.ExportSubjectPublicKeyInfo();
        var github = new GitHub();
        using var http = new HttpClient(github);
        var feed = new UpdateFeed(http, publicKey, "0.20.25-beta.3", rid);
        UpdateManifest Signed(string version, byte[] payload)
        {
            var file = new UpdatePackage(rid, "app", "Colony-NX-linux-x64.tar.gz", payload.Length,
                Convert.ToHexStringLower(SHA256.HashData(payload)));
            var draft = new UpdateManifest(1, "beta", version, "68bd14b-20261118T073011Z-game", "0.20.26",
                SupportedGame.Version, [file], "");
            var signed = draft with { Signature = Convert.ToBase64String(key.SignData(draft.Payload(), HashAlgorithmName.SHA256,
                RSASignaturePadding.Pss)) };
            github.Manifest = JsonSerializer.SerializeToUtf8Bytes(signed, UpdateManifest.Json);
            github.Package = payload;
            github.Catalog = JsonSerializer.SerializeToUtf8Bytes(new[]
            {
                new { draft = false, prerelease = false, tag_name = "v0.20.24-beta.2", assets = Array.Empty<object>() },
                new { draft = true, prerelease = false, tag_name = "v9.0.0", assets = Array.Empty<object>() },
                new { draft = false, prerelease = true, tag_name = "v" + version, assets = new object[] { new { name = UpdateFeed.ManifestName } } }
            });
            return signed;
        }

        Require(ReleaseNumber.Parse("0.20.25-beta.10")!.Value.CompareTo(ReleaseNumber.Parse("0.20.25-beta.9")!.Value) > 0,
            "Numeric beta order");
        Require(ReleaseNumber.Parse("0.20.25")!.Value.CompareTo(ReleaseNumber.Parse("0.20.25-beta.20")!.Value) > 0,
            "Final version follows beta");
        foreach (var bad in new[] { "0.20.25/22", "1.0", "1.0.0-beta.0", "1.0.0\n", "1.2147483648.1", "1.0.0-beta.5.0", "../4" })
            Require(ReleaseNumber.Parse(bad) == null, "Accepted invalid version " + bad);
        var first = Signed("0.20.25-beta.4", "first"u8.ToArray());
        var offer = await feed.CheckAsync("beta", "app", default) ?? throw new Exception("Missing release");
        Require(offer.PortChanged && offer.Manifest!.Valid(publicKey) && github.Downloads == 0, "Discovery downloaded a package");
        Require(await feed.CheckAsync("stable", "app", default) == null, "Prerelease reached stable");
        await Reject(() => feed.CheckAsync("beta", "cli", default), "CLI platform mismatch");
        await Reject(() => feed.StageAsync(offer, "stable", "app", root, null, default), "wrong channel");
        await Reject(() => feed.StageAsync(offer with { Version = "0.20.25-beta.6" }, "beta", "app", root, null, default),
            "release tag mismatch");
        await Reject(() => feed.StageAsync(offer with { Manifest = first with { PortVersion = "1.0.0" } }, "beta", "app", root, null, default),
            "signed fields modified");
        await Reject(() => feed.StageAsync(offer with { Manifest = first with { Signature = "invalid" } }, "beta", "app", root, null, default),
            "invalid signature");
        Require(github.Downloads == 0, "Downloaded an untrusted file");
        var saved = await feed.StageAsync(offer, "beta", "app", root, null, default);
        Require(File.ReadAllText(saved) == "first", "Incorrect staged content");
        var next = Signed("0.20.25-beta.10", "second"u8.ToArray());
        var newer = await feed.CheckAsync("beta", "app", default) ?? throw new Exception("New version lost");
        var older = new UpdateFeed(http, publicKey, "0.21.0", rid);
        Require(await older.CheckAsync("beta", "app", default) == null, "Downgrade offered");
        await Reject(() => older.StageAsync(newer, "beta", "app", root, null, default), "downgrade");
        github.WrongHost = true;
        await Reject(() => feed.CheckAsync("beta", "app", default), "unexpected redirect host");
        github.WrongHost = false;
        foreach (string value in new[] { "SECOND", "lo", "far too long" })
        {
            github.Package = Encoding.UTF8.GetBytes(value);
            await Reject(() => feed.StageAsync(newer, "beta", "app", root, null, default), value);
        }
        github.Package = "second"u8.ToArray();
        await Reject(() => feed.StageAsync(newer, "beta", "app", root, null, new CancellationToken(true)), "cancel");
        Require(File.ReadAllText(saved) == "first" && Directory.GetDirectories(root).Length == 1, "Staging damaged previous version");
        var current = await feed.StageAsync(newer, "beta", "app", root, null, default);
        string? Latest() => UpdateStore.LatestVerified(root, rid, "app", "beta", publicKey);
        Require(Latest() == current, "Latest signed download unavailable");
        File.WriteAllText(current, "broken");
        Require(Latest() == saved && File.ReadAllText(saved) == "first", "Fallback to verified download failed");
        Require(!Directory.EnumerateDirectories(root, ".partial-*").Any(), "Partial downloads were not removed");
        github.Catalog = "[{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v0.22.0\",\"assets\":[]}]"u8.ToArray();
        var manual = await feed.CheckAsync("beta", "app", default);
        Require(manual is { Manifest: null }, "Unsigned release should only link to GitHub");
        await Reject(() => feed.StageAsync(manual!, "beta", "app", root, null, default), "unsigned download");
        Require(!next.Valid(UpdateManifest.PublicKey()), "Test key trusted by the release build");
        Console.WriteLine("Updates passed: channels, versions, signatures, platform binding, size, hash, cancellation and fallback.");
    }
}
