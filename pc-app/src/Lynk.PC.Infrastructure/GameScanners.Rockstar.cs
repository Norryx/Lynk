using Lynk.PC.Core;
using Microsoft.Win32;

namespace Lynk.PC.Infrastructure;

public static partial class GameScanners
{
    /// <summary>
    /// One Rockstar game from its entry in Windows' uninstall list, or null for the launcher, the SDK and other publishers.
    /// GTA titles have a starter (<c>PlayGTAV.exe</c>) that brings up the launcher; otherwise the program the entry uses
    /// as its icon is started.
    /// </summary>
    public static DiscoveredGame? ParseRockstarEntry(
        string? name, string? publisher, string? uninstall, string? folder, string? icon, Func<string, bool> fileExists)
    {
        if (publisher != "Rockstar Games" || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder)) return null;
        const string marker = "-uninstall=";
        var at = uninstall?.IndexOf(marker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (at < 0) return null;
        var id = uninstall![(at + marker.Length)..].Split(' ')[0];
        if (id.Length == 0 || id.Equals("launcher", StringComparison.OrdinalIgnoreCase)) return null;

        var starter = Path.Combine(folder, "PlayGTAV.exe");
        var exe = fileExists(starter) ? starter : icon?.Split(',')[0].Trim().Trim('"');
        return string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !fileExists(exe)
            ? null
            : new DiscoveredGame("rockstar", id, name, GameKind.Executable, exe);
    }

    public sealed class RockstarScanner : IGameScanner
    {
        private const string Uninstall = @"Microsoft\Windows\CurrentVersion\Uninstall";

        public string Source => "rockstar";

        public GameScanResult Scan()
        {
            using (var launcher = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Rockstar Games\Launcher"))
            {
                if (launcher is null) return new GameScanResult(Source, false, []);
            }

            var found = new List<DiscoveredGame>();
            using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\" + Uninstall);
            foreach (var name in list?.GetSubKeyNames() ?? [])
            {
                using var key = list!.OpenSubKey(name);
                string? Value(string value) => key?.GetValue(value) as string;
                if (ParseRockstarEntry(Value("DisplayName"), Value("Publisher"), Value("UninstallString"), Value("InstallLocation"),
                        Value("DisplayIcon"), File.Exists) is { } game)
                {
                    found.Add(game);
                }
            }
            return new GameScanResult(Source, list is not null, found);
        }
    }
}
