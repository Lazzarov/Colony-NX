using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ColonyNX.Core;

internal readonly partial record struct ReleaseNumber(int Major, int Minor, int Patch, int? Beta) : IComparable<ReleaseNumber>
{
    [GeneratedRegex(@"\A(0|[1-9]\d{0,6})\.(0|[1-9]\d{0,6})\.(0|[1-9]\d{0,6})(?:-beta\.([1-9]\d{0,6}))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Pattern();

    internal static ReleaseNumber? Parse(string? value)
    {
        if (value is not { Length: > 0 and <= 48 } || !value.All(char.IsAscii)) return null;
        var match = Pattern().Match(value);
        if (!match.Success) return null;
        int Read(int i) => int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture);
        return new(Read(1), Read(2), Read(3), match.Groups[4].Success ? Read(4) : null);
    }

    public int CompareTo(ReleaseNumber other) =>
        (Major, Minor, Patch, Beta ?? int.MaxValue).CompareTo((other.Major, other.Minor, other.Patch, other.Beta ?? int.MaxValue));
}

internal sealed record UpdatePackage(string Platform, string Kind, string Name, long Size, string Sha256)
{
    internal static string? ExpectedName(string platform, string kind)
    {
        if (platform is not ("win-x64" or "linux-x64" or "linux-arm64" or "osx-x64" or "osx-arm64")) return null;
        if (kind == "cli") return platform == "win-x64" ? "Colony-NX-CLI-win-x64.zip" : $"Colony-NX-CLI-{platform}.tar.gz";
        if (kind != "app") return null;
        if (platform == "win-x64") return "Colony-NX-Installer.exe";
        return platform.StartsWith("osx-", StringComparison.Ordinal) ? $"Colony-NX-{platform}.dmg" : $"Colony-NX-{platform}.tar.gz";
    }

    internal bool Valid() => Name is { Length: > 0 } && Name == ExpectedName(Platform, Kind) &&
        Size is > 0 and <= 200L << 20 && Sha256 is { Length: 64 } && Sha256.All(char.IsAsciiHexDigitLower);
}

internal sealed record UpdateManifest(int Schema, string Channel, string Version, string PortBuild, string PortVersion,
    string GameVersion, UpdatePackage[] Assets, string Signature)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        AllowDuplicateProperties = false,
        MaxDepth = 8
    };

    internal byte[] Payload()
    {
        var lines = new List<string> { "Colony-NX/1", Channel, Version, PortBuild, PortVersion, GameVersion };
        foreach (var asset in Assets.OrderBy(a => a.Platform, StringComparer.Ordinal).ThenBy(a => a.Kind, StringComparer.Ordinal))
            lines.Add(FormattableString.Invariant($"{asset.Platform} {asset.Kind} {asset.Name} {asset.Size} {asset.Sha256}"));
        return Encoding.UTF8.GetBytes(string.Join('\n', lines));
    }

    internal bool Valid(byte[] publicKey)
    {
        var number = ReleaseNumber.Parse(Version);
        if (Schema != 1 || number is null || Channel != (number.Value.Beta == null ? "stable" : "beta") ||
            ReleaseNumber.Parse(PortVersion) is not { Beta: null } ||
            PortBuild is not { Length: >= 8 and < 90 } || !PortBuild.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ||
            GameVersion is not { Length: > 0 and <= 64 } || !GameVersion.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.') ||
            Assets is not { Length: > 0 and <= 10 } || Assets.Any(a => a == null || !a.Valid()) ||
            Assets.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count() != Assets.Length ||
            Signature is not { Length: >= 32 and <= 1024 }) return false;
        using var verifier = RSA.Create();
        try
        {
            verifier.ImportSubjectPublicKeyInfo(publicKey, out int used);
            return used == publicKey.Length && verifier.KeySize >= 2048 &&
                verifier.VerifyData(Payload(), Convert.FromBase64String(Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException) { return false; }
    }

    internal UpdatePackage Select(string platform, string kind) =>
        Assets.SingleOrDefault(a => a.Platform == platform && a.Kind == kind)
        ?? throw new InvalidDataException("This release has no package for the selected platform.");

    internal static byte[] PublicKey()
    {
        using var stream = typeof(UpdateManifest).Assembly.GetManifestResourceStream("ReleasePublicKey.txt")
            ?? throw new InvalidDataException("Missing release verification key.");
        using var reader = new StreamReader(stream);
        return Convert.FromBase64String(reader.ReadToEnd().Trim());
    }
}
