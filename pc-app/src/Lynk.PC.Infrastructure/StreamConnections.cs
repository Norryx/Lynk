using System.Net.NetworkInformation;
using System.Text;

namespace Lynk.PC.Infrastructure;

/// <summary>Notices a TV connecting from the streaming host's log, which is the only place the host reports it.</summary>
public sealed class StreamConnections(Func<string?> sunshineDirectory)
{
    private const string Marker = "CLIENT CONNECTED";
    private const string SessionMarker = "New streaming session started [active sessions: ";

    /// <summary>Video port of the streaming host at its default base port 47989.</summary>
    private const int VideoPort = 47998;

    /// <summary>
    /// True while a stream runs. The host opens this port with its first session and closes it with the last one, also
    /// when a device just disappears, so unlike the log it cannot claim a stream that is long gone.
    /// </summary>
    public static bool PortOpen()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == VideoPort);
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private long? _position;

    /// <summary>
    /// True while the log shows more TVs having connected than disconnected. An unreadable log counts as streaming:
    /// this guards putting the PC to sleep, where refusing is the harmless mistake.
    /// </summary>
    public bool Active()
    {
        if (sunshineDirectory() is not { } directory) return false;
        var path = Path.Combine(directory, "config", "sunshine.log");
        if (!File.Exists(path)) return false;
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var count = 0;
            while (reader.ReadLine() is { } line)
            {
                // A session can end without its "disconnected" line. The next new one states how many there really are.
                var at = line.IndexOf(SessionMarker, StringComparison.Ordinal);
                if (at >= 0 && int.TryParse(line.AsSpan(at + SessionMarker.Length).TrimEnd("]\r "), out var sessions))
                {
                    count = Math.Max(0, sessions - 1); // its own "connected" line follows
                }
                else if (line.Contains(Marker, StringComparison.Ordinal)) count++;
                else if (line.Contains("CLIENT DISCONNECTED", StringComparison.Ordinal)) count = Math.Max(0, count - 1);
            }
            return count > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>True if a connection was logged since the last call. The first call only notes where the log ends.</summary>
    public bool Any()
    {
        if (sunshineDirectory() is not { } directory) return false;
        try
        {
            using var log = new FileStream(Path.Combine(directory, "config", "sunshine.log"), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (_position is not { } from)
            {
                _position = log.Length;
                return false;
            }
            if (log.Length < from) from = 0; // a new log

            log.Position = from;
            var bytes = new byte[log.Length - from];
            log.ReadExactly(bytes);
            var complete = Array.LastIndexOf(bytes, (byte)'\n') + 1; // a line still being written is read next time
            _position = from + complete;
            return Encoding.UTF8.GetString(bytes, 0, complete).Contains(Marker, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
