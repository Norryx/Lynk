using Lynk.PC.Infrastructure;

namespace Lynk.PC.App;

/// <summary>
/// Build-time distribution choices. Sunshine is pinned to one tested release: the installer is
/// downloaded from the project's official GitHub release at install time (it is not bundled or
/// redistributed by Lynk) and is refused unless its SHA-256 matches the value below.
///
/// To update: pick a release, download Sunshine-Windows-AMD64-installer.msi, compute its SHA-256 and
/// compare it with the digest GitHub shows for the asset, re-test, then change all three values.
/// Sunshine is licensed GPL-3.0 (verified on the repository, 2026-12-15). Running its installer as a
/// separate program is not distribution of Sunshine by Lynk; bundling it would be.
/// </summary>
internal static class Distribution
{
    public const string SunshineTag = "v2026.914.233613";

    public static SunshineRelease? PinnedSunshine { get; } = new(
        SunshineTag,
        new Uri($"https://github.com/SunshineStream/Sunshine/releases/download/{SunshineTag}/Sunshine-Windows-AMD64-installer.msi"),
        "1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf");

    /// <summary>
    /// ViGEmBus (BSD-3-Clause, Nefarius Software Solutions), the free virtual controller driver the streaming
    /// host falls back to. The project is retired, so 1.22.0 is its last release. Downloaded from the
    /// author's official GitHub release, not bundled. GitHub shows no digest for this asset: the hash was
    /// computed from the download on 2026-12-16, and that file carried a valid Authenticode signature of
    /// Nefarius Software Solutions e.U.
    /// </summary>
    public static GamepadDriverRelease PinnedGamepadDriver { get; } = new(
        "1.22.0",
        new Uri("https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe"),
        "89220a7865076b342892f98865f3499fb7c4cfd673159e89d352c360fd014c6a");

    /// <summary>
    /// Virtual Display Driver (MIT, github.com/VirtualDrivers/Virtual-Display-Driver), for the screen that exists
    /// only for the TV. The x64 driver-only package, downloaded when the user turns the option on. On 2026-12-17 the
    /// hash of the download equalled GitHub's digest and its .cat and .dll carried a valid signature of SignPath Foundation.
    /// </summary>
    public static VirtualDisplayRelease PinnedVirtualDisplay { get; } = new(
        "26.12.3",
        new Uri("https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip"),
        "9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066");
}
