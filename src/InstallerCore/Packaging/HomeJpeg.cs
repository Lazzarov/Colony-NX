using System.Buffers.Binary;

namespace ColonyNX;

internal static class HomeJpeg
{
    // The pinned HOME shortcut uses the default JPEG tables from ITU-T T.81, Annex K.
    private static readonly byte[][] Tables =
    [
        Convert.FromHexString("0000010501010101010100000000000000000102030405060708090A0B"),
        Convert.FromHexString("100002010303020403050504040000017D01020300041105122131410613516107227114328191A1082342B1C11552D1F02433627282090A161718191A25262728292A3435363738393A434445464748494A535455565758595A636465666768696A737475767778797A838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE1E2E3E4E5E6E7E8E9EAF1F2F3F4F5F6F7F8F9FA"),
        Convert.FromHexString("0100030101010101010101010000000000000102030405060708090A0B"),
        Convert.FromHexString("1100020102040403040705040400010277000102031104052131061241510761711322328108144291A1B1C109233352F0156272D10A162434E125F11718191A262728292A35363738393A434445464748494A535455565758595A636465666768696A737475767778797A82838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE2E3E4E5E6E7E8E9EAF2F3F4F5F6F7F8F9FA")
    ];

    private static IEnumerable<(int Value, int Bits, byte Symbol)> Codes(byte[] table)
    {
        int value = 0, index = 17;
        for (int bits = 1; bits <= 16; bits++, value <<= 1)
            for (int i = 0; i < table[bits]; i++)
                yield return (value++, bits, table[index++]);
    }

    private sealed class BitReader(byte[] bytes, int position)
    {
        private int remaining, current;

        internal int Read(int bits)
        {
            int value = 0;
            for (int i = 0; i < bits; i++)
            {
                if (remaining == 0)
                {
                    current = bytes[position++];
                    if (current == 255 && bytes[position++] != 0)
                        throw new InvalidDataException("Unexpected end of JPEG scan.");
                    remaining = 8;
                }
                value = (value << 1) | ((current >> --remaining) & 1);
            }
            return value;
        }
    }

    private sealed class BitWriter(Stream target)
    {
        private int pending, count;

        internal void Write(int value, int bits)
        {
            pending = (pending << bits) | value;
            count += bits;
            while (count >= 8)
            {
                count -= 8;
                byte next = (byte)(pending >> count);
                target.WriteByte(next);
                if (next == 255) target.WriteByte(0);
            }
        }

        internal void Finish()
        {
            if (count > 0) Write((1 << (8 - count)) - 1, 8 - count);
        }
    }

    private sealed class HuffmanTable
    {
        private readonly Dictionary<int, byte> read;
        private readonly (int Value, int Bits)[] write = new (int, int)[256];

        internal HuffmanTable(byte[] source, byte[] destination)
        {
            read = Codes(source).ToDictionary(c => (1 << c.Bits) | c.Value, c => c.Symbol);
            foreach (var code in Codes(destination)) write[code.Symbol] = (code.Value, code.Bits);
        }

        internal int Transcode(BitReader reader, BitWriter writer)
        {
            int code = 1;
            for (int bit = 0; bit < 16; bit++)
            {
                code = (code << 1) | reader.Read(1);
                if (!read.TryGetValue(code, out byte symbol)) continue;
                var (value, bits) = write[symbol];
                if (bits == 0) break;
                writer.Write(value, bits);
                int extra = symbol & 15;
                writer.Write(reader.Read(extra), extra);
                return symbol;
            }
            throw new InvalidDataException("Invalid JPEG symbol.");
        }
    }

    internal static byte[] UseStandardTables(byte[] encoded)
    {
        using var output = new MemoryStream();
        int offset = 2;
        output.Write(encoded, 0, 2);
        var source = new Dictionary<byte, byte[]>();
        while (encoded[offset] == 255)
        {
            byte marker = encoded[offset + 1];
            int length = BinaryPrimitives.ReadUInt16BigEndian(encoded.AsSpan(offset + 2)) + 2;
            var payload = encoded.AsSpan(offset + 4, length - 4);
            if (marker == 0xda) break;
            if (marker == 0xc4)
                source.Add(payload[0], payload.ToArray());
            else
            {
                if (marker == 0xe0 && payload.StartsWith("JFIF\0"u8))
                    new byte[] { 1, 0, 96, 0, 96 }.CopyTo(payload[7..]);
                output.Write(encoded, offset, length);
            }
            offset += length;
        }

        ReadOnlySpan<byte> scan = [0xff, 0xda, 0, 12, 3, 1, 0, 2, 17, 3, 17, 0, 63, 0];
        if (!encoded.AsSpan(offset).StartsWith(scan) || source.Count != Tables.Length)
            throw new InvalidDataException("Unsupported JPEG scan.");
        foreach (var table in Tables)
        {
            output.Write([255, 196, 0, (byte)(table.Length + 2)]);
            output.Write(table);
        }
        output.Write(scan);
        var codes = Tables.Select(t => new HuffmanTable(source[t[0]], t)).ToArray();
        var input = new BitReader(encoded, offset + scan.Length);
        var writer = new BitWriter(output);
        for (int block = 0; block < 16 * 16 * 6; block++)
        {
            int channel = block % 6 < 4 ? 0 : 2;
            codes[channel].Transcode(input, writer);
            for (int k = 1; k < 64; k++)
            {
                int symbol = codes[channel + 1].Transcode(input, writer);
                if (symbol == 0) break;
                k += symbol >> 4;
            }
        }
        writer.Finish();
        output.Write([255, 217]);
        return output.ToArray();
    }
}
