using System.Security.Cryptography;

namespace Lynk.PC.Core;

public enum PairingError
{
    InvalidRequest,
    RateLimited,
    NotFound,
    CommitMismatch,
    AlreadyRevealed,
    Expired,
    Rejected,
    WrongSecret,
    AlreadyClaimed,
}

public abstract record PairingOutcome
{
    private PairingOutcome() { }
    public sealed record Ok : PairingOutcome;
    public sealed record Pending : PairingOutcome;
    public sealed record Approved(string Credential, string DeviceId) : PairingOutcome;
    public sealed record Failed(PairingError Error) : PairingOutcome;
}

public sealed record PairingStarted(string ChallengeId, string PcNonceHex, DateTimeOffset ExpiresAt);

/// <summary>A revealed pairing attempt waiting for the PC user to compare codes.</summary>
public sealed record PendingApproval(string ChallengeId, string DeviceName, string Code, DateTimeOffset ExpiresAt);

public sealed record PairingOptions
{
    public TimeSpan ChallengeLifetime { get; init; } = TimeSpan.FromMinutes(2);
    public int MaxPendingChallenges { get; init; } = 5;
    public int MaxStartsPerWindow { get; init; } = 5;
    public TimeSpan RateWindow { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Server side of the pairing protocol (see host-api.openapi.yaml). Time and randomness are
/// injected so every branch is testable. All members are thread safe.
/// </summary>
public sealed class PairingService
{
    private enum Stage { Created, Revealed, Approved, Rejected, Claimed }

    private sealed class Challenge
    {
        public required string Id { get; init; }
        public required string DeviceName { get; init; }
        public required string DeviceType { get; init; }
        public required byte[] Commit { get; init; }
        public required string ClaimSecretHash { get; init; }
        public required byte[] PcNonce { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public byte[]? TvNonce { get; set; }
        public string? Code { get; set; }
        public Stage Stage { get; set; } = Stage.Created;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Challenge> _challenges = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _starts = new();
    private readonly byte[] _certFingerprint;
    private readonly IPairedDeviceStore _devices;
    private readonly TimeProvider _time;
    private readonly PairingOptions _options;
    private readonly Func<int, byte[]> _random;

    public PairingService(byte[] certFingerprint, IPairedDeviceStore devices, TimeProvider? time = null,
        PairingOptions? options = null, Func<int, byte[]>? random = null)
    {
        if (certFingerprint.Length != 32) throw new ArgumentException("Fingerprint must be 32 bytes", nameof(certFingerprint));
        _certFingerprint = certFingerprint;
        _devices = devices;
        _time = time ?? TimeProvider.System;
        _options = options ?? new PairingOptions();
        _random = random ?? RandomNumberGenerator.GetBytes;
    }

    /// <summary>Raised when the set of pending approvals changes (UI refresh).</summary>
    public event EventHandler? PendingChanged;

    public (PairingStarted? Started, PairingError? Error) Start(string? deviceName, string? commitHex,
        string? claimSecretHashHex, string remoteKey, string? deviceType = null)
    {
        var name = deviceName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 64
            || !PairingCrypto.TryParseHex(commitHex, 32, out var commit)
            || !PairingCrypto.TryParseHex(claimSecretHashHex, 32, out _))
        {
            return (null, PairingError.InvalidRequest);
        }

        PairingStarted started;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            Purge(now);

            if (!TryConsumeRate(remoteKey, now) || _challenges.Count >= _options.MaxPendingChallenges)
            {
                return (null, PairingError.RateLimited);
            }

            var challenge = new Challenge
            {
                Id = Convert.ToHexStringLower(_random(16)),
                DeviceName = name,
                DeviceType = DeviceTypes.Normalize(deviceType),
                Commit = commit,
                ClaimSecretHash = claimSecretHashHex!,
                PcNonce = _random(PairingCrypto.NonceBytes),
                ExpiresAt = now + _options.ChallengeLifetime,
            };
            _challenges[challenge.Id] = challenge;
            started = new PairingStarted(challenge.Id, Convert.ToHexStringLower(challenge.PcNonce), challenge.ExpiresAt);
        }
        return (started, null);
    }

    public PairingOutcome Reveal(string challengeId, string? tvNonceHex)
    {
        PairingOutcome result;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            Purge(now);
            if (!_challenges.TryGetValue(challengeId, out var c)) return new PairingOutcome.Failed(PairingError.NotFound);
            if (c.Stage != Stage.Created) return new PairingOutcome.Failed(PairingError.AlreadyRevealed);
            if (!PairingCrypto.TryParseHex(tvNonceHex, PairingCrypto.NonceBytes, out var tvNonce))
            {
                return new PairingOutcome.Failed(PairingError.InvalidRequest);
            }

            var actual = System.Security.Cryptography.SHA256.HashData(tvNonce);
            if (!CryptographicOperations.FixedTimeEquals(actual, c.Commit))
            {
                _challenges.Remove(c.Id);
                return new PairingOutcome.Failed(PairingError.CommitMismatch);
            }

            c.TvNonce = tvNonce;
            c.Code = PairingCrypto.ComputeCode(_certFingerprint, c.PcNonce, tvNonce);
            c.Stage = Stage.Revealed;
            result = new PairingOutcome.Ok();
        }
        PendingChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    /// <summary>Revealed attempts that the PC user can still approve or reject.</summary>
    public IReadOnlyList<PendingApproval> GetPendingApprovals()
    {
        lock (_gate)
        {
            Purge(_time.GetUtcNow());
            return _challenges.Values.Where(c => c.Stage == Stage.Revealed)
                .Select(c => new PendingApproval(c.Id, c.DeviceName, c.Code!, c.ExpiresAt))
                .OrderBy(p => p.ExpiresAt).ToList();
        }
    }

    /// <summary>Local PC user approves an attempt after comparing codes. Returns false if it is no longer pending.</summary>
    public bool Approve(string challengeId) => Decide(challengeId, Stage.Approved);

    public bool Reject(string challengeId) => Decide(challengeId, Stage.Rejected);

    private bool Decide(string challengeId, Stage decision)
    {
        lock (_gate)
        {
            Purge(_time.GetUtcNow());
            if (!_challenges.TryGetValue(challengeId, out var c) || c.Stage != Stage.Revealed) return false;
            c.Stage = decision;
        }
        PendingChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public PairingOutcome Claim(string challengeId, string? claimSecretHex)
    {
        PairedDevice? device = null;
        string? credentialHex = null;
        PairingOutcome result;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (!_challenges.TryGetValue(challengeId, out var c))
            {
                return new PairingOutcome.Failed(PairingError.NotFound);
            }
            if (!PairingCrypto.TryParseHex(claimSecretHex, 32, out var secret)
                || !PairingCrypto.HashesEqual(PairingCrypto.Sha256Hex(secret), c.ClaimSecretHash))
            {
                return new PairingOutcome.Failed(PairingError.WrongSecret);
            }

            if (now >= c.ExpiresAt && c.Stage != Stage.Claimed)
            {
                _challenges.Remove(c.Id);
                return new PairingOutcome.Failed(PairingError.Expired);
            }

            switch (c.Stage)
            {
                case Stage.Created or Stage.Revealed:
                    return new PairingOutcome.Pending();
                case Stage.Rejected:
                    _challenges.Remove(c.Id);
                    return new PairingOutcome.Failed(PairingError.Rejected);
                case Stage.Claimed:
                    return new PairingOutcome.Failed(PairingError.AlreadyClaimed);
                case Stage.Approved:
                    var credential = _random(PairingCrypto.CredentialBytes);
                    credentialHex = Convert.ToHexStringLower(credential);
                    device = new PairedDevice(Convert.ToHexStringLower(_random(8)), c.DeviceName,
                        PairingCrypto.Sha256Hex(credential), now, c.DeviceType);
                    c.Stage = Stage.Claimed;
                    // Keep the claimed record until it expires so a replay returns AlreadyClaimed, not NotFound.
                    result = new PairingOutcome.Approved(credentialHex, device.Id);
                    break;
                default:
                    return new PairingOutcome.Failed(PairingError.NotFound);
            }
        }

        _devices.Add(device!);
        return result;
    }

    private bool TryConsumeRate(string key, DateTimeOffset now)
    {
        if (!_starts.TryGetValue(key, out var q)) _starts[key] = q = new Queue<DateTimeOffset>();
        while (q.Count > 0 && now - q.Peek() > _options.RateWindow) q.Dequeue();
        if (q.Count >= _options.MaxStartsPerWindow) return false;
        q.Enqueue(now);
        return true;
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var id in _challenges.Values.Where(c => now >= c.ExpiresAt).Select(c => c.Id).ToList())
        {
            _challenges.Remove(id);
        }

        foreach (var (key, q) in _starts.ToList())
        {
            while (q.Count > 0 && now - q.Peek() > _options.RateWindow) q.Dequeue();
            if (q.Count == 0) _starts.Remove(key);
        }
    }
}
