using System;
using System.IO;

namespace Nx.Content
{
    // One seekable backing stream per archive. Consumers own their logical cursors.
    internal sealed class ArchiveSource : IDisposable
    {
        readonly Stream archive;
        readonly bool leaveOpen;
        readonly object gate=new object();
        volatile bool closed;

        internal ArchiveSource(Stream source,bool leaveOpen)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (!source.CanRead || !source.CanSeek) throw new ArgumentException("Seekable archive required");
            archive=source;
            this.leaveOpen=leaveOpen;
        }

        internal long Length { get { CheckOpen(); return archive.Length; } }
        internal void CheckOpen() => ObjectDisposedException.ThrowIf(closed,this);

        internal int ReadAt(long at,Span<byte> data,bool exact)
        {
            lock (gate) {
                CheckOpen();
                if (archive.Position!=at && archive.Seek(at,SeekOrigin.Begin)!=at) throw new IOException("Archive seek");
                if (exact) { archive.ReadExactly(data); return data.Length; }
                int read=archive.Read(data);
                if (read<1 || read>data.Length) throw new EndOfStreamException("Short archive payload");
                return read;
            }
        }

        public void Dispose()
        {
            lock (gate) {
                if (closed) return;
                closed=true;
                if (!leaveOpen) archive.Dispose();
            }
        }
    }

    // Limits a consumer to a single archive entry, even when it reads ahead.
    internal sealed class PackRegion : Stream
    {
        readonly ArchiveSource owner;
        readonly long start;
        readonly int length;
        int position;
        bool closed;
        internal PackRegion(ArchiveSource owner,long start,int length)
        {
            this.owner=owner; this.start=start; this.length=length;
        }

        void Check()
        {
            ObjectDisposedException.ThrowIf(closed,this);
            owner.CheckOpen();
        }
        public override long Length { get { Check(); return length; } }
        public override long Position { get { Check(); return position; } set=>Seek(value,SeekOrigin.Begin); }
        public override bool CanSeek=>!closed;
        public override bool CanRead=>!closed;
        public override bool CanWrite=>false;
        public override void Flush() => Check();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();

        public override long Seek(long offset,SeekOrigin origin)
        {
            Check();
            long basis=origin switch {
                SeekOrigin.Begin=>0, SeekOrigin.Current=>position, SeekOrigin.End=>length,
                _=>throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (offset < -basis || offset > length-basis) throw new IOException("Outside resource region");
            return position=(int)(basis+offset);
        }

        public override int Read(byte[] buffer,int offset,int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return Read(buffer.AsSpan(offset,count));
        }

        public override int Read(Span<byte> data)
        {
            Check();
            int size=Math.Min(length-position,data.Length);
            if (size==0) return 0;
            int n=owner.ReadAt(start+position,data.Slice(0,size),false);
            position+=n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            closed=true;
            base.Dispose(disposing);
        }
    }
}
