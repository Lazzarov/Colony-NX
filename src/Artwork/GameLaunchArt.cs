using System;
using System.Buffers;
using System.IO;
using Nx.Content;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using AssetRipper.TextureDecoder.Bc;

// Host-side conversion of the owner's pinned data only. The original game's
// stream reassembly and supplied BC7 decoder are not copied into the project.
public static class GameLaunchArt
{
    public static object[] Read(string archive,string asset,int maximumWidth)
    {
        using var pack=new ResourcePack(File.OpenRead(archive));
        if (pack.Count!=6132 || asset is not ("GameTitle" or "BGPlanet") ||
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
            if (offset>length-bytes || (long)w*h>32L*1024*1024 ||
                Bc7.Decompress(joined.AsSpan(offset,bytes),w,h,out byte[] bgra)!=bytes ||
                bgra.Length!=w*h*4) throw new InvalidDataException("Launch texture decode");
            return new object[]{width,height,w*4,bgra,info.AlphaMode.ToString(),info.Swizzle.ToString()};
        } finally { ArrayPool<byte>.Shared.Return(joined); }
    }
}
