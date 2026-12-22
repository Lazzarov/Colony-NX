using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Nx.Game
{
    public static partial class AssetReads
    {
        static partial void TraceRead(SafeFileHandle file,long length,long offset,int count);
        static partial void TraceIO(int bytes,int allocated);

        public static ReadOnlySpan<byte> ReadXml(Stream source,long offset,long length)
        {
            if (offset!=0 || length<=0 || length>Array.MaxLength)
                throw new InvalidDataException("Unexpected XML file range");
            byte[] data=GC.AllocateUninitializedArray<byte>((int)length);
            source.ReadExactly(data);
            return data;
        }

        const int PageBytes=64*1024;
        [ThreadStatic] static ReadWindow window;

        sealed class ReadWindow
        {
            internal readonly SafeFileHandle File;
            readonly (long Start,byte[] Data)[] pages=new (long,byte[])[4];
            readonly WeakReference<byte[]> large=new(null);
            long largeOffset=-1;
            int next;

            internal ReadWindow(SafeFileHandle file) => File=file;

            internal ReadOnlySpan<byte> Fetch(long length,long offset,int count)
            {
                if (offset==largeOffset && large.TryGetTarget(out var previous) && previous.Length==count)
                    return previous;

                ReadOnlySpan<byte> prefix=default;
                foreach (var (start,page) in pages) {
                    long within=offset-start;
                    if (page==null || (ulong)within>=(ulong)page.Length) continue;
                    var available=page.AsSpan((int)within);
                    if (available.Length>=count) return available.Slice(0,count);
                    if (available.Length>prefix.Length) prefix=available;
                }

                int size=count>PageBytes ? count : (int)Math.Min(length-offset,PageBytes);
                byte[] data=GC.AllocateUninitializedArray<byte>(size);
                prefix.CopyTo(data);
                ReadExactly(File,offset+prefix.Length,data.AsSpan(prefix.Length));
                TraceIO(size-prefix.Length,size);
                if (size<=PageBytes) {
                    pages[next]=(offset,data);
                    next=(next+1)%pages.Length;
                } else {
                    large.SetTarget(data);
                    largeOffset=offset;
                }
                return data.AsSpan(0,count);
            }
        }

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
            if (length<0 || offset<0 || count<0 || offset>length-count)
                throw new InvalidDataException("Pack read range");
            if (count==0) return default;
            TraceRead(file,length,offset,count);
            if (window?.File!=file) window=new ReadWindow(file);
            return window.Fetch(length,offset,count);
        }

        public static void Release(SafeFileHandle file)
        {
            TraceRead(file,0,0,0);
            if (window?.File==file) window=null;
        }
    }
}
