using Microsoft.Win32;

namespace Lynk.PC.Infrastructure;

/// <summary>The list of programs Windows starts when the user signs in. An interface so tests never touch the real one.</summary>
public interface IRunKey
{
    string? Read(string name);
    void Write(string name, string value);
    void Delete(string name);
}

/// <summary>The per-user list; changing it needs no administrator rights.</summary>
public sealed class CurrentUserRunKey : IRunKey
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path);
        return key?.GetValue(name) as string;
    }

    public void Write(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Path);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>"Start Lynk when Windows starts". Off until the user turns it on.</summary>
public sealed class StartupRegistration(IRunKey key, string programPath)
{
    public const string Name = "Lynk";

    /// <summary>Started this way, Lynk sits in the tray and does not open its window.</summary>
    public const string BackgroundArgument = "--background";

    private string Command => $"\"{programPath}\" {BackgroundArgument}";

    /// <summary>False also when the entry points at another copy of Lynk; turning it on again repairs it.</summary>
    public bool IsEnabled => string.Equals(key.Read(Name), Command, StringComparison.OrdinalIgnoreCase);

    public void Set(bool enabled)
    {
        if (enabled) key.Write(Name, Command);
        else key.Delete(Name);
    }
}
