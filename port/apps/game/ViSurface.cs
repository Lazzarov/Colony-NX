using System;
using System.Runtime.InteropServices;
using Nx.Graphics;
using Waylith.Windowing;

namespace Nx.Game
{
    // Called by Waylith after it has enabled the two instance extensions. The engine
    // remains responsible for its Vulkan surface, swapchains and their destruction.
    public static class GameSurface
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern nint nxWindowApi();
        [DllImport("NxGame",ExactSpelling=true)]
        public static extern nint nxVulkanLookup();

        public static ulong Create(SurfaceHandle window,nint instance,nint lookup)
        {
            if (window is not OffscreenSurfaceHandle { Width: >0, Height: >0 } size ||
                lookup==0 || lookup!=nxVulkanLookup())
                throw new InvalidOperationException("Vulkan window or loader mismatch");
            var provider=new WindowSurface.Provider(nxWindowApi());
            int status=provider.Attach(lookup,instance,["VK_KHR_surface","VK_NN_vi_surface"],out var owner);
            if (status!=0) throw new InvalidOperationException($"vkCreateViSurfaceNN returned {status}");
            using (owner) {
                Console.WriteLine($"NX VI surface {size.Width}x{size.Height}");
                return owner.TransferOwnership();
            }
        }
    }
}
