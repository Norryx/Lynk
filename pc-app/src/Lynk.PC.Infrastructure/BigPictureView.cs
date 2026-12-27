using System.ComponentModel;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Steam Big Picture stays open when a device leaves it, and would then cover the desktop a device asks for. Steam is only told
/// to close it when its window is really there, because the same link would otherwise start Steam.
/// </summary>
public sealed class BigPictureView(IWindowControl windows, IProcessControl processes, Action<string> openLink, ILogger? logger = null)
{
    public bool CloseIfOpen()
    {
        var steam = processes.List()
            .Where(p => string.Equals(Path.GetFileName(p.Path), "steamwebhelper.exe", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Id).ToHashSet();
        // Steam translates the title but keeps the name in it.
        if (!windows.List().Any(w => steam.Contains(w.ProcessId)
            && windows.TitleOf(w.Handle).Contains("Big Picture", StringComparison.OrdinalIgnoreCase))) return false;
        try
        {
            openLink(GameScanners.BuiltInScanner.CloseBigPicture);
            logger?.LogInformation("Closed Steam Big Picture to show the desktop");
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            logger?.LogWarning(ex, "Steam Big Picture could not be closed");
            return false;
        }
    }
}
