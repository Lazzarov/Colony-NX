using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Brutal.VulkanApi;
using Handle=Brutal.VulkanApi.VulkanHandleWrapper<Brutal.VulkanApi.VkDevice,Brutal.VulkanApi.VkDevice.FunctionTable>;

namespace Nx.Game
{
    // One slot per Waylith mesh renderer. Never share a live VkPipelineCache
    // between render threads, and never persist the game's device handles.
    public static unsafe class PipelineStore
    {
        const int Slots=8, Limit=4*1024*1024, Header=32, Digest=32;
        // Some renderers never draw a mesh. A header and a short empty driver
        // record are not worth another open on the SD card.
        const int Minimum=64;
        static int nextSlot;
        static readonly Dictionary<(nint,nint),Entry> active=new();

        sealed class Entry
        {
            public string Path;
            public byte[] HeaderBytes,LastDigest;
            public int Slot;
        }

        static void Log(string value)
        {
            try { Console.WriteLine("NX pipelines "+value); }
            catch (IOException) { }
        }

        static Entry Identify(Device device)
        {
            string directory=Environment.GetEnvironmentVariable("NX_GAME_PIPELINES");
            if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory)) return null;
            int slot=Interlocked.Increment(ref nextSlot)-1;
            if ((uint)slot>=Slots) return null;
            if (device.PInvoke.vkGetPipelineCacheData.Invoke==null) return null;
            var properties=device.PhysicalDevice.GetProperties();
            var header=new byte[Header];
            BinaryPrimitives.WriteUInt32LittleEndian(header,Header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4),1);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8),properties.VendorID);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12),properties.DeviceID);
            new ReadOnlySpan<byte>(properties.PipelineCacheUUID,16).CopyTo(header.AsSpan(16));
            string key=FormattableString.Invariant(
                $"v1-{(int)RuntimeInformation.ProcessArchitecture}-{IntPtr.Size}-{properties.DriverVersion:x8}-{Convert.ToHexStringLower(header.AsSpan(8))}");
            string path=Path.Combine(directory,key,"mesh-"+slot.ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+".bin");
            return new Entry { Path=path,HeaderBytes=header,Slot=slot };
        }

        static byte[] Load(Entry entry)
        {
            string file=entry.Path;
            if (!File.Exists(file) && File.Exists(file+".old")) file+=".old";
            if (!File.Exists(file)) return null;
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            long size=stream.Length-Digest;
            if (size<Minimum || size>Limit) return null;
            byte[] data=GC.AllocateUninitializedArray<byte>((int)size);
            stream.ReadExactly(data);
            Span<byte> expected=stackalloc byte[Digest];
            stream.ReadExactly(expected);
            if (stream.ReadByte()!=-1 || !data.AsSpan(0,Header).SequenceEqual(entry.HeaderBytes) ||
                !SHA256.HashData(data).AsSpan().SequenceEqual(expected)) {
                Log($"ignored invalid slot {entry.Slot}");
                return null;
            }
            entry.LastDigest=expected.ToArray();
            return data;
        }

        static bool CacheFailure(Exception e) => e is IOException or UnauthorizedAccessException
            or NotSupportedException or CryptographicException or OutOfMemoryException;

        public static VkPipelineCache Create(Handle handle,in VkPipelineCacheCreateInfo info,VkAllocator allocator)
        {
            if (handle is not Device device || info.InitialDataSize!=0 || info.InitialData!=null ||
                info.Next!=null || (uint)info.Flags!=0) return handle.CreatePipelineCache(in info,allocator);
            Entry entry=null;
            byte[] payload=null;
            try {
                entry=Identify(device);
                if (entry!=null) payload=Load(entry);
            } catch (Exception e) when (CacheFailure(e)) { Log("read unavailable"); }
            VkPipelineCache cache=default;
            if (payload!=null) {
                var seeded=info;
                fixed (byte* bytes=payload) {
                    seeded.InitialData=bytes;
                    seeded.InitialDataSize=(nuint)payload.Length;
                    try { cache=handle.CreatePipelineCache(in seeded,allocator); }
                    catch (VkResultError e) when ((int)e.Result is -1 or -2) {
                        // A large driver blob may not fit. Try the game's normal
                        // empty cache once, propagating any error on that path.
                        Log("insufficient memory for existing cache");
                        entry.LastDigest=null;
                    }
                }
                if (!cache.IsNull()) Log($"supplied slot {entry.Slot} bytes {payload.Length}");
            }
            if (cache.IsNull()) cache=handle.CreatePipelineCache(in info,allocator);
            if (entry!=null && !cache.IsNull()) {
                lock (active) active[(device.VkHandle,cache.VkHandle)]=entry;
            }
            return cache;
        }

        static void Store(Device device,VkPipelineCache cache,Entry entry)
        {
            // This call is made at the point Waylith has finished using the
            // cache and is about to destroy it. No GPU wait or per-frame I/O.
            var get=device.PInvoke.vkGetPipelineCacheData.Invoke;
            nuint size=0;
            if (get==null || get(device.Handle,cache,&size,null)!=VkResult.Success ||
                size<Minimum || size>Limit) return;
            byte[] data=GC.AllocateUninitializedArray<byte>((int)size);
            fixed (byte* bytes=data)
                if (get(device.Handle,cache,&size,bytes)!=VkResult.Success ||
                    size<Minimum || size>(nuint)data.Length) return;
            if (!data.AsSpan(0,Header).SequenceEqual(entry.HeaderBytes)) return;
            var payload=data.AsSpan(0,(int)size);
            var digest=SHA256.HashData(payload);
            if (digest.AsSpan().SequenceEqual(entry.LastDigest)) return;
            string path=entry.Path,old=path+".old",part=path+".part";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Horizon may reject renaming over an existing entry. Keep the
            // prior generation readable during the swap, even on a full card.
            using (var stream=new FileStream(part,FileMode.Create,FileAccess.Write,FileShare.None)) {
                stream.Write(payload);
                stream.Write(digest);
                stream.Flush(true);
            }
            if (File.Exists(path)) {
                File.Delete(old);
                File.Move(path,old,false);
            }
            File.Move(part,path,false);
            File.Delete(old);
            Log($"stored slot {entry.Slot} bytes {size}");
        }

        public static void Destroy(Handle handle,VkPipelineCache cache,VkAllocator allocator)
        {
            try {
                if (handle is Device device) {
                    Entry entry;
                    lock (active) active.Remove((device.VkHandle,cache.VkHandle),out entry);
                    if (entry!=null) Store(device,cache,entry);
                }
            } catch (Exception e) when (CacheFailure(e)) { Log("write unavailable"); }
            finally { handle.DestroyPipelineCache(cache,allocator); }
        }
    }
}
