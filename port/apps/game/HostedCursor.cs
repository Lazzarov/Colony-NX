using System.Runtime.InteropServices;

namespace Nx.Game
{
    public static partial class GameInput
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern void nxGameCursor(int x,int y,int flags);

        static partial void ShowCursor(int x,int y,bool visible,bool pressed) =>
            nxGameCursor(x,y,visible ? 1 | (pressed ? 2 : 0) | (orders.Shift ? 4 : 0) : 0);
    }
}
