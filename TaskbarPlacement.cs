using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace WirelessBattery;

internal static class TaskbarPlacement
{
    internal readonly record struct Placement(Rectangle Bounds, float Scale, nint Taskbar);

    public static Placement? Find(int count)
    {
        nint taskbar = FindWindow("Shell_TrayWnd", null);
        nint notification = FindWindowEx(taskbar, 0, "TrayNotifyWnd", null);
        if (taskbar == 0 || notification == 0 || !IsWindowVisible(taskbar) || !IsWindowVisible(notification) ||
            !GetWindowRect(taskbar, out var bar) || !GetWindowRect(notification, out var tray))
            return null;

        Rectangle screen = Screen.FromHandle(taskbar).Bounds;
        Rectangle visibleBar = Rectangle.Intersect(bar.Bounds, screen);
        float dpi = Math.Max(96, GetDpiForWindow(taskbar)) / 96f;
        if (visibleBar.Height < 30 * dpi || visibleBar.Width <= visibleBar.Height ||
            tray.Left <= visibleBar.Left || ForegroundCoversScreen(taskbar, screen))
            return null;

        try
        {
            var root = AutomationElement.FromHandle(taskbar);
            var frame = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "TaskbarFrame"));
            if (frame is null)
                return null;

            var controls = frame.FindAll(TreeScope.Descendants,
                new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)));
            int usedRight = visibleBar.Left;
            if (controls.Count == 0)
                return null;

            foreach (AutomationElement control in controls)
            {
                var item = control.Current;
                var bounds = item.BoundingRectangle;
                if (!item.IsOffscreen && !bounds.IsEmpty && bounds.Left < tray.Left &&
                    bounds.Top < visibleBar.Bottom && bounds.Bottom > visibleBar.Top)
                    usedRight = Math.Max(usedRight, (int)Math.Ceiling(bounds.Right));
            }

            int right = Math.Min(tray.Left, visibleBar.Right) - (int)Math.Ceiling(6 * dpi);
            int available = right - usedRight - (int)Math.Ceiling(8 * dpi);
            float scale = Math.Min(dpi, Math.Min(available / (count * (float)BatteryStrip.ItemWidth),
                visibleBar.Height / (float)BatteryStrip.DesignHeight));
            if (scale < dpi * 0.83f)
                return null;

            int width = (int)Math.Round(count * BatteryStrip.ItemWidth * scale);
            int height = (int)Math.Round(BatteryStrip.DesignHeight * scale);
            return new Placement(new Rectangle(right - width, visibleBar.Top + (visibleBar.Height - height) / 2, width, height),
                scale, taskbar);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool ForegroundCoversScreen(nint taskbar, Rectangle screen)
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0 || foreground == taskbar || foreground == GetShellWindow() ||
            !GetWindowRect(foreground, out var window) || !window.Bounds.Contains(screen))
            return false;
        var className = new StringBuilder(64);
        GetClassName(foreground, className, className.Capacity);
        return className.ToString() is not ("Progman" or "WorkerW");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string name, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint child, string name, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
}
