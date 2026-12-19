using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nx.Content
{
    // A strict ZIP32 profile for read-only access. Authentication belongs to the source manifest.
    // No directory expansion, path normalization, payload copies or reads beyond the selected entry.
    public sealed class ResourcePack : IDisposable
    {
        public const int MaxEntryBytes=64*1024*1024, MaxEntries=32768, MaxNameBytes=512;
        const int DirectoryLimit=16*1024*1024;
        const ushort Utf8=0x800;
        static readonly UTF8Encoding StrictUtf8=new UTF8Encoding(false,true);
        readonly ArchiveSource archive;
        readonly Dictionary<string,Entry> catalog;

        sealed class Entry
        {
            internal string Name;
            internal ushort Method;
            internal uint Crc;
            internal int Bytes,Packed;
            internal long Local,Limit;
        }

        public readonly struct Info
        {
            public readonly string Name;
            public readonly int Method,Length,PackedLength,WindowBytes;
            public readonly uint Checksum;
            internal Info(string name,int method,int length,int packed,int window,uint crc)
            {
                Name=name; Method=method; Length=length; PackedLength=packed;
                WindowBytes=window; Checksum=crc;
            }
        }

        public int Count => catalog.Count;
        public IEnumerable<string> Names => catalog.Keys;
        public ResourcePack(Stream source,bool leaveOpen=false)
        {
            archive=new ArchiveSource(source,leaveOpen);
            try { catalog=Index(); }
            catch { archive.Dispose(); throw; }
        }

        static int U16(ReadOnlySpan<byte> b,int i) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(i));
        static uint U32(ReadOnlySpan<byte> b,int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(i));
        static void Require(bool good,string description)
        {
            if (!good) throw new InvalidDataException(description);
        }

        internal void CheckOpen() => archive.CheckOpen();

        static string ReadName(ReadOnlySpan<byte> data)
        {
            string name;
            try { name=StrictUtf8.GetString(data); }
            catch (DecoderFallbackException e) { throw new InvalidDataException("Invalid UTF-8 entry name",e); }
            var part=name.AsSpan();
            while (true) {
                int slash=part.IndexOf('/');
                var current=slash<0 ? part : part.Slice(0,slash);
                Require(!current.IsEmpty && !current.SequenceEqual(".") && !current.SequenceEqual(".."),
                        "Invalid path component");
                foreach (char c in current)
                    Require(!char.IsControl(c) && c!='\\' && c!=':',"Invalid path character");
                if (slash<0) return name;
                part=part.Slice(slash+1);
            }
        }

        Dictionary<string,Entry> Index()
        {
            long length=archive.Length;
            Require(length>=22 && length<=uint.MaxValue,"Expected ZIP32 file length");
            Span<byte> header=stackalloc byte[46];
            archive.ReadAt(length-22,header.Slice(0,22),true);
            Require(U32(header,0)==0x06054b50 && U32(header,4)==0 && U16(header,20)==0,
                    "Expected one disk and no archive comment");
            int count=U16(header,10);
            long start=U32(header,16),size=U32(header,12);
            Require(count>0 && count<=MaxEntries && count==U16(header,8) && size<=DirectoryLimit &&
                    size>=47L*count && start+size==length-22,"Unexpected directory bounds");
            long offset=start;
            var entries=new Entry[count];
            var result=new Dictionary<string,Entry>(count,StringComparer.Ordinal);
            Span<byte> name=stackalloc byte[MaxNameBytes];
            for (int i=0;i<count;i++) {
                Require(offset+header.Length<=length-22,"Short directory header");
                archive.ReadAt(offset,header,true);
                int n=U16(header,28);
                Require(U32(header,0)==0x02014b50 && U16(header,8)==Utf8 && U16(header,34)==0 &&
                        n>=1 && n<=MaxNameBytes && U16(header,30)==0 && U16(header,32)==0,
                        "Unsupported ZIP entry profile");
                offset+=header.Length;
                Require(offset+n<=length-22,"Short directory name");
                archive.ReadAt(offset,name.Slice(0,n),true);
                offset+=n;
                uint packed=U32(header,20),raw=U32(header,24);
                int method=U16(header,10);
                Require(raw>0 && packed>0 && raw<=MaxEntryBytes && packed<=MaxEntryBytes &&
                        ((method==0 && raw==packed) || (method==93 && packed>=6)),
                        "Unsupported method or resource size");
                var item=new Entry {
                    Name=ReadName(name.Slice(0,n)), Method=(ushort)method,Crc=U32(header,16),
                    Bytes=(int)raw,Packed=(int)packed,Local=U32(header,42)
                };
                Require(result.TryAdd(item.Name,item),"Duplicate ZIP entry");
                entries[i]=item;
            }
            Require(offset==length-22,"Directory size mismatch");
            Array.Sort(entries,(a,b)=>a.Local.CompareTo(b.Local));
            for (int i=0;i<entries.Length;i++) {
                var e=entries[i];
                e.Limit=i+1<entries.Length ? entries[i+1].Local : start;
                Require(e.Local+30+StrictUtf8.GetByteCount(e.Name)+e.Packed<=e.Limit,"Overlapping ZIP entries");
            }
            return result;
        }

        Entry Locate(string name,out long offset,out int window)
        {
            CheckOpen();
            if (!catalog.TryGetValue(name,out var entry)) throw new FileNotFoundException("Missing pack entry",name);
            Span<byte> local=stackalloc byte[30];
            archive.ReadAt(entry.Local,local,true);
            int length=U16(local,26),extra=U16(local,28);
            offset=entry.Local+30+length+extra;
            Require(U32(local,0)==0x04034b50 && U16(local,6)==Utf8 && U16(local,8)==entry.Method &&
                    U32(local,14)==entry.Crc && U32(local,18)==entry.Packed && U32(local,22)==entry.Bytes &&
                    length==StrictUtf8.GetByteCount(name) && offset+entry.Packed<=entry.Limit,"Local header mismatch");
            Span<byte> localName=stackalloc byte[MaxNameBytes];
            archive.ReadAt(entry.Local+30,localName.Slice(0,length),true);
            Require(ReadName(localName.Slice(0,length))==name,"Local entry name mismatch");
            window=0;
            if (entry.Method==93) {
                Span<byte> prefix=stackalloc byte[14];
                var bytes=prefix.Slice(0,Math.Min(prefix.Length,entry.Packed));
                archive.ReadAt(offset,bytes,true);
                window=ZstdWindow(bytes,entry.Bytes);
            }
            return entry;
        }

        // RFC 8878, section 3.1.1. This profile always carries the decompressed size and no dictionary ID.
        public const int MaxWindowLog=23;
        internal static int ZstdWindow(ReadOnlySpan<byte> prefix,int expected)
        {
            Require(prefix.Length>=6 && U32(prefix,0)==0xfd2fb528 && (prefix[4]&0x1b)==0,
                    "Unsupported Zstandard header");
            bool single=(prefix[4]&32)!=0;
            int width=(prefix[4]>>6) switch { 0=>single ? 1 : 0,1=>2,2=>4,_=>8 };
            int field=single ? 5 : 6;
            Require(width!=0 && prefix.Length>=field+width,"Expected a declared Zstandard frame length");
            ulong size=width switch {
                1=>prefix[field],2=>(ulong)U16(prefix,field)+256,4=>U32(prefix,field),
                _=>BinaryPrimitives.ReadUInt64LittleEndian(prefix.Slice(field))
            };
            Require(expected>0 && size==(ulong)expected,"ZIP and Zstandard lengths differ");
            long basis=1L<<(10+(prefix[5]>>3));
            long window=single ? expected : basis+(basis>>3)*(prefix[5]&7);
            Require(window<=1L<<MaxWindowLog,"Zstandard window too large");
            return (int)window;
        }

        public Info Describe(string name)
        {
            var entry=Locate(name,out _,out int window);
            return new Info(entry.Name,entry.Method,entry.Bytes,entry.Packed,window,entry.Crc);
        }

        public ResourceStream Open(string name,Func<Stream,Stream> decodeZstd=null)
        {
            var entry=Locate(name,out long at,out _);
            if (entry.Method==93 && decodeZstd==null) throw new NotSupportedException("Zstandard decoder required");
            var region=new PackRegion(archive,at,entry.Packed);
            Stream content=null;
            try {
                content=entry.Method==0 ? region : decodeZstd(region);
                if (content==null || !content.CanRead) throw new InvalidDataException("Invalid content reader");
                return new ResourceStream(this,region,content,entry.Bytes,entry.Crc);
            } catch {
                try { content?.Dispose(); } finally { region.Dispose(); }
                throw;
            }
        }

        public void Dispose() => archive.Dispose();
    }
}
