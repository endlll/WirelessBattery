namespace WirelessBattery;

internal static class DareuBattery
{
    public const string CableId = "VID_260D&PID_1174";
    public const string ReceiverId = "VID_260D&PID_1175";
    private const int ReportLength = 17;

    public static async Task<(bool? Connected, int? Percent)> ReadAsync(string[] nodes, bool receiver)
    {
        string id = receiver ? ReceiverId : CableId;
        var endpoints = HidDevice.Enumerate(nodes.Where(node => node.Contains(id, StringComparison.OrdinalIgnoreCase)));
        foreach (var (path, caps) in endpoints)
        {
            if (caps.Page != 0xFF02 || caps.Usage != 2 || caps.InputLength != ReportLength ||
                caps.OutputLength != ReportLength)
                continue;

            try
            {
                using var device = HidDevice.Open(path);
                if (device is null)
                    continue;

                if (receiver)
                {
                    var status = await AskAsync(device, 3);
                    if (status is null || status[6] > 1)
                        continue;
                    if (status[6] == 0)
                        return (false, null);
                }

                var reply = await AskAsync(device, 4);
                if (reply is not null && reply[6] <= 100 && reply[7] <= 1 && (reply[8] != 0 || reply[9] != 0))
                    return (true, reply[6]);
                return (true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }

        return (null, null);
    }

    private static async Task<byte[]?> AskAsync(FileStream device, byte command)
    {
        // CompX report 08 only: commands 03 and 04 query link and battery respectively.
        byte[] request = new byte[ReportLength];
        request[0] = 8;
        request[1] = command;
        request[^1] = (byte)(0x55 - 8 - command);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(650));
        try
        {
            await device.WriteAsync(request, timeout.Token);
            var reply = new byte[ReportLength];
            int count;
            while ((count = await device.ReadAsync(reply, timeout.Token)) > 0)
            {
                if (count == ReportLength && reply[0] == 8 && reply[1] == command &&
                    (reply.Sum(value => value) & 0xFF) == 0x55 && !reply.AsSpan().SequenceEqual(request))
                    return reply;
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        return null;
    }
}
