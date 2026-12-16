using System.Net;

namespace Lynk.PC.Core;

public enum StreamPairingOutcome
{
    /// <summary>The streaming host accepted the PIN; the TV may now stream.</summary>
    Paired,

    /// <summary>The streaming host is missing, not set up or not answering.</summary>
    Unavailable,

    /// <summary>The TV never asked the streaming host to pair within the waiting time.</summary>
    NoPairingRequest,

    /// <summary>The streaming host refused the PIN (wrong PIN or the TV gave up).</summary>
    PinRefused,

    /// <summary>Another pairing is already in progress.</summary>
    Busy,
}

/// <summary>
/// Completes the streaming pairing of an already Lynk-paired TV: the TV shows a PIN to nobody; it sends it here and
/// the PC confirms it with the streaming host, so the user never types a PIN.
/// </summary>
public interface IStreamPairing
{
    /// <param name="device">The authenticated TV. Its id names the streaming host's client entry.</param>
    /// <param name="pin">Four digits, already validated by <see cref="StreamPairingPin.IsValid"/>.</param>
    /// <param name="tvAddress">The TV's address as seen on the connection, never taken from the request.</param>
    Task<StreamPairingOutcome> PairAsync(PairedDevice device, string pin, IPAddress tvAddress, CancellationToken ct);

    /// <summary>Removes the streaming host's trust in this TV (used when the TV is revoked). True if nothing is left to remove.</summary>
    Task<bool> UnpairAsync(string deviceId, CancellationToken ct);
}

public static class StreamPairingPin
{
    public static bool IsValid(string? pin) => pin is { Length: 4 } && pin.All(c => c is >= '0' and <= '9');

    /// <summary>
    /// The name the streaming host stores for this TV. It is derived from the Lynk device id, not the display name,
    /// so two TVs called "Bedroom TV" cannot be confused and stale entries of one TV can be found again.
    /// </summary>
    public static string ClientName(string deviceId) => "Lynk-" + deviceId;
}
