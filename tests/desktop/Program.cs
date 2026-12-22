using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using ColonyNX;
using ColonyNX.Core;
using ColonyNX.Desktop;

internal static class DesktopChecks
{
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }

    private static void Pump(int milliseconds = 80)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        } while (clock.ElapsedMilliseconds < milliseconds);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Until(Func<bool> done, string detail, int timeout = 30000)
    {
        var time = Stopwatch.StartNew();
        while (!done() && time.ElapsedMilliseconds < timeout) Pump(40);
        Require(done(), detail);
    }

    private static void Click(Window window, Control control)
    {
        Require(control.IsEnabled && control.IsEffectivelyVisible, "Control unavailable: " + control.Name);
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new Exception("Control not attached");
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.MouseMove(new Point(1, 1));
        Pump();
    }

    private static void Capture(Window window, string output, string name)
    {
        Pump();
        using var bitmap = window.CaptureRenderedFrame() ?? throw new Exception("No rendered frame.");
        bitmap.Save(Path.Combine(output, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Console.WriteLine($"{name} {bitmap.PixelSize.Width}x{bitmap.PixelSize.Height}");
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--verify-release", var folderPath]) { UpdateChecks.VerifyRelease(folderPath); return; }
        UpdateChecks.Run().GetAwaiter().GetResult();
        if (args.Length < 1) throw new ArgumentException("Expected: <output> [game] [--build]");
        var output = Directory.CreateDirectory(args[0]).FullName;
        AppBuilder.Configure<DesktopApp>().UseSkia().WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        var working = Directory.CreateTempSubdirectory("colony-desktop-");
        try
        {
            var store = new BuildProfileStore(Path.Combine(working.FullName, "profile.json"));
            var window = new MainWindow(store, false);
            window.Show();
            Pump();
            window.OutputPath.Text = Path.Combine(output, "Colony-NX.zip");
            Pump();
            Require(window.Language.SelectedIndex == 0 && !window.Action.IsEnabled, "Initial language or action state");
            Capture(window, output, "first-start");
            var prefs = new BuildProfile();
            var updates = new UpdatesWindow(prefs, null, () => { });
            updates.Show();
            Capture(updates, output, "updates-en");
            updates.Channel.SelectedIndex = 0;
            updates.Automatic.IsChecked = true;
            Require(prefs.UpdateChannel == "stable" && prefs.CheckOnStartup, "Update preferences");
            updates.Close();
            window.Language.SelectedIndex = 1;
            Pump();
            Require(store.Load().Language == "ru" && window.Heading.Text!.Contains("пакета"), "Language change");
            string missing = Path.Combine(working.FullName, "missing");
            window.GameFolder.Text = missing;
            Pump(550);
            Require(!window.Action.IsEnabled, "Missing source was accepted");
            window.Width = 760;
            window.Height = 520;
            Capture(window, output, "small-ru");
            window.Width = 976;
            window.Height = 606;
            if (args.Length > 1)
            {
                string folder = Path.GetFullPath(args[1]);
                window.GameFolder.Text = folder;
                window.OutputPath.Text = Path.Combine(folder, "unsafe.zip");
                Pump(1300);
                Require(!window.Action.IsEnabled, "Output inside game folder");
                string zip = Path.Combine(working.FullName, "Пакет.zip");
                window.OutputPath.Text = zip;
                Until(() => window.Action.IsEnabled, "Game verification failed");
                Capture(window, output, "ready-ru");
                window.Language.SelectedIndex = 0;
                Capture(window, output, "ready-en");
                Click(window, window.Action);
                Require(!window.GameFolder.IsEnabled, "Build did not start");
                Click(window, window.Action);
                Until(() => window.GameFolder.IsEnabled, "Cancellation timed out");
                Require(!File.Exists(zip) && !Directory.EnumerateFiles(working.FullName, "*.partial").Any(), "Cancelled ZIP survived");
                Require(!store.Load().HasGameDirectory, "Cancelled build modified the profile");
                if (args.Contains("--build"))
                {
                    Click(window, window.Action);
                    Until(() => window.Finished.IsVisible, "Build did not finish", 300000);
                    Capture(window, output, "complete-en");
                    Require(File.Exists(zip) && store.Load().OutputZip == zip, "No verified output");
                    File.Copy(zip, Path.Combine(output, "desktop.zip"), false);
                    Click(window, window.Action);
                    Require(window.OutputPath.Text != zip, "Previous output reused");
                    window.Close();
                    var saved = store.Load();
                    saved.LastPortBuild = "previous";
                    store.Save(saved);
                    window = new MainWindow(store, false);
                    window.Show();
                    Until(() => window.Action.IsEnabled, "Restart did not restore the source");
                    Require(window.GameFolder.Text == folder && window.RebuildBanner.IsVisible, "Missing rebuild offer");
                    Capture(window, output, "rebuild-en");
                }
            }
            window.Close();
            Pump();
            Console.WriteLine("Desktop checks passed.");
        }
        finally { working.Delete(recursive: true); }
    }
}
