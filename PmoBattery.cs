namespace WirelessBattery;

internal static class PmoBattery
{
    public const string CableId = "VID_36B0&PID_302B";
    public const string ReceiverId = "VID_36B0&PID_3002";

    public static async Task<(int? Percent, bool Paired)> ReadAsync(string[] nodes, bool receiver)
    {
        string id = receiver ? ReceiverId : CableId;
        var endpoints = HidDevice.Enumerate(nodes.Where(node => node.Contains(id, StringComparison.OrdinalIgnoreCase)));
        foreach (var (path, caps) in endpoints)
        {
            if (caps.Page != 0xFF60 || caps.Usage != 0x61 || caps.InputLength != caps.OutputLength ||
                caps.OutputLength is not (33 or 65))
                continue;
            try
            {
                using var device = HidDevice.Open(path);
                if (device is null)
                    continue;
                byte sessionLength = (byte)(caps.OutputLength - 9);
                try
                {
                    var start = await AskAsync(device, caps.OutputLength, 0x10, sessionLength)
                        ?? await AskAsync(device, caps.OutputLength, 0x10, sessionLength);
                    if (start is not { Length: >= 10 } || start[8] != 0x55)
                        continue;
                    if (receiver && (start.Length < 14 || start[10] != 0xB0 || start[11] != 0x36 ||
                        start[12] != 0x2B || start[13] != 0x30))
                        continue;
                    var reply = await AskAsync(device, caps.OutputLength, 0x30, 0x18);
                    int? level = reply is { Length: >= 10 } && reply[8] == 0x55 && reply[9] <= 100
                        ? reply[9] : null;
                    // PMO uses this cable ID for wired-only variants too, which can return zero.
                    return (!receiver && level == 0 ? null : level, true);
                }
                finally { await AskAsync(device, caps.OutputLength, 0x11, sessionLength); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return (null, false);
    }

    // PMO Hub raw HID uses report ID 0 and echoes the command and two reserved bytes.
    private static async Task<byte[]?> AskAsync(FileStream device, int reportLength, byte command, byte payloadLength)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(650));
        var report = new byte[reportLength];
        report[1] = 0xAA;
        report[2] = command;
        report[5] = payloadLength;
        try
        {
            await device.WriteAsync(report, timeout.Token);
            var reply = new byte[reportLength];
            int count;
            while ((count = await device.ReadAsync(reply, timeout.Token)) > 0)
            {
                if (count >= 10 && reply[0] == 0 && reply[1] == 0xAA && reply[2] == command &&
                    reply[3] == 0 && reply[4] == 0)
                    return reply[..count];
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        return null;
    }
}
