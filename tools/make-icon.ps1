# Redraw the app mark at each shell icon size. Run with PowerShell 7 on Windows.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing.Common
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
public static class ColonyIcon {
    static PointF[] Shape(params float[] xy) {
        var points = new PointF[xy.Length/2];
        for (int i=0; i<points.Length; ++i) points[i] = new PointF(xy[2*i],xy[2*i+1]);
        return points;
    }
    static byte[] Draw(int size) {
        using var bitmap = new Bitmap(size,size,PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(size/64f,size/64f);
            using var background = new SolidBrush(Color.FromArgb(25,34,42));
            using var light = new SolidBrush(Color.FromArgb(249,249,245));
            using var accent = new SolidBrush(Color.FromArgb(251,187,78));
            g.FillPolygon(background,Shape(12,1,52,1,63,12,63,52,52,63,12,63,1,52,1,12));
            g.FillPolygon(light,Shape(10,21,21,10,43,10,52,19,45,26,38,19,25,19,19,25,19,39,
                                       25,45,38,45,45,38,52,45,43,54,21,54,10,43));
            g.FillPolygon(accent,Shape(38,21,41.5f,28.5f,50,32,41.5f,35.5f,38,43,34.5f,35.5f,26,32,34.5f,28.5f));
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream,ImageFormat.Png);
        return stream.ToArray();
    }
    public static void Write(string path) {
        int[] sizes = {16,20,24,32,40,48,64,128,256};
        byte[][] data = Array.ConvertAll(sizes,Draw);
        using var output = new BinaryWriter(File.Create(path));
        output.Write((ushort)0);
        output.Write((ushort)1);
        output.Write((ushort)sizes.Length);
        int start = 6+16*sizes.Length;
        for (int i=0; i<sizes.Length; i++) {
            output.Write((byte)sizes[i]);
            output.Write((byte)sizes[i]);
            output.Write((ushort)0);
            output.Write((ushort)1);
            output.Write((ushort)32);
            output.Write(data[i].Length);
            output.Write(start);
            start += data[i].Length;
        }
        foreach (var bytes in data) output.Write(bytes);
    }
}
'@ -ReferencedAssemblies @('System.Drawing.Common','System.Drawing.Primitives','System.Runtime','System.ComponentModel.Primitives','System.Drawing','System.Private.Windows.Core','System.Private.Windows.GdiPlus','System.Memory')
[ColonyIcon]::Write([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../src/App.ico')))
