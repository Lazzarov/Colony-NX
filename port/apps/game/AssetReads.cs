using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Nx.Game
{
    public static class AssetReads
    {
        public static ReadOnlySpan<byte> ReadXml(Stream source,long offset,long length)
        {
            if (offset!=0 || length<=0 || length>Array.MaxLength)
                throw new InvalidDataException("Unexpected XML file range");
            byte[] data=GC.AllocateUninitializedArray<byte>((int)length);
            source.ReadExactly(data);
            return data;
        }

        const int PageBytes=16*1024;
        [ThreadStatic] static SafeFileHandle cachedFile;
        [ThreadStatic] static byte[] page;
        [ThreadStatic] static long start;

        static void ReadExactly(SafeFileHandle file,long offset,Span<byte> buffer)
        {
            while (!buffer.IsEmpty) {
                int n=RandomAccess.Read(file,buffer,offset);
                if (n<=0) throw new EndOfStreamException("Short read in asset pack");
                offset+=n;
                buffer=buffer.Slice(n);
            }
        }

        public static ReadOnlySpan<byte> Read(SafeFileHandle file,long length,long offset,int count)
        {
            if (file==null || file.IsClosed) throw new ObjectDisposedException("Asset pack");
            if (offset<0 || count<0 || offset>length-count) throw new InvalidDataException("Pack read range");
            if (count==0) return default;
            int prefix=0;
            if (file==cachedFile && page!=null && offset>=start && offset-start<page.Length) {
                int within=(int)(offset-start);
                prefix=page.Length-within;
                if (count<=prefix) return page.AsSpan(within,count);
            }
            int bytes=count<=PageBytes ? (int)Math.Min(length-offset,PageBytes) : count;
            byte[] data=GC.AllocateUninitializedArray<byte>(bytes);
            if (prefix!=0) page.AsSpan(page.Length-prefix).CopyTo(data);
            ReadExactly(file,offset+prefix,data.AsSpan(prefix));
            if (bytes<=PageBytes) {
                page=data;
                cachedFile=file;
                start=offset;
            }
            return data.AsSpan(0,count);
        }

        public static void Release(SafeFileHandle file)
        {
            if (cachedFile!=file) return;
            cachedFile=null;
            page=null;
        }
    }
}
