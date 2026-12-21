using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Nx.Game
{
    public static class PlatformServices
    {
        [DllImport("NxGame",ExactSpelling=true)]
        static extern void nxGameWaitNanos(long nanoseconds);
        public static void SleepForFrame(TimeSpan duration)
        {
            long ticks=duration.Ticks;
            if (ticks>0) nxGameWaitNanos(Math.Min(ticks,TimeSpan.TicksPerSecond)*100);
        }
        public static void CheckPageSize()
        {
            int size=Environment.SystemPageSize;
            if (size!=4096) throw new PlatformNotSupportedException($"Unexpected memory page size {size}");
            Console.Error.WriteLine($"NX managed page size {size}");
        }

        public static void ReportUnhandled(UnhandledExceptionEventArgs args)
        {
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
        public static bool HasDesktopClient()
        {
            if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture==Architecture.X64 &&
                File.Exists(Path.Combine(AppContext.BaseDirectory,"steam_api64.dll"))) return true;
            Console.Error.WriteLine("NX platform: desktop client unavailable, Steam services remain disconnected");
            return false;
        }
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
