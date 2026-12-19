using System;
using System.IO;
using ZstdSharp;
using ZstdSharp.Unsafe;

namespace Nx.Content
{
    // Match the explicit frame-header limit in ResourcePack, including subsequent frames.
    public static class ZstdResource
    {
        public static Stream Open(Stream region)
        {
            var decoder=new DecompressionStream(region,32768,checkEndOfStream:true,leaveOpen:true);
            try {
                decoder.SetParameter(ZSTD_dParameter.ZSTD_d_windowLogMax,ResourcePack.MaxWindowLog);
                return decoder;
            } catch {
                decoder.Dispose();
                throw;
            }
        }
    }
}
