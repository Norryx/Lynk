using System.Diagnostics;

namespace Lynk.PC.Infrastructure;

public sealed record AudioDevice(string Id, string Name);

/// <summary>Lists the playback devices the streaming host can capture, using the tool that ships with it.</summary>
public static class AudioDevices
{
    public static string ToolPath(string sunshineDirectory) => Path.Combine(sunshineDirectory, "tools", "audio-info.exe");

    /// <summary>Reads the tool's output: blocks starting "Device ID" and "Device name". Disabled or unplugged devices are skipped.</summary>
    public static IReadOnlyList<AudioDevice> Parse(string output)
    {
        var devices = new List<AudioDevice>();
        string? id = null, name = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            switch (key)
            {
                case "Device ID": id = value; name = null; break;
                case "Device name": name = value; break;
                case "Device state":
                    if (id is not null && name is not null && value == "Active") devices.Add(new AudioDevice(id, name));
                    id = null;
                    break;
            }
        }
        return devices;
    }

    public static async Task<IReadOnlyList<AudioDevice>> ListAsync(string? sunshineDirectory, CancellationToken ct = default)
    {
        if (sunshineDirectory is null || !File.Exists(ToolPath(sunshineDirectory))) return [];
        try
        {
            using var process = Process.Start(new ProcessStartInfo(ToolPath(sunshineDirectory))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            });
            if (process is null) return [];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var text = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return Parse(text);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or OperationCanceledException)
        {
            return [];
        }
    }
}
