using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

public sealed record PendingItem(string ChallengeId, string DeviceName, string Code, string ExpiresIn);
public sealed record DeviceItem(string Id, string Name, string PairedAt, string Details = "", bool IsEditing = false, string Type = "",
    ScreenSize? Wants = null)
{
    public string SizeOffer => Wants is { } size ? Texts.Get("SizeOffer", size.Width, size.Height) : "";
    public bool HasSizeOffer => Wants is not null;
    public string FillTitle => Texts.Get("Setup3Fill", Name);
}
/// <summary>A sound device choice; a null device means Windows decides.</summary>
public sealed record AudioOption(AudioDevice? Device, string Label);
/// <summary><paramref name="Level"/> is "Ok", "Warning" or "Problem"; the window picks the symbol by it.</summary>
public sealed record CheckItem(string Title, string Status, string Detail, string Level);
public sealed record LinkSpeedOption(int Mbps, string Label);
/// <summary>A language choice; an empty tag follows Windows.</summary>
public sealed record LanguageOption(string Tag, string Label);
public sealed record GameItem(string Id, string Title, string Kind, string Detail, string Origin, bool Hidden, string UpdateText = "")
{
    public string Description => (Origin.Length == 0 ? Kind : Origin + " - " + Kind)
        + (UpdateText.Length > 0 ? " - " + UpdateText : "");
    /// <summary>The state the switch shows; <see cref="ToggleText"/> is what pressing it does.</summary>
    public string StateText => Hidden ? Texts.Get("NotOnTv") : Texts.Get("OnTv");
    public string ToggleText => Hidden ? Texts.Get("ShowOnTv") : Texts.Get("HideFromTv");
    public bool CanRemove => Origin.Length == 0;
    public ImageSource? Picture { get; init; }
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
    Func<int, Task<string>>? ApplyLinkSpeed = null,
    Func<string, Task>? ChangeLanguage = null,
    Func<GameEntry, ImageSource?>? Thumbnail = null,
    Func<bool>? StartsWithWindows = null,
    Action<bool>? SetStartsWithWindows = null,
    Func<bool, Task>? SetAllowTvSleep = null,
    Func<Task<(bool Enabled, bool TurnOffMonitor, bool Ready)>>? GetVirtualDisplay = null,
    Func<bool, bool, Task<string>>? ApplyVirtualDisplay = null,
    Func<string, DeviceContact?>? LastContact = null,
    Func<System.Net.IPAddress, Task<int?>>? MeasureLatency = null,
    Func<AudioDevice?>? GetAudioOutput = null,
    Func<Task<IReadOnlyList<AudioDevice>>>? ListAudioDevices = null,
    Func<AudioDevice?, Task<string>>? ApplyAudioOutput = null,
    Func<string, ScreenSize?>? MissingScreenSize = null,
    Func<ScreenSize, Task<string>>? AllowScreenSize = null,
    Func<Task>? FinishSetup = null);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly MainViewModelServices _s;

    public AddDeviceViewModel? AddDevice { get; init; }

    public MainViewModel(AppSettings settings, AppVersionInfo version, string connectionDetails, MainViewModelServices services)
    {
        _s = services;
        DisplayName = settings.DisplayName;
        Version = version.InformationalVersion;
        ConnectionDetails = connectionDetails;
        Languages = [new("", Texts.Get("LanguageSystem")), new("cs", "Čeština"), new("en", "English")];
        _selectedLanguage = Languages.FirstOrDefault(l => l.Tag == settings.Language) ?? Languages[0];
        _setupDone = settings.SetupDone;
        _selectedPage = _setupDone ? OverviewPage : SetupPageIndex;
        Apply(HostStatusSnapshot.Initial);
        RefreshPending();
        RefreshDevices();
        RefreshGames();
        _startWithWindows = ReadStartup();
        _allowTvSleep = settings.AllowTvSleep;
    }

    private bool _allowTvSleep;

    public bool AllowTvSleep
    {
        get => _allowTvSleep;
        set
        {
            if (value == _allowTvSleep) return;
            _ = SaveAllowTvSleepAsync(value);
        }
    }

    private async Task SaveAllowTvSleepAsync(bool value)
    {
        try
        {
            if (_s.SetAllowTvSleep is { } save) await save(value);
            _allowTvSleep = value;
            PowerMessage = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PowerMessage = Texts.Get("SettingFailed", ex.Message);
        }
        // Also after a failure, so the box shows what is really saved.
        OnPropertyChanged(nameof(AllowTvSleep));
    }

    private readonly Dictionary<string, ImageSource> _pictures = [];

    // The order of the pages in the window.
    public const int SetupPageIndex = 0;
    public const int OverviewPage = 1;
    public const int DevicesPage = 3;

    [ObservableProperty] private int _selectedPage;
    [ObservableProperty] private string _statusHeadline = "";
    [ObservableProperty] private string _statusLevel = "Warning";
    [ObservableProperty] private string _checksSummary = "";
    [ObservableProperty] private string _checksLevel = "Ok";
    [ObservableProperty] private bool _addPanelOpen;
    [ObservableProperty] private string _powerMessage = "";

    private bool _startWithWindows;

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows) return;
            try
            {
                _s.SetStartsWithWindows?.Invoke(value);
                PowerMessage = "";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                PowerMessage = Texts.Get("StartupFailed", ex.Message);
            }
            _startWithWindows = ReadStartup();
            OnPropertyChanged();
            // The wake check depends on it.
            if (Checks.Count > 0) _ = RunChecksCommand.ExecuteAsync(null);
        }
    }

    private bool ReadStartup()
    {
        try { return _s.StartsWithWindows?.Invoke() ?? false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    [RelayCommand]
    private void ToggleAddPanel() => AddPanelOpen = !AddPanelOpen;

    public string DisplayName { get; }
    public string Version { get; }
    public string ConnectionDetails { get; }
    public string PcNameText => Texts.Get("PcName", DisplayName);
    public string VersionText => Texts.Get("Version", Version);
    public IReadOnlyList<LanguageOption> Languages { get; }

    [ObservableProperty] private LanguageOption _selectedLanguage;

    partial void OnSelectedLanguageChanged(LanguageOption value) => _ = _s.ChangeLanguage?.Invoke(value.Tag);

    public ObservableCollection<PendingItem> Pending { get; } = [];
    public ObservableCollection<DeviceItem> Devices { get; } = [];
    public ObservableCollection<CheckItem> Checks { get; } = [];
    /// <summary>Only the checks that need the user; the full list is in the details.</summary>
    public ObservableCollection<CheckItem> OpenChecks { get; } = [];
    public ObservableCollection<GameItem> Games { get; } = [];

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _lastExportMessage = "";
    [ObservableProperty] private string _setupMessage = "";
    private StreamingStatus _streamingStatus = StreamingStatus.NotInstalled;
    [ObservableProperty] private string _streamingText = Texts.Get("CheckingStreaming");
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
        new(50, Texts.Get("Speed50")),
        new(100, Texts.Get("Speed100")),
        new(1000, Texts.Get("Speed1000")),
    ];

    [ObservableProperty] private bool _virtualScreen;
    [ObservableProperty] private bool _turnOffMonitor;
    [ObservableProperty] private string _screenMessage = "";

    private async Task RefreshVirtualDisplayAsync()
    {
        if (_s.GetVirtualDisplay is null) return;
        var (enabled, turnOff, _) = await _s.GetVirtualDisplay();
        VirtualScreen = enabled;
        TurnOffMonitor = turnOff;
    }

    [RelayCommand]
    private async Task ApplyVirtualScreenAsync()
    {
        if (_s.ApplyVirtualDisplay is null) return;
        ScreenMessage = Texts.Get("Working");
        var message = await _s.ApplyVirtualDisplay(VirtualScreen, VirtualScreen && TurnOffMonitor);
        await RefreshStreamingAsync();
        ScreenMessage = message;
    }

    private async Task RefreshLinkSpeedAsync()
    {
        if (_s.GetLinkSpeed is null) return;
        var (mbps, supported) = await _s.GetLinkSpeed();
        LinkSpeeds.Clear();
        foreach (var option in StandardLinkSpeeds) LinkSpeeds.Add(option);
        if (StandardLinkSpeeds.All(o => o.Mbps != mbps)) LinkSpeeds.Add(new LinkSpeedOption(mbps, Texts.Get("SpeedByHand", mbps)));
        SelectedLinkSpeed = LinkSpeeds.First(o => o.Mbps == mbps);
        LinkSpeedSupported = supported;
        LinkSpeedText = supported
            ? Texts.Get("SpeedChoose")
            : Texts.Get("SpeedUnsupported");
    }

    [RelayCommand]
    private async Task ApplyLinkSpeedAsync()
    {
        if (_s.ApplyLinkSpeed is null || SelectedLinkSpeed is null || !LinkSpeedSupported) return;
        SetupMessage = Texts.Get("Working");
        var message = await _s.ApplyLinkSpeed(SelectedLinkSpeed.Mbps);
        await RefreshStreamingAsync();
        SetupMessage = message;
    }

    private HostStatusSnapshot _snapshot = HostStatusSnapshot.Initial;

    public void Apply(HostStatusSnapshot snapshot)
    {
        _snapshot = snapshot;
        StatusText = Describe(snapshot.State);
        StatusDetail = snapshot.State switch
        {
            HostState.Offline => Texts.Get("DetailOffline"),
            HostState.Starting => Texts.Get("DetailStarting"),
            HostState.Ready => Texts.Get("DetailReady"),
            HostState.Streaming => Texts.Get("DetailStreaming"),
            HostState.Error => snapshot.ErrorMessage ?? Texts.Get("DetailError"),
            _ => "",
        };
        CanRetry = snapshot.State is HostState.Error or HostState.Offline;
        StatusHeadline = snapshot.State switch
        {
            HostState.Ready => Texts.Get("HeroReady"),
            HostState.Streaming => Texts.Get("HeroStreaming"),
            _ => StatusText,
        };
        StatusLevel = snapshot.State switch
        {
            HostState.Ready or HostState.Streaming => "Ok",
            HostState.Error => "Problem",
            _ => "Warning",
        };
        // Answering the network is not enough: without streaming no game can be played.
        if (snapshot.State == HostState.Ready && _evaluated && !HasStreamingAdmin)
        {
            StatusHeadline = Texts.Get("HeroNeedsSetup");
            StatusDetail = StreamingText;
            StatusLevel = "Warning";
        }
    }

    public static string Describe(HostState state) => state switch
    {
        HostState.Offline => Texts.Get("StateOffline"),
        HostState.Starting => Texts.Get("StateStarting"),
        HostState.Ready => Texts.Get("StateReady"),
        HostState.Streaming => Texts.Get("StateStreaming"),
        HostState.Error => Texts.Get("StateError"),
        _ => state.ToString(),
    };

    public void RefreshPending()
    {
        var now = _s.Time.GetUtcNow();
        Pending.Clear();
        foreach (var p in _s.Pairing.GetPendingApprovals())
        {
            var left = Math.Max(0, (int)(p.ExpiresAt - now).TotalSeconds);
            Pending.Add(new PendingItem(p.ChallengeId, p.DeviceName, p.Code, Texts.Get("SecondsLeft", left)));
        }
        HasPending = Pending.Count > 0;
    }

    public void RefreshDevices()
    {
        var before = Devices.Count;
        Devices.Clear();
        foreach (var d in _s.Devices.List().OrderBy(d => d.PairedAt))
        {
            Devices.Add(new DeviceItem(d.Id, d.Name, Texts.Get("PairedAt", d.PairedAt.LocalDateTime.ToString("g")),
                DescribeContact(d.Id, null), d.Id == _renamingId,
                Texts.Get("DeviceType_" + d.Type), _s.MissingScreenSize?.Invoke(d.Id)));
        }
        HasNoDevices = Devices.Count == 0;
        // The new device is here, so the instructions for adding it are done.
        if (Devices.Count > before && AddDevice is { IsOpen: true, IsBusy: false }) AddDevice.IsOpen = false;
        RefreshSetup();
        _ = RefreshDeviceDetailsAsync();
    }

    [ObservableProperty] private string _sizeMessage = "";

    /// <summary>Lets the PC stream in the exact size of a phone or tablet.</summary>
    [RelayCommand]
    private async Task AllowScreenSizeAsync(DeviceItem item)
    {
        if (_s.AllowScreenSize is null || item.Wants is not { } size) return;
        SizeMessage = Texts.Get("Working");
        await RefreshStreamingAsync();
        if (!HasStreamingAdmin)
        {
            // Without streaming the step cannot succeed, so do not ask for it: lead to what is missing.
            SizeMessage = "";
            SetupMessage = Texts.Get("SizeNeedsSetup");
            OpenSetup();
            return;
        }
        var message = await _s.AllowScreenSize(size);
        RefreshDevices();
        await RefreshVirtualDisplayAsync();
        SizeMessage = message;
    }

    private string DescribeContact(string id, int? latencyMs)
    {
        if (_s.LastContact?.Invoke(id) is not { } contact) return Texts.Get("TvNotSeen");
        var ago = _s.Time.GetUtcNow() - contact.At;
        var when = ago.TotalSeconds < 90 ? Texts.Get("TvJustNow")
            : ago.TotalMinutes < 90 ? Texts.Get("TvMinutesAgo", (int)ago.TotalMinutes)
            : contact.At.LocalDateTime.ToString("g");
        var text = Texts.Get("TvContact", contact.Address, when);
        return latencyMs is { } ms ? text + " - " + Texts.Get("TvLatency", ms) : text;
    }

    /// <summary>Pings each TV that has been heard from. A TV that does not answer keeps the plain details.</summary>
    public async Task RefreshDeviceDetailsAsync()
    {
        if (_s.LastContact is null || _s.MeasureLatency is null) return;
        foreach (var item in Devices.ToList())
        {
            if (_s.LastContact(item.Id) is not { } contact) continue;
            var ms = await _s.MeasureLatency(contact.Address);
            var index = Devices.IndexOf(item);
            if (index >= 0) Devices[index] = item with { Details = DescribeContact(item.Id, ms) + (ms is null ? " - " + Texts.Get("TvNoReply") : "") };
        }
    }

    partial void OnSelectedPageChanged(int value)
    {
        if (value == DevicesPage) RefreshDevices();
        if (value == SetupPageIndex && _setupDone) CurrentStep = NeededStep;
    }

    public ObservableCollection<AudioOption> AudioOptions { get; } = [];
    [ObservableProperty] private AudioOption? _selectedAudio;
    [ObservableProperty] private string _audioMessage = "";

    private async Task RefreshAudioAsync()
    {
        if (_s.ListAudioDevices is null || _s.GetAudioOutput is null) return;
        var devices = await _s.ListAudioDevices();
        var chosen = _s.GetAudioOutput();
        AudioOptions.Clear();
        AudioOptions.Add(new AudioOption(null, Texts.Get("AudioDefault")));
        foreach (var d in devices) AudioOptions.Add(new AudioOption(d, d.Name));
        // A device that is unplugged right now is still shown, so the saved choice is not silently lost.
        if (chosen is not null && devices.All(d => d.Id != chosen.Id))
        {
            AudioOptions.Add(new AudioOption(chosen, Texts.Get("AudioMissing", chosen.Name)));
        }
        SelectedAudio = AudioOptions.FirstOrDefault(o => o.Device?.Id == chosen?.Id) ?? AudioOptions[0];
    }

    [RelayCommand]
    private async Task ApplyAudioAsync()
    {
        if (_s.ApplyAudioOutput is null || SelectedAudio is null) return;
        AudioMessage = Texts.Get("Working");
        var message = await _s.ApplyAudioOutput(SelectedAudio.Device);
        await RefreshStreamingAsync();
        AudioMessage = message;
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
        else
        {
            await RefreshLinkSpeedAsync();
            await RefreshVirtualDisplayAsync();
            await RefreshAudioAsync();
        }
        await PlaceSetupAsync();
        Apply(_snapshot);
    }

    [RelayCommand]
    private void OpenStreamingAdminPage() => _s.OpenStreamingAdmin();

    /// <summary>Shows or hides the admin sign-in. The password is only read when the user asks for it.</summary>
    [RelayCommand]
    private void ToggleLogin()
    {
        if (LoginVisible) { LoginVisible = false; LoginText = ""; return; }
        var login = _s.GetStreamingLogin();
        LoginText = login is null ? Texts.Get("NoLogin") : Texts.Get("Login", login.Value.User, login.Value.Password);
        LoginVisible = true;
    }

    [RelayCommand]
    private void CopyPassword()
    {
        var login = _s.GetStreamingLogin();
        if (login is not null) { _s.CopyText(login.Value.Password); SetupMessage = Texts.Get("PasswordCopied"); }
    }

    public void RefreshGames()
    {
        Games.Clear();
        foreach (var g in _s.Games.Games)
        {
            Games.Add(new GameItem(g.Id, g.Title,
                KindName(g),
                _s.Games.IsLaunchable(g) ? g.Target : Texts.Get("FileNotFound", g.Target),
                OriginName(g.Source), g.Hidden, UpdateText(_s.Games.UpdateOf(g.Id))) { Picture = PictureOf(g) });
        }
        // The desktop is always offered, so it does not count as a game that was found.
        HasNoGames = _s.Games.Games.All(g => g.Source == GameEntry.BuiltInSource);
    }

    private static string KindName(GameEntry game) => game switch
    {
        { Kind: GameKind.Desktop } => Texts.Get("DesktopKind"),
        { Source: GameEntry.BuiltInSource } => Texts.Get("BigPictureKind"),
        { Kind: GameKind.Executable } => Texts.Get("Program"),
        _ => Texts.Get("Link"),
    };

    // The list is rebuilt on every update step; only pictures that were found are kept, others may appear later.
    private ImageSource? PictureOf(GameEntry game)
    {
        if (_pictures.TryGetValue(game.Id, out var known)) return known;
        var picture = _s.Thumbnail?.Invoke(game);
        if (picture is not null) _pictures[game.Id] = picture;
        return picture;
    }

    public static string UpdateText(GameUpdate? update) => update is null ? ""
        : update.Pending ? Texts.Get("UpdateAvailable")
        : (update.Paused ? Texts.Get("UpdatePaused") : Texts.Get("Updating")) + (update.Percent is { } p ? $" {p}%" : "");

    /// <summary>Empty for a game added by hand; otherwise the launcher it was found in.</summary>
    public static string OriginName(string? source) => source switch
    {
        null => "",
        "steam" => "Steam",
        "epic" => "Epic Games",
        "gog" => "GOG",
        "rockstar" => "Rockstar Games",
        GameEntry.BuiltInSource => "Lynk",
        var other => other,
    };

    public static string DescribeGameError(GameValidationError error) => error switch
    {
        GameValidationError.InvalidTitle => Texts.Get("ErrTitle"),
        GameValidationError.PathNotAbsolute => Texts.Get("ErrPath"),
        GameValidationError.NotAnExecutable => Texts.Get("ErrExe"),
        GameValidationError.FileNotFound => Texts.Get("ErrMissing"),
        GameValidationError.InvalidUri => Texts.Get("ErrUri"),
        GameValidationError.SchemeNotAllowed => Texts.Get("ErrScheme"),
        GameValidationError.Duplicate => Texts.Get("ErrDuplicate"),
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
            GameMessage = game is null ? DescribeGameError(error) : Texts.Get("Added", game.Title);
            if (game is not null)
            {
                NewGameTitle = "";
                NewGameLink = "";
            }
        }
        catch (IOException ex)
        {
            GameMessage = Texts.Get("SaveFailed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task ToggleHiddenAsync(GameItem item)
    {
        try
        {
            await _s.Games.SetHiddenAsync(item.Id, !item.Hidden);
            GameMessage = item.Hidden ? Texts.Get("Shown", item.Title) : Texts.Get("HiddenNow", item.Title);
        }
        catch (IOException ex)
        {
            GameMessage = Texts.Get("SaveFailed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task FindGamesAsync()
    {
        GameMessage = Texts.Get("Looking");
        GameMessage = await _s.ScanGames() ? Texts.Get("ListUpdated") : Texts.Get("NoNewGames");
    }

    [RelayCommand]
    private async Task RemoveGameAsync(GameItem item)
    {
        try
        {
            await _s.Games.RemoveAsync(item.Id);
            GameMessage = Texts.Get("Removed", item.Title);
        }
        catch (IOException ex)
        {
            GameMessage = Texts.Get("SaveFailed", ex.Message);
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

    private string? _renamingId;
    [ObservableProperty] private string _renameText = "";
    [ObservableProperty] private string _renameMessage = "";

    [RelayCommand]
    private void StartRename(DeviceItem item)
    {
        _renamingId = item.Id;
        RenameText = item.Name;
        RenameMessage = "";
        RefreshDevices();
    }

    [RelayCommand]
    private void CancelRename()
    {
        _renamingId = null;
        RenameMessage = "";
        RefreshDevices();
    }

    [RelayCommand]
    private void SaveRename()
    {
        var name = RenameText.Trim();
        if (_renamingId is null) return;
        if (name.Length == 0 || name.Length > MaxDeviceNameLength)
        {
            RenameMessage = Texts.Get("RenameInvalid", MaxDeviceNameLength);
            return;
        }
        try
        {
            _s.Devices.Rename(_renamingId, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RenameMessage = Texts.Get("SettingFailed", ex.Message);
            return;
        }
        CancelRename();
    }

    public const int MaxDeviceNameLength = 60;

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
        SetupMessage = Texts.Get("CheckingPc");
        var checks = await _s.RunChecks();
        Checks.Clear();
        OpenChecks.Clear();
        foreach (var c in checks)
        {
            var item = new CheckItem(c.Title, Texts.Get("Status" + c.Status), c.Detail, c.Status.ToString());
            Checks.Add(item);
            if (c.Status != CheckStatus.Ok) OpenChecks.Add(item);
        }
        var open = checks.Count(c => c.Status != CheckStatus.Ok);
        ChecksSummary = open == 0 ? Texts.Get("AllOk") : Texts.Get("NeedsAttention", open);
        ChecksLevel = checks.Any(c => c.Status == CheckStatus.Problem) ? "Problem" : open > 0 ? "Warning" : "Ok";
        SetupMessage = "";
        await RefreshStreamingAsync();
    }

    [RelayCommand]
    private async Task StreamingActionAsync()
    {
        HasStreamingAction = false;
        SetupMessage = Texts.Get("Working");
        var message = await _s.RunStreamingAction(_streamingStatus);
        await RunChecksAsync();
        SetupMessage = message; // keep the result visible after the checks refresh
        if (HasStreamingAdmin && CurrentStep == SetupStep.Streaming) CurrentStep = NeededStep;
    }

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        try
        {
            var path = await _s.ExportDiagnostics();
            LastExportMessage = Texts.Get("Saved", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastExportMessage = Texts.Get("ExportFailed", ex.Message);
        }
    }
}
