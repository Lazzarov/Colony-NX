using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ColonyNX.Core;

namespace ColonyNX.Desktop;

public sealed partial class MainWindow
{
    private UpdateOffer? offered;
    private CancellationTokenSource? startupCheck;

    private void UpdateBadge()
    {
        Updates.Content = offered == null ? T("Updates", "Обновления")
            : T("Update available", "Доступно обновление") + "  •  " + offered.Version;
        Updates.Foreground = new SolidColorBrush(Color.Parse(offered == null ? "#ABBAD1" : "#FBC052"));
    }

    private async Task LookForUpdatesAsync()
    {
        using var cancel = new CancellationTokenSource();
        startupCheck = cancel;
        try
        {
            var update = await new UpdateFeed().CheckAsync(profile.UpdateChannel, "app", cancel.Token);
            if (closed || cancel.IsCancellationRequested) return;
            offered = update;
            UpdateBadge();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
            OperationCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { }
        finally { startupCheck = null; }
    }

    private async Task OpenUpdatesAsync()
    {
        startupCheck?.Cancel();
        var dialog = new UpdatesWindow(profile, offered, SavePreferences) { Icon = Icon };
        await dialog.ShowDialog(this);
        offered = dialog.Offer;
        UpdateBadge();
    }
}

public sealed partial class UpdatesWindow : Window
{
    private readonly BuildProfile profile;
    private readonly Action save;
    private CancellationTokenSource? operation;
    private bool closed;
    private string? saved;
    private string? verified;
    private bool Russian => profile.Language == "ru";
    internal UpdateOffer? Offer { get; private set; }
    private string T(string en, string ru) => Russian ? ru : en;

    public UpdatesWindow() : this(new BuildProfile(), null, () => { }) { }

    internal UpdatesWindow(BuildProfile settings, UpdateOffer? offer, Action savePreferences)
    {
        profile = settings;
        save = savePreferences;
        Offer = offer;
        InitializeComponent();
        Title = T("Colony-NX  ·  Updates", "Colony-NX  ·  Обновления");
        Heading.Text = T("Updates", "Обновления");
        BuilderLabel.Text = T("Package builder", "Сборщик");
        BuilderVersion.Text = ReleaseInfo.Version;
        PortLabel.Text = T("Switch port", "Порт для Switch");
        PortVersion.Text = ReleaseInfo.PortVersion;
        GameVersion.Text = SupportedGame.ShortVersions;
        ChannelLabel.Text = T("Release channel", "Канал обновлений");
        Channel.ItemsSource = new[] { T("Stable", "Стабильный"), T("Stable and beta", "Стабильный и бета") };
        Channel.SelectedIndex = profile.UpdateChannel == "beta" ? 1 : 0;
        Automatic.Content = T("Check for updates at startup", "Проверять обновления при запуске");
        Automatic.IsChecked = profile.CheckOnStartup;
        Privacy.Text = T("Checks GitHub Releases. Your game files and paths stay on this computer.",
            "Проверка идёт через GitHub Releases. Файлы игры и пути остаются на вашем компьютере.");
        Releases.Content = T("GitHub Releases", "Релизы на GitHub");
        Cached.Content = T("Open last verified download", "Открыть папку последнего проверенного обновления");
        Opened += async (_, _) => await LoadCachedAsync();
        Cached.Click += async (_, _) =>
        {
            if (verified == null) return;
            try
            {
                var location = new DirectoryInfo(Path.GetDirectoryName(verified)!);
                if (!await Launcher.LaunchDirectoryInfoAsync(location)) Message.Text = location.FullName;
            }
            catch (Exception ex) { Message.Text = ex.Message; }
        };
        Channel.SelectionChanged += (_, _) =>
        {
            profile.UpdateChannel = Channel.SelectedIndex == 1 ? "beta" : "stable";
            Offer = null;
            saved = null;
            save();
            Render();
            _ = LoadCachedAsync();
        };
        Automatic.IsCheckedChanged += (_, _) => { profile.CheckOnStartup = Automatic.IsChecked == true; save(); };
        Check.Click += async (_, _) => await OperateAsync(false);
        Download.Click += async (_, _) => await OperateAsync(true);
        Releases.Click += async (_, _) =>
        {
            try
            {
                if (!await Launcher.LaunchUriAsync(new Uri(Offer?.Page ?? ReleaseInfo.Repository + "/releases")))
                    Message.Text = T("Could not open your browser.", "Не удалось открыть браузер.");
            }
            catch (Exception ex) { Message.Text = ex.Message; }
        };
        Closed += (_, _) => { closed = true; operation?.Cancel(); };
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) Close(); };
        Render();
    }

    private async Task LoadCachedAsync()
    {
        Cached.IsVisible = false;
        string channel = profile.UpdateChannel;
        if (!Directory.Exists(UpdateStore.DefaultFolder)) return;
        try
        {
            var path = await Task.Run(() => UpdateStore.LatestVerified(UpdateStore.DefaultFolder,
                ReleaseInfo.Platform, "app", channel, UpdateManifest.PublicKey()));
            if (closed || channel != profile.UpdateChannel) return;
            verified = path;
            Cached.IsVisible = path != null && path != saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BuildError or InvalidDataException) { }
    }

    private void Render()
    {
        Check.Content = T("Check now", "Проверить");
        Check.IsEnabled = Channel.IsEnabled = Automatic.IsEnabled = true;
        Download.IsVisible = Offer?.Manifest != null;
        Download.Content = saved == null ? T("Download", "Скачать") : T("Open folder", "Открыть папку");
        Transfer.IsVisible = false;
        if (Offer == null)
        {
            Message.Text = T("Check for a newer builder or Switch port.", "Проверьте, вышла ли новая версия сборщика или порта.");
            return;
        }
        if (Offer.Manifest == null)
        {
            Message.Text = T($"Version {Offer.Version} is on GitHub. No signed download is available here.",
                $"Версия {Offer.Version} доступна на GitHub. Для неё нет подписанного файла обновления.");
            return;
        }
        var release = Offer.Manifest;
        var state = Offer.PortChanged
            ? T($"Switch port {release.PortVersion} is included. Rebuild your ZIP after updating.",
                $"Включена версия порта {release.PortVersion}. После обновления пересоберите ZIP.")
            : T("The bundled Switch port is unchanged.", "Версия порта для Switch прежняя.");
        var game = release.GameVersion == SupportedGame.Version ? "" :
            T($" Requires RimWorld {release.GameVersion}.", $" Нужна RimWorld {release.GameVersion}.");
        Message.Text = saved != null
            ? T("Download verified. Open the folder to install it. Your current app is unchanged.",
                "Загрузка проверена. Откройте папку для установки. Текущее приложение не изменено.")
            : T($"Builder {release.Version} is available. ", $"Доступен сборщик {release.Version}. ") + state + game;
    }

    private async Task OperateAsync(bool download)
    {
        if (operation != null) { operation.Cancel(); return; }
        using var cancel = new CancellationTokenSource();
        operation = cancel;
        Check.Content = T("Cancel", "Отмена");
        Channel.IsEnabled = Automatic.IsEnabled = false;
        Download.IsVisible = false;
        Transfer.IsVisible = true;
        Transfer.Value = 0;
        Transfer.IsIndeterminate = !download;
        string? status = null;
        try
        {
            var feed = new UpdateFeed();
            if (!download)
            {
                Message.Text = T("Checking GitHub Releases…", "Проверяю GitHub Releases…");
                Offer = await feed.CheckAsync(profile.UpdateChannel, "app", cancel.Token);
                saved = null;
                if (Offer == null) status = T("No newer release on this channel.", "На этом канале нет более новой версии.");
            }
            else if (Offer != null && saved == null)
            {
                Message.Text = T("Downloading and verifying…", "Скачиваю и проверяю…");
                var progress = new Progress<int>(value => { if (operation == cancel) Transfer.Value = value; });
                saved = await feed.StageAsync(Offer, profile.UpdateChannel, "app", UpdateStore.DefaultFolder, progress, cancel.Token);
                Cached.IsVisible = false;
            }
            else if (saved != null)
            {
                var folder = new DirectoryInfo(Path.GetDirectoryName(saved)!);
                if (!await Launcher.LaunchDirectoryInfoAsync(folder)) status = folder.FullName;
            }
        }
        catch (OperationCanceledException)
        {
            status = cancel.IsCancellationRequested ? T("Cancelled.", "Отменено.") :
                T("The request timed out. Try again later.", "Время ожидания истекло. Попробуйте позже.");
        }
        catch (InvalidDataException)
        {
            status = T("The release could not be verified. Your current files are unchanged.",
                "Не удалось проверить подлинность обновления. Текущие файлы не изменены.");
        }
        catch (Exception ex)
        {
            status = T("Update check or download failed. ", "Не удалось проверить или скачать обновление. ") + ex.Message;
        }
        finally { operation = null; }
        if (closed) return;
        Render();
        if (status != null) Message.Text = status;
    }
}
