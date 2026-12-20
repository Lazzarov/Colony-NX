using System;
using System.Buffers.Binary;
using System.Drawing;
using System.IO;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

// The existing HOME package is immutable. A different valid Windows JPEG may
// be used in the NRO, but never in that package. Both assets come from the
// player's verified copy of the game.
internal static class LaunchSlots
{
    internal const int IconLength = 31427;
    private const int HomeIcon = 228064;
    private const int NacpLength = 16384;
    private const string OriginalIcon = "d320ce7b6a16f384d4a92352981f46a826513eb65d761b729f273aa2c5056fd1";

    internal static (byte[] home, byte[] app) Fill(byte[] home, byte[] app, byte[] icon, int offset)
    {
        Require(icon.Length is > 4 and <= 131072 && icon[0]==255 && icon[1]==216 &&
                icon[^2]==255 && icon[^1]==217, "Invalid icon JPEG");
        using (var stream = new MemoryStream(icon,false))
        using (var image = Image.FromStream(stream,true,true))
            Require(image.Width==256 && image.Height==256, "Invalid icon dimensions");

        int end = BinaryPrimitives.ReadInt32LittleEndian(app.AsSpan(24));
        Require(end==offset-56 && end>128 && app.Length==offset+IconLength+NacpLength &&
                app.AsSpan(end,4).SequenceEqual("ASET"u8), "Unexpected NRO assets");
        var header = app.AsSpan(end,56);
        Require(BinaryPrimitives.ReadUInt64LittleEndian(header[8..])==56 &&
                BinaryPrimitives.ReadUInt64LittleEndian(header[16..])==IconLength &&
                BinaryPrimitives.ReadUInt64LittleEndian(header[24..])==56+IconLength &&
                BinaryPrimitives.ReadUInt64LittleEndian(header[32..])==NacpLength &&
                !header[40..].ContainsAnyExcept((byte)0) &&
                !home.AsSpan(HomeIcon,IconLength).ContainsAnyExcept((byte)0) &&
                !app.AsSpan(offset,IconLength).ContainsAnyExcept((byte)0), "Icon slots");

        if (Hash(icon)==OriginalIcon)
        {
            icon.CopyTo(home,HomeIcon);
            Require(Hash(home)==HomeHash, "Unexpected HOME package");
        }
        else
        {
            home = null;
            // ASET follows the executable. Resize only its JPEG and relocate
            // the unchanged NACP, keeping every executable byte intact.
            var result = new byte[offset+icon.Length+NacpLength];
            app.AsSpan(0,offset).CopyTo(result);
            app.AsSpan(offset+IconLength,NacpLength).CopyTo(result.AsSpan(offset+icon.Length));
            BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(end+16),(ulong)icon.Length);
            BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(end+24),56UL+(ulong)icon.Length);
            app = result;
        }
        icon.CopyTo(app,offset);
        return (home,app);
    }
}
