using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lynk.PC.Core;

namespace Lynk.PC.IntegrationTests;

public class StreamPairingApiTests
{
    private static async Task<(ApiFixture F, string Token)> ReadyAsync()
    {
        var f = await ApiFixture.StartAsync();
        f.Running();
        return (f, await new ApiFixture.TvSession(f).PairFullyAsync());
    }

    private static Task<HttpResponseMessage> Pair(ApiFixture f, string? token, object body)
    {
        var req = f.Authed("/api/v1/streaming/pairing", token, HttpMethod.Post);
        req.Content = JsonContent.Create(body);
        return f.Http.SendAsync(req);
    }

    private static async Task<string?> Code(HttpResponseMessage r)
        => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    [Fact]
    public async Task Needs_a_credential_and_never_reaches_the_bridge_without_one()
    {
        var (f, _) = await ReadyAsync();
        await using var _ = f;

        Assert.Equal(HttpStatusCode.Unauthorized, (await Pair(f, null, new { pin = "1234" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Pair(f, new string('0', 64), new { pin = "1234" })).StatusCode);
        Assert.Empty(f.StreamPairing.Calls);
    }

    [Fact]
    public async Task Hands_the_pin_the_device_and_the_connections_address_to_the_bridge()
    {
        var (f, token) = await ReadyAsync();
        await using var _ = f;

        var response = await Pair(f, token, new { pin = "0420", address = "10.9.9.9" }); // an address in the body is ignored

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("paired", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var call = Assert.Single(f.StreamPairing.Calls);
        Assert.Equal("0420", call.Pin);
        Assert.Equal("Bedroom TV", call.Device.Name);
        Assert.Equal(IPAddress.Loopback, call.Address.IsIPv4MappedToIPv6 ? call.Address.MapToIPv4() : call.Address);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("")]
    public async Task A_pin_that_is_not_four_digits_is_refused_before_the_bridge(string pin)
    {
        var (f, token) = await ReadyAsync();
        await using var _ = f;

        var response = await Pair(f, token, new { pin });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_pin", await Code(response));
        Assert.Empty(f.StreamPairing.Calls);
    }

    [Fact]
    public async Task A_missing_pin_is_refused()
    {
        var (f, token) = await ReadyAsync();
        await using var _ = f;

        Assert.Equal(HttpStatusCode.BadRequest, (await Pair(f, token, new { })).StatusCode);
    }

    [Theory]
    [InlineData(StreamPairingOutcome.Unavailable, 503, "streaming_unavailable", true)]
    [InlineData(StreamPairingOutcome.NoPairingRequest, 504, "pairing_request_missing", true)]
    [InlineData(StreamPairingOutcome.PinRefused, 422, "pin_refused", false)]
    [InlineData(StreamPairingOutcome.Busy, 409, "pairing_busy", true)]
    public async Task Outcomes_map_to_contract_errors(StreamPairingOutcome outcome, int status, string code, bool retryable)
    {
        var (f, token) = await ReadyAsync();
        await using var _ = f;
        f.StreamPairing.Outcome = outcome;

        var response = await Pair(f, token, new { pin = "1234" });

        Assert.Equal(status, (int)response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, json.GetProperty("code").GetString());
        Assert.Equal(retryable, json.GetProperty("retryable").GetBoolean());
    }
}
