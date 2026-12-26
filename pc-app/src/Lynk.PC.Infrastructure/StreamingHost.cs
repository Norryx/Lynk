using System.Diagnostics;
using System.Security.Principal;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

public enum StreamingStatus
{
    /// <summary>No streaming host on this PC.</summary>
    NotInstalled,

    /// <summary>One exists that Lynk did not install. Lynk will not touch it without the user's consent.</summary>
    NotManaged,

    /// <summary>Lynk manages it but its account or settings are not applied yet (needs the administrator step).</summary>
    NeedsSetup,

    Ready,
}

public sealed record StreamingInfo(StreamingStatus Status, string Message, string? ActionText);

public enum ElevatedSetupOutcome { Done, Cancelled, Failed, ControllerDriverFailed, VirtualDisplayFailed }

/// <summary>
/// Owns the streaming host (Sunshine) on behalf of Lynk: ownership marker, the account Lynk creates for
/// its local API, the single elevated setup step, and keeping its app list in step with the game catalog.
/// </summary>
public sealed class StreamingHost(AppPaths paths, Func<SunshineStatus> detect, ILogger<StreamingHost>? logger = null,
    GamepadDriverInstaller? gamepadDriver = null, VirtualDisplayInstaller? virtualDisplay = null)
{
    /// <summary>Raise when the elevated step gains a setting, so already configured PCs are offered the update once.</summary>
    public const int CurrentSettingsRevision = 5;

    public const string ElevatedArgument = "--configure-streaming";

    private readonly StreamingStateStore _state = new(paths.StreamingStateFile);
    private readonly StreamingCredentialStore _credentials = new(paths.StreamingCredentialsFile);
    private readonly SemaphoreSlim _sync = new(1, 1);

    public async Task<StreamingInfo> EvaluateAsync(CancellationToken ct = default)
    {
        var sunshine = detect();
        if (!sunshine.Installed)
        {
            return new StreamingInfo(StreamingStatus.NotInstalled,
                Texts.Get("HostMissing"), Texts.Get("InstallAction"));
        }

        if (!_state.Load().Managed)
        {
            return new StreamingInfo(StreamingStatus.NotManaged,
                Texts.Get("NotManaged"),
                Texts.Get("ManageTitle"));
        }

        if (SettingsOutdated)
        {
            return new StreamingInfo(StreamingStatus.NeedsSetup,
                Texts.Get("Outdated"), Texts.Get("ApplyUpdate"));
        }

        using var client = CreateClient(sunshine);
        if (client is not null && await client.CheckAsync(ct).ConfigureAwait(false))
        {
            return new StreamingInfo(StreamingStatus.Ready, Texts.Get("HostReady"), null);
        }

        if (IsStopped(sunshine))
        {
            logger?.LogWarning("The streaming host service is stopped");
            return new StreamingInfo(StreamingStatus.NeedsSetup,
                Texts.Get("HostStopped"), Texts.Get("RepairHost"));
        }

        if (_state.Load().ConfiguredAt is not null)
        {
            logger?.LogWarning("The streaming host did not answer its local API although setup had run");
            return new StreamingInfo(StreamingStatus.NeedsSetup,
                Texts.Get("HostSilent"), Texts.Get("CheckAgain"));
        }

        return new StreamingInfo(StreamingStatus.NeedsSetup,
            Texts.Get("NeedsSetup"), Texts.Get("FinishSetup"));
    }

    /// <summary>
    /// The service reports Running a few seconds before its web interface listens, so after a restart wait
    /// for the local API to answer instead of judging by a single immediate attempt.
    /// </summary>
    public async Task<bool> WaitUntilReadyAsync(TimeSpan timeout, TimeSpan? pause = null, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            using (var client = CreateClient())
            {
                if (client is not null && await client.CheckAsync(ct).ConfigureAwait(false)) return true;
            }
            if (DateTime.UtcNow >= deadline) return false;
            await Task.Delay(pause ?? TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
    }

    /// <summary>True when Windows reports the host's service as stopped. Waiting does not help then, only starting it.</summary>
    public bool ServiceStopped => IsStopped(detect());

    private static bool IsStopped(SunshineStatus status) =>
        status.Installed && status.ServiceState is "Stopped" or "StopPending";

    /// <summary>True for a host that was set up by an older Lynk and lacks a newer setting.</summary>
    public bool SettingsOutdated
    {
        get { var s = _state.Load(); return s.Managed && s.ConfiguredAt is not null && s.SettingsRevision < CurrentSettingsRevision; }
    }

    public const string AdminAddress = "https://localhost:47990/";

    /// <summary>The sign-in for the host's own admin page, for the user to see on request. Null until setup has run.</summary>
    public (string User, string Password)? GetLogin()
    {
        if (!_state.Load().Managed || _state.Load().ConfiguredAt is null) return null;
        var password = _credentials.TryLoadPassword();
        return password is null ? null : (StreamingCredentialStore.UserName, password);
    }

    /// <summary>The link speed in effect and whether the installed host can use it.</summary>
    public (int Mbps, bool Supported) GetLinkSpeed()
    {
        var dir = detect().InstallDirectory;
        return dir is null ? (LinkSpeed.Default, false) : (LinkSpeed.Read(dir), LinkSpeed.IsSupported(dir));
    }

    /// <summary>
    /// Saves the chosen speed and runs the administrator step, which writes it to the host's configuration
    /// and restarts the host. When that does not happen, the previous choice is kept.
    /// </summary>
    public async Task<ElevatedSetupOutcome> ApplyLinkSpeedAsync(int mbps, Func<Task<ElevatedSetupOutcome>> runSetup)
    {
        var previous = _state.Load().LinkSpeedMbps;
        _state.Update(s => s with { LinkSpeedMbps = LinkSpeed.Clamp(mbps) });
        var outcome = await runSetup().ConfigureAwait(false);
        // The driver step is separate and runs before the configuration, which did succeed in that case.
        if (outcome is not (ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed or ElevatedSetupOutcome.VirtualDisplayFailed))
        {
            _state.Update(s => s with { LinkSpeedMbps = previous });
        }
        return outcome;
    }

    /// <summary>The sound device the TV should hear; null when Windows decides.</summary>
    public AudioDevice? GetAudioOutput()
    {
        var s = _state.Load();
        return s.AudioOutputId is null ? null : new AudioDevice(s.AudioOutputId, s.AudioOutputName ?? s.AudioOutputId);
    }

    public Task<IReadOnlyList<AudioDevice>> ListAudioDevicesAsync() => AudioDevices.ListAsync(detect().InstallDirectory);

    /// <summary>Saves the choice and runs the administrator step. The previous choice is kept when that does not happen.</summary>
    public async Task<ElevatedSetupOutcome> ApplyAudioOutputAsync(AudioDevice? device, Func<Task<ElevatedSetupOutcome>> runSetup)
    {
        var previous = _state.Load();
        _state.Update(s => s with { AudioOutputId = device?.Id, AudioOutputName = device?.Name });
        var outcome = await runSetup().ConfigureAwait(false);
        if (outcome is not (ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed or ElevatedSetupOutcome.VirtualDisplayFailed))
        {
            _state.Update(s => s with { AudioOutputId = previous.AudioOutputId, AudioOutputName = previous.AudioOutputName });
        }
        return outcome;
    }

    /// <summary>The user's choice about the virtual screen, and whether the host has been pointed at one.</summary>
    public (bool Enabled, bool TurnOffMonitor, bool Ready) GetVirtualDisplay()
    {
        var s = _state.Load();
        return (s.VirtualDisplay, s.TurnOffMonitor, s.VirtualDisplay && s.VirtualDisplayId is not null);
    }

    /// <summary>Saves the choice and runs the administrator step. The previous choice is kept when that does not happen.</summary>
    public async Task<ElevatedSetupOutcome> ApplyVirtualDisplayAsync(bool enabled, bool turnOffMonitor, Func<Task<ElevatedSetupOutcome>> runSetup)
    {
        var previous = _state.Load();
        _state.Update(s => s with { VirtualDisplay = enabled, TurnOffMonitor = enabled && turnOffMonitor });
        var outcome = await runSetup().ConfigureAwait(false);
        if (outcome is not (ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed))
        {
            _state.Update(s => s with { VirtualDisplay = previous.VirtualDisplay, TurnOffMonitor = previous.TurnOffMonitor });
        }
        return outcome;
    }

    private const int MaxScreenSizes = 16;

    /// <summary>
    /// Gives the virtual screen the size of a phone or tablet, and turns the virtual screen on when it is off.
    /// The previous choice is kept when the administrator step does not happen.
    /// </summary>
    public async Task<ElevatedSetupOutcome> AddScreenSizeAsync(ScreenSize size, Func<Task<ElevatedSetupOutcome>> runSetup)
    {
        var previous = _state.Load();
        // The newest first: when there are too many, the oldest falls off the list but stays in the driver.
        var sizes = (previous.ScreenSizes ?? []).Prepend(size.ToString()).Distinct().Take(MaxScreenSizes).ToList();
        _state.Update(s => s with { VirtualDisplay = true, ScreenSizes = sizes });
        var outcome = await runSetup().ConfigureAwait(false);
        if (outcome is not (ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed))
        {
            _state.Update(s => s with { VirtualDisplay = previous.VirtualDisplay, ScreenSizes = previous.ScreenSizes });
        }
        return outcome;
    }

    /// <summary>Whether a stream can have exactly this size now.</summary>
    public bool OffersScreenSize(ScreenSize size) =>
        GetVirtualDisplay().Ready ? VirtualDisplay.Offers(size) : DisplayModes.Has(size);

    /// <summary>Records that Lynk owns the host: it installed it, or the user explicitly handed it over.</summary>
    public void MarkManaged() => _state.Update(s => s.Managed ? s : s with { Managed = true, ManagedSince = DateTimeOffset.UtcNow });

    public SunshineClient? CreateClient(SunshineStatus? status = null)
    {
        status ??= detect();
        if (!status.Installed || status.InstallDirectory is null) return null;
        var password = _credentials.TryLoadPassword();
        var cert = SunshineClient.LoadCertificate(paths.StreamingHostCertFile);
        if (password is null || cert is null) return null;
        return new SunshineClient(new Uri($"https://127.0.0.1:{SunshineClient.DefaultPort}"), StreamingCredentialStore.UserName, password, cert);
    }

    /// <summary>Asks Windows for administrator approval and runs the setup step in an elevated copy of this program.</summary>
    public async Task<ElevatedSetupOutcome> RunElevatedSetupAsync(CancellationToken ct = default)
    {
        if (!_state.Load().Managed) return ElevatedSetupOutcome.Failed;
        _credentials.LoadOrCreatePassword();

        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ElevatedArgument)
            {
                UseShellExecute = true,
                Verb = "runas",
            }) ?? throw new InvalidOperationException("Setup did not start.");
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            logger?.LogInformation("Streaming setup finished with code {Code}", process.ExitCode);
            return (ConfigureResult)process.ExitCode switch
            {
                ConfigureResult.Ok => ElevatedSetupOutcome.Done,
                ConfigureResult.ControllerDriverFailed => ElevatedSetupOutcome.ControllerDriverFailed,
                ConfigureResult.VirtualDisplayFailed => ElevatedSetupOutcome.VirtualDisplayFailed,
                _ => ElevatedSetupOutcome.Failed,
            };
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return ElevatedSetupOutcome.Cancelled; // the user declined the administrator prompt
        }
    }

    /// <summary>The body of the elevated copy. Returns the process exit code (a <see cref="ConfigureResult"/>).</summary>
    public async Task<int> ElevatedMainAsync(CancellationToken ct = default)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return (int)ConfigureResult.NotAdministrator;
        if (!_state.Load().Managed) return (int)ConfigureResult.NotManaged;

        var sunshine = detect();
        if (!sunshine.Installed || sunshine.InstallDirectory is null) return (int)ConfigureResult.SunshineMissing;

        // Before the service restart below, so the host finds the driver when it comes back. A failure does
        // not block the rest of the setup: streaming works without it, only the gamepad does not.
        var driverReady = gamepadDriver is null || await gamepadDriver.EnsureInstalledAsync(ct).ConfigureAwait(false);

        // Also before the restart, so the host lists the new screen when it comes back.
        var choice = _state.Load();
        var screenReady = false;
        if (choice.VirtualDisplay && virtualDisplay is not null)
        {
            // The file belongs to the user and this copy is an administrator, so the sizes are checked again.
            var sizes = (choice.ScreenSizes ?? []).Select(s => ScreenSize.TryParse(s, out var size) ? size : default)
                .Where(s => s != default).Distinct().Take(MaxScreenSizes).ToList();
            screenReady = await virtualDisplay.EnsureInstalledAsync(sizes, ct).ConfigureAwait(false);
            if (screenReady) await HideVirtualScreenAsync(ct).ConfigureAwait(false);
        }

        var password = _credentials.LoadOrCreatePassword();
        var dir = sunshine.InstallDirectory;
        var configurator = new SunshineConfigurator(dir,
            (user, pass, token) => SunshineConfigurator.RunCredentialsCommandAsync(dir, user, pass, token),
            SunshineConfigurator.RestartServiceAsync, logger, _state.Load().LinkSpeedMbps,
            audioOutputId: choice.AudioOutputId, audioAppliedId: choice.AudioAppliedId);
        var result = await configurator
            .ConfigureAsync(StreamingCredentialStore.UserName, password, ct).ConfigureAwait(false);

        if (result != ConfigureResult.Ok) return (int)result;

        // The normal (non-elevated) app cannot read the host's credentials folder, so hand it the public
        // certificate it must pin. Only this one file is copied; the private key stays where it is.
        var pem = SunshineClient.LoadCertificate(SunshineClient.HostCertificatePath(dir));
        if (pem is null) return (int)ConfigureResult.ConfigFailed;
        Directory.CreateDirectory(Path.GetDirectoryName(paths.StreamingHostCertFile)!);
        File.Copy(SunshineClient.HostCertificatePath(dir), paths.StreamingHostCertFile, overwrite: true);

        var screenFailed = false;
        if (virtualDisplay is not null)
        {
            var deviceId = screenReady ? await WaitForScreenIdAsync(dir, ct).ConfigureAwait(false) : null;
            screenFailed = choice.VirtualDisplay && deviceId is null;
            // When it could not be set up, whatever worked before stays.
            if (!screenFailed)
            {
                var applied = await configurator.ApplyScreenAsync(deviceId, choice.TurnOffMonitor, choice.VirtualDisplayId, ct)
                    .ConfigureAwait(false);
                if (applied != ConfigureResult.Ok) return (int)applied;
                _state.Update(s => s with { VirtualDisplayId = deviceId });
                // The screen is certainly there now, even if it was slow to appear after the install.
                if (deviceId is not null && !DisplayTopology.DeactivateVirtual())
                {
                    logger?.LogWarning("Windows did not take the virtual screen off the desktop");
                }
            }
        }

        // Without the driver the revision stays behind, so the update is offered again.
        var revision = driverReady ? CurrentSettingsRevision : CurrentSettingsRevision - 1;
        _state.Update(s => s with { ConfiguredAt = DateTimeOffset.UtcNow, SettingsRevision = revision, AudioAppliedId = choice.AudioOutputId });
        if (screenFailed) return (int)ConfigureResult.VirtualDisplayFailed;
        return (int)(driverReady ? ConfigureResult.Ok : ConfigureResult.ControllerDriverFailed);
    }

    /// <summary>A new screen appears on the desktop a few seconds after its driver starts.</summary>
    private async Task HideVirtualScreenAsync(CancellationToken ct)
    {
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
            if (!DisplayTopology.DeactivateVirtual()) logger?.LogWarning("Windows did not take the virtual screen off the desktop");
        }
    }

    private static async Task<string?> WaitForScreenIdAsync(string sunshineDirectory, CancellationToken ct)
    {
        var log = Path.Combine(sunshineDirectory, "config", "sunshine.log");
        for (var i = 0; i < 60; i++)
        {
            try
            {
                using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                if (VirtualDisplay.FindDeviceId(await reader.ReadToEndAsync(ct).ConfigureAwait(false)) is { } id) return id;
            }
            catch (IOException)
            {
                // Not there yet, or being rotated.
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>Brings the host's app list in line with the catalog. Safe to call often; calls are serialized.</summary>
    public async Task<bool> SyncAppsAsync(IReadOnlyList<GameEntry> games, CancellationToken ct = default)
    {
        await _sync.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var client = CreateClient();
            if (client is null) return false;
            var managed = _state.Load().AppUuids?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var ok = await client.SyncAppsAsync(games, managed, ct).ConfigureAwait(false);
            if (ok)
            {
                var desired = SunshineAppSync.DesiredUuids(games).ToList();
                _state.Update(s => s with { AppUuids = desired });
            }
            return ok;
        }
        finally
        {
            _sync.Release();
        }
    }
}
