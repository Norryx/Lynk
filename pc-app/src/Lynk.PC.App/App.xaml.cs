using System.Diagnostics;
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
    private readonly HostLifecycleManager _lifecycle = new();
    private WebApplication? _agent;
    private X509Certificate2? _certificate;
    private PairingService? _pairing;
    private StreamingHost? _streaming;
    private IStreamPairing? _streamPairing;
    private readonly GameScanners.SteamGameFiles _steamFiles = new();
    private GameStopper? _stopper;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains(StreamingHost.ElevatedArgument))
        {
            // Elevated copy started by the normal app: do the one administrator step and exit, no window.
            var driver = new GamepadDriverInstaller(Distribution.PinnedGamepadDriver, new HttpFileDownloader(new HttpClient()),
                new GamepadDriverRunner(), GamepadDriverDetector.IsInstalled);
            var code = await new StreamingHost(_paths, () => SunshineDetector.Detect(), gamepadDriver: driver).ElevatedMainAsync();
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
                ? "No private network address was found. Connect this PC to your home network."
                : string.Join(Environment.NewLine, lan.Select(a => $"{a.Address}:{ApiDefaults.Port}  ({a.InterfaceName})"))
                  + Environment.NewLine + "Identity: " + FormatFingerprint(fingerprint);

            _installer = new SunshineInstaller(Distribution.PinnedSunshine, new HttpFileDownloader(new HttpClient()),
                new ElevatedProcessRunner(), () => SunshineDetector.Detect(), _loggerFactory.CreateLogger<SunshineInstaller>());
            _streaming = new StreamingHost(_paths, () => SunshineDetector.Detect(), _loggerFactory.CreateLogger<StreamingHost>());
            _streamPairing = new StreamPairingBridge(() => _streaming.CreateClient(), logger: _loggerFactory.CreateLogger<StreamPairingBridge>());

            var services = new MainViewModelServices(_pairing, _devices, ExportDiagnosticsAsync, StartAgentAsync,
                () => Task.Run<IReadOnlyList<CompatibilityCheck>>(() => CompatibilityReport.Evaluate(CompatibilityReport.Gather())),
                () => _streaming.EvaluateAsync(), RunStreamingActionAsync, TimeProvider.System, _games, PickProgram,
                () => _streaming.GetLogin(),
                () => Process.Start(new ProcessStartInfo(StreamingHost.AdminAddress) { UseShellExecute = true }),
                text => Clipboard.SetText(text),
                UnpairStreamingDeviceAsync, ScanGamesAsync,
                () => Task.Run(() => _streaming.GetLinkSpeed()), ApplyLinkSpeedAsync);
            _viewModel = new MainViewModel(_settings, _version, details, services);
            _pairing.PendingChanged += (_, _) => Dispatcher.BeginInvoke(() => _viewModel.RefreshPending());
            _devices.Changed += (_, _) => Dispatcher.BeginInvoke(() => _viewModel.RefreshDevices());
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
            _window.Show();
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
            MessageBox.Show($"Lynk could not start.\n\n{ex.Message}", "Lynk",
                MessageBoxButton.OK, MessageBoxImage.Error);
            await ExitAsync();
        }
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
                    new DeviceAuthenticator(_devices!), _games!, _steamFiles, _steamFiles,
                    _stopper ??= new GameStopper(_steamFiles, new WindowsProcessControl(), logger: _loggerFactory!.CreateLogger<GameStopper>(),
                        windows: new WindowsWindowControl()), _launches!, _streamPairing!, IPAddress.Any, ApiDefaults.Port,
                    local => NetworkInfo.WakeTargetFor(local)),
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
                $"The companion API could not start on port {ApiDefaults.Port}. Another program may be using it."));
        }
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

    /// <summary>Whatever the Setup tab's single button means right now: install, take over, or finish setup.</summary>
    private async Task<string> ApplyLinkSpeedAsync(int mbps)
    {
        if (_streaming is null) return "";
        var consent = MessageBox.Show(
            "Changing the network speed restarts the streaming host. A running stream will end. Windows will ask for administrator approval. Continue?",
            "Network speed to the TV", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (!consent) return "Nothing was changed.";

        var outcome = await _streaming.ApplyLinkSpeedAsync(mbps, () => _streaming.RunElevatedSetupAsync());
        _log?.LogInformation("Link speed {Mbps} Mbps: {Outcome}", mbps, outcome);
        if (outcome == ElevatedSetupOutcome.Cancelled) return "Administrator approval was declined. Nothing was changed.";
        if (outcome == ElevatedSetupOutcome.Failed) return "The speed could not be changed. Export diagnostics for details.";
        return await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(60))
            ? "The network speed was changed."
            : "The speed was saved. The streaming host is still starting; check again in a moment.";
    }

    private async Task<string> RunStreamingActionAsync(StreamingStatus status)
    {
        if (_streaming is null || _installer is null) return "";

        if (status == StreamingStatus.NeedsSetup && !_checkAgainFailed && !_streaming.SettingsOutdated && _streaming.GetLogin() is not null)
        {
            // Already configured: "Check again" only re-reads the state, no administrator prompt.
            if (await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(20)))
            {
                await SyncStreamingAppsAsync();
                return "Streaming is set up.";
            }
            _checkAgainFailed = true;
            return "Still not answering. Choose the button again to repeat setup.";
        }
        _checkAgainFailed = false;

        if (status == StreamingStatus.NotInstalled)
        {
            var consent = MessageBox.Show(
                "Lynk will download the streaming component and a controller driver, check them, and install them. Windows will ask for administrator approval, once for the install and once to finish setup. Continue?",
                "Set up streaming", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            var result = await _installer.InstallAsync(consent);
            _log?.LogInformation("Streaming host install result: {Result}", result);
            if (result != InstallResult.Installed)
            {
                return result switch
                {
                    InstallResult.ConsentRequired => "Nothing was installed.",
                    InstallResult.NoPinnedRelease => "Automatic install is not available in this build.",
                    InstallResult.HashMismatch => "The download did not match the expected checksum and was discarded.",
                    InstallResult.DownloadFailed => "The download failed. Check your internet connection and try again.",
                    _ => "The installer did not finish. Try again.",
                };
            }
            _streaming.MarkManaged();
        }
        else if (status == StreamingStatus.NotManaged)
        {
            var consent = MessageBox.Show(
                "A streaming host is already installed on this PC. To manage it, Lynk will set its sign-in account, limit its settings page to this PC and install a controller driver if there is none. Programs you added to it stay as they are. Continue?",
                "Let Lynk manage it", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            if (!consent) return "Nothing was changed.";
            _streaming.MarkManaged();
        }

        var outcome = await _streaming.RunElevatedSetupAsync();
        _log?.LogInformation("Streaming setup outcome: {Outcome}", outcome);
        var answering = outcome == ElevatedSetupOutcome.Done && await _streaming.WaitUntilReadyAsync(TimeSpan.FromSeconds(45));
        if (answering) await SyncStreamingAppsAsync();
        return outcome switch
        {
            ElevatedSetupOutcome.Done when answering => "Streaming is set up.",
            ElevatedSetupOutcome.Done => "Setup finished, but the streaming host is slow to start. Choose Check again in a moment.",
            ElevatedSetupOutcome.ControllerDriverFailed => "Streaming is set up, but the controller driver could not be installed, so a gamepad will not work in games. Check your internet connection and choose Apply update.",
            ElevatedSetupOutcome.Cancelled => "Setup was cancelled. Choose Finish setup when you are ready.",
            _ => "Setup did not finish. Export diagnostics from the About tab if this keeps happening.",
        };
    }

    private static string? PickProgram()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a game",
            Filter = "Programs and shortcuts (*.exe;*.lnk)|*.exe;*.lnk",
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
        Shutdown();
    }
}
