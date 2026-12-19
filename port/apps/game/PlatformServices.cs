using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Nx.Game
{
    public static class PlatformServices
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern void nxGameWaitNanos(long nanoseconds);

        // FrameSleep.Sleep checks its absolute deadline again after this call.
        // Keep sub-millisecond waits and never pass libnx a yield sentinel.
        public static void SleepForFrame(TimeSpan duration)
        {
            long ticks=duration.Ticks;
            if (ticks>0) nxGameWaitNanos(Math.Min(ticks,TimeSpan.TicksPerSecond)*100);
        }

        // Resolve this on the managed entry thread. A first lookup inside the
        // ImGui reverse P/Invoke allocator cannot propagate an exception safely.
        public static void CheckPageSize()
        {
            int size=Environment.SystemPageSize;
            if (size!=4096) throw new PlatformNotSupportedException($"Unexpected memory page size {size}");
            Console.Error.WriteLine($"NX managed page size {size}");
        }

        public static void ReportUnhandled(UnhandledExceptionEventArgs args)
        {
            // Write the original failure before the engine queries the driver
            // for a full crash report. Preserve Waylith's own handler and exit.
            try {
                Console.Error.WriteLine("NX unhandled exception");
                Console.Error.WriteLine(args.ExceptionObject);
                Console.Error.Flush();
            } catch (Exception) { }
        }

        public static int ReportFailure(Exception error)
        {
            Console.Error.WriteLine("NX game entry failed");
            Console.Error.WriteLine(error);
            Console.Error.Flush();
            return 71;
        }

        // The shipping desktop client is Windows x64 only. Keep the original
        // service decisions when that client is actually available.
        public static bool HasDesktopClient()
        {
            if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture==Architecture.X64 &&
                File.Exists(Path.Combine(AppContext.BaseDirectory,"steam_api64.dll"))) return true;
            Console.Error.WriteLine("NX platform: desktop client unavailable, Steam services remain disconnected");
            return false;
        }

        // Horizon has no Steam client. The game normally turns that state into
        // a startup message box, which is not useful on the console. Keep the
        // SteamManager state untouched and suppress only that presentation path.
        public static bool SuppressSteamNotice()
        {
            if (!OperatingSystem.IsWindows()) {
                Console.Error.WriteLine("NX platform: Steam notice suppressed on Horizon");
                return true;
            }
            return false;
        }
    }
}
