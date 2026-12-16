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
public sealed record LinkSpeedOption(int Mbps, string Label);
public sealed record GameItem(string Id, string Title, string Kind, string Detail, string Origin, bool Hidden, string UpdateText = "")
{
    public string Description => (Origin.Length == 0 ? Kind : Origin + " - " + Kind)
        + (UpdateText.Length > 0 ? " - " + UpdateText : "") + (Hidden ? " - hidden from the TV" : "");
    public string HideButtonText => Hidden ? "Show on TV" : "Hide from TV";
    public string RemoveButtonText => Origin.Length == 0 ? "Remove" : "";
}

/// <summary>Actions the window needs from the host application, kept as delegates so the view model stays testable.</summary>
public sealed record MainViewModelServices(
    PairingService Pairing,
    IPairedDeviceStore Devices,
    Func<Task<string>> ExportDiagnostics,
    Func<Task> Retry,
    Func<Task<IReadOnlyList<CompatibilityCheck>>> RunChecks,
    Func<Task<StreamingInfo>> EvaluateStreaming,
    Func<StreamingStatus, Task<string>> RunStreamingAction,
    TimeProvider Time,
    GameCatalog Games,
    Func<string?> PickProgram,
    Func<(string User, string Password)?> GetStreamingLogin,
    Action OpenStreamingAdmin,
    Action<string> CopyText,
    Func<string, Task> UnpairStreamingDevice,
    Func<Task<bool>> ScanGames,
    Func<Task<(int Mbps, bool Supported)>>? GetLinkSpeed = null,
    Func<int, Task<string>>? ApplyLinkSpeed = null);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly MainViewModelServices _s;

    public MainViewModel(AppSettings settings, AppVersionInfo version, string connectionDetails, MainViewModelServices services)
    {
        _s = services;
        DisplayName = settings.DisplayName;
        Version = version.InformationalVersion;
        ConnectionDetails = connectionDetails;
        Apply(HostStatusSnapshot.Initial);
        RefreshPending();
        RefreshDevices();
        RefreshGames();
    }

    public string DisplayName { get; }
    public string Version { get; }
    public string ConnectionDetails { get; }

    public ObservableCollection<PendingItem> Pending { get; } = [];
    public ObservableCollection<DeviceItem> Devices { get; } = [];
    public ObservableCollection<CheckItem> Checks { get; } = [];
    public ObservableCollection<GameItem> Games { get; } = [];

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _lastExportMessage = "";
    [ObservableProperty] private string _setupMessage = "";
    private StreamingStatus _streamingStatus = StreamingStatus.NotInstalled;
    [ObservableProperty] private string _streamingText = "Checking the streaming host.";
    [ObservableProperty] private string _streamingActionText = "";
    [ObservableProperty] private bool _hasStreamingAction;
    [ObservableProperty] private bool _hasStreamingAdmin;
    [ObservableProperty] private bool _loginVisible;
    [ObservableProperty] private string _loginText = "";
    [ObservableProperty] private string _newGameTitle = "";
    [ObservableProperty] private string _newGameLink = "";
    [ObservableProperty] private string _gameMessage = "";
    [ObservableProperty] private bool _hasNoGames = true;
    [ObservableProperty] private bool _hasPending;
    [ObservableProperty] private bool _hasNoDevices = true;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    private bool _canRetry;

    public ObservableCollection<LinkSpeedOption> LinkSpeeds { get; } = [];
    [ObservableProperty] private LinkSpeedOption? _selectedLinkSpeed;
    [ObservableProperty] private bool _linkSpeedSupported;
    [ObservableProperty] private string _linkSpeedText = "";

    private static readonly LinkSpeedOption[] StandardLinkSpeeds =
    [
        new(50, "50 Mbps - slow Wi-Fi"),
        new(100, "100 Mbps - TV with a 100 Mbit port (default)"),
        new(1000, "1 Gbps - gigabit all the way to the TV"),
    ];

    private async Task RefreshLinkSpeedAsync()
    {
        if (_s.GetLinkSpeed is null) return;
        var (mbps, supported) = await _s.GetLinkSpeed();
        LinkSpeeds.Clear();
        foreach (var option in StandardLinkSpeeds) LinkSpeeds.Add(option);
        if (StandardLinkSpeeds.All(o => o.Mbps != mbps)) LinkSpeeds.Add(new LinkSpeedOption(mbps, $"{mbps} Mbps - set by hand"));
        SelectedLinkSpeed = LinkSpeeds.First(o => o.Mbps == mbps);
        LinkSpeedSupported = supported;
        LinkSpeedText = supported
            ? "Choose the slowest link between this PC and the TV. Keep the picture bitrate on the TV below about 60 % of it. Applying restarts the streaming host and ends a running stream."
            : "The installed streaming host does not have this setting, so it cannot be changed here.";
    }

    [RelayCommand]
    private async Task ApplyLinkSpeedAsync()
    {
        if (_s.ApplyLinkSpeed is null || SelectedLinkSpeed is null || !LinkSpeedSupported) return;
        SetupMessage = "Working on it.";
        var message = await _s.ApplyLinkSpeed(SelectedLinkSpeed.Mbps);
        await RefreshStreamingAsync();
        SetupMessage = message;
    }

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

    public async Task RefreshStreamingAsync()
    {
        var info = await _s.EvaluateStreaming();
        _streamingStatus = info.Status;
        StreamingText = info.Message;
        StreamingActionText = info.ActionText ?? "";
        HasStreamingAction = info.ActionText is not null;
        HasStreamingAdmin = info.Status == StreamingStatus.Ready;
        if (!HasStreamingAdmin) { LoginVisible = false; LoginText = ""; }
        else await RefreshLinkSpeedAsync();
    }

    [RelayCommand]
    private void OpenStreamingAdminPage() => _s.OpenStreamingAdmin();

    /// <summary>Shows or hides the admin sign-in. The password is only read when the user asks for it.</summary>
    [RelayCommand]
    private void ToggleLogin()
    {
        if (LoginVisible) { LoginVisible = false; LoginText = ""; return; }
        var login = _s.GetStreamingLogin();
        LoginText = login is null ? "The sign-in is not available yet." : $"User name: {login.Value.User}    Password: {login.Value.Password}";
        LoginVisible = true;
    }

    [RelayCommand]
    private void CopyPassword()
    {
        var login = _s.GetStreamingLogin();
        if (login is not null) { _s.CopyText(login.Value.Password); SetupMessage = "Password copied."; }
    }

    public void RefreshGames()
    {
        Games.Clear();
        foreach (var g in _s.Games.Games)
        {
            Games.Add(new GameItem(g.Id, g.Title,
                g.Kind == GameKind.Executable ? "Program" : "Launcher link",
                _s.Games.IsLaunchable(g) ? g.Target : g.Target + " (file not found)",
                OriginName(g.Source), g.Hidden, UpdateText(_s.Games.UpdateOf(g.Id))));
        }
        HasNoGames = Games.Count == 0;
    }

    public static string UpdateText(GameUpdate? update) => update is null ? ""
        : update.Pending ? "update available"
        : (update.Paused ? "update paused" : "updating") + (update.Percent is { } p ? $" {p}%" : "");

    /// <summary>Empty for a game added by hand; otherwise the launcher it was found in.</summary>
    public static string OriginName(string? source) => source switch
    {
        null => "",
        "steam" => "Steam",
        "epic" => "Epic Games",
        "gog" => "GOG",
        "rockstar" => "Rockstar Games",
        var other => other,
    };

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
    private async Task ToggleHiddenAsync(GameItem item)
    {
        try
        {
            await _s.Games.SetHiddenAsync(item.Id, !item.Hidden);
            GameMessage = item.Hidden ? $"{item.Title} is shown on the TV again." : $"{item.Title} is hidden from the TV.";
        }
        catch (IOException ex)
        {
            GameMessage = $"Could not save the game list: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task FindGamesAsync()
    {
        GameMessage = "Looking for games in Steam, Epic Games and GOG.";
        GameMessage = await _s.ScanGames() ? "The game list was updated." : "No new games found.";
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
        // The streaming host keeps its own trust in the TV; without this the revoked TV could still stream. Failures are logged, not blocking.
        _ = _s.UnpairStreamingDevice(item.Id);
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
        await RefreshStreamingAsync();
    }

    [RelayCommand]
    private async Task StreamingActionAsync()
    {
        HasStreamingAction = false;
        SetupMessage = "Working on it.";
        var message = await _s.RunStreamingAction(_streamingStatus);
        await RunChecksAsync();
        SetupMessage = message; // keep the result visible after the checks refresh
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
