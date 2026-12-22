using SkiaSharp;

if (args is not [var destination])
    throw new ArgumentException("Expected a new PNG path.");
string[] messages =
[
    "Checking game files…", "Preparing your profile…", "Starting .NET…", "Loading RimWorld…",
    "Open hbmenu in Application Mode", "Game files not found", "Cannot access the SD card folder",
    "Not enough memory to start", "Could not start RimWorld", "Could not open game settings"
];

using var typeface = SKTypeface.FromFile("tools/LaunchLabels/Inter-Regular.ttf")
    ?? throw new InvalidDataException("Inter Regular is missing.");
using var font = new SKFont(typeface, 22) { Edging = SKFontEdging.Antialias };
using var image = new SKBitmap(640, 80 * messages.Length, SKColorType.Bgra8888, SKAlphaType.Premul);
using var canvas = new SKCanvas(image);
canvas.Clear(SKColors.Transparent);
using var paint = new SKPaint { Color = new SKColor(226, 234, 240) };
for (int i = 0; i < messages.Length; i++)
{
    if (font.MeasureText(messages[i]) > 560) throw new InvalidDataException(messages[i]);
    canvas.DrawText(messages[i], 355, i * 80 + 40, SKTextAlign.Center, font, paint);
}
canvas.Flush();
using var png = image.Encode(SKEncodedImageFormat.Png, 100);
using var output = new FileStream(destination, FileMode.CreateNew);
png.SaveTo(output);
