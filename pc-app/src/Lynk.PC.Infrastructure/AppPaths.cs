namespace Lynk.PC.Infrastructure;

/// <summary>Per-user storage locations. All data lives under %LOCALAPPDATA%.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
    }

    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lynk"));

    public string Root { get; }
    public string LogDirectory => Path.Combine(Root, "logs");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string IdentityCertificateFile => Path.Combine(Root, "identity.pfx.dpapi");
    public string DevicesFile => Path.Combine(Root, "devices.dpapi");
    public string StreamingHostCertFile => Path.Combine(Root, "streaming-host-cert.pem");
    public string StreamingStateFile => Path.Combine(Root, "streaming.json");
    public string StreamingCredentialsFile => Path.Combine(Root, "streaming-credentials.dpapi");
    public string GamesFile => Path.Combine(Root, "games.json");
    public string DiagnosticsDirectory => Path.Combine(Root, "diagnostics");
}
