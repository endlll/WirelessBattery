using System.Runtime.InteropServices;

namespace WirelessBattery;

internal static class PnpDevices
{
    private const uint PresentOnly = 0x100;
    private const uint BufferSmall = 0x1A;
    private const uint BytePropertyType = 0x03;
    // Windows publishes the HFP indicator on the Hands-Free AG node on this PC.
    internal static readonly PropertyKey HandsFreeBattery = new(new("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    internal static readonly PropertyKey BatteryLife = new(new("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 10);
    private static readonly PropertyKey BusDescription = new(new("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), 4);

    public static string[] GetPresentIds()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint result = CM_Get_Device_ID_List_SizeW(out uint length, null, PresentOnly);
            if (result != 0)
                throw new InvalidOperationException($"设备枚举失败（0x{result:X}）");

            var list = new char[length];
            result = CM_Get_Device_ID_ListW(null, list, length, PresentOnly);
            if (result == 0)
                return new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (result != BufferSmall)
                throw new InvalidOperationException($"设备枚举失败（0x{result:X}）");
        }

        throw new InvalidOperationException("设备列表正在变化，请刷新重试");
    }

    public static int? ReadPercent(string instanceId, PropertyKey key)
    {
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0)
            return null;

        var buffer = new byte[1];
        uint size = 1;
        uint result = CM_Get_DevNode_PropertyW(node, in key, out uint type, buffer, ref size, 0);
        return result == 0 && type == BytePropertyType && size == 1 && buffer[0] <= 100 ? buffer[0] : null;
    }

    public static string? ReadBusDescription(string instanceId)
    {
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0)
            return null;

        var buffer = new byte[512];
        uint size = (uint)buffer.Length;
        uint result = CM_Get_DevNode_PropertyW(node, in BusDescription, out uint type, buffer, ref size, 0);
        const uint stringPropertyType = 0x12;
        return result == 0 && type == stringPropertyType && size % 2 == 0
            ? System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0') : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PropertyKey(Guid Format, uint Id);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint device, string id, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint device, in PropertyKey key, out uint type,
        [Out] byte[] buffer, ref uint size, uint flags);
}
