using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using Lynk.PC.Agent;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Serilog;
using System.Net.Http;

namespace Lynk.PC.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Lynk.PC.App";

    private Mutex? _singleInstance;
    private Serilog.Core.Logger? _serilog;
    private ILoggerFactory? _loggerFactory;
    private ILogger<App>? _log;
    private AppPaths _paths = AppPaths.Default;
    private AppVersionInfo _version = AppVersionInfo.From(typeof(App).Assembly);
    private AppSettings _settings = new();
    private readonly DeviceActivity _activity = new();
    private readonly DeviceScreens _screens = new();
    private readonly StreamGate _gate = new(StreamConnections.PortOpen);
    private readonly HostLifecycleManager _lifecycle = new();
    private WebApplication? _agent;
    private X509Certificate2? _certificate;
    private PairingService? _pairing;
    private StreamingHost? _streaming;
    private IStreamPairing? _streamPairing;
    private readonly GameScanners.SteamGameFiles _steamFiles = new();
    private readonly GameArtwork _artwork = new(new(), new());
    private GameStopper? _stopper;
    private SteamControllerSupport? _controllers;
    private readonly CancellationTokenSource _scanCts = new();
    private bool _checkAgainFailed;
    private SunshineInstaller? _installer;
    private ProtectedDeviceStore? _devices;
    private GameCatalog? _games;
    private LaunchService? _launches;
    private DnsSdAdvertiser? _advertiser;
    private System.Windows.Threading.DispatcherTimer? _timer;
    private MainWindow? _window;
    private MainViewModel? _viewModel;
    private TrayIcon? _tray;
    private bool _exiting;
    private bool _restart;
    private readonly StartupRegistration _startup = new(new CurrentUserRunKey(), Environment.ProcessPath ?? "");
    private readonly HashSet<string> _seenRequests = [];

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains(StreamingHost.ElevatedArgument))
        {
            // Elevated copy started by the normal app: do the one administrator step and exit, no window.
            var driver = new GamepadDriverInstaller(Distribution.PinnedGamepadDriver, new HttpFileDownloader(new HttpClient()),
                new GamepadDriverRunner(), GamepadDriverDetector.IsInstalled);
            var screen = new VirtualDisplayInstaller(Distribution.PinnedVirtualDisplay, new HttpFileDownloader(new HttpClient()),
                VirtualDisplay.IsInstalled, VirtualDisplayDevice.Create, VirtualDisplayInstaller.SetSettingsFolder,
                VirtualDisplay.DefaultDirectory, restartDevice: VirtualDisplayDevice.Restart);
            var code = await new StreamingHost(_paths, () => SunshineDetector.Detect(), gamepadDriver: driver, virtualDisplay: screen)
                .ElevatedMainAsync();
            Shutdown(code);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            // Another instance owns the tray icon and the API port.
            Shutdown();
            return;
        }

        try
        {
            _serilog = LoggingSetup.CreateLogger(_paths);
            _loggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(_serilog);
            _log = _loggerFactory.CreateLogger<App>();
            _log.LogInformation("Starting {Version} (API {ApiVersion})", _version.InformationalVersion, _version.ApiVersion);

            DispatcherUnhandledException += (_, args) =>
            {
                _log.LogCritical(args.Exception, "Unhandled UI exception");
                _lifecycle.TryApply(new HostEvent.Failed("ui_unhandled_exception", args.Exception.Message));
                args.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                _log.LogCritical(args.ExceptionObject as Exception, "Unhandled exception, terminating={Terminating}", args.IsTerminating);
                _serilog.Dispose();
            };

            _settings = await new JsonSettingsStore(_paths.SettingsFile,
                _loggerFactory.CreateLogger<JsonSettingsStore>()).LoadAsync();
            Texts.Use(_settings.Language, CultureInfo.CurrentUICulture);

            _certificate = new IdentityCertificateStore(_paths.IdentityCertificateFile,
                _loggerFactory.CreateLogger<IdentityCertificateStore>()).LoadOrCreate();
            var fingerprint = IdentityCertificateStore.Fingerprint(_certificate);
            _devices = new ProtectedDeviceStore(_paths.DevicesFile, _loggerFactory.CreateLogger<ProtectedDeviceStore>());
            _pairing = new PairingService(fingerprint, _devices);
            _games = new GameCatalog(new JsonGameStore(_paths.GamesFile, _loggerFactory.CreateLogger<JsonGameStore>()));
            await _games.LoadAsync();
            _launches = new LaunchService(_games,
                new ShellGameLauncher(logger: _loggerFactory.CreateLogger<ShellGameLauncher>()), () => _lifecycle.Current.State);

            var lan = NetworkInfo.PrivateIPv4Addresses();
            var details = lan.Count == 0
                ? Texts.Get("NoNetwork")
                : string.Join(Environment.NewLine, lan.Select(a => $"{a.Address}:{ApiDefaults.Port}  ({a.InterfaceName})"))
                  + Environment.NewLine + Texts.Get("Identity", FormatFingerprint(fingerprint));

            _installer = new SunshineInstaller(Distribution.PinnedSunshine, new HttpFileDownloader(new HttpClient()),
                new ElevatedProcessRunner(), () => SunshineDetector.Detect(), _loggerFactory.CreateLogger<SunshineInstaller>());
            _streaming = new StreamingHost(_paths, () => SunshineDetector.Detect(), _loggerFactory.CreateLogger<StreamingHost>());
            // A stream cut off by a crash or a power loss can leave only the virtual screen in use.
            if (_streaming.GetVirtualDisplay().Ready && !new StreamConnections(() => SunshineDetector.Detect().InstallDirectory).Active()
                && !DisplayTopology.DeactivateVirtual())
            {
                _log.LogWarning("Windows did not take the virtual screen off the desktop; Win+P switches screens by hand");
            }
            _streamPairing = new StreamPairingBridge(() => _streaming.CreateClient(), logger: _loggerFactory.CreateLogger<StreamPairingBridge>());

            var services = new MainViewModelServices(_pairing, _devices, ExportDiagnosticsAsync, StartAgentAsync,
                () => Task.Run<IReadOnlyList<CompatibilityCheck>>(() => CompatibilityReport.Evaluate(CompatibilityReport.Gather(_startup.IsEnabled))),
                () => _streaming.EvaluateAsync(), RunStreamingActionAsync, TimeProvider.System, _games, PickProgram,
                () => _streaming.GetLogin(),
                () => Process.Start(new ProcessStartInfo(StreamingHost.AdminAddress) { UseShellExecute = true }),
                text => Clipboard.SetText(text),
                UnpairStreamingDeviceAsync, ScanGamesAsync,
                () => Task.Run(() => _streaming.GetLinkSpeed()), ApplyLinkSpeedAsync, ChangeLanguageAsync,
                LoadThumbnail, () => _startup.IsEnabled, _startup.Set, SetAllowTvSleepAsync,
                () => Task.Run(() => _streaming.GetVirtualDisplay()), ApplyVirtualDisplayAsync,
                _activity.Last, MeasureLatencyAsync,
                () => _streaming.GetAudioOutput(), () => _streaming.ListAudioDevicesAsync(), ApplyAudioOutputAsync,
                id => _screens.Of(id) is { } size && !_streaming.OffersScreenSize(size) ? size : null, AllowScreenSizeAsync,
                FinishSetupAsync);
            _viewModel = new MainViewModel(_settings, _version, details, services)
            {
                AddDevice = new AddDeviceViewModel(_paths.Root, new AndroidApps(
                        System.IO.Path.Combine(AppContext.BaseDirectory, "android", "lynk-tv.apk"),
                        System.IO.Path.Combine(AppContext.BaseDirectory, "android", "lynk-mobile.apk")),
                    PickApk, ConfirmAction,
                    address => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }),
                    _loggerFactory.CreateLogger<TvInstaller>()),
            };
            _pairing.PendingChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _viewModel.RefreshPending();
                ShowNewRequests();
            });
            _devices.Changed += (_, _) => Dispatcher.BeginInvoke(() => _viewModel.RefreshDevices());
            _screens.Changed += (_, _) => Dispatcher.BeginInvoke(() => _viewModel.RefreshDevices());
            _games.StatusChanged += (_, _) => Dispatcher.BeginInvoke(() => _viewModel.RefreshGames());
            _games.Changed += (_, _) =>
            {
                Dispatcher.BeginInvoke(() => _viewModel.RefreshGames());
                _ = SyncStreamingAppsAsync();
            };
            _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => _viewModel.RefreshPending();
            _timer.Start();
            _lifecycle.Changed += (_, snapshot) =>
                Dispatcher.BeginInvoke(() =>
                {
                    _viewModel.Apply(snapshot);
                    _tray?.SetStatus(MainViewModel.Describe(snapshot.State));
                });

            _window = new MainWindow(_viewModel, () => _exiting);
            _tray = new TrayIcon(ShowWindow, () => _ = ExitAsync());
            _tray.SetStatus(MainViewModel.Describe(_lifecycle.Current.State));
            if (!e.Args.Contains(StartupRegistration.BackgroundArgument)) _window.Show();
            _ = _viewModel.RunChecksCommand.ExecuteAsync(null);
            _ = SyncStreamingAppsAsync();
            _ = ScanGamesLoopAsync();
            var connections = new StreamConnections(() => SunshineDetector.Detect().InstallDirectory);
            var focuser = new GameFocuser(_steamFiles, new WindowsProcessControl(), new WindowsWindowControl(),
                logger: _loggerFactory.CreateLogger<GameFocuser>(), tvConnected: connections.Any);
            _ = Task.Run(() => focuser.RunAsync(() => _games.VisibleGames, _scanCts.Token));

            await StartAgentAsync();
        }
        catch (Exception ex)
        {
            _log?.LogCritical(ex, "Startup failed");
            MessageBox.Show(Texts.Get("StartFailed", ex.Message), "Lynk",
                MessageBoxButton.OK, MessageBoxImage.Error);
            await ExitAsync();
        }
    }

    /// <summary>
    /// A request expires in a short time, so it must not wait unseen in the tray or behind another page. Not while a
    /// TV is playing: a window must not jump over a running game.
    /// </summary>
    private void ShowNewRequests()
    {
        if (_viewModel is null) return;
        var arrived = false;
        foreach (var request in _viewModel.Pending) arrived |= _seenRequests.Add(request.ChallengeId);
        if (!arrived) return;
        _viewModel.ShowRequests();
        // The lifecycle never enters "streaming", so the host's log is what tells.
        if (!new StreamConnections(() => SunshineDetector.Detect().InstallDirectory).Active()) ShowWindow();
    }

    private System.Windows.Media.ImageSource? LoadThumbnail(GameEntry game)
    {
        try
        {
            if (_artwork.Load(game) is not { } file) return null;
            var image = new System.Windows.Media.Imaging.BitmapImage();
            using var stream = new System.IO.MemoryStream(file.Bytes);
            image.BeginInit();
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 192;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // A damaged picture only means the row shows none.
            return null;
        }
    }

    private static void OpenLink(string link)
    {
        using var _ = Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
    }

    private async Task StartAgentAsync()
    {
        if (!_lifecycle.TryApply(new HostEvent.StartRequested()))
        {
            return;
        }

        try
        {
            _agent = CompanionApi.Build(new CompanionApiOptions(_lifecycle, _settings, _version, _certificate!, _pairing!,
                    new DeviceAuthenticator(_devices!), _games!, _steamFiles, _artwork,
                    _stopper ??= new GameStopper(_steamFiles, new WindowsProcessControl(), logger: _loggerFactory!.CreateLogger<GameStopper>(),
                        windows: new WindowsWindowControl(),
                        openLink: OpenLink), _launches!, _streamPairing!, IPAddress.Any, ApiDefaults.Port,
                    local => NetworkInfo.WakeTargetFor(local),
                    _controllers ??= new SteamControllerSupport(logger: _loggerFactory!.CreateLogger<SteamControllerSupport>()),
                    () => _streaming!.GetVirtualDisplay().Ready ? 2160 : DisplayModes.MaxVideoHeight(),
                    CreateSleep(), _activity, _gate,
                    (device, size) =>
                    {
                        _screens.Record(device, size);
                        return _streaming!.OffersScreenSize(size);
                    },
                    () => new BigPictureView(new WindowsWindowControl(), new WindowsProcessControl(), OpenLink, _log).CloseIfOpen()),
                logging => logging.AddSerilog(_serilog!));
            await _agent.StartAsync();
            _log?.LogInformation("Companion API listening on {Urls}", string.Join(", ", _agent.Urls));
            _advertiser = new DnsSdAdvertiser(_loggerFactory!.CreateLogger<DnsSdAdvertiser>());
            _advertiser.Start(_settings.DisplayName, ApiDefaults.Port, _settings.HostId, "1",
                NetworkInfo.PrivateIPv4Addresses().FirstOrDefault()?.Address);
            _lifecycle.TryApply(new HostEvent.BecameReady());
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "Companion API failed to start");
            await DisposeAgentAsync();
            _lifecycle.TryApply(new HostEvent.Failed("agent_start_failed",
                Texts.Get("ApiFailed", ApiDefaults.Port)));
        }
    }

    private PcSleep CreateSleep()
    {
        var connections = new StreamConnections(() => SunshineDetector.Detect().InstallDirectory);
        return new PcSleep(() => _settings.AllowTvSleep,
            () => _lifecycle.Current.State == HostState.Streaming || _launches!.IsLaunching || connections.Active(),
            () => WindowsSleep.Suspend(_log));
    }

    private async Task SetAllowTvSleepAsync(bool allow)
    {
        var next = _settings with { AllowTvSleep = allow };
        await new JsonSettingsStore(_paths.SettingsFile, _loggerFactory!.CreateLogger<JsonSettingsStore>()).SaveAsync(next);
        _settings = next;
    }

    private async Task FinishSetupAsync()
    {
        var next = _settings with { SetupDone = true };
        await new JsonSettingsStore(_paths.SettingsFile, _loggerFactory!.CreateLogger<JsonSettingsStore>()).SaveAsync(next);
        _settings = next;
    }

    private async Task<string> ExportDiagnosticsAsync()
    {
        var path = await new DiagnosticExporter(_paths, _version)
            .ExportAsync(_settings, _lifecycle.Current);
        _log?.LogInformation("Diagnostics exported to {Path}", path);
        // Reveal the file for the user; ignore failures, the path is shown in the window anyway.
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return path;
    }

    /// <summary>Looks for games in the installed launchers and adds new ones (visible). True if the list changed.</summary>
    private async Task<bool> ScanGamesAsync()
    {
        try
        {
            if (_games is null) return false;
            var logger = _loggerFactory?.CreateLogger("GameScanner");
            var results = await Task.Run(() => GameScanners.ScanAll(GameScanners.CreateDefault(logger), logger));
            var changed = await _games.ImportAsync(results);
            if (changed) _log?.LogInformation("Game list updated from the installed launchers");
            return changed;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "Could not update the game list from the installed launchers");
            return false;
        }
    }

    private async Task ScanGamesLoopAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            do { await ScanGamesAsync(); }
            while (await timer.WaitForNextTickAsync(_scanCts.Token));
        }
        catch (OperationCanceledException)
        {
            // Lynk is closing.
        }
    }

    private async Task UnpairStreamingDeviceAsync(string deviceId)
    {
        try
        {
            if (_streamPairing is not null && !await _streamPairing.UnpairAsync(deviceId, CancellationToken.None))
            {
                _log?.LogWarning("The streaming host still trusts a removed TV; remove it in the streaming host's own page");
            }
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "Removing a TV from the streaming host failed");
        }
    }

    private async Task SyncStreamingAppsAsync()
    {
        try
        {
            if (_streaming is null || _games is null) return;
            if ((await _streaming.EvaluateAsync()).Status != StreamingStatus.Ready) return;
            if (!await _streaming.SyncAppsAsync(_games.VisibleGames))
            {
                _log?.LogWarning("Could not update the streaming host's game list");
            }
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "Updating the streaming host's game list failed");
        }
    }

    /// <summary>Whatever the overview's single setup button means right now: install, take over, or finish setup.</summary>
    private async Task<string> ApplyLinkSpeedAsync(int mbps)
    {
        if (_streaming is null) return "";
        var consent = MessageBox.Show(
            Texts.Get("SpeedConfirm"),
            Texts.Get("LinkSpeed"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (!consent) return Texts.Get("NothingChanged");

        var outcome = await _streaming.ApplyLinkSpeedAsync(mbps, () => _streaming.RunElevatedSetupAsync());
        _log?.LogInformation("Link speed {Mbps} Mbps: {Outcome}", mbps, outcome);
        if (outcome == ElevatedSetupOutcome.Cancelled) return Texts.Get("SpeedDeclined");
        if (outcome == ElevatedSetupOutcome.Failed) return Texts.Get("SpeedFailed");
        return await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(60))
            ? Texts.Get("SpeedChanged")
            : Texts.Get("SpeedSaved");
    }

    private async Task<string> ApplyVirtualDisplayAsync(bool enabled, bool turnOffMonitor)
    {
        if (_streaming is null) return "";
        var question = Texts.Get(!enabled ? "ScreenOffConfirm" : turnOffMonitor ? "ScreenOnlyConfirm" : "ScreenConfirm");
        var consent = MessageBox.Show(question, Texts.Get("ScreenTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question)
                      == MessageBoxResult.Yes;
        if (!consent) return Texts.Get("NothingChanged");

        var outcome = await _streaming.ApplyVirtualDisplayAsync(enabled, turnOffMonitor, () => _streaming.RunElevatedSetupAsync());
        _log?.LogInformation("Virtual screen {Enabled}, monitor off {Off}: {Outcome}", enabled, turnOffMonitor, outcome);
        // Also after a failure: the driver may have added its screen before something else went wrong.
        if (outcome != ElevatedSetupOutcome.Cancelled && !DisplayTopology.DeactivateVirtual())
        {
            _log?.LogWarning("Windows did not take the virtual screen off the desktop");
        }
        return outcome switch
        {
            ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed => Texts.Get("ScreenSaved"),
            ElevatedSetupOutcome.Cancelled => Texts.Get("SetupCancelled"),
            ElevatedSetupOutcome.VirtualDisplayFailed => Texts.Get("ScreenFailed"),
            _ => Texts.Get("SetupFailed"),
        };
    }

    private async Task<string> AllowScreenSizeAsync(ScreenSize size)
    {
        if (_streaming is null) return "";
        // The step restarts the streaming host, which would cut off whoever is playing.
        if (StreamConnections.PortOpen()) return Texts.Get("SizeStreaming");
        var question = _streaming.GetVirtualDisplay().Enabled ? Texts.Get("SizeConfirm", size.Width, size.Height) : Texts.Get("ScreenConfirm");
        if (!ConfirmAction(question)) return Texts.Get("NothingChanged");

        var outcome = await _streaming.AddScreenSizeAsync(size, () => _streaming.RunElevatedSetupAsync());
        _log?.LogInformation("Screen size {Size}: {Outcome}", size, outcome);
        // Restarting the driver puts its screen on the desktop, also when something else then went wrong.
        if (outcome != ElevatedSetupOutcome.Cancelled && !DisplayTopology.DeactivateVirtual())
        {
            _log?.LogWarning("Windows did not take the virtual screen off the desktop");
        }
        return outcome switch
        {
            ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed => Texts.Get("SizeSaved", size.Width, size.Height),
            ElevatedSetupOutcome.Cancelled => Texts.Get("SetupCancelled"),
            ElevatedSetupOutcome.VirtualDisplayFailed => Texts.Get("SizeFailed"),
            _ => Texts.Get("SetupFailed"),
        };
    }

    private async Task<string> ApplyAudioOutputAsync(AudioDevice? device)
    {
        if (_streaming is null) return "";
        var consent = MessageBox.Show(Texts.Get("AudioConfirm"), Texts.Get("AudioTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question)
                      == MessageBoxResult.Yes;
        if (!consent) return Texts.Get("NothingChanged");

        var outcome = await _streaming.ApplyAudioOutputAsync(device, () => _streaming.RunElevatedSetupAsync());
        _log?.LogInformation("Sound output for the TV set to {Device}: {Outcome}", device?.Name ?? "Windows default", outcome);
        return outcome switch
        {
            ElevatedSetupOutcome.Done or ElevatedSetupOutcome.ControllerDriverFailed or ElevatedSetupOutcome.VirtualDisplayFailed => Texts.Get("AudioSaved"),
            ElevatedSetupOutcome.Cancelled => Texts.Get("SetupCancelled"),
            _ => Texts.Get("SetupFailed"),
        };
    }

    /// <summary>Round trip to the TV in milliseconds, or null when it does not answer (asleep, off the network).</summary>
    private static async Task<int?> MeasureLatencyAsync(System.Net.IPAddress address)
    {
        try
        {
            using var ping = new System.Net.NetworkInformation.Ping();
            var reply = await ping.SendPingAsync(address, 1500);
            return reply.Status == System.Net.NetworkInformation.IPStatus.Success ? (int)reply.RoundtripTime : null;
        }
        catch (System.Net.NetworkInformation.PingException)
        {
            return null;
        }
    }

    private async Task<string> RunStreamingActionAsync(StreamingStatus status)
    {
        if (_streaming is null || _installer is null) return "";

        if (status == StreamingStatus.NeedsSetup && !_checkAgainFailed && !_streaming.ServiceStopped && !_streaming.SettingsOutdated && _streaming.GetLogin() is not null)
        {
            // Already configured: "Check again" only re-reads the state, no administrator prompt.
            if (await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(20)))
            {
                await SyncStreamingAppsAsync();
                return Texts.Get("SetUp");
            }
            _checkAgainFailed = true;
            return Texts.Get("StillNotAnswering");
        }
        _checkAgainFailed = false;

        if (status == StreamingStatus.NotInstalled)
        {
            // The guide says what will be installed right above the button that leads here.
            var result = await _installer.InstallAsync(true);
            _log?.LogInformation("Streaming host install result: {Result}", result);
            if (result != InstallResult.Installed)
            {
                return result switch
                {
                    InstallResult.ConsentRequired => Texts.Get("NotInstalledNow"),
                    InstallResult.NoPinnedRelease => Texts.Get("NoRelease"),
                    InstallResult.HashMismatch => Texts.Get("Hash"),
                    InstallResult.DownloadFailed => Texts.Get("Download"),
                    _ => Texts.Get("Installer"),
                };
            }
            _streaming.MarkManaged();
        }
        else if (status == StreamingStatus.NotManaged)
        {
            // The guide says what will be changed right above the button that leads here.
            _streaming.MarkManaged();
        }

        var outcome = await _streaming.RunElevatedSetupAsync();
        _log?.LogInformation("Streaming setup outcome: {Outcome}", outcome);
        var answering = outcome == ElevatedSetupOutcome.Done && await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(45));
        if (answering) await SyncStreamingAppsAsync();
        return outcome switch
        {
            ElevatedSetupOutcome.Done when answering => Texts.Get("SetUp"),
            ElevatedSetupOutcome.Done => Texts.Get("SlowStart"),
            ElevatedSetupOutcome.ControllerDriverFailed => Texts.Get("NoDriver"),
            ElevatedSetupOutcome.VirtualDisplayFailed => Texts.Get("ScreenFailed"),
            ElevatedSetupOutcome.Cancelled => Texts.Get("SetupCancelled"),
            _ => Texts.Get("SetupFailed"),
        };
    }

    private static bool ConfirmAction(string question) =>
        MessageBox.Show(question, "Lynk", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private static string? PickApk()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Android (*.apk)|*.apk", CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static string? PickProgram()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Texts.Get("ChooseGame"),
            Filter = Texts.Get("Filter"),
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static string FormatFingerprint(byte[] fp)
        => string.Join(" ", Convert.ToHexStringLower(fp.AsSpan(0, 8)).Chunk(4).Select(c => new string(c)));

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        // Windows may refuse focus to a background app; this still puts the window above the others.
        _window.Topmost = true;
        _window.Topmost = false;
    }

    private async Task DisposeAgentAsync()
    {
        _advertiser?.Stop();
        var agent = _agent;
        _agent = null;
        if (agent is null) return;
        try
        {
            await agent.StopAsync();
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "Error while stopping companion API");
        }
        await agent.DisposeAsync();
    }

    /// <summary>Texts are built once, so another language needs a new start.</summary>
    private async Task ChangeLanguageAsync(string language)
    {
        if (language == _settings.Language) return;
        _settings = _settings with { Language = language };
        await new JsonSettingsStore(_paths.SettingsFile, _loggerFactory!.CreateLogger<JsonSettingsStore>()).SaveAsync(_settings);
        _restart = true;
        await ExitAsync();
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _scanCts.Cancel();
        _lifecycle.TryApply(new HostEvent.Stopped());
        await DisposeAgentAsync();
        _timer?.Stop();
        _advertiser?.Dispose();
        _certificate?.Dispose();
        _tray?.Dispose();
        _window?.Close();
        _log?.LogInformation("Exited");
        _loggerFactory?.Dispose();
        _serilog?.Dispose();
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        // Only now: the new copy needs the single-instance lock and the API port.
        if (_restart && Environment.ProcessPath is { } program) Process.Start(program)?.Dispose();
        Shutdown();
    }
}
