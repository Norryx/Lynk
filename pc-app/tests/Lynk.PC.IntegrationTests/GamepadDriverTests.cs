using System.Security.Cryptography;
using Lynk.PC.Infrastructure;

namespace Lynk.PC.IntegrationTests;

public sealed class GamepadDriverTests
{
    private static readonly byte[] Payload = [1, 2, 3];

    private sealed class Downloader(byte[]? bytes) : IFileDownloader
    {
        public int Calls;
        public string? Path;

        public Task DownloadAsync(Uri url, string destinationPath, CancellationToken cancellationToken)
        {
            Calls++;
            Path = destinationPath;
            if (bytes is null) throw new HttpRequestException("offline");
            return File.WriteAllBytesAsync(destinationPath, bytes, cancellationToken);
        }
    }

    private sealed class Runner(int exit) : IInstallerRunner
    {
        public int Calls;
        public bool WritableWhileRunning;

        public Task<int> RunElevatedAsync(string installerPath, CancellationToken cancellationToken)
        {
            Calls++;
            try { File.WriteAllBytes(installerPath, [9]); WritableWhileRunning = true; }
            catch (IOException) { }
            return Task.FromResult(exit);
        }
    }

    private static GamepadDriverRelease Release(string? hash = null) =>
        new("1.0", new Uri("https://example.invalid/d.exe"), hash ?? Convert.ToHexStringLower(SHA256.HashData(Payload)));

    [Fact]
    public async Task An_installed_driver_is_left_alone()
    {
        var downloader = new Downloader(Payload);
        var runner = new Runner(0);

        Assert.True(await new GamepadDriverInstaller(Release(), downloader, runner, () => true).EnsureInstalledAsync());
        Assert.Equal(0, downloader.Calls);
        Assert.Equal(0, runner.Calls);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3010, true)]
    [InlineData(1603, false)]
    public async Task The_installer_exit_code_decides_and_the_file_is_locked_and_removed(int exit, bool expected)
    {
        var downloader = new Downloader(Payload);
        var runner = new Runner(exit);

        Assert.Equal(expected, await new GamepadDriverInstaller(Release(), downloader, runner, () => false).EnsureInstalledAsync());
        Assert.False(runner.WritableWhileRunning);
        Assert.False(File.Exists(downloader.Path));
    }

    [Fact]
    public async Task A_wrong_hash_or_a_failed_download_runs_nothing()
    {
        var runner = new Runner(0);

        Assert.False(await new GamepadDriverInstaller(Release(new string('0', 64)), new Downloader(Payload), runner, () => false).EnsureInstalledAsync());
        Assert.False(await new GamepadDriverInstaller(Release(), new Downloader(null), runner, () => false).EnsureInstalledAsync());
        Assert.Equal(0, runner.Calls);
    }
}
