using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Nx.Game
{
    public static partial class GameInput
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern unsafe int nxGameKeyboard(byte* initial,byte* result,int capacity,int limit,int multiline);

        static partial void ShowKeyboard(string initial,bool multiline,ref string result)
        {
            const int capacity=keyboardLimit*4+1;
            Span<byte> before=stackalloc byte[capacity];
            Span<byte> after=stackalloc byte[capacity];
            before[Encoding.UTF8.GetBytes(initial,before)]=0;
            int length;
            unsafe {
                fixed (byte* src=before,dst=after)
                    length=nxGameKeyboard(src,dst,capacity,keyboardLimit,multiline ? 1 : 0);
            }
            if (length>=0 && length<capacity) result=Encoding.UTF8.GetString(after[..length]);
        }
    }
}
