using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Lynk.PC.Core;

namespace Lynk.PC.App;

/// <summary>Notification-area icon with Open and Exit actions. WPF has no native tray control.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(Action open, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Texts.Get("Open"), null, (_, _) => open());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Texts.Get("Exit"), null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Lynk",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
    }

    /// <summary>The application icon embedded in the executable, or the generic one if it cannot be read.</summary>
    private static Icon LoadIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path is not null && Icon.ExtractAssociatedIcon(path) is { } icon) return icon;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }
        return SystemIcons.Application;
    }

    public void SetStatus(string status)
    {
        // NotifyIcon.Text is limited to 63 characters.
        var text = $"Lynk - {status}";
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
