using System;
using System.IO;
using System.Threading.Tasks;

namespace Nx.Game
{
    public static class TextureCache
    {
        static readonly object replacing=new();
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
        public static Task WritePage(Action write)
        {
            write();
            return Task.CompletedTask;
        }
    }
}
