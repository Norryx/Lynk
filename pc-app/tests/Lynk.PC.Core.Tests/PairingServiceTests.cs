using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class PairingServiceTests
{
    private readonly FakeTime _time = new();
    private readonly MemoryDeviceStore _store = new();
    private readonly byte[] _fp = Convert.FromHexString("2e880d182d8edef4e90347f346c0e3f0c32629a3210d857bdef20c2326901ff5");
    private PairingService _svc;

    public PairingServiceTests()
    {
        _svc = new PairingService(_fp, _store, _time);
    }

    private (FakeTv tv, PairingStarted started) Start(string remote = "192.168.1.5")
    {
        var tv = new FakeTv();
        var (started, error) = _svc.Start("Living room TV", tv.Commit, tv.ClaimSecretHash, remote);
        Assert.Null(error);
        return (tv, started!);
    }

    private static PairingError? ErrorOf(PairingOutcome o) => (o as PairingOutcome.Failed)?.Error;

    [Fact]
    public void Happy_path_issues_one_credential_that_authenticates()
    {
        var (tv, started) = Start();
        Assert.IsType<PairingOutcome.Pending>(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex));
        Assert.IsType<PairingOutcome.Ok>(_svc.Reveal(started.ChallengeId, tv.TvNonceHex));

        var pending = Assert.Single(_svc.GetPendingApprovals());
        var expected = PairingCrypto.ComputeCode(_fp, Convert.FromHexString(started.PcNonceHex), tv.TvNonce);
        Assert.Equal(expected, pending.Code);
        Assert.Equal("Living room TV", pending.DeviceName);

        Assert.True(_svc.Approve(started.ChallengeId));
        var approved = Assert.IsType<PairingOutcome.Approved>(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex));
        Assert.Equal(64, approved.Credential.Length);

        var device = new DeviceAuthenticator(_store).Authenticate(approved.Credential);
        Assert.NotNull(device);
        Assert.Equal("Living room TV", device!.Name);
        // The credential itself is never stored.
        Assert.DoesNotContain(_store.List(), d => d.CredentialHash == approved.Credential);
    }

    [Theory]
    [InlineData(null, "tv")]
    [InlineData("tv", "tv")]
    [InlineData("phone", "phone")]
    [InlineData("tablet", "tablet")]
    [InlineData("fridge", "other")]
    public void The_type_a_device_reports_is_kept_and_an_old_tv_app_stays_a_tv(string? sent, string expected)
    {
        var tv = new FakeTv();
        var (started, _) = _svc.Start("Device", tv.Commit, tv.ClaimSecretHash, "192.168.1.5", sent);
        _svc.Reveal(started!.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);
        _svc.Claim(started.ChallengeId, tv.ClaimSecretHex);

        Assert.Equal(expected, Assert.Single(_store.List()).Type);
    }

    [Fact]
    public void Credential_can_be_collected_only_once()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);
        Assert.IsType<PairingOutcome.Approved>(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex));

        Assert.Equal(PairingError.AlreadyClaimed, ErrorOf(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex)));
        Assert.Single(_store.List());
    }

    [Fact]
    public void Rejected_pairing_never_issues_a_credential()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        Assert.True(_svc.Reject(started.ChallengeId));

        Assert.Equal(PairingError.Rejected, ErrorOf(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex)));
        Assert.Empty(_store.List());
        Assert.Empty(_svc.GetPendingApprovals());
    }

    [Fact]
    public void Expired_pairing_never_issues_a_credential_even_if_approved()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);
        _time.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));

        Assert.Equal(PairingError.Expired, ErrorOf(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex)));
        Assert.Empty(_store.List());
    }

    [Fact]
    public void Expired_attempt_disappears_from_pending_and_cannot_be_approved()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _time.Advance(TimeSpan.FromMinutes(3));

        Assert.Empty(_svc.GetPendingApprovals());
        Assert.False(_svc.Approve(started.ChallengeId));
    }

    [Fact]
    public void Nothing_is_shown_to_the_user_before_the_reveal()
    {
        Start();
        Assert.Empty(_svc.GetPendingApprovals());
    }

    [Fact]
    public void Cannot_approve_before_reveal()
    {
        var (_, started) = Start();
        Assert.False(_svc.Approve(started.ChallengeId));
    }

    [Fact]
    public void Wrong_reveal_destroys_the_challenge()
    {
        var (tv, started) = Start();
        var other = new FakeTv();

        Assert.Equal(PairingError.CommitMismatch, ErrorOf(_svc.Reveal(started.ChallengeId, other.TvNonceHex)));
        Assert.Equal(PairingError.NotFound, ErrorOf(_svc.Reveal(started.ChallengeId, tv.TvNonceHex)));
        Assert.Equal(PairingError.NotFound, ErrorOf(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex)));
    }

    [Fact]
    public void Second_reveal_is_rejected()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        Assert.Equal(PairingError.AlreadyRevealed, ErrorOf(_svc.Reveal(started.ChallengeId, tv.TvNonceHex)));
    }

    [Fact]
    public void Claim_with_wrong_secret_is_refused_and_does_not_consume_the_challenge()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);

        Assert.Equal(PairingError.WrongSecret, ErrorOf(_svc.Claim(started.ChallengeId, new FakeTv().ClaimSecretHex)));
        Assert.Equal(PairingError.WrongSecret, ErrorOf(_svc.Claim(started.ChallengeId, null)));
        Assert.IsType<PairingOutcome.Approved>(_svc.Claim(started.ChallengeId, tv.ClaimSecretHex));
    }

    [Fact]
    public void Unknown_challenge_is_not_found()
    {
        Assert.Equal(PairingError.NotFound, ErrorOf(_svc.Claim("nope", new FakeTv().ClaimSecretHex)));
        Assert.Equal(PairingError.NotFound, ErrorOf(_svc.Reveal("nope", new FakeTv().TvNonceHex)));
        Assert.False(_svc.Approve("nope"));
    }

    [Theory]
    [InlineData(null, "ab", "ab")]
    [InlineData("", "ab", "ab")]
    [InlineData("TV", "short", "short")]
    public void Start_validates_input(string? name, string commit, string claim)
        => Assert.Equal(PairingError.InvalidRequest, _svc.Start(name, commit, claim, "ip").Error);

    [Fact]
    public void Start_rejects_overlong_device_names()
    {
        var tv = new FakeTv();
        Assert.Equal(PairingError.InvalidRequest, _svc.Start(new string('x', 65), tv.Commit, tv.ClaimSecretHash, "ip").Error);
    }

    [Fact]
    public void Start_is_rate_limited_per_remote_address_and_recovers()
    {
        _svc = new PairingService(_fp, _store, _time, new PairingOptions { MaxStartsPerWindow = 3, MaxPendingChallenges = 100 });
        for (var i = 0; i < 3; i++) Start("10.0.0.9");

        var tv = new FakeTv();
        Assert.Equal(PairingError.RateLimited, _svc.Start("TV", tv.Commit, tv.ClaimSecretHash, "10.0.0.9").Error);
        // A different address is not affected.
        Assert.Null(_svc.Start("TV", tv.Commit, tv.ClaimSecretHash, "10.0.0.10").Error);

        _time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Assert.Null(_svc.Start("TV", tv.Commit, tv.ClaimSecretHash, "10.0.0.9").Error);
    }

    [Fact]
    public void Pending_challenges_are_capped()
    {
        _svc = new PairingService(_fp, _store, _time, new PairingOptions { MaxPendingChallenges = 2, MaxStartsPerWindow = 100 });
        Start("a"); Start("b");
        var tv = new FakeTv();
        Assert.Equal(PairingError.RateLimited, _svc.Start("TV", tv.Commit, tv.ClaimSecretHash, "c").Error);
    }

    [Fact]
    public void Revoked_device_credential_no_longer_authenticates()
    {
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);
        var approved = (PairingOutcome.Approved)_svc.Claim(started.ChallengeId, tv.ClaimSecretHex);
        var auth = new DeviceAuthenticator(_store);
        Assert.NotNull(auth.Authenticate(approved.Credential));

        Assert.True(_store.Remove(approved.DeviceId));

        Assert.Null(auth.Authenticate(approved.Credential));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-hex")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public void Unknown_or_malformed_credentials_do_not_authenticate(string? credential)
        => Assert.Null(new DeviceAuthenticator(_store).Authenticate(credential));

    [Fact]
    public void PendingChanged_fires_on_reveal_and_decision()
    {
        var count = 0;
        _svc.PendingChanged += (_, _) => count++;
        var (tv, started) = Start();
        _svc.Reveal(started.ChallengeId, tv.TvNonceHex);
        _svc.Approve(started.ChallengeId);
        Assert.Equal(2, count);
    }
}
