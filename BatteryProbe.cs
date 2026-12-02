using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace WirelessBattery;

internal enum DeviceKind { Mouse, Keyboard, Headset }

internal sealed record DeviceTarget(DeviceKind Kind, string Brand, string Name, string? UsbId, string NameMarker);

internal sealed record BatteryReading(string Device, string State, int? Percent, string? Source,
    string Detail, int? WindowsHandsFreePercent = null, DateTimeOffset? ReadAt = null,
    string? Connection = null, string[]? HidCollections = null, string[]? BluetoothEndpoints = null,
    bool IsConnected = false);

internal static class BatteryProbe
{
    private const string Connected = "System.Devices.Aep.IsConnected";
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Battery = "System.Devices.BatteryLife";
    private const string HandsFreePrefix = @"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}";
    private const string Dm02UsbAudioPrefix = @"USB\VID_3654&PID_4A55&MI_00\";
    private static readonly string[] Properties = [Connected, Address, Battery];

    public static IReadOnlyList<DeviceTarget> Targets { get; } = Array.AsReadOnly<DeviceTarget>(
    [
        new(DeviceKind.Mouse, "DAREU", "DAREU A950 Air", DareuBattery.ReceiverId, "A950"),
        new(DeviceKind.Keyboard, "PMO", "PMO P75", PmoBattery.CableId, "P75"),
        new(DeviceKind.Headset, "XIBERIA", "西伯利亚 DM02", null, "DM02")
    ]);

    public static DeviceWatcher[] CreateWatchers() =>
    [
        DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            [Connected], DeviceInformationKind.AssociationEndpoint),
        DeviceInformation.CreateWatcher(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            [Connected], DeviceInformationKind.AssociationEndpoint)
    ];

    public static async Task<BatteryReading[]> ReadAsync(bool diagnostics = false)
    {
        string[]? presentIds = null;
        string? pnpError = null;
        try { presentIds = PnpDevices.GetPresentIds(); }
        catch (InvalidOperationException ex) { pnpError = ex.Message; }

        var classic = FindAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        var le = FindAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
        await Task.WhenAll(classic, le);
        return await Task.WhenAll(Targets.Select(target =>
            ReadDeviceAsync(target, presentIds ?? [], classic.Result, le.Result, pnpError, diagnostics)));
    }

    private static async Task<DeviceInformationCollection?> FindAsync(string selector)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            return await DeviceInformation.FindAllAsync(selector, Properties, DeviceInformationKind.AssociationEndpoint)
                .AsTask(timeout.Token);
        }
        catch (Exception ex) when (IsDeviceError(ex)) { return null; }
    }

    private static async Task<BatteryReading> ReadDeviceAsync(DeviceTarget target, string[] ids,
        DeviceInformationCollection? classic, DeviceInformationCollection? le, string? pnpError, bool diagnostics)
    {
        var classicMatches = Match(classic, target);
        var leMatches = Match(le, target);
        var connectedClassic = classicMatches.Where(IsConnected).ToArray();
        var connectedLe = leMatches.Where(IsConnected).ToArray();
        string[] usbNodes = target.UsbId is { } usbId
            ? ids.Where(id => (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)) &&
                (id.Contains(usbId, StringComparison.OrdinalIgnoreCase) ||
                    target.Kind == DeviceKind.Mouse && id.Contains(DareuBattery.CableId, StringComparison.OrdinalIgnoreCase))).ToArray()
            : [];
        string[]? hidCollections = diagnostics && usbNodes.Length > 0
            ? HidDevice.Enumerate(usbNodes).Select(endpoint =>
                $"{endpoint.Caps.Page:X4}:{endpoint.Caps.Usage:X4} · 输入 {endpoint.Caps.InputLength} · 输出 {endpoint.Caps.OutputLength} · 功能 {endpoint.Caps.FeatureLength}").ToArray()
            : null;
        string[]? bluetoothEndpoints = diagnostics ? classicMatches.Concat(leMatches).Select(device =>
            $"{device.Name} · {(GetProperty(device, Connected) switch { true => "已连接", false => "未连接", _ => "状态未知" })}")
            .ToArray() : null;

        var classicHeadset = connectedClassic.Length == 1 ? connectedClassic[0]
            : connectedClassic.Length == 0 && classicMatches.Length == 1 ? classicMatches[0] : null;
        string? address = target.Kind == DeviceKind.Headset && classicHeadset is not null
            ? (GetProperty(classicHeadset, Address) as string)?.Replace(":", "").Replace("-", "") : null;
        int? handsFree = address is { Length: 12 } && address.All(Uri.IsHexDigit)
            ? UniquePercent(ids.Where(id => id.StartsWith(HandsFreePrefix, StringComparison.OrdinalIgnoreCase) &&
                id.Contains($"&{address}_", StringComparison.OrdinalIgnoreCase))
                .Select(id => PnpDevices.ReadPercent(id, PnpDevices.HandsFreeBattery)))
            : null;

        var connectedEndpoints = connectedClassic.Concat(connectedLe).ToArray();
        // Other headsets share this USB VID/PID. Confirm the audio interface's product name as well.
        var usbAudio = target.Kind == DeviceKind.Headset ? ids.Where(id =>
            id.StartsWith(Dm02UsbAudioPrefix, StringComparison.OrdinalIgnoreCase) &&
            PnpDevices.ReadBusDescription(id)?.Contains(target.NameMarker, StringComparison.OrdinalIgnoreCase) == true).ToArray() : [];
        if (UniquePercent(usbAudio.Select(id => PnpDevices.ReadPercent(id, PnpDevices.BatteryLife))) is int usbLevel)
            return Report(usbLevel, "Windows USB 设备属性", "已连接", connection: "USB 音频", isConnected: true);

        if (target.Kind == DeviceKind.Keyboard && usbNodes.Length > 0)
        {
            var pmo = await PmoBattery.ReadAsync(usbNodes, receiver: false);
            return pmo.Percent is int level
                ? Report(level, "PMO Hub HID", "已连接", connection: "有线", isConnected: true)
                : Report(null, null, "已连接", "PMO 有线接口未返回可用电量", "有线", isConnected: true);
        }

        if (target.Kind == DeviceKind.Mouse && usbNodes.Any(id => id.Contains(DareuBattery.CableId, StringComparison.OrdinalIgnoreCase)))
        {
            var wired = await DareuBattery.ReadAsync(usbNodes, receiver: false);
            return Report(wired.Percent, wired.Percent.HasValue ? "达尔优 HID" : null, "已连接",
                wired.Percent.HasValue ? null : "达尔优有线接口未返回可用电量", "有线", isConnected: true);
        }

        if (UniquePercent(connectedEndpoints.Select(device => GetProperty(device, Battery) is byte value && value <= 100
            ? (int?)value : null)) is int endpointLevel)
            return Report(endpointLevel, "Windows 蓝牙设备属性", "已连接", connection: "蓝牙", isConnected: true);

        if (connectedClassic.Length == 1 && handsFree is int handsFreeLevel)
            return Report(handsFreeLevel, "Windows 蓝牙 HFP", "已连接", connection: "蓝牙", isConnected: true);

        if (connectedLe.Length == 1 && await ReadGattAsync(connectedLe[0].Id) is int gattLevel)
            return Report(gattLevel, "蓝牙 LE 电池服务", "已连接", connection: "蓝牙 LE", isConnected: true);

        if (usbAudio.Length > 0)
            return Report(null, null, "已连接", "USB 音频接口未上报电量", "USB 音频", isConnected: true);

        if (target.Kind == DeviceKind.Keyboard && connectedEndpoints.Length == 0 &&
            ids.Any(id => id.Contains(PmoBattery.ReceiverId, StringComparison.OrdinalIgnoreCase)))
        {
            var pmo = await PmoBattery.ReadAsync(ids, receiver: true);
            if (pmo.Percent is int level)
                return Report(level, "PMO Hub HID", "已连接", connection: "2.4G 接收器", isConnected: true);
            return Report(null, null, "连接未确认", pmo.Paired ? "接收器已配对 P75，键盘暂未回报电量"
                : "检测到兼容接收器，尚未确认已连接 P75", "2.4G 接收器");
        }

        if (connectedEndpoints.Length > 0)
            return Report(null, null, "已连接", "蓝牙接口未返回可用电量", "蓝牙", isConnected: true);
        if (usbNodes.Length > 0)
        {
            var mouse = await DareuBattery.ReadAsync(usbNodes, receiver: true);
            return mouse.Connected switch
            {
                true => Report(mouse.Percent, mouse.Percent.HasValue ? "达尔优 HID" : null, "已连接",
                    mouse.Percent.HasValue ? null : "鼠标已回报连接，暂未读到电量", "2.4G 接收器", isConnected: true),
                false => Report(null, null, "未连接", "接收器已插入，鼠标未连接", "2.4G 接收器"),
                null => Report(null, null, "连接未确认", "接收器已插入，鼠标尚未回报状态", "2.4G 接收器")
            };
        }
        if (classic is null || le is null || (target.UsbId is not null && pnpError is not null) ||
            classicMatches.Concat(leMatches).Any(device => GetProperty(device, Connected) is not bool))
            return Report(null, null, "状态未知", pnpError ?? "Windows 未返回完整连接状态");

        return Report(null, null, "未连接", handsFree is not null
            ? "Windows 仍有 HFP 电量记录，当前连接未确认" : "等待设备连接");

        BatteryReading Report(int? percent, string? source, string state, string? detail = null,
            string? connection = null, bool isConnected = false) =>
            new(target.Name, state, percent, source, detail ?? "读取成功", handsFree,
                percent.HasValue ? DateTimeOffset.Now : null, connection, hidCollections, bluetoothEndpoints, isConnected);
    }

    private static DeviceInformation[] Match(DeviceInformationCollection? devices, DeviceTarget target) =>
        devices?.Where(device => device.Name.Contains(target.NameMarker, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];

    private static bool IsConnected(DeviceInformation device) => GetProperty(device, Connected) is true;

    private static object? GetProperty(DeviceInformation device, string key) =>
        device.Properties.TryGetValue(key, out var value) ? value : null;

    private static int? UniquePercent(IEnumerable<int?> values)
    {
        var distinct = values.OfType<int>().Distinct().Take(2).ToArray();
        return distinct.Length == 1 ? distinct[0] : null;
    }

    private static async Task<int?> ReadGattAsync(string id)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var device = await BluetoothLEDevice.FromIdAsync(id).AsTask(timeout.Token);
            if (device is null || device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return null;

            var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached)
                .AsTask(timeout.Token);
            if (services.Status != GattCommunicationStatus.Success)
                return null;

            var values = new List<int?>();
            try
            {
                foreach (var service in services.Services)
                {
                    var characteristics = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel,
                        BluetoothCacheMode.Cached).AsTask(timeout.Token);
                    if (characteristics.Status != GattCommunicationStatus.Success)
                        continue;
                    foreach (var characteristic in characteristics.Characteristics)
                    {
                        var result = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                        if (result.Status != GattCommunicationStatus.Success || result.Value.Length != 1)
                            continue;
                        using var reader = DataReader.FromBuffer(result.Value);
                        byte value = reader.ReadByte();
                        if (value <= 100)
                            values.Add(value);
                    }
                }
            }
            finally
            {
                foreach (var service in services.Services)
                    service.Dispose();
            }

            return UniquePercent(values);
        }
        catch (Exception ex) when (IsDeviceError(ex)) { return null; }
    }

    private static bool IsDeviceError(Exception ex) => ex is OperationCanceledException or
        System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException;
}
