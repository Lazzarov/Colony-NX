using System.Runtime.InteropServices;

namespace Nx.Game
{
    public static partial class GameInput
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern void nxGameCursor(int x,int y,int flags);

        static int publishedX,publishedY,publishedFlags=-1;

        static partial void ShowCursor(int x,int y,bool visible,bool pressed)
        {
            int flags=visible ? 1 | (pressed ? 2 : 0) | (orders.Shift ? 4 : 0) : 0;
            if (flags==publishedFlags && (!visible || (x==publishedX && y==publishedY))) return;
            nxGameCursor(x,y,flags);
            publishedX=x;
            publishedY=y;
            publishedFlags=flags;
        }
    }
}
