using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ColonyNX.Core;

namespace ColonyNX.Desktop;

internal static class Dialogs
{
    private static Window Create(Window owner, string title, Control content, double width, double height)
    {
        var dialog = new Window
        {
            Title = "Colony-NX  ·  " + title, Icon = owner.Icon, Width = width, Height = height,
            MinWidth = 440, MinHeight = 300, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Thickness(24), Child = content }
        };
        dialog.KeyDown += (_, args) => { if (args.Key == Avalonia.Input.Key.Escape) dialog.Close(); };
        return dialog;
    }

    internal static Task Notices(Window owner, bool ru)
    {
        var assembly = typeof(ReleaseInfo).Assembly;
        var items = assembly.GetManifestResourceNames().Where(s => s.StartsWith("notices/", StringComparison.Ordinal))
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var list = new ComboBox
        {
            ItemsSource = items.Select(Path.GetFileNameWithoutExtension).ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260
        };
        var body = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21 };
        var scroll = new ScrollViewer { Content = body, Margin = new Thickness(0, 15, 0, 0) };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(items[list.SelectedIndex])!);
            body.Text = reader.ReadToEnd();
            scroll.ScrollToHome();
        };
        list.SelectedIndex = 0;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(list);
        grid.Children.Add(scroll);
        return Create(owner, ru ? "Лицензии" : "Licenses", grid, 720, 506).ShowDialog(owner);
    }

    internal static Task Help(Window owner, bool ru)
    {
        var text = ru ?
            $"Для сборки нужна RimWorld {SupportedGame.Version.Replace(" or ", " или ")} из Steam или папка с файлами игры. Поддерживается базовая игра без DLC, модов и функций Steam.\n\n1. Выберите папку RimWorld из Steam. На macOS можно выбрать папку common/RimWorld с RimWorld.app. Дождитесь проверки файлов.\n\n2. Укажите новый ZIP за пределами папки игры. Сборка не меняет исходники или предыдущие архивы.\n\n3. Распакуйте папку switch в корень microSD. Для ярлыка HOME установите RimWorld.nsp через DBI. Можно также запустить RimWorld из hbmenu в Application Mode.\n\nПосле успешной сборки программа запомнит выбранную папку. Если игра обновилась, старая версия ZIP останется доступной." :
            $"Use a Steam RimWorld folder or a folder containing the game files for RimWorld {SupportedGame.Version}. The base game is supported without DLC, mods or Steam features.\n\n1. Select the Steam common/RimWorld folder. On macOS, choose the folder containing RimWorld.app. Colony-NX reads the managed files inside the app bundle.\n\n2. Choose a new ZIP outside the game folder. Existing archives and game files are left untouched.\n\n3. Extract the switch folder to the root of your microSD. For a HOME shortcut, install RimWorld.nsp with DBI. You can also launch from hbmenu in Application Mode.\n\nAfter a successful build, Colony-NX remembers the selected folder. If the game updates, you can still use your previous ZIP.";
        var body = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 22 };
        return Create(owner, ru ? "Справка" : "Help", new ScrollViewer { Content = body }, 620, 458).ShowDialog(owner);
    }
}
