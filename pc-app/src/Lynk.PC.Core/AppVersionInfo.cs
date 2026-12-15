using System.Reflection;

namespace Lynk.PC.Core;

/// <summary>Version metadata read from the assembly (InformationalVersion carries the git sha).</summary>
public sealed record AppVersionInfo(string Version, string InformationalVersion, string ApiVersion)
{
    /// <summary>Semver of host-api.openapi.yaml implemented by this build.</summary>
    public const string CurrentApiVersion = "0.1.2";

    public static AppVersionInfo From(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                            ?? assembly.GetName().Version?.ToString()
                            ?? "unknown";
        var version = informational.Split('+')[0];
        return new AppVersionInfo(version, informational, CurrentApiVersion);
    }
}
