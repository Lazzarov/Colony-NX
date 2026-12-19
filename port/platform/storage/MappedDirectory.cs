using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nx.Storage
{
    // One component at a time. This format is shared with probes/g2fs/leaf.h.
    public static class MappedName
    {
        public const int MaxBytes = 125;
        public const int HexLimit = 96;
        private const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";
        private const string Prefix = "nx1-";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private static bool Valid(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "." || name == "..") return false;
            foreach (char c in name)
                if (c < 32 || c == 127 || c == '/' || c == '\\' || c == ':') return false;
            return true;
        }

        public static string Encode(string name)
        {
            if (!Valid(name)) throw new ArgumentException("Expected a single filename.", nameof(name));
            if (Utf8.GetByteCount(name) > MaxBytes)
                throw new PathTooLongException("Filename exceeds 125 UTF-8 bytes.");
            byte[] bytes = Utf8.GetBytes(name);
            if (bytes.Length <= HexLimit) return Prefix + Convert.ToHexStringLower(bytes);
            var stored = new StringBuilder("nx2-", 204);
            int bits = 0, count = 0;
            foreach (byte b in bytes)
            {
                bits = (bits << 8) | b;
                count += 8;
                while (count >= 5)
                {
                    count -= 5;
                    stored.Append(Alphabet[(bits >> count) & 31]);
                }
            }
            if (count != 0) stored.Append(Alphabet[(bits << (5 - count)) & 31]);
            return stored.ToString();
        }

        private static bool DecodeCompact(string stored, out string name)
        {
            name = string.Empty;
            if (stored.Length < 160 || stored.Length > 204) return false;
            Span<byte> data = stackalloc byte[MaxBytes];
            int bits = 0, count = 0, size = 0;
            foreach (char c in stored.AsSpan(4))
            {
                if (c > 127) return false;
                int digit = Alphabet.IndexOf(char.ToLowerInvariant(c));
                if (digit < 0) return false;
                bits = (bits << 5) | digit;
                count += 5;
                if (count >= 8)
                {
                    count -= 8;
                    data[size++] = (byte)((bits >> count) & 255);
                }
            }
            if (size <= HexLimit || count >= 5 || (bits & ((1 << count) - 1)) != 0) return false;
            try
            {
                string decoded = Utf8.GetString(data.Slice(0, size));
                if (!Valid(decoded)) return false;
                name = decoded;
                return true;
            }
            catch (DecoderFallbackException) { return false; }
        }

        public static bool TryDecode(string stored, out string name)
        {
            name = string.Empty;
            if (stored != null && stored.StartsWith("nx2-", StringComparison.OrdinalIgnoreCase))
                return DecodeCompact(stored, out name);
            if (stored == null || stored.Length < Prefix.Length + 2 ||
                stored.Length > Prefix.Length + 2 * MaxBytes || stored.Length % 2 != 0 ||
                !stored.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                string decoded = Utf8.GetString(Convert.FromHexString(stored.AsSpan(Prefix.Length)));
                if (!Valid(decoded)) return false;
                name = decoded;
                return true;
            }
            catch (FormatException) { return false; }
            catch (DecoderFallbackException) { return false; }
        }
    }

    // Only for application-owned files. The caller supplies the trusted base directory.
    public sealed class MappedDirectory
    {
        private readonly string root;

        public MappedDirectory(string appDirectory)
        {
            if (!Path.IsPathFullyQualified(appDirectory))
                throw new ArgumentException("Expected an absolute app directory.", nameof(appDirectory));
            root = Path.Combine(appDirectory, "names-v1");
            Directory.CreateDirectory(root);
        }

        private string Physical(string name)
        {
            string leaf = MappedName.Encode(name);
            string path = Path.Combine(root, leaf);
            if (leaf.StartsWith("nx2-", StringComparison.Ordinal))
            {
                // Older test builds used hex all the way to 125 bytes. Never migrate on read.
                string legacy = Path.Combine(root, "nx1-" + Convert.ToHexStringLower(Encoding.UTF8.GetBytes(name)));
                if (File.Exists(legacy))
                {
                    if (File.Exists(path)) throw new IOException("Duplicate mapped filename.");
                    return legacy;
                }
            }
            return path;
        }

        public FileStream CreateNew(string name) =>
            new FileStream(Physical(name), FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public FileStream OpenRead(string name) => File.OpenRead(Physical(name));

        public void Rename(string from, string to) => File.Move(Physical(from), Physical(to));

        public void Delete(string name) => File.Delete(Physical(name));

        public IEnumerable<string> Names()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(root))
            {
                if (!MappedName.TryDecode(Path.GetFileName(file), out string name)) continue;
                if (!seen.Add(name)) throw new IOException("Duplicate mapped filename.");
                yield return name;
            }
        }
    }
}
