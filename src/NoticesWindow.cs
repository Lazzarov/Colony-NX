using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ColonyNX;

internal sealed class NoticesWindow : Form
{
    internal NoticesWindow(bool ru)
    {
        Text = ru ? "Colony-NX  ·  Лицензии" : "Colony-NX  ·  Notices";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(740,510);
        MinimumSize = new Size(440,300);
        Font = new Font("Segoe UI",10f);
        Padding = new Padding(18);
        var assembly = typeof(NoticesWindow).Assembly;
        var entries = assembly.GetManifestResourceNames().Where(s => s.StartsWith("notices/",StringComparison.Ordinal))
            .OrderBy(x => x,StringComparer.Ordinal).ToArray();
        var list = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        var body = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, WordWrap = true, TabStop = true };
        Controls.Add(body);
        Controls.Add(new Panel { Height = 14, Dock = DockStyle.Top });
        Controls.Add(list);
        list.Items.AddRange(entries.Select(s => (object)Path.GetFileNameWithoutExtension(s)).ToArray());
        list.SelectedIndexChanged += (_,_) => {
            using var stream = assembly.GetManifestResourceStream(entries[list.SelectedIndex]);
            using var reader = new StreamReader(stream);
            body.Text = reader.ReadToEnd().ReplaceLineEndings();
            body.Select(0,0);
            body.ScrollToCaret();
        };
        if (entries.Length > 0) list.SelectedIndex = 0;
    }
}
