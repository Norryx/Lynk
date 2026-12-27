namespace Lynk.PC.Core;

public enum SetupStep { Streaming = 1, Device = 2, Finish = 3 }

/// <summary>Which step of the setup guide the user needs.</summary>
public static class SetupGuide
{
    public static SetupStep Needed(bool streamingReady, int pairedDevices)
        => !streamingReady ? SetupStep.Streaming : pairedDevices == 0 ? SetupStep.Device : SetupStep.Finish;

    /// <summary>Nothing later works without streaming; a device can be added another time.</summary>
    public static bool CanLeave(SetupStep step, bool streamingReady) => step != SetupStep.Streaming || streamingReady;
}
