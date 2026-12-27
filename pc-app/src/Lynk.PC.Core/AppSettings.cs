namespace Lynk.PC.Core;

/// <summary>
/// Non-secret user settings persisted as JSON. Never put credentials or pairing secrets here;
/// those belong in a DPAPI-protected store (Phase 2).
/// </summary>
public sealed record AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Stable, non-secret host identifier, generated once.</summary>
    public string HostId { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>Friendly name shown on the TV.</summary>
    public string DisplayName { get; init; } = Environment.MachineName;

    /// <summary>"cs" or "en"; empty follows Windows.</summary>
    public string Language { get; init; } = "";

    /// <summary>Whether a paired TV may put this PC to sleep. Off unless the user turns it on.</summary>
    public bool AllowTvSleep { get; init; }

    /// <summary>Whether the user went through the setup guide; until then the window opens on it.</summary>
    public bool SetupDone { get; init; }
}
