using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lynk.PC.Agent;
using Lynk.PC.Core;

namespace Lynk.PC.IntegrationTests;

public class CompanionApiTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Health_is_public_and_matches_the_contract_shape()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();

        var response = await f.Http.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await Json(response);
        Assert.Equal("host-1", json.GetProperty("hostId").GetString());
        Assert.Equal("Test PC", json.GetProperty("displayName").GetString());
        Assert.Equal("ready", json.GetProperty("state").GetString());
        Assert.Equal(AppVersionInfo.CurrentApiVersion, json.GetProperty("apiVersion").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("activeSessionId").ValueKind);
        Assert.False(json.TryGetProperty("sunshineReady", out _));
    }

    [Fact]
    public async Task Health_returns_503_with_api_error_when_offline()
    {
        await using var f = await ApiFixture.StartAsync();

        var response = await f.Http.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var json = await Json(response);
        Assert.Equal("host_unavailable", json.GetProperty("code").GetString());
        Assert.True(json.GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public async Task Server_speaks_https_with_the_identity_certificate()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();
        Assert.StartsWith("https://", f.Http.BaseAddress!.ToString());

        await f.Http.GetAsync("/api/v1/health");

        Assert.Equal(f.Fingerprint, f.SeenFingerprint);
    }

    [Fact]
    public async Task Plain_http_is_not_served()
    {
        await using var f = await ApiFixture.StartAsync();
        var http = new HttpClient();
        var uri = new UriBuilder(f.Http.BaseAddress!) { Scheme = "http" }.Uri;
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync(new Uri(uri, "/api/v1/health")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-credential")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task Host_status_requires_a_valid_credential(string? token)
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();

        var response = await f.Http.SendAsync(f.Authed("/api/v1/host/status", token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Paired_device_can_read_host_status_until_revoked()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();
        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();

        var ok = await f.Http.SendAsync(f.Authed("/api/v1/host/status", credential));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("ready", (await Json(ok)).GetProperty("state").GetString());

        f.Devices.Remove(f.Devices.List().Single().Id);

        var revoked = await f.Http.SendAsync(f.Authed("/api/v1/host/status", credential));
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task Sleep_needs_a_paired_tv_the_permission_and_an_idle_pc()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();
        f.SleepAllowed = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.PostAsync("/api/v1/host/sleep", null)).StatusCode);

        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();
        async Task<HttpStatusCode> Ask()
        {
            var request = f.Authed("/api/v1/host/sleep", credential);
            request.Method = HttpMethod.Post;
            return (await f.Http.SendAsync(request)).StatusCode;
        }

        f.SleepAllowed = false;
        Assert.Equal(HttpStatusCode.Forbidden, await Ask());
        f.SleepAllowed = true;
        f.SleepBusy = true;
        Assert.Equal(HttpStatusCode.Conflict, await Ask());
        Assert.Equal(0, f.Slept);
        f.SleepBusy = false;
        Assert.Equal(HttpStatusCode.Accepted, await Ask());
        await f.Sleep.Pending;
        Assert.Equal(1, f.Slept);

        var status = await Json(await f.Http.SendAsync(f.Authed("/api/v1/host/status", credential)));
        Assert.True(status.GetProperty("sleepAllowed").GetBoolean());
        var health = await Json(await f.Http.GetAsync("/api/v1/health"));
        Assert.False(health.TryGetProperty("sleepAllowed", out _));
    }

    [Fact]
    public async Task Screen_size_is_sent_to_a_paired_tv_only()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();
        f.MaxVideoHeight = 1440;
        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();

        var status = await Json(await f.Http.SendAsync(f.Authed("/api/v1/host/status", credential)));
        Assert.Equal(1440, status.GetProperty("maxVideoHeight").GetInt32());

        var health = await Json(await f.Http.GetAsync("/api/v1/health"));
        Assert.False(health.TryGetProperty("maxVideoHeight", out _));
    }

    [Fact]
    public async Task A_phone_reports_its_screen_and_learns_whether_the_pc_has_that_size()
    {
        await using var f = await ApiFixture.StartAsync();
        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();
        var device = f.Devices.List().Single().Id;
        async Task<JsonElement> Status(string query) => await Json(await f.Http.SendAsync(f.Authed("/api/v1/host/status" + query, credential)));

        Assert.False((await Status("?screen=2400x1080")).GetProperty("screenReady").GetBoolean());
        Assert.Equal(new ScreenSize(2400, 1080), f.Screens.Of(device));
        f.ScreenReady = true;
        Assert.True((await Status("?screen=2400x1080")).GetProperty("screenReady").GetBoolean());

        Assert.False((await Status("")).TryGetProperty("screenReady", out _));
        Assert.False((await Status("?screen=1x1")).TryGetProperty("screenReady", out _));
        Assert.Equal(new ScreenSize(2400, 1080), f.Screens.Of(device));
    }

    [Fact]
    public async Task Both_sides_compute_the_same_code_and_a_wrong_certificate_would_not()
    {
        await using var f = await ApiFixture.StartAsync();
        var tv = new ApiFixture.TvSession(f);
        (await tv.StartAsync()).EnsureSuccessStatusCode();
        (await tv.RevealAsync()).EnsureSuccessStatusCode();

        var pending = Assert.Single(f.Pairing.GetPendingApprovals());

        Assert.Equal(pending.Code, tv.TvCode());
        var otherCert = new byte[32];
        Assert.NotEqual(pending.Code, PairingCrypto.ComputeCode(otherCert, tv.PcNonce!, tv.TvNonce));
    }

    [Fact]
    public async Task Claim_is_pending_until_the_pc_user_approves_then_pays_out_once()
    {
        await using var f = await ApiFixture.StartAsync();
        var tv = new ApiFixture.TvSession(f);
        (await tv.StartAsync()).EnsureSuccessStatusCode();
        (await tv.RevealAsync()).EnsureSuccessStatusCode();

        var pending = await tv.ClaimAsync();
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal("pending", (await Json(pending)).GetProperty("status").GetString());

        f.Pairing.Approve(tv.ChallengeId!);
        var approved = await tv.ClaimAsync();
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var json = await Json(approved);
        Assert.Equal("approved", json.GetProperty("status").GetString());
        Assert.Equal("host-1", json.GetProperty("hostId").GetString());
        Assert.Matches("^[0-9a-f]{64}$", json.GetProperty("credential").GetString());

        var again = await tv.ClaimAsync();
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Rejected_pairing_returns_410_and_issues_no_credential()
    {
        await using var f = await ApiFixture.StartAsync();
        var tv = new ApiFixture.TvSession(f);
        (await tv.StartAsync()).EnsureSuccessStatusCode();
        (await tv.RevealAsync()).EnsureSuccessStatusCode();
        f.Pairing.Reject(tv.ChallengeId!);

        var claim = await tv.ClaimAsync();

        Assert.Equal(HttpStatusCode.Gone, claim.StatusCode);
        Assert.Equal("pairing_rejected", (await Json(claim)).GetProperty("code").GetString());
        Assert.Empty(f.Devices.List());
    }

    [Fact]
    public async Task Expired_pairing_returns_410_and_issues_no_credential()
    {
        await using var f = await ApiFixture.StartAsync();
        var tv = new ApiFixture.TvSession(f);
        (await tv.StartAsync()).EnsureSuccessStatusCode();
        (await tv.RevealAsync()).EnsureSuccessStatusCode();
        f.Pairing.Approve(tv.ChallengeId!);
        f.Time.Advance(TimeSpan.FromMinutes(3));

        var claim = await tv.ClaimAsync();

        Assert.Equal(HttpStatusCode.Gone, claim.StatusCode);
        Assert.Empty(f.Devices.List());
        var status = await f.Http.SendAsync(f.Authed("/api/v1/host/status", null));
        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);
    }

    [Fact]
    public async Task Wrong_commit_is_refused_and_the_challenge_is_destroyed()
    {
        await using var f = await ApiFixture.StartAsync();
        var tv = new ApiFixture.TvSession(f);
        (await tv.StartAsync()).EnsureSuccessStatusCode();

        var reveal = await tv.RevealAsync(new byte[16]);

        Assert.Equal(HttpStatusCode.BadRequest, reveal.StatusCode);
        Assert.Equal("commit_mismatch", (await Json(reveal)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await tv.ClaimAsync()).StatusCode);
    }

    [Fact]
    public async Task Challenge_creation_is_rate_limited_with_429()
    {
        await using var f = await ApiFixture.StartAsync(new PairingOptions { MaxStartsPerWindow = 2 });

        Assert.Equal(HttpStatusCode.Created, (await new ApiFixture.TvSession(f).StartAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await new ApiFixture.TvSession(f).StartAsync()).StatusCode);
        var third = await new ApiFixture.TvSession(f).StartAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True((await Json(third)).GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public async Task Malformed_start_is_400()
    {
        await using var f = await ApiFixture.StartAsync();
        var response = await f.Http.PostAsJsonAsync("/api/v1/pairing/challenges", new { deviceName = "TV", commit = "zz", claimSecretHash = "zz" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Oversized_bodies_are_refused()
    {
        await using var f = await ApiFixture.StartAsync();
        var big = new StringContent(new string('x', 10_000), System.Text.Encoding.UTF8, "application/json");
        var response = await f.Http.PostAsync("/api/v1/pairing/challenges", big);
        Assert.True((int)response.StatusCode is 400 or 413);
    }

    [Fact]
    public async Task Unimplemented_routes_are_404()
    {
        await using var f = await ApiFixture.StartAsync();
        var response = await f.Http.GetAsync("/api/v1/sessions/abc/stop");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("192.168.100.84", true)]
    [InlineData("169.254.10.10", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("::ffff:192.168.1.5", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("172.15.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("::ffff:8.8.8.8", false)]
    public void Network_filter_allows_only_local_peers(string address, bool allowed)
        => Assert.Equal(allowed, NetworkFilter.IsAllowed(IPAddress.Parse(address)));

    [Fact]
    public void Network_filter_refuses_unknown_peers()
        => Assert.False(NetworkFilter.IsAllowed(null));
}
