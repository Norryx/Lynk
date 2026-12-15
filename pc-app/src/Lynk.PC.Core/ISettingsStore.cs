namespace Lynk.PC.Core;

public interface ISettingsStore
{
    /// <summary>Loads settings, falling back to the last good backup, then to new defaults.</summary>
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Persists settings atomically so a crash never leaves a half-written file.</summary>
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
