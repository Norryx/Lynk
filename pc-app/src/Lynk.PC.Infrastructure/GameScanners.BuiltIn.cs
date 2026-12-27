using Lynk.PC.Core;

namespace Lynk.PC.Infrastructure;

public static partial class GameScanners
{
    /// <summary>What Lynk offers besides games: Steam's screen for the couch, where Steam is installed, and the desktop.</summary>
    public sealed class BuiltInScanner(string? steamRoot = null) : IGameScanner
    {
        public const string OpenBigPicture = "steam://open/bigpicture";
        public const string CloseBigPicture = "steam://close/bigpicture";

        /// <summary>
        /// Must differ from "Steam Big Picture": the streaming host ships an entry of that name, devices look entries up by
        /// name, and ending the host's own one waits for steam.exe to exit, which blocks all streaming while Steam runs.
        /// </summary>
        public const string BigPictureTitle = "Big Picture (Steam)";

        public string Source => GameEntry.BuiltInSource;

        public GameScanResult Scan()
        {
            var found = new List<DiscoveredGame>();
            if ((steamRoot ?? SteamScanner.FindRoot()) is { } root && File.Exists(Path.Combine(root, "steam.exe")))
            {
                found.Add(new DiscoveredGame(Source, GameEntry.BigPictureId, BigPictureTitle, GameKind.Uri, OpenBigPicture));
            }
            found.Add(new DiscoveredGame(Source, GameEntry.DesktopId, Texts.Get("DesktopTitle"), GameKind.Desktop, ""));
            return new GameScanResult(Source, true, found);
        }
    }
}
