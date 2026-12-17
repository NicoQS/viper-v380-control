using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ViperV380.App.Tray;

internal static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateStatusIcon(bool connected, bool micMuted)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        Color bg = Color.FromArgb(20, 23, 30);
        Color ring = connected ? Color.FromArgb(229, 25, 55) : Color.FromArgb(100, 110, 125);

        using (var bgBrush = new SolidBrush(bg))
        {
            g.FillEllipse(bgBrush, 1, 1, 30, 30);
        }

        using (var ringPen = new Pen(ring, 2.6f))
        {
            g.DrawEllipse(ringPen, 2.5f, 2.5f, 27, 27);
        }

        // Stylized "V" viper emblem
        using (var vPen = new Pen(Color.FromArgb(245, 247, 250), 3.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLines(vPen, [new PointF(9, 10), new PointF(16, 22), new PointF(23, 10)]);
        }

        if (micMuted)
        {
            using var badgeBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
            g.FillEllipse(badgeBrush, 20, 20, 10, 10);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
