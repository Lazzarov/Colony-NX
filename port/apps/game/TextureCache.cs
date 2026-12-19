using System;
using System.IO;
using System.Threading.Tasks;

namespace Nx.Game
{
    public static class TextureCache
    {
        static readonly object replacing=new();

        // Horizon's SD filesystem can reject rename over an existing file.
        // Use only for Waylith's regenerable caches. Never handle Saves here.
        public static void Move(string source,string target,bool overwrite)
        {
            if (!overwrite || !string.Equals(Path.GetDirectoryName(source),Path.GetDirectoryName(target),
                                            StringComparison.Ordinal) ||
                string.Equals(source,target,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected cache replacement");
            lock (replacing) {
                if (!File.Exists(target)) {
                    File.Move(source,target,false);
                    return;
                }
                // Retain the previous bytes until the complete new file has a
                // permanent name. Waylith reaps abandoned *.tmp cache files.
                string old=target+"."+Path.GetRandomFileName()+".tmp";
                File.Move(target,old,false);
                try { File.Move(source,target,false); }
                catch {
                    if (!File.Exists(target)) File.Move(old,target,false);
                    throw;
                }
                File.Delete(old);
            }
        }

        // The producer has already released its queue lock. Complete the original
        // write (including its finally block) before allocating the next atlas page.
        // Any exception outside the engine's own I/O handler reaches the caller.
        public static Task WritePage(Action write)
        {
            write();
            return Task.CompletedTask;
        }
    }
}
