using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>Asks Windows to sleep, not to hibernate and without forcing programs that object.</summary>
public static class WindowsSleep
{
    public static void Suspend(ILogger? logger = null)
    {
        logger?.LogInformation("Putting the PC to sleep on a TV's request");
        if (!SetSuspendState(false, false, false))
        {
            logger?.LogWarning("Windows did not go to sleep, error {Error}", Marshal.GetLastWin32Error());
        }
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);
}
