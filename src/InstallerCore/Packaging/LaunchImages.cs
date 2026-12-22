using System.Runtime.InteropServices;
using System.Runtime.Loader;
using SkiaSharp;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

internal static class LaunchImages
{
    private static SKImage Decode(object[] pixels, int width, int height, string alpha)
    {
        Require((int)pixels[0] == width && (int)pixels[1] == height && (string)pixels[4] == alpha,
            "Launch texture dimensions");
        var format = alpha == "Opaque" ? SKAlphaType.Opaque : SKAlphaType.Unpremul;
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, format);
        for (int y = 0; y < height; y++)
            Marshal.Copy((byte[])pixels[3], y * (int)pixels[2], bitmap.GetPixels() + y * bitmap.RowBytes, width * 4);
        return SKImage.FromBitmap(bitmap);
    }

    private static (object[] Planet, object[] Title) ReadTextures(RuntimeBundle bundle, string inputs, string assets)
    {
        var context = new AssemblyLoadContext("LaunchArt", isCollectible: true);
        try
        {
            foreach (string file in new[] { "Waylith.dll", "AssetRipper.TextureDecoder.dll", "ZstdSharp.dll" })
            {
                var item = bundle.Files.Single(x => x.Name == file);
                var data = File.ReadAllBytes(Path.Combine(inputs, file));
                Require(Hash(data) == item.SourceHash, "Texture decoder " + file);
                using var buffer = new MemoryStream(data, false);
                var loaded = context.LoadFromStream(buffer);
                Require(loaded.GetName().Name + ".dll" == file, "Decoder identity");
            }
            using var helper = new MemoryStream(bundle.Read(bundle.Build.Prefix + "Nx.LaunchArt.dll"), false);
            var read = context.LoadFromStream(helper).GetType("GameLaunchArt", true)!.GetMethod("Read")!;
            var title = (object[])read.Invoke(null, [assets, "GameTitle", 1024])!;
            var planet = (object[])read.Invoke(null, [assets, "BGPlanet", 2048])!;
            return (planet, title);
        }
        finally { context.Unload(); }
    }

    private static byte[] Splash(RuntimeBundle bundle, string inputs, string assets)
    {
        using var pinned = File.OpenRead(assets);
        Require(Hash(pinned) == bundle.Files.Single(x => x.Name == "Assets.zip").Hash, "Launch archive");
        var pixels = ReadTextures(bundle, inputs, assets);
        using var background = Decode(pixels.Planet, 2000, 1250, "Opaque");
        using var title = Decode(pixels.Title, bundle.Build.TitleWidth, bundle.Build.TitleHeight, "Straight");
        using var bitmap = new SKBitmap(1280, 1120, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = new SKColor(3, 7, 12, 55) };
        var sampling = new SKSamplingOptions(SKCubicResampler.CatmullRom);
        canvas.DrawImage(background, SKRect.Create(0, -40, 1280, 800), sampling);
        canvas.DrawRect(0, 0, 1280, 720, paint);
        canvas.DrawImage(title, SKRect.Create(787, 288, 416, 59), sampling);
        using var surface = SKImage.FromBitmap(bitmap);
        using var stream = typeof(LaunchImages).Assembly.GetManifestResourceStream("LaunchLabels.png")
            ?? throw new InvalidDataException("Missing launch labels.");
        using var labels = SKImage.FromEncodedData(stream);
        Require(labels.Width == 640 && labels.Height == 800, "Launch labels");
        for (int i = 0; i < 10; i++)
        {
            int x = 640 * (i % 2), y = 720 + 80 * (i / 2);
            canvas.DrawImage(surface, SKRect.Create(640, 352, 640, 80), SKRect.Create(x, y, 640, 80));
            canvas.DrawImage(labels, SKRect.Create(0, i * 80, 640, 80), SKRect.Create(x, y, 640, 80));
            if (i >= 4) continue;
            for (int n = 0; n < 4; n++)
            {
                paint.Color = n <= i ? new SKColor(196, 216, 232) : new SKColor(69, 83, 96);
                canvas.DrawRect(x + 283 + 37 * n, y + 60, 33, 2, paint);
            }
        }
        canvas.Flush();
        for (int quality = 95; quality >= 80; quality--)
        {
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (encoded.Size > bundle.Build.SplashCapacity) continue;
            using var check = SKCodec.Create(encoded);
            Require(check.Info.Width == 1280 && check.Info.Height == 1120, "Launch JPEG");
            return encoded.ToArray();
        }
        throw new InvalidDataException("Launch image is too large.");
    }

    internal static (byte[]? Home, byte[] App) Create(RuntimeBundle bundle, string inputs, string assets)
    {
        var icon = HomeIcon.Create(Path.Combine(inputs, "RimWorld.dll"));
        var (home, app) = LaunchSlots.Fill(bundle.Read("home.bin"), bundle.Read(bundle.Build.Prefix + "port.bin"), icon, bundle.Build.IconOffset);
        Require(!app.AsSpan(bundle.Build.SplashOffset, bundle.Build.SplashCapacity).ContainsAnyExcept((byte)0), "Launch image slot");
        Splash(bundle, inputs, assets).CopyTo(app, bundle.Build.SplashOffset);
        return (home, app);
    }
}
