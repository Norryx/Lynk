using System.Text;

namespace Lynk.PC.Infrastructure;

/// <summary>Notices a TV connecting from the streaming host's log, which is the only place the host reports it.</summary>
public sealed class StreamConnections(Func<string?> sunshineDirectory)
{
    private const string Marker = "CLIENT CONNECTED";

    private long? _position;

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
