using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ColonyNX;

internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(25,34,42);
    private static readonly Color Subtle = Color.FromArgb(79,94,105);
    private static readonly Color Border = Color.FromArgb(193,201,206);
    private static readonly Color Gold = Color.FromArgb(251,187,78);
    private static readonly Color Surface = Color.FromArgb(246,247,248);
    private static readonly Color Success = Color.FromArgb(24,118,78);
    private bool closing, completed, hbmenuOnly;
    private CancellationTokenSource running;
    private readonly Panel header = new(), form = new(), done = new(), track = new(), fill = new();
    private readonly Label heading, intro, sourceLabel, destinationLabel, status, footnote, finished, instructions, location;
    private readonly TextBox game, output;
    private readonly Button browse, save, action, notices, restart;
    private readonly ComboBox language;
    private bool ru => language.SelectedIndex == 1;
    private string archivePath;
    private string T(string en, string russian) => ru ? russian : en;
    private static Font Face(float size, bool bold = false) =>
        new("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);

    private static TControl Place<TControl>(Control parent,TControl child,int x,int y,int w,int h) where TControl : Control
    {
        child.SetBounds(x,y,w,h);
        parent.Controls.Add(child);
        return child;
    }

    private static Label Caption(Control parent,int x,int y,int w,int h,int size,bool bold = false,Color? color = null) =>
        Place(parent,new Label { AutoSize = false, ForeColor = color ?? Ink, Font = Face(size,bold),
            TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, BackColor = Color.Transparent },x,y,w,h);

    private static Button ButtonAt(Control parent,int x,int y,int w,int h,Color bg,Color fg,bool border = false,bool bold = false)
    {
        var b = new Button { FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, BackColor = bg, ForeColor = fg,
            Font = Face(14,bold), UseVisualStyleBackColor = false, UseMnemonic = false };
        b.FlatAppearance.BorderSize = border ? 1 : 0;
        b.FlatAppearance.BorderColor = Border;
        return Place(parent,b,x,y,w,h);
    }

    private static TextBox Entry(Control parent,int y)
    {
        var frame = Place(parent,new Panel { BackColor = Border },0,y,492,38);
        var inset = Place(frame,new Panel { BackColor = Color.White },1,1,490,36);
        var box = Place(inset,new TextBox { Font = Face(15), BorderStyle = BorderStyle.None, ForeColor = Ink,
            BackColor = Color.White, AutoSize = false, AllowDrop = true },11,8,468,22);
        box.Enter += (_,_) => frame.BackColor = Color.FromArgb(64,112,151);
        box.Leave += (_,_) => frame.BackColor = Border;
        box.DragEnter += (_,e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        box.DragDrop += (_,e) => {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length:1 } files)
                box.Text = File.Exists(files[0]) && Path.GetFileName(files[0]).Equals("RimWorld.exe",StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(files[0]) : files[0];
        };
        return box;
    }

    internal MainForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(692,494);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        Text = "Colony-NX";
        BackColor = Surface;
        Font = Face(14);
        using var iconData = typeof(MainForm).Assembly.GetManifestResourceStream("App.ico");
        Icon = new Icon(iconData,32,32);
        Place(this,header,0,0,692,80).BackColor = Ink;
        var mark = Place(header,new PictureBox { SizeMode = PictureBoxSizeMode.Zoom },29,16,48,48);
        using (var logo = new Icon(Icon,48,48)) mark.Image = logo.ToBitmap();
        Caption(header,88,17,195,44,28,true,Color.White).Text = "Colony-NX";
        Caption(header,250,22,280,38,14,true,Gold).Text = "0.20.24    /    BETA 2";
        language = Place(header,new ComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            Font = Face(15), ForeColor = Ink, BackColor = Color.White
        },526,26,134,28);
        language.Items.AddRange(["English","Русский"]);
        language.SelectedIndex = 0;
        Place(this,form,32,99,628,257);
        heading = Caption(form,0,0,628,36,23,true);
        intro = Caption(form,0,39,628,27,15,false,Subtle);
        sourceLabel = Caption(form,0,82,628,24,14,true);
        game = Entry(form,110);
        browse = ButtonAt(form,504,110,124,38,Color.White,Ink,true);
        destinationLabel = Caption(form,0,162,628,24,14,true);
        output = Entry(form,190);
        save = ButtonAt(form,504,190,124,38,Color.White,Ink,true);
        browse.Click += (_,_) => ChooseGame();
        save.Click += (_,_) => ChooseZip();
        Place(this,done,32,100,628,252).Visible = false;
        finished = Caption(done,0,0,628,37,24,true,Success);
        location = Caption(done,0,42,628,40,14,false,Subtle);
        location.AutoEllipsis = true;
        instructions = Caption(done,0,94,628,150,16);
        instructions.TextAlign = ContentAlignment.TopLeft;
        Place(this,track,32,356,628,4).BackColor = Color.FromArgb(222,227,230);
        Place(track,fill,0,0,0,4).BackColor = Color.FromArgb(208,132,22);
        status = Caption(this,32,365,628,28,14,false,Subtle);
        Place(this,new Panel { BackColor = Color.FromArgb(218,222,226) },0,404,692,1);
        notices = ButtonAt(this,25,431,114,34,Surface,Subtle);
        notices.TextAlign = ContentAlignment.MiddleLeft;
        notices.Click += (_,_) => { using var viewer = new NoticesWindow(ru); viewer.ShowDialog(this); };
        footnote = Caption(this,144,426,275,44,13,false,Subtle);
        footnote.TextAlign = ContentAlignment.MiddleRight;
        restart = ButtonAt(this,230,426,185,44,Surface,Ink);
        restart.Visible = false;
        restart.Click += (_,_) => ResetForm();
        action = ButtonAt(this,440,424,220,48,Gold,Ink,false,true);
        action.Font = Face(16,true);
        action.Click += async (_,_) => await Act();
        AcceptButton = action;
        FormClosing += (_,e) => {
            if (running == null) return;
            e.Cancel = true;
            closing = true;
            Cancel();
        };
        game.TextChanged += (_,_) => ResetStatus();
        output.TextChanged += (_,_) => ResetStatus();
        language.SelectedIndexChanged += (_,_) => Translate();
        Translate();
        ResumeLayout(false);
        Shown += async (_,_) => {
            output.Text = GameLocator.NewArchive();
            string detected = await Task.Run(GameLocator.Find);
            if (!IsDisposed && running == null && game.Text.Length == 0) game.Text = detected;
            if (!IsDisposed) { if (game.Text.Length == 0) game.Focus(); else action.Focus(); }
        };
    }

    private void Translate()
    {
        language.AccessibleName = T("Installer language","Язык установщика");
        heading.Text = T("Build a package for Nintendo Switch","Сборка для Nintendo Switch");
        intro.Text = T("Select your Windows copy of RimWorld 1.7.5021 rev1365. Base game only.",
            "Нужна RimWorld 1.7.5021 rev1365 для Windows. В архив войдёт только базовая игра.");
        sourceLabel.Text = T("Game folder","Папка игры");
        game.PlaceholderText = T("Folder containing RimWorld.exe","Папка, в которой лежит RimWorld.exe");
        game.AccessibleName = sourceLabel.Text;
        destinationLabel.Text = T("Save the ZIP as","Куда сохранить ZIP");
        output.AccessibleName = destinationLabel.Text;
        browse.Text = T("Browse…","Выбрать…");
        save.Text = T("Change…","Изменить…");
        notices.Text = T("Licenses","Лицензии");
        footnote.Text = T("For personal use only","Для личного использования");
        finished.Text = T("Your ZIP is ready","Архив готов");
        instructions.Text = T("1.  Extract the ZIP to the root of your microSD card.\r\n\r\n2.  Open DBI, select RimWorld.nsp and press X → Install.\r\n\r\n3.  Launch RimWorld from HOME. Allow about two minutes to start.",
            "1.  Распакуйте ZIP в корень карты microSD.\r\n\r\n2.  В DBI выберите RimWorld.nsp и нажмите X → Install.\r\n\r\n3.  Запустите RimWorld из HOME. Загрузка займёт около двух минут.");
        if (hbmenuOnly)
        {
            finished.Text = T("Your ZIP is ready for hbmenu","Архив для hbmenu готов");
            instructions.Text = T(
                "Windows produced a different HOME icon. This ZIP has no NSP.\r\n\r\n1.  Extract the switch folder to the root of your microSD card.\r\n\r\n2.  Open hbmenu in Application Mode and launch RimWorld.",
                "Windows создала другую иконку HOME. В архиве нет NSP.\r\n\r\n1.  Распакуйте папку switch в корень карты microSD.\r\n\r\n2.  Откройте hbmenu в Application Mode и запустите RimWorld.");
        }
        restart.Text = T("Build another ZIP","Собрать ещё один");
        action.Text = completed ? T("Show in folder","Показать в папке") : T("Create ZIP","Создать ZIP");
        ResetStatus();
    }

    private void ResetStatus()
    {
        if (running != null) return;
        status.ForeColor = completed ? Success : Subtle;
        status.Text = completed ? T("All 1,669 files verified. Keep the ZIP private.","Все 1 669 файлов проверены. Не распространяйте архив.") :
            T("Files stay on this PC. Your original installation is left untouched.",
              "Сборка идёт на этом ПК. Исходные файлы игры останутся без изменений.");
        if (completed && hbmenuOnly)
            status.Text = T("All 1,668 files verified. Keep the ZIP private.","Все 1 668 файлов проверены. Не распространяйте архив.");
        fill.Width = completed ? track.ClientSize.Width : 0;
        fill.BackColor = completed ? Success : Color.FromArgb(208,132,22);
    }

    private void ChooseGame()
    {
        using var picker = new FolderBrowserDialog {
            UseDescriptionForTitle = true, Description = game.PlaceholderText,
            ShowNewFolderButton = false, SelectedPath = Directory.Exists(game.Text) ? game.Text : ""
        };
        if (picker.ShowDialog(this) == DialogResult.OK) game.Text = picker.SelectedPath;
    }

    private void ChooseZip()
    {
        string suggested = GameLocator.NewArchive();
        using var picker = new SaveFileDialog {
            Title = destinationLabel.Text, Filter = "ZIP (*.zip)|*.zip", DefaultExt = "zip",
            FileName = Path.GetFileName(suggested), InitialDirectory = Path.GetDirectoryName(suggested),
            AddExtension = true, OverwritePrompt = false, CheckPathExists = true
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        if (Path.Exists(picker.FileName))
        {
            MessageBox.Show(this,T("Choose a new filename. Existing files are kept.",
                "Выберите другое имя. Существующие файлы сохраняются."),Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        output.Text = picker.FileName;
    }

    private void ShowProgress(BuildProgress p)
    {
        if (running == null || running.IsCancellationRequested || IsDisposed) return;
        string message = p.Step switch {
            Step.Checking => T("Checking game files","Проверяю файлы игры"),
            Step.Adapting => T("Preparing the Switch version","Подготавливаю версию для Switch"),
            Step.Artwork => T("Preparing the icon and loading screen","Подготавливаю значок и экран загрузки"),
            Step.Writing => T("Creating the ZIP","Создаю ZIP"),
            Step.Verifying => T("Verifying the archive","Проверяю архив"),
            _ => T("Done","Готово")
        };
        status.Text = $"{message}    ·    {p.Percent}%";
        fill.Width = track.ClientSize.Width*p.Percent/100;
    }

    private void Cancel()
    {
        running?.Cancel();
        action.Enabled = false;
        status.Text = T("Cancelling…","Останавливаю сборку…");
    }

    private void ResetForm()
    {
        completed = hbmenuOnly = false;
        done.Visible = restart.Visible = false;
        form.Visible = footnote.Visible = true;
        output.Text = GameLocator.NewArchive();
        Translate();
    }

    private async Task Act()
    {
        if (running != null) { Cancel(); return; }
        if (completed)
        {
            try
            {
                if (!File.Exists(archivePath)) { ResetForm(); return; }
                var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))
                    { UseShellExecute = false, Arguments = "/select,\""+archivePath+"\"" };
                Process.Start(info)?.Dispose();
            }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information); }
            return;
        }
        string source = game.Text.Trim().Trim('"');
        string destination = output.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(source)) { ChooseGame(); return; }
        if (string.IsNullOrWhiteSpace(destination)) { ChooseZip(); return; }
        form.Enabled = language.Enabled = false;
        running = new CancellationTokenSource();
        action.Text = T("Cancel","Отменить");
        status.ForeColor = Subtle;
        var builder = new PackageBuilder(ru,new Progress<BuildProgress>(ShowProgress),running.Token);
        string error = null;
        try
        {
            await Task.Run(() => builder.Run(source,destination));
            hbmenuOnly = builder.HbmenuOnly;
            completed = true;
            location.Text = archivePath = Path.GetFullPath(destination);
            form.Visible = footnote.Visible = false;
            done.Visible = restart.Visible = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = builder.ErrorText(ex); }
        finally
        {
            running.Dispose();
            running = null;
            form.Enabled = language.Enabled = action.Enabled = true;
            Translate();
        }
        if (closing) { Close(); return; }
        if (error != null)
            MessageBox.Show(this,error,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
}
