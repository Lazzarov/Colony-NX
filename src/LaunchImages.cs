using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Mono.Cecil;
using static ColonyNX.RuntimeBundle;

namespace ColonyNX;

// Both JPEGs are made on the player's PC from verified resources in their own game.
internal static class LaunchImages
{
    private static readonly string[] Labels = {
        "Чтение файлов игры…", "Подготовка профиля…", "Запуск среды .NET…", "Загрузка RimWorld…",
        "Запустите из hbmenu в Application Mode", "Не найдены файлы игры",
        "Нет доступа к папке на карте памяти", "Недостаточно памяти для запуска",
        "Не удалось запустить RimWorld", "Не удалось открыть настройки игры"
    };

    private static byte[] Jpeg(Bitmap canvas, int quality)
    {
        var jpeg = ImageCodecInfo.GetImageEncoders().Single(c => c.MimeType == "image/jpeg");
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        using var output = new MemoryStream();
        canvas.Save(output, jpeg, options);
        return output.ToArray();
    }

    private static void Restore(byte[] rgb, int side)
    {
        // Limit sharpening to strong edges. Clamp to the neighbourhood to avoid halos.
        var src = (byte[])rgb.Clone();
        int stride = 3 * side;
        for (int y = 2; y < side-2; y++)
        for (int x = 2; x < side-2; x++)
        {
            int p = (y*side+x)*3;
            for (int c = p; c < p+3; c++)
            {
                int lo = 255, hi = 0, sum = 0;
                for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++)
                {
                    int s = src[c+i*3+j*stride];
                    lo = Math.Min(lo,s);
                    hi = Math.Max(hi,s);
                    sum += s;
                }
                if (hi-lo < 32) continue;
                int v = src[c];
                rgb[c] = (byte)Math.Clamp(v+(25*v-sum)*7/100,lo,hi);
            }
        }
    }

    private static byte[] Icon(string original)
    {
        using var module = ModuleDefinition.ReadModule(original);
        var resource = (EmbeddedResource)module.Resources.Single(r => r.Name == "RimWorld.ico");
        byte[] ico = resource.GetResourceData();
        Require(Hash(ico) == "023ec058fd245e2fbe2cdc259b9aeef95fb477eb4a5a6c3bf4af2d0140b27566", "Icon source");
        const int entry = 6+4*16;
        using var stream = new MemoryStream(ico, BitConverter.ToInt32(ico,entry+12), BitConverter.ToInt32(ico,entry+8), false);
        using var src = Image.FromStream(stream,true,true);
        Require(src.Width == 128 && src.Height == 128, "Icon dimensions");
        using var canvas = new Bitmap(256,256,PixelFormat.Format24bppRgb);
        var target = new Rectangle(0,0,256,256);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.Clear(Color.FromArgb(24,30,38));
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(src,target,0,0,128,128,GraphicsUnit.Pixel);
        }
        var map = canvas.LockBits(target,ImageLockMode.ReadWrite,canvas.PixelFormat);
        try
        {
            Require(map.Stride == 768,"Icon pitch");
            var pixels = new byte[256*768];
            Marshal.Copy(map.Scan0,pixels,0,pixels.Length);
            Restore(pixels,256);
            Marshal.Copy(pixels,0,map.Scan0,pixels.Length);
        }
        finally { canvas.UnlockBits(map); }
        // GDI+ uses the JPEG encoder shipped by the local Windows build. Its
        // quantization tables and metadata vary between Windows releases, so
        // a byte-for-byte hash would reject an otherwise valid player icon.
        // Keep the structural checks that the HOME slot needs instead.
        var output = Jpeg(canvas,100);
        Require(output.Length == 31427 && output[0]==0xff && output[1]==0xd8 &&
                output[^2]==0xff && output[^1]==0xd9,
            "Could not encode the HOME icon. " + Hash(output));
        return output;
    }

    private static Bitmap Decode(object[] pixels, int width, int height, string alpha)
    {
        Require((int)pixels[0] == width && (int)pixels[1] == height && (string)pixels[4] == alpha,
            "Launch texture dimensions");
        var bmp = new Bitmap(width,height,PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0,0,width,height);
        var map = bmp.LockBits(rect,ImageLockMode.WriteOnly,bmp.PixelFormat);
        try
        {
            for (int y=0; y<height; y++)
                Marshal.Copy((byte[])pixels[3], y*(int)pixels[2], map.Scan0+y*map.Stride, width*4);
        }
        finally { bmp.UnlockBits(map); }
        return bmp;
    }

    private static (object[] planet, object[] title) ReadTextures(RuntimeBundle bundle, string inputs, string assets)
    {
        var context = new AssemblyLoadContext("LaunchArt", isCollectible:true);
        try
        {
            foreach (string file in new[] { "Waylith.dll", "AssetRipper.TextureDecoder.dll", "ZstdSharp.dll" })
            {
                var item = bundle.Files.Single(x => x.Name == file);
                var data = File.ReadAllBytes(Path.Combine(inputs,file));
                Require(Hash(data) == item.SourceHash, "Texture decoder " + file);
                using var buffer = new MemoryStream(data,false);
                var loaded = context.LoadFromStream(buffer);
                Require(loaded.GetName().Name + ".dll" == file, "Decoder identity");
            }
            using var helper = new MemoryStream(bundle.Read("Nx.LaunchArt.dll"),false);
            var read = context.LoadFromStream(helper).GetType("GameLaunchArt",true).GetMethod("Read");
            var title = (object[])read.Invoke(null,[assets,"GameTitle",1024]);
            var planet = (object[])read.Invoke(null,[assets,"BGPlanet",2048]);
            return (planet,title);
        }
        finally { context.Unload(); }
    }

    private static byte[] Splash(RuntimeBundle bundle, string inputs, string assets)
    {
        using var pinned = File.OpenRead(assets);
        Require(Hash(pinned) == bundle.Files.Single(x => x.Name == "Assets.zip").Hash, "Launch archive");
        var pixels = ReadTextures(bundle,inputs,assets);
        using var bg = Decode(pixels.planet,2000,1250,"Opaque");
        using var logo = Decode(pixels.title,516,73,"Straight");
        using var canvas = new Bitmap(1280,1120,PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawImage(bg,new Rectangle(0,-40,1280,800),0,0,2000,1250,GraphicsUnit.Pixel);
            using var shade = new SolidBrush(Color.FromArgb(55,3,7,12));
            graphics.FillRectangle(shade,0,0,1280,720);
            graphics.DrawImage(logo,new Rectangle(787,288,416,59),0,0,516,73,GraphicsUnit.Pixel);
            graphics.Flush();
            using var strip = canvas.Clone(new Rectangle(640,352,640,80),canvas.PixelFormat);
            using var font = new Font("Segoe UI",22,FontStyle.Regular,GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var brush = new SolidBrush(Color.FromArgb(226,234,240));
            for (int i=0; i<Labels.Length; i++)
            {
                int x = 640*(i%2), y = 720+80*(i/2);
                graphics.DrawImageUnscaled(strip,x,y);
                Require(graphics.MeasureString(Labels[i],font).Width <= 588, "Launch text layout");
                graphics.DrawString(Labels[i],font,brush,new PointF(x+355,y+32),format);
                if (i>=4) continue;
                for (int n=0; n<4; n++)
                {
                    brush.Color = n<=i ? Color.FromArgb(196,216,232) : Color.FromArgb(69,83,96);
                    graphics.FillRectangle(brush,x+283+37*n,y+60,33,2);
                }
                brush.Color = Color.FromArgb(226,234,240);
            }
        }

        // Font rasterization differs across Windows versions. The host decoder consumes
        // a fixed-size buffer and stops at JPEG EOI. Only the reserved strip may vary.
        for (int quality=94; quality>=88; quality--)
        {
            var bytes = Jpeg(canvas,quality);
            if (bytes.Length > 297618) continue;
            using var buffer = new MemoryStream(bytes,false);
            using var check = Image.FromStream(buffer,true,true);
            Require(check.Width == 1280 && check.Height == 1120 && bytes[^2] == 255 && bytes[^1] == 217,
                "Launch JPEG");
            return bytes;
        }
        throw new InvalidDataException("Launch image is too large");
    }

    internal static (byte[] home, byte[] app) Create(RuntimeBundle bundle, string inputs, string assets)
    {
        var icon = Icon(Path.Combine(inputs,"RimWorld.dll"));
        var home = bundle.Read("home.bin");
        var app = bundle.Read("port.bin");
        const int offset = 16742720, capacity = 297618;
        Require(!home.AsSpan(228064,icon.Length).ContainsAnyExcept((byte)0) &&
            !app.AsSpan(28786744,icon.Length).ContainsAnyExcept((byte)0) &&
            !app.AsSpan(offset,capacity).ContainsAnyExcept((byte)0),"Launch image slots");
        icon.CopyTo(home,228064);
        icon.CopyTo(app,28786744);
        var splash = Splash(bundle,inputs,assets);
        splash.CopyTo(app,offset);
        if (Hash(splash) == "d5e38357fa10814198f5c0faa9f5a23c77976f792dab0d0a240b5adf981d6b4f")
            Require(Hash(app) == AppHash,"Standalone application");
        return (home,app);
    }
}
