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
public sealed record GameItem(string Id, string Title, string Kind, string Detail);

/// <summary>Actions the window needs from the host application, kept as delegates so the view model stays testable.</summary>
public sealed record MainViewModelServices(
    PairingService Pairing,
    IPairedDeviceStore Devices,
    Func<Task<string>> ExportDiagnostics,
    Func<Task> Retry,
    Func<Task<IReadOnlyList<CompatibilityCheck>>> RunChecks,
    Func<Task<string>> InstallSunshine,
    bool SunshineInstallAvailable,
    TimeProvider Time,
    GameCatalog Games,
    Func<string?> PickProgram,
    Func<SunshineStatus> DetectSunshine);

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
        RefreshGames();
        RefreshSunshine();
    }

    public string DisplayName { get; }
    public string Version { get; }
    public string ConnectionDetails { get; }
    public bool SunshineInstallAvailable { get; }

    /// <summary>True while Sunshine is not on this PC and an install can be offered.</summary>
    public bool CanInstallSunshine => SunshineInstallAvailable && !SunshineInstalled;

    public string SunshineInstallHint => SunshineInstallAvailable
        ? "Installs a tested Sunshine version after you confirm."
        : "Automatic Sunshine install is not available in this build. Install Sunshine yourself; Lynk will detect it.";

    public ObservableCollection<PendingItem> Pending { get; } = [];
    public ObservableCollection<DeviceItem> Devices { get; } = [];
    public ObservableCollection<CheckItem> Checks { get; } = [];
    public ObservableCollection<GameItem> Games { get; } = [];

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _lastExportMessage = "";
    [ObservableProperty] private string _setupMessage = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallSunshine))]
    private bool _sunshineInstalled;
    [ObservableProperty] private string _sunshineStatusText = "";
    [ObservableProperty] private string _newGameTitle = "";
    [ObservableProperty] private string _newGameLink = "";
    [ObservableProperty] private string _gameMessage = "";
    [ObservableProperty] private bool _hasNoGames = true;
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

    public void RefreshSunshine()
    {
        var status = _s.DetectSunshine();
        SunshineInstalled = status.Installed;
        SunshineStatusText = status.Installed
            ? $"Sunshine is installed (version {status.Version ?? "unknown"}). Service: {status.ServiceState ?? "not found"}."
            : "Sunshine is not installed on this PC.";
    }

    public void RefreshGames()
    {
        Games.Clear();
        foreach (var g in _s.Games.Games)
        {
            Games.Add(new GameItem(g.Id, g.Title,
                g.Kind == GameKind.Executable ? "Program" : "Launcher link",
                _s.Games.IsLaunchable(g) ? g.Target : g.Target + " (file not found)"));
        }
        HasNoGames = Games.Count == 0;
    }

    public static string DescribeGameError(GameValidationError error) => error switch
    {
        GameValidationError.InvalidTitle => "Enter a name of up to 64 characters.",
        GameValidationError.PathNotAbsolute => "Choose a program on this PC. Network locations are not allowed.",
        GameValidationError.NotAnExecutable => "Only .exe programs and .lnk shortcuts can be added.",
        GameValidationError.FileNotFound => "That file does not exist.",
        GameValidationError.InvalidUri => "That is not a valid launcher link.",
        GameValidationError.SchemeNotAllowed => "Only Steam, Epic, GOG, Ubisoft, EA and Battle.net links can be added.",
        GameValidationError.Duplicate => "That game is already in the list.",
        _ => "",
    };

    [RelayCommand]
    private async Task AddProgramAsync()
    {
        var path = _s.PickProgram();
        if (path is null) return;
        var title = string.IsNullOrWhiteSpace(NewGameTitle) ? Path.GetFileNameWithoutExtension(path) : NewGameTitle;
        await AddGameAsync(title, GameKind.Executable, path);
    }

    [RelayCommand]
    private Task AddLinkAsync() => AddGameAsync(NewGameTitle, GameKind.Uri, NewGameLink);

    private async Task AddGameAsync(string title, GameKind kind, string target)
    {
        try
        {
            var (game, error) = await _s.Games.AddAsync(title, kind, target);
            GameMessage = game is null ? DescribeGameError(error) : $"Added {game.Title}.";
            if (game is not null)
            {
                NewGameTitle = "";
                NewGameLink = "";
            }
        }
        catch (IOException ex)
        {
            GameMessage = $"Could not save the game list: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RemoveGameAsync(GameItem item)
    {
        try
        {
            await _s.Games.RemoveAsync(item.Id);
            GameMessage = $"Removed {item.Title}.";
        }
        catch (IOException ex)
        {
            GameMessage = $"Could not save the game list: {ex.Message}";
        }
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
        RefreshSunshine();
    }

    [RelayCommand]
    private async Task InstallSunshineAsync()
    {
        var message = await _s.InstallSunshine();
        await RunChecksAsync();
        SetupMessage = message; // keep the install result visible after the checks refresh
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
