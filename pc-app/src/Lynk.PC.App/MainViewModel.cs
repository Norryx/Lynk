using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;

namespace Lynk.PC.App;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly Func<Task<string>> _exportDiagnostics;
    private readonly Func<Task> _retry;

    public MainViewModel(AppSettings settings, AppVersionInfo version, string apiEndpoint,
        Func<Task<string>> exportDiagnostics, Func<Task> retry)
    {
        DisplayName = settings.DisplayName;
        Version = version.InformationalVersion;
        ApiEndpoint = apiEndpoint;
        _exportDiagnostics = exportDiagnostics;
        _retry = retry;
        Apply(HostStatusSnapshot.Initial);
    }

    public string DisplayName { get; }
    public string Version { get; }
    public string ApiEndpoint { get; }

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _lastExportMessage = "";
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

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync() => _retry();

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        try
        {
            var path = await _exportDiagnostics();
            LastExportMessage = $"Diagnostics saved to {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastExportMessage = $"Could not export diagnostics: {ex.Message}";
        }
    }
}
