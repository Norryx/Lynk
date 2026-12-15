using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

public sealed record PendingItem(string ChallengeId, string DeviceName, string Code, string ExpiresIn);
public sealed record DeviceItem(string Id, string Name, string PairedAt);
public sealed record CheckItem(string Title, string Status, string Detail);

/// <summary>Actions the window needs from the host application, kept as delegates so the view model stays testable.</summary>
public sealed record MainViewModelServices(
    PairingService Pairing,
    IPairedDeviceStore Devices,
    Func<Task<string>> ExportDiagnostics,
    Func<Task> Retry,
    Func<Task<IReadOnlyList<CompatibilityCheck>>> RunChecks,
    Func<Task<string>> InstallSunshine,
    bool SunshineInstallAvailable,
    TimeProvider Time);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly MainViewModelServices _s;

    public MainViewModel(AppSettings settings, AppVersionInfo version, string connectionDetails, MainViewModelServices services)
    {
        _s = services;
        DisplayName = settings.DisplayName;
        Version = version.InformationalVersion;
        ConnectionDetails = connectionDetails;
        SunshineInstallAvailable = services.SunshineInstallAvailable;
        Apply(HostStatusSnapshot.Initial);
        RefreshPending();
        RefreshDevices();
    }

    public string DisplayName { get; }
    public string Version { get; }
    public string ConnectionDetails { get; }
    public bool SunshineInstallAvailable { get; }
    public string SunshineInstallHint => SunshineInstallAvailable
        ? "Installs a tested Sunshine version after you confirm."
        : "Automatic Sunshine install is not available in this build. Install Sunshine yourself; Lynk will detect it.";

    public ObservableCollection<PendingItem> Pending { get; } = [];
    public ObservableCollection<DeviceItem> Devices { get; } = [];
    public ObservableCollection<CheckItem> Checks { get; } = [];

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _lastExportMessage = "";
    [ObservableProperty] private string _setupMessage = "";
    [ObservableProperty] private bool _hasPending;
    [ObservableProperty] private bool _hasNoDevices = true;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    private bool _canRetry;

    public void Apply(HostStatusSnapshot snapshot)
    {
        StatusText = Describe(snapshot.State);
        StatusDetail = snapshot.State switch
        {
            HostState.Offline => "The host agent is not running.",
            HostState.Starting => "Starting the host agent.",
            HostState.Ready => "Ready for the TV to connect.",
            HostState.Streaming => "A TV is streaming.",
            HostState.Error => snapshot.ErrorMessage ?? "Something went wrong. Export diagnostics for details.",
            _ => "",
        };
        CanRetry = snapshot.State is HostState.Error or HostState.Offline;
    }

    public static string Describe(HostState state) => state switch
    {
        HostState.Offline => "Offline",
        HostState.Starting => "Starting",
        HostState.Ready => "Ready",
        HostState.Streaming => "Streaming",
        HostState.Error => "Error",
        _ => state.ToString(),
    };

    public void RefreshPending()
    {
        var now = _s.Time.GetUtcNow();
        Pending.Clear();
        foreach (var p in _s.Pairing.GetPendingApprovals())
        {
            var left = Math.Max(0, (int)(p.ExpiresAt - now).TotalSeconds);
            Pending.Add(new PendingItem(p.ChallengeId, p.DeviceName, p.Code, $"{left} s left"));
        }
        HasPending = Pending.Count > 0;
    }

    public void RefreshDevices()
    {
        Devices.Clear();
        foreach (var d in _s.Devices.List().OrderBy(d => d.PairedAt))
        {
            Devices.Add(new DeviceItem(d.Id, d.Name, d.PairedAt.LocalDateTime.ToString("g")));
        }
        HasNoDevices = Devices.Count == 0;
    }

    [RelayCommand]
    private void Approve(PendingItem item)
    {
        _s.Pairing.Approve(item.ChallengeId);
        RefreshPending();
    }

    [RelayCommand]
    private void Reject(PendingItem item)
    {
        _s.Pairing.Reject(item.ChallengeId);
        RefreshPending();
    }

    [RelayCommand]
    private void RemoveDevice(DeviceItem item)
    {
        _s.Devices.Remove(item.Id);
        RefreshDevices();
    }

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync() => _s.Retry();

    [RelayCommand]
    private async Task RunChecksAsync()
    {
        SetupMessage = "Checking this PC.";
        var checks = await _s.RunChecks();
        Checks.Clear();
        foreach (var c in checks) Checks.Add(new CheckItem(c.Title, c.Status.ToString(), c.Detail));
        SetupMessage = "";
    }

    [RelayCommand]
    private async Task InstallSunshineAsync()
    {
        SetupMessage = await _s.InstallSunshine();
        await RunChecksAsync();
    }

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        try
        {
            var path = await _s.ExportDiagnostics();
            LastExportMessage = $"Diagnostics saved to {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastExportMessage = $"Could not export diagnostics: {ex.Message}";
        }
    }
}
