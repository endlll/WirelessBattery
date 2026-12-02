using Windows.Devices.Enumeration;

namespace WirelessBattery;

internal sealed class TrayApplication : ApplicationContext
{
    private readonly DevicePanel panel = new();
    private readonly ContextMenuStrip menu = new();
    private readonly System.Windows.Forms.Timer periodic = new() { Interval = 10_000 };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 700 };
    private readonly System.Windows.Forms.Timer followTaskbar = new() { Interval = 550 };
    private readonly DeviceWatcher[] watchers;
    private readonly DateTimeOffset?[] lastSuccess = new DateTimeOffset?[BatteryProbe.Targets.Count];
    private readonly BatteryStrip strip;
    private readonly NotifyIcon fallback;
    private bool refreshing;
    private bool positioning;
    private bool refreshQueued;
    private volatile bool stopping;

    public TrayApplication()
    {
        _ = panel.Handle;
        menu.Items.Add("查看设备", null, (_, _) => ShowPanel());
        menu.Items.Add("立即刷新", null, (_, _) => Refresh());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        strip = new BatteryStrip(menu);
        strip.OpenRequested += (_, _) => ShowPanel();
        fallback = new NotifyIcon { ContextMenuStrip = menu, Icon = SystemIcons.Application, Text = "无线设备电量" };
        fallback.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };

        for (int index = 0; index < lastSuccess.Length; index++)
            UpdateEntry(index, new(BatteryProbe.Targets[index].Name, "等待读取", null, null, "正在启动"));

        periodic.Tick += (_, _) => Refresh();
        debounce.Tick += (_, _) => { debounce.Stop(); Refresh(); };
        followTaskbar.Tick += (_, _) => RefreshPosition();
        panel.RefreshRequested += (_, _) => Refresh();
        panel.DevicesChanged += (_, _) => ScheduleRefresh();

        watchers = BatteryProbe.CreateWatchers();
        foreach (var watcher in watchers)
        {
            watcher.EnumerationCompleted += (_, _) => ScheduleRefresh();
            watcher.Updated += (_, _) => ScheduleRefresh();
            watcher.Removed += (_, _) => ScheduleRefresh();
            watcher.Added += (sender, _) =>
            {
                if (sender.Status == DeviceWatcherStatus.EnumerationCompleted)
                    ScheduleRefresh();
            };
            try { watcher.Start(); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or
                UnauthorizedAccessException or InvalidOperationException)
            {
                // The timer still refreshes Bluetooth if a watcher fails to start.
            }
        }

        periodic.Start();
        debounce.Start();
        followTaskbar.Start();
    }

    private async void RefreshPosition()
    {
        if (stopping)
            return;

        int count = strip.DeviceCount;
        if (count == 0)
        {
            strip.PositionAt(null);
            fallback.Visible = true;
            return;
        }

        if (positioning)
            return;

        positioning = true;
        try
        {
            var position = await Task.Run(() => TaskbarPlacement.Find(count));
            if (!stopping && strip.DeviceCount == count)
                fallback.Visible = !strip.PositionAt(position);
        }
        finally { positioning = false; }
    }

    private void ScheduleRefresh()
    {
        if (stopping)
            return;

        try
        {
            panel.BeginInvoke(() =>
            {
                if (stopping)
                    return;
                debounce.Stop();
                debounce.Start();
            });
        }
        catch (InvalidOperationException) when (stopping) { }
    }

    private async void Refresh()
    {
        if (stopping)
            return;
        if (refreshing)
        {
            refreshQueued = true;
            return;
        }

        refreshing = true;
        try
        {
            BatteryReading[] readings;
            try { readings = await Task.Run(() => BatteryProbe.ReadAsync()); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or
                UnauthorizedAccessException or InvalidOperationException)
            {
                readings = BatteryProbe.Targets.Select(target => new BatteryReading(target.Name, "读取失败", null, null,
                    $"Windows 设备接口错误 0x{ex.HResult:X8}")).ToArray();
            }

            if (stopping)
                return;
            for (int index = 0; index < readings.Length; index++)
                UpdateEntry(index, readings[index]);
            strip.UpdateReadings(readings);
            RefreshPosition();
        }
        finally
        {
            refreshing = false;
            if (refreshQueued && !stopping)
            {
                refreshQueued = false;
                ScheduleRefresh();
            }
        }
    }

    private void UpdateEntry(int index, BatteryReading reading)
    {
        lastSuccess[index] = reading.ReadAt ?? lastSuccess[index];
        panel.UpdateCard(index, reading, lastSuccess[index]);
    }

    private void ShowPanel()
    {
        var bounds = Screen.FromPoint(Cursor.Position).WorkingArea;
        panel.Location = new Point(Math.Max(bounds.Left, bounds.Right - panel.Width - 10),
            Math.Max(bounds.Top, bounds.Bottom - panel.Height - 10));
        panel.Show();
        panel.Activate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !stopping)
        {
            stopping = true;
            periodic.Dispose();
            debounce.Dispose();
            followTaskbar.Dispose();
            foreach (var watcher in watchers)
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            }
            strip.Dispose();
            fallback.Dispose();
            menu.Dispose();
            panel.Dispose();
        }
        base.Dispose(disposing);
    }

}
