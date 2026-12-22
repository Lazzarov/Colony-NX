using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ColonyNX.Core;

namespace ColonyNX.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly BuildProfileStore store;
    private readonly BuildProfile profile;
    private CancellationTokenSource? scanning, building;
    private GameUpdateResult? game;
    private BuildResult? result;
    private Exception? gameError, fileError, outputError;
    private int fileCount;
    private bool closed, closeWhenDone, initializing = true;
    private bool Russian => profile.Language == "ru";
    private string T(string en, string ru) => Russian ? ru : en;
    private string Source => GameFolder.Text?.Trim().Trim('"') ?? "";
    private string Destination => OutputPath.Text?.Trim().Trim('"') ?? "";
    private bool Rebuild => game?.State is GameUpdateState.NewBuildDetected or GameUpdateState.PortChanged;
    private bool Ready => game?.CanBuild == true && fileCount > 0 && outputError == null && scanning == null;

    public MainWindow() : this(new BuildProfileStore()) { }

    internal MainWindow(BuildProfileStore preferences, bool discover = true)
    {
        store = preferences;
        profile = store.Load();
        InitializeComponent();
        SizeChanged += (_, args) => Compact(args.NewSize.Height < 570);
        using var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("App.ico");
        if (icon != null) Icon = new WindowIcon(icon);
        Language.SelectedIndex = Russian ? 1 : 0;
        GameFolder.Text = profile.HasGameDirectory ? profile.GameDirectory : "";
        OutputPath.Text = GameLocator.NewArchive(profile.OutputZip);
        Language.SelectionChanged += (_, _) => ChangeLanguage();
        GameFolder.TextChanged += (_, _) => { if (!initializing) _ = ScanAsync(); };
        OutputPath.TextChanged += (_, _) => { if (!initializing) Refresh(); };
        BrowseGame.Click += async (_, _) => await PickAsync(true);
        BrowseOutput.Click += async (_, _) => await PickAsync(false);
        Action.Click += async (_, _) => await ActAsync();
        OpenFolder.Click += async (_, _) => await ShowOutputAsync(false);
        CopyPath.Click += async (_, _) => await ShowOutputAsync(true);
        Licenses.Click += async (_, _) => await Dialogs.Notices(this, Russian);
        Help.Click += async (_, _) => await Dialogs.Help(this, Russian);
        Updates.Click += async (_, _) => await OpenUpdatesAsync();
        Closing += (_, args) =>
        {
            if (building == null) return;
            closeWhenDone = true;
            args.Cancel = true;
            building.Cancel();
        };
        Closed += (_, _) => { closed = true; scanning?.Cancel(); startupCheck?.Cancel(); };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape && building != null)
            {
                building.Cancel();
                args.Handled = true;
            }
        };
        Localize();
        Opened += async (_, _) =>
        {
            Compact(ClientSize.Height < 570);
            initializing = false;
            if (profile.CheckOnStartup && discover) _ = LookForUpdatesAsync();
            if (discover && Source.Length == 0)
            {
                string found = await Task.Run(GameLocator.Find);
                if (closed) return;
                if (found.Length != 0 && Source.Length == 0) GameFolder.Text = found;
            }
            await ScanAsync();
        };
    }

    private void Compact(bool small)
    {
        TopBar.Padding = new Thickness(34, small ? 8 : 18);
        TitleBlock.Margin = new Thickness(0, 0, 0, small ? 12 : 24);
        Body.Margin = new Thickness(34, small ? 12 : 24, 34, 8);
        Heading.FontSize = small ? 24 : 29;
        ActionBar.Margin = new Thickness(34, 8, 34, small ? 10 : 25);
        Footer.Padding = new Thickness(28, small ? 5 : 10);
    }

    private void ChangeLanguage()
    {
        if (initializing || Language.SelectedIndex < 0) return;
        profile.Language = Language.SelectedIndex == 1 ? "ru" : "en";
        Localize();
        Refresh();
        SavePreferences();
    }

    private void SavePreferences()
    {
        try
        {
            if (Source.Length > 0) store.ValidateTarget(Source, Destination);
            store.Save(profile);
        }
        catch (Exception ex) { Status(T("Could not save preferences. ", "Не удалось сохранить настройки. ") + Describe(ex), false); }
    }

    private void Localize()
    {
        Subtitle.Text = T("RimWorld package builder", "Сборщик пакетов RimWorld");
        SourceTitle.Text = T("RimWorld folder", "Папка RimWorld");
        SourceHint.Text = T($"Choose a Steam game folder ({SupportedGame.ShortVersions}).",
            $"Выберите папку игры из Steam ({SupportedGame.ShortVersions}).");
        OutputTitle.Text = T("Output ZIP", "Архив ZIP");
        OutputHint.Text = T("Save the ZIP outside your game folder.", "Сохраните ZIP за пределами папки игры.");
        GameFolder.PlaceholderText = T("Steam RimWorld folder or folder containing RimWorld.exe", "Папка Steam RimWorld или папка с RimWorld.exe");
        OutputPath.PlaceholderText = T("Choose a new ZIP file", "Выберите имя нового ZIP");
        BrowseGame.Content = BrowseOutput.Content = T("Browse", "Обзор");
        ChecksTitle.Text = T("Checks", "Проверка");
        VersionLabel.Text = T("Game version", "Версия игры");
        FilesLabel.Text = T("Game files", "Файлы игры");
        OutputLabel.Text = T("Output ZIP", "Архив ZIP");
        Licenses.Content = T("Licenses", "Лицензии");
        Help.Content = T("Help", "Справка");
        UpdateBadge();
        VersionText.Text = $"Colony-NX   {ReleaseInfo.Version}";
        OpenFolder.Content = T("Open folder", "Открыть папку");
        CopyPath.Content = T("Copy path", "Копировать путь");
        Refresh();
    }

    private async Task ScanAsync()
    {
        scanning?.Cancel();
        scanning = null;
        game = null;
        gameError = fileError = null;
        fileCount = 0;
        string folder = Source;
        if (folder.Length == 0) { Refresh(); return; }
        using var cancel = new CancellationTokenSource();
        scanning = cancel;
        Refresh();
        try
        {
            await Task.Delay(260, cancel.Token);
            var snapshot = await Task.Run(() => GameVersionProbe.Read(folder), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            game = GameVersionProbe.Compare(profile, snapshot);
            Refresh();
            if (game.CanBuild)
            {
                int count = await Task.Run(() => PackageBuilder.VerifySources(folder, cancel.Token), cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                fileCount = count;
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (scanning != cancel) return;
            if (game == null) gameError = ex;
            else fileError = ex;
        }
        finally
        {
            if (scanning == cancel && !closed)
            {
                scanning = null;
                Refresh();
            }
        }
    }

    private void Refresh()
    {
        if (building != null || closed) return;
        if (result != null) { Completion(result); return; }
        Fields.IsVisible = true;
        Finished.IsVisible = false;
        Heading.Text = T("Build a personal Switch package", "Создание пакета для Switch");
        Intro.Text = T("Use your own copy of RimWorld. Your game files stay on this computer.",
            "Используйте свою копию RimWorld. Файлы игры останутся на этом компьютере.");
        outputError = null;
        try
        {
            if (Destination.Length == 0 || !Path.IsPathFullyQualified(Destination))
                throw new BuildError("Choose where to save the ZIP.", "Укажите полный путь к ZIP.");
            var folder = Source.Length == 0 ? AppContext.BaseDirectory : Source;
            PackageBuilder.ValidateOutput(folder, Destination);
        }
        catch (Exception ex) { outputError = ex; }
        RebuildBanner.IsVisible = Rebuild;
        RebuildMessage.Text = game?.State == GameUpdateState.PortChanged
            ? T("The bundled Switch port has changed. Rebuild to use it. Your previous ZIP will be kept.",
                "В сборщике другая версия порта. Создайте новый ZIP, чтобы её использовать. Старый архив сохранится.")
            : T("New RimWorld build detected. Rebuild to include it in a new ZIP.",
                "Обнаружена новая версия RimWorld. Пересоберите ZIP, чтобы включить её в архив.");
        Mark(VersionMark, gameError != null ? false : game?.CanBuild);
        Mark(FilesMark, fileError != null ? false : fileCount > 0 ? true : null);
        Mark(OutputMark, Destination.Length == 0 ? null : outputError == null);
        ToolTip.SetTip(GameFolder, Source.Length == 0 ? null : Source);
        ToolTip.SetTip(OutputPath, Destination.Length == 0 ? null : Destination);
        ToolTip.SetTip(VersionMark, game?.Current?.Version ?? SupportedGame.ShortVersions);
        ToolTip.SetTip(FilesMark, fileCount == 0 ? null : T($"{fileCount} files verified", $"Проверено файлов — {fileCount}"));
        ToolTip.SetTip(OutputMark, outputError == null ? Destination : Describe(outputError));
        Action.IsEnabled = Ready;
        ActionLabel.Text = Rebuild ? T("Rebuild ZIP", "Пересобрать") : T("Create ZIP", "Создать ZIP");
        PackageIcon.IsVisible = true;
        Progress.IsIndeterminate = scanning != null;
        Progress.Value = 0;
        if (Source.Length == 0) Status(T("Select the Steam RimWorld folder or a folder containing RimWorld.exe.", "Выберите папку Steam RimWorld или папку с RimWorld.exe."));
        else if (gameError != null) Status(Describe(gameError), false);
        else if (game is { CanBuild: false })
        {
            bool changed = profile.LastGame != null && profile.LastGame.Version != game.Current?.Version;
            var message = changed
                ? T($"RimWorld changed to {game.Current?.Version}. Keep your last ZIP until the port supports it.",
                    $"RimWorld обновилась до {game.Current?.Version}. Используйте прежний ZIP до выхода совместимого порта.")
                : T($"Found {game.Current?.Version}. Select an unmodified Steam copy of RimWorld {SupportedGame.ShortVersions}.",
                    $"Найдена версия {game.Current?.Version}. Выберите исходную копию RimWorld {SupportedGame.ShortVersions} из Steam.");
            Status(message, false);
        }
        else if (scanning != null) Status(T("Checking game files…", "Проверяю файлы игры…"));
        else if (fileError != null) Status(Describe(fileError), false);
        else if (outputError != null) Status(Describe(outputError), false);
        else if (Ready) Status(T($"RimWorld {game?.Current?.Version} is ready to build", $"RimWorld {game?.Current?.Version} готова к сборке"), true);
    }

    private void Status(string text, bool? success = null)
    {
        StateText.Text = text;
        ToolTip.SetTip(StateText, text.Length > 90 ? text : null);
        StateText.Foreground = new SolidColorBrush(Color.Parse(success == false ? "#FFAA9D" : "#DEE6F5"));
        Mark(StateMark, success);
    }

    private static void Mark(ContentControl host, bool? success)
    {
        var ink = new SolidColorBrush(Color.Parse("#0E1523"));
        var color = Color.Parse(success switch { true => "#70DA95", false => "#FF998B", _ => "#61748E" });
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(success switch
            {
                true => "M5 10L8.3 13.3L15.2 6.4",
                false => "M6 6L14 14M14 6L6 14",
                _ => "M6 10L14 10"
            }),
            Stroke = ink, StrokeThickness = 2.2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
        };
        host.Content = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(color),
            Child = path
        };
    }

    private string Describe(Exception error) => error.GetBaseException() switch
    {
        BuildError ex when Russian => ex.Russian,
        FileNotFoundException when Russian => "Выберите папку Steam RimWorld или папку с RimWorld.exe и Version.txt.",
        UnauthorizedAccessException when Russian => "Нет доступа к файлу или папке. Проверьте права доступа.",
        _ => error.GetBaseException().Message
    };
}
