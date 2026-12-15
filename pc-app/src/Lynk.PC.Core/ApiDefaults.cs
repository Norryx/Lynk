namespace Lynk.PC.Core;

public static class ApiDefaults
{
    /// <summary>
    /// Default companion API port. Must stay outside Sunshine's range (47984-48010) and match
    /// the default in host-api.openapi.yaml.
    /// </summary>
    public const int Port = 47600;
}
