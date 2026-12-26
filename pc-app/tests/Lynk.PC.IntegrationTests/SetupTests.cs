using System.Security.Cryptography;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public class SetupTests
{
    private static readonly SunshineStatus Missing = new(false, null, null, null);
    private static readonly SunshineStatus Present = new(true, "2025.1", "C:\\Sunshine", "Running");
    private static readonly byte[] Payload = [1, 2, 3, 4, 5];
    private static readonly string PayloadHash = Convert.ToHexStringLower(SHA256.HashData(Payload));

    private sealed class FakeDownloader(byte[]? bytes) : IFileDownloader
    {
        public int Calls;
        public Task DownloadAsync(Uri url, string destinationPath, CancellationToken ct)
        {
            Calls++;
            if (bytes is null) throw new HttpRequestException("offline");
            return File.WriteAllBytesAsync(destinationPath, bytes, ct);
        }
    }

    private sealed class FakeRunner(int exit) : IInstallerRunner
    {
        public int Calls;
        public string? Path;
        public Task<int> RunElevatedAsync(string path, CancellationToken ct) { Calls++; Path = path; return Task.FromResult(exit); }
    }

    private static SunshineRelease Release(string? hash = null) => new("1.0", new Uri("https://example.invalid/s.exe"), hash ?? PayloadHash);

    [Fact]
    public async Task Without_consent_nothing_is_downloaded_or_run()
    {
        var dl = new FakeDownloader(Payload); var run = new FakeRunner(0);
        var result = await new SunshineInstaller(Release(), dl, run, () => Missing).InstallAsync(false);
        Assert.Equal(InstallResult.ConsentRequired, result);
        Assert.Equal(0, dl.Calls); Assert.Equal(0, run.Calls);
    }

    [Fact]
    public async Task Without_a_pinned_release_the_install_is_unavailable()
    {
        var dl = new FakeDownloader(Payload);
        var installer = new SunshineInstaller(null, dl, new FakeRunner(0), () => Missing);
        Assert.False(installer.IsConfigured);
        Assert.Equal(InstallResult.NoPinnedRelease, await installer.InstallAsync(true));
        Assert.Equal(0, dl.Calls);
    }

    [Fact]
    public async Task An_existing_installation_is_never_replaced()
    {
        var dl = new FakeDownloader(Payload); var run = new FakeRunner(0);
        Assert.Equal(InstallResult.AlreadyInstalled, await new SunshineInstaller(Release(), dl, run, () => Present).InstallAsync(true));
        Assert.Equal(0, dl.Calls); Assert.Equal(0, run.Calls);
    }

    [Fact]
    public async Task Hash_mismatch_blocks_execution_and_removes_the_file()
    {
        var run = new FakeRunner(0);
        var result = await new SunshineInstaller(Release(new string('0', 64)), new FakeDownloader(Payload), run, () => Missing).InstallAsync(true);
        Assert.Equal(InstallResult.HashMismatch, result);
        Assert.Equal(0, run.Calls);
    }

    [Fact]
    public async Task Download_failure_is_reported()
        => Assert.Equal(InstallResult.DownloadFailed,
            await new SunshineInstaller(Release(), new FakeDownloader(null), new FakeRunner(0), () => Missing).InstallAsync(true));

    [Fact]
    public async Task Verified_download_runs_elevated_and_the_file_is_cleaned_up()
    {
        var run = new FakeRunner(0);
        var result = await new SunshineInstaller(Release(), new FakeDownloader(Payload), run, () => Missing).InstallAsync(true);
        Assert.Equal(InstallResult.Installed, result);
        Assert.Equal(1, run.Calls);
        Assert.False(File.Exists(run.Path));
    }

    [Fact]
    public async Task Failing_installer_is_reported()
        => Assert.Equal(InstallResult.InstallerFailed,
            await new SunshineInstaller(Release(), new FakeDownloader(Payload), new FakeRunner(1), () => Missing).InstallAsync(true));

    [Fact]
    public void Detector_reports_not_installed_for_an_empty_location()
        => Assert.False(SunshineDetector.Detect([Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N"))]).Installed);

    private static SystemFacts Facts(int build = 26100, string[]? gpus = null, string[]? ips = null, SunshineStatus? s = null)
        => new(build, gpus ?? ["NVIDIA GeForce RTX 4070"], ips ?? ["192.168.1.10"], s ?? Present);

    [Fact]
    public void Healthy_pc_has_no_warnings()
        => Assert.All(CompatibilityReport.Evaluate(Facts()), c => Assert.Equal(CheckStatus.Ok, c.Status));

    [Fact]
    public void Old_windows_is_a_problem()
        => Assert.Equal(CheckStatus.Problem, CompatibilityReport.Evaluate(Facts(build: 18000)).Single(c => c.Id == "windows").Status);

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", "NVIDIA NVENC")]
    [InlineData("AMD Radeon RX 7800", "AMD AMF")]
    [InlineData("Intel(R) UHD Graphics", "Intel Quick Sync")]
    [InlineData("Microsoft Basic Display Adapter", null)]
    public void Encoder_is_recognised_from_the_adapter_name(string gpu, string? expected)
        => Assert.Equal(expected, CompatibilityReport.Encoder(gpu));

    [Fact]
    public void Unknown_gpu_and_missing_network_and_sunshine_are_flagged()
    {
        var checks = CompatibilityReport.Evaluate(Facts(gpus: ["Basic"], ips: [], s: Missing));
        Assert.Equal(CheckStatus.Warning, checks.Single(c => c.Id == "gpu").Status);
        Assert.Equal(CheckStatus.Problem, checks.Single(c => c.Id == "network").Status);
        Assert.Equal(CheckStatus.Warning, checks.Single(c => c.Id == "sunshine").Status);
    }

    [Fact]
    public void A_stopped_streaming_service_is_a_warning_and_a_running_one_is_not()
    {
        var stopped = new SunshineStatus(true, "1", "C:\\Sunshine", "Stopped");
        Assert.Equal(CheckStatus.Warning, CompatibilityReport.Evaluate(Facts(s: stopped)).Single(c => c.Id == "sunshine").Status);
        Assert.Equal(CheckStatus.Ok, CompatibilityReport.Evaluate(Facts(s: stopped with { ServiceState = "Running" })).Single(c => c.Id == "sunshine").Status);
    }

    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("192.168.1.1", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("169.254.1.1", false)]
    public void Private_address_detection(string ip, bool expected)
        => Assert.Equal(expected, NetworkInfo.IsPrivate(System.Net.IPAddress.Parse(ip)));

    [Fact]
    public void Msi_installers_run_through_msiexec_elevated_and_exes_run_directly()
    {
        var msi = ElevatedProcessRunner.BuildStartInfo(@"C:\Temp\a b\x.MSI");
        Assert.Equal("msiexec.exe", msi.FileName);
        Assert.Equal("\"C:\\Temp\\a b\\x.MSI\"".Insert(0, "/i ") + " /passive /norestart", msi.Arguments);
        Assert.Equal("runas", msi.Verb);

        var exe = ElevatedProcessRunner.BuildStartInfo(@"C:\Temp\x.exe");
        Assert.Equal(@"C:\Temp\x.exe", exe.FileName);
        Assert.Equal("runas", exe.Verb);
    }

    [Theory]
    [InlineData(0, InstallResult.Installed)]
    [InlineData(3010, InstallResult.Installed)]
    [InlineData(1603, InstallResult.InstallerFailed)]
    public async Task Installer_exit_codes_map_to_results(int exit, InstallResult expected)
    {
        var dl = new FakeDownloader(Payload);
        var result = await new SunshineInstaller(Release(), dl, new FakeRunner(exit), () => Missing).InstallAsync(true);
        Assert.Equal(expected, result);
    }
}
