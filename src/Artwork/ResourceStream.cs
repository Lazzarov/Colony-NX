using System;
using System.IO;

namespace Nx.Content
{
    internal static class ZipChecksum
    {
        static readonly uint[] Table=MakeTable();
        static uint[] MakeTable()
        {
            var values=new uint[256];
            for (uint i=0;i<256;i++) {
                uint c=i;
                for (int j=0;j<8;j++) c=(c>>1)^((c&1)!=0 ? 0xedb88320u : 0u);
                values[i]=c;
            }
            return values;
        }

        public static uint Extend(uint previous,ReadOnlySpan<byte> data)
        {
            uint state=~previous;
            foreach (byte value in data) state=Table[(byte)(state^value)]^(state>>8);
            return ~state;
        }
    }

    // Sequential reads validate the entire decoded payload, including an explicit EOF check.
    // Random access is available only for stored entries. A rewind starts a fresh checksum.
    public sealed class ResourceStream : Stream
    {
        readonly ResourcePack owner;
        readonly PackRegion region;
        readonly Stream content;
        readonly int length;
        readonly uint expected;
        bool closed,failed,sequential=true;
        uint crc;
        int position;

        public bool Verified { get; private set; }

        internal ResourceStream(ResourcePack owner,PackRegion region,Stream content,int length,uint checksum)
        {
            this.owner=owner;
            this.region=region;
            this.content=content;
            this.length=length;
            expected=checksum;
        }

        void Check()
        {
            ObjectDisposedException.ThrowIf(closed,this);
            owner.CheckOpen();
            if (failed) throw new InvalidDataException("A previous resource read failed");
        }
        public override long Length { get { Check(); return length; } }
        public override long Position { get { Check(); return position; } set=>Seek(value,SeekOrigin.Begin); }
        public override bool CanRead=>!closed && !failed;
        public override bool CanWrite=>false;
        public override bool CanSeek=>CanRead && ReferenceEquals(region,content);
        public override void Flush() => Check();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();

        public override long Seek(long offset,SeekOrigin origin)
        {
            Check();
            if (!CanSeek) throw new NotSupportedException("Compressed resources are sequential");
            int next=checked((int)region.Seek(offset,origin));
            if (next!=position) {
                Verified=false;
                sequential=next==0;
                crc=0;
                position=next;
            }
            return position;
        }

        public override int Read(byte[] buffer,int offset,int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return Read(buffer.AsSpan(offset,count));
        }

        public override int Read(Span<byte> buffer)
        {
            Check();
            int size=Math.Min(length-position,buffer.Length);
            if (size==0) return 0;
            try {
                int n=content.Read(buffer.Slice(0,size));
                if (n<1 || n>size) throw new InvalidDataException("Unexpected end of resource");
                if (sequential) crc=ZipChecksum.Extend(crc,buffer.Slice(0,n));
                position+=n;
                if (position==length) {
                    Span<byte> extra=stackalloc byte[1];
                    if (content.Read(extra)!=0 || region.Position!=region.Length || (sequential && crc!=expected))
                        throw new InvalidDataException("Resource length or ZIP CRC mismatch");
                    Verified=sequential;
                }
                return n;
            } catch {
                failed=true;
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (closed) return;
            closed=true;
            try {
                if (disposing) {
                    try { content.Dispose(); }
                    finally { if (!ReferenceEquals(region,content)) region.Dispose(); }
                }
            } finally { base.Dispose(disposing); }
        }
    }
}
