using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using ColonyNX.Core;

namespace ColonyNX.Desktop;

public sealed partial class MainWindow
{
    private async Task PickAsync(bool chooseSource)
    {
        try
        {
            if (chooseSource)
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = SourceTitle.Text, AllowMultiple = false,
                    SuggestedStartLocation = await ExistingFolder(Source)
                });
                if (folders.Count == 0) return;
                using var folder = folders[0];
                string? selected = folder.TryGetLocalPath();
                if (selected == null) throw LocalOnly();
                if (GameFolder.Text == selected) await ScanAsync();
                else GameFolder.Text = selected;
            }
            else
            {
                using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = OutputTitle.Text, DefaultExtension = "zip",
                    FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }],
                    SuggestedFileName = Path.GetFileName(GameLocator.NewArchive(Destination)),
                    SuggestedStartLocation = await ExistingFolder(Path.GetDirectoryName(Destination))
                });
                if (file == null) return;
                var path = file.TryGetLocalPath() ?? throw LocalOnly();
                OutputPath.Text = Path.HasExtension(path) ? path : path + ".zip";
            }
        }
        catch (Exception ex) { Status(Describe(ex), false); }
    }

    private static BuildError LocalOnly() => new("Choose a local folder.", "Выберите папку на локальном диске.");

    private async Task<IStorageFolder?> ExistingFolder(string? path)
    {
        if (!SteamGameLocator.LocalPath(path) || !Directory.Exists(path)) return null;
        return await StorageProvider.TryGetFolderFromPathAsync(path);
    }

    private async Task ActAsync()
    {
        if (building != null)
        {
            building.Cancel();
            Action.IsEnabled = false;
            Status(T("Cancelling…", "Отменяю…"));
            return;
        }
        if (result != null)
        {
            result = null;
            OutputPath.Text = GameLocator.NewArchive(profile.OutputZip);
            await ScanAsync();
            return;
        }
        if (!Ready) return;
        string folder = Source, output = Destination;
        using var cancel = new CancellationTokenSource();
        building = cancel;
        SetInputsEnabled(false);
        RebuildBanner.IsVisible = false;
        ActionLabel.Text = T("Cancel", "Отмена");
        PackageIcon.IsVisible = false;
        var progress = new Progress<BuildProgress>(p =>
        {
            if (building != cancel || cancel.IsCancellationRequested) return;
            Progress.Value = p.Percent;
            var stage = p.Step switch
            {
                Step.Checking => T("Checking game files", "Проверяю файлы игры"),
                Step.Adapting => T("Preparing Switch controls and game code", "Подготавливаю управление и код игры"),
                Step.Artwork => T("Creating the HOME icon", "Создаю значок для HOME"),
                Step.Writing => T("Writing the ZIP", "Записываю архив"),
                Step.Verifying => T("Verifying the ZIP", "Проверяю архив"),
                _ => T("Finishing", "Завершаю сборку")
            };
            Status($"{stage}   {p.Percent}%");
        });
        string? failure = null;
        try
        {
            result = await Task.Run(() => BuildSession.Run(folder, output, profile, store, progress, cancel.Token));
        }
        catch (OperationCanceledException) { failure = T("Cancelled. No ZIP was created.", "Создание ZIP отменено."); }
        catch (Exception ex) { failure = Describe(ex); }
        finally
        {
            building = null;
            SetInputsEnabled(true);
            Action.IsEnabled = true;
        }
        if (closeWhenDone) { Close(); return; }
        Refresh();
        if (failure != null) Status(failure, cancel.IsCancellationRequested ? null : false);
    }

    private void SetInputsEnabled(bool enabled)
    {
        GameFolder.IsEnabled = OutputPath.IsEnabled = BrowseGame.IsEnabled = BrowseOutput.IsEnabled = enabled;
        Language.IsEnabled = Updates.IsEnabled = enabled;
    }

    private void Completion(BuildResult built)
    {
        Fields.IsVisible = RebuildBanner.IsVisible = false;
        Finished.IsVisible = true;
        Heading.Text = T("Your Switch package is ready", "Пакет для Switch готов");
        Intro.Text = T("Keep this ZIP for personal use. It contains files from your copy of RimWorld.",
            "Архив содержит файлы вашей копии RimWorld и предназначен для личного использования.");
        ResultTitle.Text = built.HbmenuOnly ? T("Application Mode only", "Только Application Mode") :
            T("Verified ZIP with RimWorld.nsp", "ZIP с RimWorld.nsp проверен");
        ResultPath.Text = built.OutputZip;
        Instructions.Text = built.HbmenuOnly
            ? T("Copy the switch folder to the root of your microSD. Open RimWorld from hbmenu in Application Mode. This ZIP has no HOME shortcut.",
                "Скопируйте папку switch в корень microSD. Запустите RimWorld через hbmenu в Application Mode. В этом архиве нет ярлыка HOME.")
            : T("1. Extract the switch folder to the root of your microSD. Keep your existing saves.\n2. Install RimWorld.nsp using DBI for the HOME shortcut, or start RimWorld from hbmenu in Application Mode.",
                "1. Распакуйте папку switch в корень microSD. При обновлении оставьте свои сохранения на месте.\n2. Установите RimWorld.nsp через DBI для запуска из HOME или откройте RimWorld через hbmenu в Application Mode.");
        Progress.IsIndeterminate = false;
        Progress.Value = 100;
        ActionLabel.Text = T("Build another", "Собрать ещё");
        Action.IsEnabled = true;
        PackageIcon.IsVisible = false;
        if (built.ProfileWarning == null)
            Status(T("ZIP created and verified", "Архив создан и проверен"), true);
        else Status(T("ZIP verified. Could not save preferences. ", "Архив проверен. Не удалось сохранить настройки. ") + built.ProfileWarning, false);
    }

    private async Task ShowOutputAsync(bool copy)
    {
        if (result == null) return;
        try
        {
            if (copy)
            {
                if (Clipboard == null) throw new BuildError("Clipboard unavailable.", "Буфер обмена недоступен.");
                await Clipboard.SetTextAsync(result.OutputZip);
                Status(T("Path copied", "Путь скопирован"), true);
            }
            else if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(Path.GetDirectoryName(result.OutputZip)!)))
                Status(T("Could not open the folder. Copy the path above.", "Не удалось открыть папку. Скопируйте путь выше."), false);
        }
        catch (Exception ex) { Status(Describe(ex), false); }
    }
}
