using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

public sealed record SetupStepItem(int Number, string Title, bool Done, bool Current);

/// <summary>The guide shown after installing: one step at a time, each with one thing to do.</summary>
public sealed partial class MainViewModel
{
    private bool _setupDone;
    private bool _evaluated;

    [ObservableProperty] private SetupStep _currentStep = SetupStep.Streaming;

    partial void OnCurrentStepChanged(SetupStep value) => RefreshSetup();

    public ObservableCollection<SetupStepItem> SetupSteps { get; } = [];
    public ObservableCollection<DeviceItem> SizeOffers { get; } = [];

    private SetupStep NeededStep => SetupGuide.Needed(HasStreamingAdmin, Devices.Count);

    public bool OnStreamingStep => CurrentStep == SetupStep.Streaming;
    public bool OnDeviceStep => CurrentStep == SetupStep.Device;
    public bool OnFinishStep => CurrentStep == SetupStep.Finish;
    public bool CanGoBack => CurrentStep != SetupStep.Streaming;
    public bool CanGoNext => SetupGuide.CanLeave(CurrentStep, HasStreamingAdmin);
    public bool IsSkipping => OnDeviceStep && HasNoDevices;
    public string SetupNextText => Texts.Get(OnFinishStep ? "SetupFinish" : IsSkipping ? "SetupLater" : "SetupNext");
    public string SetupDeviceText => HasNoDevices ? Texts.Get("Setup2Text", DisplayName) : Texts.Get("Setup2Done");

    /// <summary>The overview offers the guide until it is finished, and again when streaming stops working.</summary>
    public bool NeedsSetup => _evaluated && (!_setupDone || !HasStreamingAdmin);

    /// <summary>Pressing the button is the consent, so the text says everything that will be changed.</summary>
    public string SetupStreamingText => !_evaluated ? StreamingText : _streamingStatus switch
    {
        StreamingStatus.NotInstalled => Texts.Get("Setup1Install"),
        StreamingStatus.NotManaged => Texts.Get("Setup1Manage"),
        _ => StreamingText,
    };

    private void RefreshSetup()
    {
        SetupSteps.Clear();
        SetupSteps.Add(new(1, Texts.Get("Setup1Short"), HasStreamingAdmin, OnStreamingStep));
        SetupSteps.Add(new(2, Texts.Get("Setup2Short"), !HasNoDevices, OnDeviceStep));
        SetupSteps.Add(new(3, Texts.Get("Setup3Short"), _setupDone, OnFinishStep));
        SizeOffers.Clear();
        foreach (var device in Devices.Where(d => d.HasSizeOffer)) SizeOffers.Add(device);
        foreach (var name in (string[])[nameof(OnStreamingStep), nameof(OnDeviceStep), nameof(OnFinishStep), nameof(CanGoBack),
                     nameof(CanGoNext), nameof(IsSkipping), nameof(SetupNextText), nameof(SetupDeviceText), nameof(NeedsSetup), nameof(SetupStreamingText)])
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>After the first look at the PC: starts at the step that is missing, or skips the guide on a PC set up earlier.</summary>
    private async Task PlaceSetupAsync()
    {
        var first = !_evaluated;
        _evaluated = true;
        if (first)
        {
            CurrentStep = NeededStep;
            if (!_setupDone && NeededStep == SetupStep.Finish)
            {
                await SaveSetupDoneAsync();
                if (SelectedPage == SetupPageIndex) SelectedPage = OverviewPage;
            }
        }
        RefreshSetup();
    }

    private async Task<bool> SaveSetupDoneAsync()
    {
        try
        {
            if (_s.FinishSetup is { } save) await save();
            _setupDone = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PowerMessage = Texts.Get("SettingFailed", ex.Message);
            return false;
        }
    }

    /// <summary>A pairing request is shown on the guide as well, so it does not pull the user out of it.</summary>
    public void ShowRequests() => SelectedPage = _setupDone ? OverviewPage : SetupPageIndex;

    [RelayCommand]
    private void OpenSetup()
    {
        CurrentStep = NeededStep;
        SelectedPage = SetupPageIndex;
    }

    [RelayCommand]
    private void SetupBack()
    {
        if (CanGoBack) CurrentStep--;
    }

    [RelayCommand]
    private async Task SetupNextAsync()
    {
        if (!CanGoNext) return;
        if (!OnFinishStep) { CurrentStep++; return; }
        if (!await SaveSetupDoneAsync()) return;
        RefreshSetup();
        SelectedPage = OverviewPage;
    }
}
