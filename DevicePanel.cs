namespace WirelessBattery;

internal sealed class DevicePanel : Form
{
    private readonly (PictureBox Icon, Label Level, Label Detail, Label Time)[] cards;
    public event EventHandler? RefreshRequested;
    public event EventHandler? DevicesChanged;

    public DevicePanel()
    {
        Text = "无线设备电量";
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(660, 286);
        Font = new Font("Microsoft YaHei UI", 9);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Padding = new Padding(10) };
        for (int index = 0; index < 3; index++)
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        cards = new (PictureBox, Label, Label, Label)[BatteryProbe.Targets.Count];
        for (int index = 0; index < cards.Length; index++)
        {
            var target = BatteryProbe.Targets[index];
            var column = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(5) };
            column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            column.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            var picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.CenterImage };
            column.Controls.Add(picture, 0, 0);
            column.Controls.Add(MakeLabel(target.Brand), 0, 1);
            column.Controls.Add(MakeLabel(target.Name), 0, 2);
            var level = MakeLabel("—");
            var detail = MakeLabel("等待读取");
            detail.MaximumSize = new Size(192, 0);
            var time = MakeLabel("");
            column.Controls.Add(level, 0, 3);
            column.Controls.Add(detail, 0, 4);
            column.Controls.Add(time, 0, 5);
            layout.Controls.Add(column, index, 0);
            cards[index] = (picture, level, detail, time);
        }

        var refresh = new Button { Text = "立即刷新", AutoSize = true, Anchor = AnchorStyles.Right };
        refresh.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);
        layout.Controls.Add(refresh, 2, 1);
    }

    public void UpdateCard(int index, BatteryReading reading, DateTimeOffset? lastSuccess)
    {
        var card = cards[index];
        var previous = card.Icon.Image;
        card.Icon.Image = TrayArtwork.Draw(BatteryProbe.Targets[index].Kind, reading.Percent, 32, false);
        previous?.Dispose();
        card.Level.Text = reading.Percent is int percent ? $"{percent}%" : "—";
        string state = reading.Connection is { } connection ? $"{connection} · {reading.State}" : reading.State;
        card.Detail.Text = $"{state}\n{reading.Source ?? reading.Detail}";
        card.Time.Text = lastSuccess is { } time ? $"最近成功读取 {time:MM-dd HH:mm:ss}" : "暂无成功读取记录";
    }

    protected override void WndProc(ref Message message)
    {
        const int deviceChange = 0x0219;
        const int nodesChanged = 7;
        const int powerBroadcast = 0x0218;
        const int resumeAutomatic = 0x12;
        if ((message.Msg == deviceChange && message.WParam == nodesChanged) ||
            (message.Msg == powerBroadcast && message.WParam == resumeAutomatic))
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        base.WndProc(ref message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var card in cards)
                card.Icon.Image?.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text, AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        Margin = new Padding(2, 3, 2, 3)
    };
}
