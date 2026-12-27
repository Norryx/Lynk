using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.App;

public sealed record FoundTv(string Address, string Label);

/// <summary>"Add a device": find an Android TV, phone or tablet on the network and put Lynk on it.</summary>
public sealed partial class AddDeviceViewModel(
    string lynkRoot,
    AndroidApps bundled,
    Func<string?> pickApk,
    Func<string, bool> confirm,
    Action<string> openLink,
    ILogger? logger = null) : ObservableObject
{
    private AndroidApps _apps = bundled;
    private bool _missingIsTv;

    public ObservableCollection<FoundTv> Found { get; } = [];
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTools), nameof(OnUnlock), nameof(OnDebugging), nameof(OnCode), nameof(CanGoBack), nameof(CanGoNext))]
    private bool _needsTools;

    /// <summary>1 unlock developer options, 2 turn on debugging, 3 type in the code and install.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OnUnlock), nameof(OnDebugging), nameof(OnCode), nameof(CanGoBack), nameof(CanGoNext), nameof(PageText))]
    private int _page = 1;

    public const int LastPage = 3;
    public bool HasTools => !NeedsTools;
    public bool OnUnlock => !NeedsTools && Page == 1;
    public bool OnDebugging => !NeedsTools && Page == 2;
    public bool OnCode => !NeedsTools && Page == LastPage;
    public bool CanGoBack => !NeedsTools && Page > 1;
    public bool CanGoNext => !NeedsTools && Page < LastPage;
    public string PageText => Texts.Get("AddPage", Page, LastPage);

    [RelayCommand]
    private void Back()
    {
        if (CanGoBack) Page--;
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (!CanGoNext) return;
        Page++;
        // The device announces itself only once debugging is on, so there is no point in looking earlier.
        if (OnCode) await SearchAsync();
    }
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
        AdbTool.Find(lynkRoot) is { } adb ? new TvInstaller(new AdbProcessRunner(adb), logger: logger) : null;

    [RelayCommand]
    private void Toggle()
    {
        IsOpen = !IsOpen;
        if (!IsOpen) return;
        Page = 1;
        Message = "";
        NeedsTools = AdbTool.Find(lynkRoot) is null;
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
    }

    [RelayCommand]
    private void OpenLicense() => openLink(AdbTool.LicenseAddress);

    [RelayCommand]
    private void ChooseApk()
    {
        if (pickApk() is not { } chosen) return;
        _apps = _missingIsTv ? _apps with { Tv = chosen } : _apps with { Phone = chosen };
        NeedsApk = false;
        Message = "";
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (IsBusy || Installer() is not { } installer) return;
        await RunAsync(async () =>
        {
            var progress = new Progress<string>(step => Message = Texts.Get("AddStep_" + step));
            var outcome = await installer.InstallAsync(Address, Code, _apps, progress);
            // Progress reports are posted, so let them arrive before the result replaces them.
            await Task.Yield();
            Message = Texts.Get("AddResult_" + outcome.Result);
            if (outcome.Detail.Length > 0) Message += Environment.NewLine + outcome.Detail;
            // Which app is missing is known only now, once the device has said what it is.
            NeedsApk = outcome.Result is TvInstallResult.NoTvApp or TvInstallResult.NoPhoneApp;
            _missingIsTv = outcome.Result == TvInstallResult.NoTvApp;
            // The device accepts a code once and its port only pairs, so neither may be sent again after pairing.
            if (Code.Length > 0 && outcome.Result is not (TvInstallResult.InvalidAddress or TvInstallResult.InvalidCode
                or TvInstallResult.PairingPortNeeded or TvInstallResult.PairingFailed))
            {
                Code = "";
                Address = Address.Split(':')[0].Trim();
            }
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
