using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

public sealed record FoundTv(string Address, string Label);

/// <summary>"Add a device": find a TV on the network and put the Lynk TV app on it.</summary>
public sealed partial class AddDeviceViewModel(
    string lynkRoot,
    string bundledApk,
    Func<string?> pickApk,
    Func<string, bool> confirm,
    Action<string> openLink) : ObservableObject
{
    private string _apk = bundledApk;

    public ObservableCollection<FoundTv> Found { get; } = [];
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _needsTools;
    [ObservableProperty] private bool _needsApk;
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private FoundTv? _selected;

    partial void OnSelectedChanged(FoundTv? value)
    {
        if (value is not null) Address = value.Address;
    }

    private TvInstaller? Installer() =>
        AdbTool.Find(lynkRoot) is { } adb ? new TvInstaller(new AdbProcessRunner(adb)) : null;

    [RelayCommand]
    private async Task ToggleAsync()
    {
        IsOpen = !IsOpen;
        if (!IsOpen) return;
        NeedsTools = AdbTool.Find(lynkRoot) is null;
        NeedsApk = !File.Exists(_apk);
        if (!NeedsTools) await SearchAsync();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (IsBusy || Installer() is not { } installer) return;
        await RunAsync(async () =>
        {
            Message = Texts.Get("AddSearching");
            var found = await installer.FindAsync();
            Found.Clear();
            foreach (var tv in found)
            {
                var label = tv.PairingPort is null ? tv.Address : $"{tv.Address} - {Texts.Get("AddWantsCode")}";
                Found.Add(new FoundTv(tv.Address, label));
            }
            if (found.Count == 1) Selected = Found[0];
            Message = found.Count == 0 ? Texts.Get("AddNothingFound") : "";
        });
    }

    [RelayCommand]
    private async Task DownloadToolsAsync()
    {
        if (IsBusy || !confirm(Texts.Get("AddToolsConfirm", AdbTool.LicenseAddress))) return;
        await RunAsync(async () =>
        {
            Message = Texts.Get("AddDownloading");
            using var http = new HttpClient();
            await AdbTool.DownloadAsync(lynkRoot, http);
            NeedsTools = AdbTool.Find(lynkRoot) is null;
            Message = "";
        });
        if (!NeedsTools) await SearchAsync();
    }

    [RelayCommand]
    private void OpenLicense() => openLink(AdbTool.LicenseAddress);

    [RelayCommand]
    private void ChooseApk()
    {
        if (pickApk() is not { } chosen) return;
        _apk = chosen;
        NeedsApk = false;
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (IsBusy || Installer() is not { } installer) return;
        if (!File.Exists(_apk))
        {
            NeedsApk = true;
            Message = Texts.Get("AddNoApk");
            return;
        }
        await RunAsync(async () =>
        {
            var progress = new Progress<string>(step => Message = Texts.Get("AddStep_" + step));
            var outcome = await installer.InstallAsync(Address, Code, _apk, progress);
            // Progress reports are posted, so let them arrive before the result replaces them.
            await Task.Yield();
            Message = Texts.Get("AddResult_" + outcome.Result);
            if (outcome.Detail.Length > 0) Message += Environment.NewLine + outcome.Detail;
            if (outcome.Result is TvInstallResult.Installed or TvInstallResult.InstalledNotStarted) Code = "";
        });
    }

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException
            or InvalidDataException or TaskCanceledException)
        {
            Message = Texts.Get("AddFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
