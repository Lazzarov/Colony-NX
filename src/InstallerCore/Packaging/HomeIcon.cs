using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Mono.Cecil;
using SkiaSharp;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

internal static class HomeIcon
{
    private const int SourceSize = 128;
    private const int Size = 2 * SourceSize;
    private const string SourceHash = "023ec058fd245e2fbe2cdc259b9aeef95fb477eb4a5a6c3bf4af2d0140b27566";

    // Q16 sampling coefficients for the two pixel phases of the original Windows shortcut.
    private static readonly int[][] Weights =
    [
        [-4068, 21299, 51517, -2947, -265],
        [-289, -2771, 51821, 20771, -3996]
    ];

    internal static byte[] Create(string gameAssembly)
    {
        using var module = ModuleDefinition.ReadModule(gameAssembly);
        var resource = (EmbeddedResource)module.Resources.Single(r => r.Name == "RimWorld.ico");
        byte[] icon = resource.GetResourceData();
        Require(Hash(icon) == SourceHash, "Icon source");
        var entry = icon.AsSpan(6 + 4 * 16, 16);
        int start = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
        var info = new SKImageInfo(SourceSize, SourceSize, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var image = SKBitmap.Decode(icon.AsSpan(start, length).ToArray(), info)
            ?? throw new InvalidDataException("Invalid icon source.");
        byte[] source = image.Bytes;
        for (int i = 0; i < source.Length; i += 4)
            for (int c = 0; c < 3; c++)
                source[i + c] = Multiply(source[i + c], source[i + 3]);

        var upscaled = DoubleAxis(DoubleAxis(source, false), true);
        Composite(upscaled);
        Sharpen(upscaled);
        using var bitmap = new SKBitmap(Size, Size, SKColorType.Bgra8888, SKAlphaType.Opaque);
        Marshal.Copy(upscaled, 0, bitmap.GetPixels(), upscaled.Length);
        using var pixels = bitmap.PeekPixels();
        using var jpeg = pixels.Encode(new SKJpegEncoderOptions(100,
            SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore))
            ?? throw new InvalidDataException("Failed to encode the HOME icon.");
        return HomeJpeg.UseStandardTables(jpeg.ToArray());
    }

    private static byte Multiply(int a, int b) => (byte)((a * b + 127) / 255);

    private static byte[] DoubleAxis(byte[] source, bool vertical)
    {
        var result = new byte[source.Length * 2];
        int rows = vertical ? Size : SourceSize;
        int stride = vertical ? Size * 4 : 4;
        for (int row = 0; row < rows; row++)
        for (int x = 0; x < Size; x++)
        {
            int read = vertical ? row * 4 : row * SourceSize * 4;
            int write = (vertical ? row + x * Size : row * Size + x) * 4;
            var kernel = Weights[x & 1];
            for (int c = 0; c < 4; c++)
            {
                int value = 1 << 15;
                for (int i = 0; i < kernel.Length; i++)
                {
                    int pos = x / 2 + i - 2;
                    if ((uint)pos < SourceSize) value += source[read + pos * stride + c] * kernel[i];
                }
                result[write + c] = (byte)Math.Clamp(value >> 16, 0, 255);
            }
        }
        return result;
    }

    private static void Composite(byte[] pixels)
    {
        ReadOnlySpan<byte> background = [38, 30, 24];
        for (int y = 0; y < Size; y++)
        {
            bool previousOpaque = false;
            for (int x = 0; x < Size; x += 4)
            {
                bool opaque = true;
                for (int dx = 0; dx < 4; dx++)
                {
                    int p = (y * Size + x + dx) * 4;
                    int alpha = pixels[p + 3];
                    opaque &= alpha == 255;
                    // The 24-bit GDI+ writer clears four extra bytes after an opaque four-pixel group.
                    for (int c = 0; c < 3; c++)
                        if (!previousOpaque || 3 * dx + c >= 4)
                            pixels[p + c] = (byte)Math.Min(255, pixels[p + c] + Multiply(background[c], 255 - alpha));
                    pixels[p + 3] = 255;
                }
                previousOpaque = opaque;
            }
        }
    }

    private static void Sharpen(byte[] pixels)
    {
        var original = (byte[])pixels.Clone();
        for (int y = 2; y < Size - 2; y++)
        for (int x = 2; x < Size - 2; x++)
        for (int c = 0; c < 3; c++)
        {
            int p = (y * Size + x) * 4 + c;
            int min = 255, max = 0, sum = 0;
            for (int j = -2; j <= 2; j++)
            for (int i = -2; i <= 2; i++)
            {
                int sample = original[p + (j * Size + i) * 4];
                min = Math.Min(min, sample);
                max = Math.Max(max, sample);
                sum += sample;
            }
            if (max - min < 32) continue;
            int value = original[p];
            pixels[p] = (byte)Math.Clamp(value + (25 * value - sum) * 7 / 100, min, max);
        }
    }
}
