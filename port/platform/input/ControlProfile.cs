using System;
using System.IO;
using System.Buffers.Binary;

namespace Nx.Input
{
    // Stable v1 indices. Each row has seven presets, with the same units as the UI.
    public readonly struct ControlProfile
    {
        static readonly int[][] Values={
            new[]{460,690,920,1150,1380,1610,1840}, new[]{6,10,14,18,22,26,30},
            new[]{350,525,700,875,1050,1225,1400}, new[]{250,350,500,650,800,1000,1200}
        };
        // Physical A, B, X, Y, L, R, ZL, ZR, Minus, Left, Up, Right, Down.
        // One nibble per binding. Plus and the stick clicks stay accessible
        // even after swapping both primary buttons.
        public const int ButtonCount=13;
        internal const ulong Identity=0xCBA9876543210UL;
        public static readonly ControlProfile Default=new ControlProfile(0x02020302);
        internal readonly uint Bits;
        internal readonly ulong Bindings;
        internal ControlProfile(uint bits,ulong bindings=Identity) { Bits=bits; Bindings=bindings; }
        public int ActionFor(int button)
        {
            if ((uint)button>=ButtonCount) throw new ArgumentOutOfRangeException(nameof(button));
            return (int)(Bindings>>(4*button))&15;
        }
        public ControlProfile Swap(int a,int b)
        {
            ulong diff=(ulong)(ActionFor(a)^ActionFor(b));
            return new ControlProfile(Bits,Bindings ^ (diff<<(4*a)) ^ (diff<<(4*b)));
        }
        internal bool Valid()
        {
            for (int i=0;i<4;i++) if (Index(i)>=7) return false;
            int seen=0;
            for (int i=0;i<ButtonCount;i++) seen|=1<<ActionFor(i);
            return seen==(1<<ButtonCount)-1 && (Bindings>>(4*ButtonCount))==0;
        }
        public int Index(int field)
        {
            if ((uint)field>=4) throw new ArgumentOutOfRangeException();
            return (int)(Bits>>(8*field)) & 255;
        }
        public static int Value(int field, int row) => Values[field][row];
        public int Value(int field) => Value(field,Index(field));
        public ControlProfile With(int field, int index)
        {
            if ((uint)field>=4 || (uint)index>=7) throw new ArgumentOutOfRangeException();
            return new ControlProfile((Bits & ~(255u<<(8*field))) | ((uint)index<<(8*field)),Bindings);
        }
        public void Apply(ControlActions actions) =>
            actions.Configure(Value(0),Value(1)/100f,Value(2),Value(3)/1000f);
    }

    public enum ProfileStatus { Default, Loaded, Recovered, Saved, ReadOnly, Error }

    // One writer. Never open the active slot for writing. Do not downgrade other formats.
    public sealed class ProfileStore
    {
        readonly string[] paths;
        readonly bool game;
        uint Magic => game ? 0x0243584eu : 0x0143584eu;
        int Size => game ? 24 : 16;
        int active=-1;
        uint sequence;
        public ControlProfile Saved { get; private set; }=ControlProfile.Default;
        public ProfileStatus Status { get; private set; }
        enum Slot { Missing, Invalid, Valid, Unknown }

        // A preview never consults or replaces either SD profile slot.
        ProfileStore() { paths=Array.Empty<string>(); }
        public static ProfileStore ForPreview() => new ProfileStore();

        public ProfileStore(string directory) : this(directory,false) { }
        public static ProfileStore ForGame(string directory) => new ProfileStore(directory,true);

        ProfileStore(string directory,bool game)
        {
            this.game=game;
            string prefix=game ? "gamepad-" : "controls-";
            paths=new[]{Path.Combine(directory,prefix+"a.bin"),Path.Combine(directory,prefix+"b.bin")};
            bool bad=false, locked=false;
            for (int i=0;i<2;++i) {
                try {
                    var state=Read(i,out uint gen,out var profile);
                    locked |= state==Slot.Unknown;
                    bad |= state==Slot.Invalid;
                    if (state==Slot.Valid && (active<0 || gen>sequence)) {
                        active=i; sequence=gen; Saved=profile;
                    }
                }
                catch (Exception e) when (IoError(e)) { locked=true; }
            }
            Status=locked ? ProfileStatus.ReadOnly : bad ? (active<0 ? ProfileStatus.Error : ProfileStatus.Recovered) :
                active<0 ? ProfileStatus.Default : ProfileStatus.Loaded;
        }

        static bool IoError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
            e is NotSupportedException;

        static uint Checksum(ReadOnlySpan<byte> data)
        {
            uint crc=uint.MaxValue;
            foreach (byte value in data) {
                crc^=value;
                for (int bit=0;bit<8;++bit) crc=(crc>>1)^((crc&1)==0 ? 0u : 0xedb88320u);
            }
            return ~crc;
        }

        Slot Read(int i, out uint gen, out ControlProfile value)
        {
            gen=0; value=default;
            Span<byte> data=stackalloc byte[Size];
            try {
                using var f=File.OpenRead(paths[i]);
                if (f.Length>Size) return Slot.Unknown;
                if (f.Length<4) return Slot.Invalid;
                f.ReadExactly(data.Slice(0,4));
                if (BinaryPrimitives.ReadUInt32LittleEndian(data)!=Magic) return Slot.Unknown;
                if (f.Length!=Size) return Slot.Invalid;
                f.ReadExactly(data.Slice(4));
            }
            catch (FileNotFoundException) { return Slot.Missing; }
            gen=BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4));
            value=new ControlProfile(BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8)),
                game ? BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(12)) : ControlProfile.Identity);
            if (gen==0 || Checksum(data[..^4])!=BinaryPrimitives.ReadUInt32LittleEndian(data[^4..]) || !value.Valid())
                return Slot.Invalid;
            return Slot.Valid;
        }

        public bool Save(ControlProfile value)
        {
            if (paths.Length==0 || !value.Valid() || (!game && value.Bindings!=ControlProfile.Identity)) return false;
            if (Status==ProfileStatus.ReadOnly) return false;
            Status=ProfileStatus.Error;
            if (sequence==uint.MaxValue) return false;
            int next=active==0 ? 1 : 0;
            try {
                var old=Read(next,out uint previous,out _);
                if (old==Slot.Unknown || (old==Slot.Valid && previous>sequence)) return false;
                Span<byte> data=stackalloc byte[Size];
                BinaryPrimitives.WriteUInt32LittleEndian(data,Magic);
                BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(4),sequence+1);
                BinaryPrimitives.WriteUInt32LittleEndian(data.Slice(8),value.Bits);
                if (game) BinaryPrimitives.WriteUInt64LittleEndian(data.Slice(12),value.Bindings);
                BinaryPrimitives.WriteUInt32LittleEndian(data[^4..],Checksum(data[..^4]));
                var mode=old==Slot.Missing ? FileMode.CreateNew : FileMode.Create;
                using (var f=new FileStream(paths[next],mode,FileAccess.Write,FileShare.None)) {
                    f.Write(data);
                    f.Flush(true);
                }
                if (Read(next,out uint gen,out var copy)!=Slot.Valid ||
                    gen!=sequence+1 || copy.Bits!=value.Bits || copy.Bindings!=value.Bindings) return false;
                active=next; sequence=gen; Saved=copy; Status=ProfileStatus.Saved;
                return true;
            }
            catch (Exception e) when (IoError(e)) { return false; }
        }
    }
}
