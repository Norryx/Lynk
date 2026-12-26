using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Creates the device the driver runs on. A driver for made-up hardware is not found by Windows on its own;
/// this is what Microsoft's devcon tool does. Needs administrator rights.
/// </summary>
public static class VirtualDisplayDevice
{
    private const uint GenerateId = 1;
    private const uint HardwareIdProperty = 1;
    private const uint RegisterDevice = 0x19;
    private const uint RemoveDevice = 0x05;
    private const uint Force = 1;

    /// <summary>Restarts the driver's devices with Windows' own tool. Needs administrator rights.</summary>
    public static bool Restart()
    {
        var restarted = false;
        foreach (var id in VirtualDisplay.Instances().ToList())
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
            {
                ArgumentList = { "/restart-device", id },
                CreateNoWindow = true,
                UseShellExecute = false,
            });
            if (process is null || !process.WaitForExit(TimeSpan.FromSeconds(30))) continue;
            restarted |= process.ExitCode == 0;
        }
        return restarted;
    }

    public static bool Create(string infPath)
    {
        var displayClass = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
        var list = SetupDiCreateDeviceInfoList(ref displayClass, IntPtr.Zero);
        if (list == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var device = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
            if (!SetupDiCreateDeviceInfo(list, "Display", ref displayClass, null, IntPtr.Zero, GenerateId, ref device)) throw new Win32Exception();
            var ids = Encoding.Unicode.GetBytes(VirtualDisplay.HardwareId + "\0\0");
            if (!SetupDiSetDeviceRegistryProperty(list, ref device, HardwareIdProperty, ids, (uint)ids.Length)) throw new Win32Exception();
            if (!SetupDiCallClassInstaller(RegisterDevice, list, ref device)) throw new Win32Exception();

            if (UpdateDriverForPlugAndPlayDevices(IntPtr.Zero, VirtualDisplay.HardwareId, Path.GetFullPath(infPath), Force, out _)) return true;

            // Without its driver the device would only be a warning in Device Manager.
            var error = Marshal.GetLastWin32Error();
            SetupDiCallClassInstaller(RemoveDevice, list, ref device);
            throw new Win32Exception(error);
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(list);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public uint Size;
        public Guid Class;
        public uint Instance;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid classGuid, IntPtr parent);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiCreateDeviceInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiCreateDeviceInfo(IntPtr list, string name, ref Guid classGuid, string? description,
        IntPtr parent, uint flags, ref DeviceInfo device);

    [DllImport("setupapi.dll", SetLastError = true, EntryPoint = "SetupDiSetDeviceRegistryPropertyW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiSetDeviceRegistryProperty(IntPtr list, ref DeviceInfo device, uint property, byte[] value, uint size);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiCallClassInstaller(uint function, IntPtr list, ref DeviceInfo device);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);

    [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "UpdateDriverForPlugAndPlayDevicesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr window, string hardwareId, string infPath, uint flags,
        [MarshalAs(UnmanagedType.Bool)] out bool restartNeeded);
}
