using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WirelessBattery;

internal static class HidDevice
{
    private static readonly Guid InterfaceClass = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    public static IEnumerable<(string Path, Caps Caps)> Enumerate(IEnumerable<string> instanceIds)
    {
        foreach (var id in instanceIds.Where(id => id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)))
        {
            if (CM_Get_Device_Interface_List_SizeW(out uint length, in InterfaceClass, id, 0) != 0 || length <= 1)
                continue;
            var buffer = new char[length];
            if (CM_Get_Device_Interface_ListW(in InterfaceClass, id, buffer, length, 0) != 0)
                continue;
            foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out IntPtr descriptor))
                    continue;
                Caps caps;
                int status;
                try { status = HidP_GetCaps(descriptor, out caps); }
                finally { HidD_FreePreparsedData(descriptor); }
                if (status == 0x00110000)
                    yield return (path, caps);
            }
        }
    }

    public static FileStream? Open(string path)
    {
        const uint genericReadWrite = 0xC0000000;
        const uint overlapped = 0x40000000;
        var handle = CreateFileW(path, genericReadWrite, 3, IntPtr.Zero, 3, overlapped, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }

        try { return new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true); }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    internal struct Caps
    {
        [FieldOffset(0)] public ushort Usage;
        [FieldOffset(2)] public ushort Page;
        [FieldOffset(4)] public ushort InputLength;
        [FieldOffset(6)] public ushort OutputLength;
        [FieldOffset(8)] public ushort FeatureLength;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, in Guid interfaceClass, string id, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(in Guid interfaceClass, string id,
        [Out] char[] buffer, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint sharing,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr descriptor);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr descriptor);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr descriptor, out Caps caps);
}
