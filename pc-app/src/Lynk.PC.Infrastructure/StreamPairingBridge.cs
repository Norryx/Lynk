using System.Net;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// Completes the streaming host's pairing for a TV that is already paired with Lynk. The TV starts its side of the
/// streaming pairing and sends the PIN it generated here; the PC waits until the host lists that TV's pending pairing
/// (matched by the connection's address), removes stale entries of the same TV, and submits the PIN.
/// </summary>
public sealed class StreamPairingBridge(
    Func<SunshineClient?> createClient,
    TimeSpan? waitForRequest = null,
    TimeSpan? pollPause = null,
    ILogger? logger = null) : IStreamPairing
{
    // The TV's first pairing call spent 12 s generating its key before it reached the host, so the wait has to be generous.
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(40);

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<StreamPairingOutcome> PairAsync(PairedDevice device, string pin, IPAddress tvAddress, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false)) return StreamPairingOutcome.Busy;
        try
        {
            using var client = createClient();
            if (client is null || !await client.CheckAsync(ct).ConfigureAwait(false)) return StreamPairingOutcome.Unavailable;

            var name = StreamPairingPin.ClientName(device.Id);
            // Stale entries first: pairing the same TV identity twice leaves two entries and the host then rejects it.
            if (!await client.UnpairByNameAsync(name, ct).ConfigureAwait(false))
            {
                logger?.LogWarning("Could not remove the old streaming entry of a TV before pairing it again");
                return StreamPairingOutcome.Unavailable;
            }

            var address = tvAddress.IsIPv4MappedToIPv6 ? tvAddress.MapToIPv4().ToString() : tvAddress.ToString();
            var deadline = DateTime.UtcNow + (waitForRequest ?? DefaultWait);
            SunshineClient.PendingPairing? match = null;
            while (true)
            {
                var pending = await client.GetPendingPairingsAsync(ct).ConfigureAwait(false);
                match = pending?.FirstOrDefault(p => SunshineClient.SameAddress(p.Address, address));
                if (match is not null) break;
                if (DateTime.UtcNow >= deadline) return StreamPairingOutcome.NoPairingRequest;
                await Task.Delay(pollPause ?? TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
            }

            var accepted = await client.SubmitPinToAsync(match.Id, pin, name, ct).ConfigureAwait(false);
            logger?.LogInformation("Streaming pairing for a TV finished: {Accepted}", accepted);
            return accepted ? StreamPairingOutcome.Paired : StreamPairingOutcome.PinRefused;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> UnpairAsync(string deviceId, CancellationToken ct)
    {
        using var client = createClient();
        // Without a reachable host there is nothing of ours to remove; a host that was never set up trusts nobody.
        if (client is null) return true;
        return await client.UnpairByNameAsync(StreamPairingPin.ClientName(deviceId), ct).ConfigureAwait(false);
    }
}
