using System.Net;
using System.Text.Json;

namespace ColonyNX.Core;

internal sealed record UpdateOffer(string Version, UpdateManifest? Manifest)
{
    internal bool PortChanged => Manifest != null && Manifest.PortBuild != ReleaseInfo.PortBuild;
    internal string Page => ReleaseInfo.Repository + "/releases/tag/v" + Version;
}

internal sealed class UpdateFeed
{
    internal const string ManifestName = "Colony-NX-updates.json";
    private const string ListUrl = "https://api.github.com/repos/Lazzarov/Colony-NX/releases?per_page=50";
    private static readonly HttpClient Shared = CreateClient();
    private readonly HttpClient http;
    private readonly byte[] key;
    private readonly string current;
    private readonly string platform;

    internal UpdateFeed() : this(Shared, UpdateManifest.PublicKey(), ReleaseInfo.Version, ReleaseInfo.Platform) { }

    internal UpdateFeed(HttpClient client, byte[] publicKey, string currentVersion, string rid)
    {
        http = client;
        key = publicKey.ToArray();
        current = currentVersion;
        platform = rid;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            UseCookies = false, AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Colony-NX/" + ReleaseInfo.Version);
        return client;
    }

    private static string AssetUrl(string version, string file) =>
        $"{ReleaseInfo.Repository}/releases/download/v{version}/{file}";

    private async Task<HttpResponseMessage> OpenAsync(string url, long limit, CancellationToken token)
    {
        Uri target = new(url);
        for (int hop = 0; hop <= 4; hop++)
        {
            RequireGitHub(target);
            var response = await http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            try
            {
                RequireGitHub(response.RequestMessage?.RequestUri);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    if (response.Headers.Location is not { } location) throw new InvalidDataException("Missing release redirect.");
                    target = new Uri(target, location);
                    response.Dispose();
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new HttpRequestException($"GitHub returned HTTP {(int)response.StatusCode}.");
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Release data is too large.");
                return response;
            }
            catch { response.Dispose(); throw; }
        }
        throw new InvalidDataException("Too many release redirects.");
    }

    private static void RequireGitHub(Uri? uri)
    {
        if (uri == null || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.IdnHost is not ("api.github.com" or "github.com" or "release-assets.githubusercontent.com" or
                "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
            throw new InvalidDataException("Unexpected release download host.");
    }

    private async Task<byte[]> ReadAsync(string url, int limit, CancellationToken token)
    {
        using var response = await OpenAsync(url, limit, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[16384];
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0) break;
            if (body.Length + read > limit) throw new InvalidDataException("Oversized GitHub response.");
            body.Write(buffer, 0, read);
        }
        return body.ToArray();
    }

    private static bool Accepts(string channel, ReleaseNumber number) =>
        channel == "beta" || (channel == "stable" && number.Beta == null);

    internal async Task<UpdateOffer?> CheckAsync(string channel, string kind, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var data = await ReadAsync(ListUrl, 2 << 20, limit.Token).ConfigureAwait(false);
        using var json = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 24 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid GitHub releases.");
        ReleaseNumber latest = ReleaseNumber.Parse(current) ?? throw new InvalidDataException("Invalid installed version.");
        string? version = null;
        bool signed = false;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || (channel == "stable" && release.GetProperty("prerelease").GetBoolean()))
                continue;
            var tag = release.GetProperty("tag_name").GetString();
            if (tag is not { Length: > 1 } || tag[0] != 'v' || ReleaseNumber.Parse(tag[1..]) is not { } parsed ||
                parsed.CompareTo(latest) <= 0 || !Accepts(channel, parsed)) continue;
            latest = parsed;
            version = tag[1..];
            signed = release.GetProperty("assets").EnumerateArray().Any(asset => asset.GetProperty("name").GetString() == ManifestName);
        }
        if (version == null) return null;
        if (!signed) return new UpdateOffer(version, null);
        var bytes = await ReadAsync(AssetUrl(version, ManifestName), 32768, limit.Token).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(bytes, UpdateManifest.Json)
            ?? throw new InvalidDataException("Release metadata is missing.");
        Validate(manifest, channel, kind, version);
        return new UpdateOffer(version, manifest);
    }

    private UpdatePackage Validate(UpdateManifest manifest, string channel, string kind, string version)
    {
        if (!manifest.Valid(key) || manifest.Version != version ||
            ReleaseNumber.Parse(version) is not { } target || !Accepts(channel, target) ||
            target.CompareTo(ReleaseNumber.Parse(current)!.Value) <= 0)
            throw new InvalidDataException("Cannot verify the release signature, version or channel.");
        return manifest.Select(platform, kind);
    }

    internal async Task<string> StageAsync(UpdateOffer offer, string channel, string kind, string folder,
        IProgress<int>? progress, CancellationToken token)
    {
        var manifest = offer.Manifest ?? throw new InvalidDataException("This release has no signed download.");
        var file = Validate(manifest, channel, kind, offer.Version);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await OpenAsync(AssetUrl(offer.Version, file.Name), file.Size, lifetime.Token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(lifetime.Token).ConfigureAwait(false);
        return await UpdateStore.SaveAsync(stream, file, manifest, folder, progress, lifetime.Token).ConfigureAwait(false);
    }
}
