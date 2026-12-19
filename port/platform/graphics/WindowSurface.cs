using System;
using System.Runtime.InteropServices;

namespace Nx.Graphics
{
    // One foreground owner. The supplied instance must outlive the surface. Its device and any
    // swapchains must be drained and detached by their owner before the surface is disposed.
    public sealed unsafe class WindowSurface : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        readonly struct Api
        {
            internal readonly uint Version,Bytes;
            internal readonly byte* Base,Platform;
            internal readonly delegate* unmanaged[Cdecl]<nint,nint,ulong*,nint*,int> Attach;
        }

        public sealed class Provider
        {
            readonly Api api;
            public string BaseExtension { get; }
            public string PlatformExtension { get; }

            public Provider(nint address) : this(address,false) {}
            internal Provider(nint address,bool headless)
            {
                if (address==0 || sizeof(Api)!=32 || IntPtr.Size!=8) throw new ArgumentException("Window ABI");
                api=*(Api*)address;
                if (api.Version!=1 || api.Bytes!=sizeof(Api) || api.Attach==null ||
                    api.Base==null || api.Platform==null) throw new InvalidOperationException("Window API mismatch");
                BaseExtension=Marshal.PtrToStringUTF8((nint)api.Base);
                PlatformExtension=Marshal.PtrToStringUTF8((nint)api.Platform);
                if (BaseExtension!="VK_KHR_surface" ||
                    PlatformExtension!=(headless?"VK_EXT_headless_surface":"VK_NN_vi_surface"))
                    throw new InvalidOperationException("Unexpected platform extensions");
            }

            // Do not infer enabled extensions from enumeration. The caller passes the names it
            // actually supplied at instance creation. A loader error is returned without translation.
            public int Attach(nint lookup,nint instance,ReadOnlySpan<string> enabled,out WindowSurface surface)
            {
                surface=null;
                if (lookup==0 || instance==0) throw new ArgumentException("Missing Vulkan instance or resolver");
                bool core=false,platform=false;
                foreach (string value in enabled) {
                    if (value==BaseExtension) core=true;
                    if (value==PlatformExtension) platform=true;
                }
                if (!core || !platform) throw new InvalidOperationException("Missing required instance extension");
                var owner=new WindowSurface(instance);
                ulong handle=0;
                nint destroy=0;
                int result=api.Attach(lookup,instance,&handle,&destroy);
                if (result!=0) return result;
                if (handle==0 || destroy==0) throw new InvalidOperationException("Incomplete native surface");
                owner.surface=handle;
                owner.release=(delegate* unmanaged[Cdecl]<nint,ulong,void*,void>)destroy;
                surface=owner;
                return 0;
            }
        }

        readonly nint instance;
        readonly int thread;
        ulong surface,serial,active;
        bool focused,visible;
        int width,height;
        delegate* unmanaged[Cdecl]<nint,ulong,void*,void> release;
        WindowSurface(nint instance) { this.instance=instance; thread=Environment.CurrentManagedThreadId; }

        void CheckOwner()
        {
            if (thread!=Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Window access from another thread");
        }

        public ulong Handle
        {
            get {
                CheckOwner();
                ObjectDisposedException.ThrowIf(surface==0,this);
                return surface;
            }
        }

        // A renderer that uses its own Vulkan destruction path can take the handle once.
        // On return the managed owner can no longer begin frames or destroy the surface.
        internal ulong TransferOwnership()
        {
            ulong handle=Handle;
            if (active!=0) throw new InvalidOperationException("Frame still in progress");
            surface=0;
            release=null;
            return handle;
        }

        public void Update(bool inFocus,bool shown,int pixelWidth,int pixelHeight)
        {
            _=Handle;
            if (active!=0) throw new InvalidOperationException("Frame still in progress");
            if (pixelWidth<0 || pixelHeight<0) throw new ArgumentOutOfRangeException("Negative extent");
            focused=inFocus;
            visible=shown;
            width=pixelWidth;
            height=pixelHeight;
        }

        public Frame Begin()
        {
            _=Handle;
            if (active!=0) throw new InvalidOperationException("Nested frame");
            active=checked(++serial);
            return new Frame(this,active,focused && visible && width>0 && height>0);
        }

        public readonly ref struct Frame
        {
            readonly WindowSurface owner;
            readonly ulong id;
            readonly bool allowed;
            internal Frame(WindowSurface owner,ulong id,bool allowed)
            {
                this.owner=owner; this.id=id; this.allowed=allowed;
            }
            public bool CanPresent {
                get {
                    if (owner==null) return false;
                    owner.CheckOwner();
                    return allowed && id==owner.active;
                }
            }
            public void Dispose()
            {
                if (owner==null) return;
                owner.CheckOwner();
                // A stale copy of a value-type scope must not close a later frame.
                if (owner.active==id) owner.active=0;
            }
        }

        public void Dispose()
        {
            CheckOwner();
            if (surface==0) return;
            if (active!=0) throw new InvalidOperationException("Frame still in progress");
            ulong handle=surface;
            surface=0;
            release(instance,handle,null);
        }
    }
}
