using System;
using System.Buffers;
using System.IO;
using Nx.Content;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using AssetRipper.TextureDecoder.Bc;

public static class GameLaunchArt
{
    static byte[] DownsamplePlanet(ReadOnlySpan<byte> blocks,int width,int height)
    {
        int rowBytes=width*4;
        var pixels=new byte[checked(width*height/4)];
        for (int y=0;y<height;y+=32) {
            int rows=Math.Min(32,height-y);
            int length=width*rows;
            if (Bc7.Decompress(blocks.Slice(y*width,length),width,rows,out byte[] band)!=length ||
                band.Length!=rows*rowBytes) throw new InvalidDataException("Planet texture band");
            for (int row=0;row<rows;row+=4) {
                for (int x=0;x<width;x+=4) {
                    int dst=(y+row)/4*width+x;
                    for (int channel=0;channel<4;channel++) {
                        int sum=0;
                        for (int dy=0;dy<4;dy++) {
                            int i=(row+dy)*rowBytes+x*4+channel;
                            sum+=band[i]+band[i+4]+band[i+8]+band[i+12];
                        }
                        pixels[dst+channel]=(byte)((sum+8)/16);
                    }
                }
            }
        }
        return pixels;
    }

    public static object[] Read(string archive,string asset,int maximumWidth)
    {
        using var pack=new ResourcePack(File.OpenRead(archive));
        if (pack.Count is not (6132 or 6152) || asset is not ("GameTitle" or "BGPlanet") ||
            maximumWidth<320 || maximumWidth>2048) throw new InvalidDataException("Launch art identity");
        using var input=pack.Open("Resources/Textures/UI/HeroArt/"+asset+".png.dds.split",ZstdResource.Open);
        var source=new byte[checked((int)input.Length)];
        input.ReadExactly(source);
        if (!input.Verified || !DdsFile.TryReadHeader(source,out var info) ||
            info.Format!=LoadedTextureFormat.Bc7 || info.Width<1 || info.Height<1 ||
            info.Width>8192 || info.Height>8192 || info.MipCount<1 || info.MipCount>14 ||
            !DdsFile.TryJoin(source,out byte[] joined,out int length))
            throw new InvalidDataException("Unexpected launch texture");
        try {
            int width=info.Width,height=info.Height,offset=148;
            for (int level=1;level<info.MipCount && width>maximumWidth;level++) {
                offset=checked(offset+DdsFile.LevelLength(width,height,info.Format));
                width=Math.Max(1,width/2);
                height=Math.Max(1,height/2);
            }
            int bytes=DdsFile.LevelLength(width,height,info.Format);
            int w=(width+3)&~3,h=(height+3)&~3;
            if (asset=="BGPlanet" && width==8000 && height==5000 && maximumWidth==2048 &&
                offset==148 && length==offset+bytes && bytes==width*height) {
                var planet=DownsamplePlanet(joined.AsSpan(offset,bytes),width,height);
                return new object[]{width/4,height/4,width,planet,info.AlphaMode.ToString(),info.Swizzle.ToString()};
            }
            if (offset>length-bytes || (long)w*h>32L*1024*1024)
                throw new InvalidDataException($"Launch texture range: {asset} {width}x{height}, {offset}+{bytes}/{length}");
            int decoded=Bc7.Decompress(joined.AsSpan(offset,bytes),w,h,out byte[] bgra);
            if (decoded!=bytes || bgra.Length!=w*h*4)
                throw new InvalidDataException($"Launch texture decode: {asset} {w}x{h} {decoded}/{bytes}, {bgra.Length}");
            return new object[]{width,height,w*4,bgra,info.AlphaMode.ToString(),info.Swizzle.ToString()};
        } finally { ArrayPool<byte>.Shared.Return(joined); }
    }
}
