using System;
using System.Buffers.Binary;
using System.IO;
using Nx.Storage;
using Verse;

namespace Nx.Game
{
    // Keep the content and .rws suffix native to RimWorld. Only the filename
    // component has to cross the SD filesystem's restricted character set.
    public static partial class ColonyFiles
    {
        static partial void SelectProfile(ref string folder);
        const string Pending=".nx-write";
        const string Extension=".rws";
        static readonly object gate=new();
        static volatile string initialized;

        static string Encode(string title)
        {
            if (string.IsNullOrEmpty(title) || title is "." or ".." || title.IndexOfAny(['/', '\\', '\0'])>=0)
                throw new InvalidDataException("Invalid colony name");
            bool escape=title.StartsWith("nx1-",StringComparison.OrdinalIgnoreCase) ||
                        title.StartsWith("nx2-",StringComparison.OrdinalIgnoreCase);
            foreach (char c in title)
                if (c<' ' || c>'~' || c is ':' or '*' or '?' or '"' or '<' or '>' or '|') escape=true;
            return escape ? MappedName.Encode(title) : title;
        }

        public static string Combine(string folder,string file)
        {
            if (!file.EndsWith(Extension,StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected colony file extension");
            return Path.Combine(folder,Encode(file[..^Extension.Length])+Extension);
        }

        public static string Name(FileSystemInfo item)
        {
            string file=item.Name;
            if (item is not FileInfo info || !file.EndsWith(Extension,StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(info.DirectoryName,initialized,StringComparison.Ordinal)) return file;
            string stem=file[..^Extension.Length];
            // Avoid decoding a plain ASCII filename that happens to look like hex.
            if (!MappedName.TryDecode(stem,out string title) ||
                !string.Equals(stem,Encode(title),StringComparison.OrdinalIgnoreCase)) return file;
            return title+file[^Extension.Length..];
        }

        public static string Folder(string leaf)
        {
            if (leaf!="Saves") throw new InvalidDataException("Expected the game's Saves directory");
            string folder=Path.Combine(GenFilePaths.SaveDataFolderPath,leaf);
            SelectProfile(ref folder);
            lock (gate) {
                if (initialized==folder && Directory.Exists(folder)) return folder;
                Directory.CreateDirectory(folder);
                foreach (string marker in Directory.GetFiles(folder,"*.rws"+Pending)) {
                    if (!marker.EndsWith(Extension+Pending,StringComparison.OrdinalIgnoreCase)) continue;
                    try { Recover(marker[..^Pending.Length]); }
                    catch (IOException) { Console.Error.WriteLine("NX interrupted save kept for recovery"); }
                    catch (UnauthorizedAccessException) { Console.Error.WriteLine("NX recovery requires writable storage"); }
                }
                initialized=folder;
                return folder;
            }
        }

        static void Recover(string path)
        {
            string marker=path+Pending;
            if (!File.Exists(marker)) return;
            Span<byte> data=stackalloc byte[16];
            using (var input=new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if (input.Length!=data.Length) return;
                input.ReadExactly(data);
            }
            if (!data[..8].SequenceEqual("NXRWS001"u8)) return;
            long prior=BinaryPrimitives.ReadInt64LittleEndian(data[8..]);
            if (!File.Exists(path)) {
                // Only an interrupted write may restore an old file. A deliberate
                // in-game deletion with a surviving .old must remain deleted.
                string old=path+".old";
                if (prior<=0 || !File.Exists(old) || new FileInfo(old).Length!=prior) return;
                File.Move(old,path,false);
                Console.WriteLine("NX restored previous colony after interrupted replacement");
            }
            if (new FileInfo(path).Length>0) File.Delete(marker);
        }

        public static void Write(string path,string document,Action serialize,bool leaveOld)
        {
            if (document!="savegame" || !path.EndsWith(Extension,StringComparison.Ordinal) ||
                Path.GetDirectoryName(path)!=GenFilePaths.SavedGamesFolderPath)
                throw new InvalidDataException("Unexpected colony destination");
            lock (gate) {
                Recover(path);
                string marker=path+Pending;
                if (File.Exists(marker)) throw new IOException("Unresolved interrupted colony write");
                if (!File.Exists(path)) {
                    // SafeSaver writes a first save directly. Keep that first
                    // generation outside the load list until serialization finishes.
                    string creating=path+".nx-"+Guid.NewGuid().ToString("N")[..12];
                    if (File.Exists(creating)) throw new IOException("Occupied colony staging file");
                    SafeSaver.Save(creating,document,serialize,leaveOld);
                    if (new FileInfo(creating).Length<=0) throw new InvalidDataException("Empty colony");
                    File.Move(creating,path,false);
                    return;
                }
                long length=new FileInfo(path).Length;
                if (length<=0) throw new IOException("Refusing to overwrite an empty colony");
                Span<byte> data=stackalloc byte[16];
                "NXRWS001"u8.CopyTo(data);
                BinaryPrimitives.WriteInt64LittleEndian(data[8..],length);
                string pending=path+".nx-"+Guid.NewGuid().ToString("N")[..12];
                using (var stream=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    stream.Write(data);
                    stream.Flush(true);
                }
                File.Move(pending,marker,false);
                // Keep SafeSaver's own swap, retries, rollback and error dialog.
                // Its leaveOldFile option retains the last complete generation.
                SafeSaver.Save(path,document,serialize,true);
                if (new FileInfo(path).Length<=0 || new FileInfo(path+".old").Length!=length)
                    throw new IOException("Colony replacement did not preserve the previous file");
                File.Delete(marker);
            }
        }
    }
}
