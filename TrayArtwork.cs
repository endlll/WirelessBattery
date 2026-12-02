using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace WirelessBattery;

internal static class TrayArtwork
{
    public static Icon Create(DeviceKind kind, int? percent, int size)
    {
        using var image = Draw(kind, percent, size, size >= 24);
        IntPtr handle = image.GetHicon();
        try
        {
            using var icon = Icon.FromHandle(handle);
            return (Icon)icon.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    public static Bitmap Draw(DeviceKind kind, int? percent, int size, bool showNumber)
    {
        var image = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var canvas = Graphics.FromImage(image);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.ScaleTransform(size / 32f, size / 32f);
        using var background = new SolidBrush(Color.FromArgb(29, 36, 43));
        using var border = new Pen(Color.FromArgb(91, 105, 119), 1.2f);
        canvas.FillRectangle(background, 1, 1, 30, 30);
        canvas.DrawRectangle(border, 1, 1, 30, 30);

        var foreground = percent.HasValue ? Color.FromArgb(237, 244, 250) : Color.FromArgb(167, 175, 183);
        var level = percent <= 20 ? Color.FromArgb(255, 161, 109) : Color.FromArgb(122, 224, 173);
        using var outline = new Pen(foreground, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (showNumber)
            canvas.TranslateTransform(0, -2);

        DrawDevice(canvas, kind, outline);

        if (showNumber)
        {
            canvas.TranslateTransform(0, 2);
            using var textBrush = new SolidBrush(percent.HasValue ? level : foreground);
            using var font = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            canvas.DrawString(percent?.ToString() ?? "—", font, textBrush, new RectangleF(1, 18, 30, 13), format);
        }
        else
        {
            using var track = new SolidBrush(Color.FromArgb(105, 117, 127));
            using var fill = new SolidBrush(level);
            canvas.FillRectangle(track, 4, 24, 24, 4);
            if (percent is > 0)
                canvas.FillRectangle(fill, 4, 24, 24 * percent.Value / 100f, 4);
            if (percent is null)
                canvas.DrawLine(outline, 12, 26, 20, 26);
        }

        return image;
    }

    public static void DrawDevice(Graphics canvas, DeviceKind kind, Pen outline)
    {
        switch (kind)
        {
            case DeviceKind.Mouse:
                canvas.DrawEllipse(outline, 10, 5, 12, 15);
                canvas.DrawLine(outline, 16, 6, 16, 11);
                break;
            case DeviceKind.Keyboard:
                canvas.DrawRectangle(outline, 5, 7, 22, 12);
                canvas.DrawLine(outline, 9, 11, 10, 11);
                canvas.DrawLine(outline, 15, 11, 16, 11);
                canvas.DrawLine(outline, 21, 11, 22, 11);
                canvas.DrawLine(outline, 12, 15, 20, 15);
                break;
            case DeviceKind.Headset:
                canvas.DrawArc(outline, 6, 5, 20, 18, 180, 180);
                canvas.DrawRectangle(outline, 6, 13, 4, 6);
                canvas.DrawRectangle(outline, 22, 13, 4, 6);
                break;
        }
    }

    public static int GetTrayIconSize()
    {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        uint dpi = tray != IntPtr.Zero ? GetDpiForWindow(tray) : GetDpiForSystem();
        return Math.Max(16, GetSystemMetricsForDpi(49, dpi == 0 ? 96 : dpi)); // SM_CXSMICON
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
