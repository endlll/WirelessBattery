using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WirelessBattery;

internal sealed class BatteryStrip : Form
{
    internal const int ItemWidth = 90;
    internal const int DesignHeight = 42;
    private (DeviceTarget Target, BatteryReading Reading)[] devices = [];
    private readonly ToolTip tooltip = new() { ShowAlways = true, InitialDelay = 350 };
    private readonly WinEventCallback foregroundChanged;
    private readonly nint foregroundHook;
    private TaskbarPlacement.Placement? placement;
    private bool lightTheme;
    private bool needsRedraw;
    private int hoveredItem = -1;

    public event EventHandler? OpenRequested;
    public int DeviceCount => devices.Length;

    public BatteryStrip(ContextMenuStrip menu)
    {
        Text = "任务栏设备电量";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ContextMenuStrip = menu;
        Cursor = Cursors.Hand;
        foregroundChanged = OnForegroundChanged;
        const uint foregroundEvent = 3; // EVENT_SYSTEM_FOREGROUND
        foregroundHook = SetWinEventHook(foregroundEvent, foregroundEvent, 0, foregroundChanged, 0, 0, 0);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var settings = base.CreateParams;
            settings.ExStyle |= 0x00080000 | 0x08000000 | 0x00000080; // Layered, no activate, tool window.
            return settings;
        }
    }

    public bool PositionAt(TaskbarPlacement.Placement? next)
    {
        if (next is null || DeviceCount == 0)
        {
            placement = null;
            if (Visible)
                Hide();
            return false;
        }

        bool light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 1) is not 0;
        if (placement == next && lightTheme == light && Visible && !needsRedraw)
        {
            KeepAboveTaskbar(next.Value.Taskbar);
            return true;
        }

        placement = next;
        lightTheme = light;
        Bounds = next.Value.Bounds;
        if (!Redraw())
        {
            Hide();
            return false;
        }
        needsRedraw = false;

        if (!Visible)
            Show();
        KeepAboveTaskbar(next.Value.Taskbar);
        return true;
    }

    private void OnForegroundChanged(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        const uint rootWindow = 2; // GA_ROOT
        if (placement is { } current && Visible && window != 0 &&
            (window == current.Taskbar || GetAncestor(window, rootWindow) == current.Taskbar))
            KeepAboveTaskbar(current.Taskbar);
    }

    private void KeepAboveTaskbar(nint taskbar)
    {
        const uint previousWindow = 3; // GW_HWNDPREV
        const uint keepSizePositionAndFocus = 0x0013; // SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE
        nint strip = Handle;
        for (nint window = GetWindow(strip, previousWindow); window != 0; window = GetWindow(window, previousWindow))
        {
            if (window != taskbar)
                continue;
            SetWindowPos(strip, -1, 0, 0, 0, 0, keepSizePositionAndFocus); // HWND_TOPMOST
            return;
        }
    }

    public void UpdateReadings(IReadOnlyList<BatteryReading> readings)
    {
        var connected = BatteryProbe.Targets.Zip(readings, (target, reading) => (Target: target, Reading: reading))
            .Where(device => device.Reading.IsConnected).ToArray();
        if (!devices.Select(device => device.Target).SequenceEqual(connected.Select(device => device.Target)))
            ClearHover();
        else if (hoveredItem >= 0)
            tooltip.SetToolTip(this, Describe(connected[hoveredItem].Reading));
        needsRedraw |= !devices.Select(device => (device.Target, device.Reading.Percent))
            .SequenceEqual(connected.Select(device => (device.Target, device.Reading.Percent)));
        devices = connected;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = e.X * DeviceCount / Math.Max(1, ClientSize.Width);
        if (index == hoveredItem || index < 0 || index >= DeviceCount)
            return;
        hoveredItem = index;
        tooltip.SetToolTip(this, Describe(devices[index].Reading));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        ClearHover();
        base.OnMouseLeave(e);
    }

    private void ClearHover()
    {
        if (hoveredItem < 0)
            return;
        hoveredItem = -1;
        tooltip.Hide(this);
        tooltip.SetToolTip(this, null);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left)
            OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    private static Bitmap DrawStrip(Size size, float scale, bool light,
        IReadOnlyList<(DeviceTarget Target, BatteryReading Reading)> devices)
    {
        var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var canvas = Graphics.FromImage(image);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        canvas.ScaleTransform(scale, scale);
        using var surface = new SolidBrush(Color.FromArgb(10, light ? Color.White : Color.Black));
        using var labelFont = new Font("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brandFont = new Font("Segoe UI", 9, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brandAlign = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var levelAlign = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center };
        for (int index = 0; index < devices.Count; index++)
        {
            var (target, reading) = devices[index];
            int? percent = reading.Percent;
            var neutral = light ? Color.FromArgb(37, 47, 55) : Color.FromArgb(241, 245, 249);
            var muted = light ? Color.FromArgb(80, 91, 99) : Color.FromArgb(179, 191, 202);
            var accent = percent is <= 20 ? (light ? Color.Firebrick : Color.LightSalmon) : target.Kind switch
            {
                DeviceKind.Mouse => light ? Color.FromArgb(0, 111, 144) : Color.FromArgb(115, 217, 246),
                DeviceKind.Keyboard => light ? Color.FromArgb(6, 112, 79) : Color.FromArgb(119, 225, 165),
                _ => light ? Color.FromArgb(93, 73, 158) : Color.FromArgb(196, 174, 255)
            };
            using var outline = new Pen(percent.HasValue ? accent : muted, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var brandBrush = new SolidBrush(percent.HasValue ? neutral : muted);
            using var track = new SolidBrush(Color.FromArgb(76, muted));
            using var fill = new SolidBrush(accent);
            var state = canvas.Save();
            canvas.TranslateTransform(index * ItemWidth, 0);
            canvas.FillRectangle(surface, 1, 2, ItemWidth - 3, DesignHeight - 4);
            var iconState = canvas.Save();
            canvas.TranslateTransform(6.6f, 3);
            canvas.ScaleTransform(0.96f, 0.96f);
            TrayArtwork.DrawDevice(canvas, target.Kind, outline);
            canvas.Restore(iconState);
            canvas.DrawString(target.Brand, brandFont, brandBrush, new RectangleF(1, 25, 42, 12), brandAlign);
            canvas.DrawString(percent is int number ? $"{number}%" : "—", labelFont, brandBrush,
                new RectangleF(41, 5, 46, 23), levelAlign);
            var meter = new RectangleF(46, 29, 35, 2.5f);
            canvas.FillRectangle(track, meter);
            if (percent is > 0)
                canvas.FillRectangle(fill, meter.X, meter.Y, meter.Width * percent.Value / 100f, meter.Height);
            canvas.Restore(state);
        }
        return image;
    }

    private bool Redraw()
    {
        if (placement is not { } current)
            return false;
        using var image = DrawStrip(current.Bounds.Size, current.Scale, lightTheme, devices);
        nint memory = CreateCompatibleDC(0);
        if (memory == 0)
            return false;
        nint bitmap = 0;
        nint previous = 0;
        try
        {
            var header = new BitmapHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapHeader>(), Width = image.Width, Height = -image.Height,
                Planes = 1, BitsPerPixel = 32
            };
            bitmap = CreateDIBSection(memory, in header, 0, out nint pixels, 0, 0);
            if (bitmap == 0 || pixels == 0)
                return false;
            CopyPixels(image, pixels);
            previous = SelectObject(memory, bitmap);
            var destination = current.Bounds.Location;
            var size = current.Bounds.Size;
            var source = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
            return UpdateLayeredWindow(Handle, 0, ref destination, ref size, memory, ref source, 0, ref blend, 2);
        }
        finally
        {
            if (previous != 0 && previous != -1)
                SelectObject(memory, previous);
            if (bitmap != 0)
                DeleteObject(bitmap);
            DeleteDC(memory);
        }
    }

    private static void CopyPixels(Bitmap image, nint destination)
    {
        var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int rowBytes = image.Width * 4;
            byte[] row = new byte[rowBytes];
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, rowBytes);
                Marshal.Copy(row, 0, destination + y * rowBytes, rowBytes);
            }
        }
        finally { image.UnlockBits(data); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (foregroundHook != 0)
                UnhookWinEvent(foregroundHook);
            tooltip.Dispose();
        }
        base.Dispose(disposing);
    }

    private static string Describe(BatteryReading reading)
    {
        string level = reading.Percent is int percent ? $"{percent}%" : reading.State;
        return reading.Connection is { } mode ? $"{reading.Device} · {level} · {mode}" : $"{reading.Device} · {level}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction { public byte Operation, Flags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitsPerPixel;
        public uint Compression, ImageSize;
        public int PixelsPerMeterX, PixelsPerMeterY;
        public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint destinationDc,
        ref Point destination, ref Size size, nint sourceDc, ref Point source, uint colorKey, ref BlendFunction blend, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint source);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapHeader info,
        uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    private delegate void WinEventCallback(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint firstEvent, uint lastEvent, nint module,
        WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint direction);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
