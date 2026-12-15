using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

/// <summary>
/// Build-time distribution choices. <see cref="PinnedSunshine"/> stays null until a release has
/// been pinned with a verified SHA-256 and the Sunshine redistribution decision in
/// docs/phase0.md is closed. While null, the app only detects Sunshine and never installs it.
/// </summary>
internal static class Distribution
{
    public static SunshineRelease? PinnedSunshine => null;
}
