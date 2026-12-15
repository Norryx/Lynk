using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lynk.PC.Agent;
using Lynk.PC.Core;

namespace Lynk.PC.IntegrationTests;

public class CompanionApiTests : IAsyncLifetime
{
    private readonly HostLifecycleManager _lifecycle = new();
    private readonly AppSettings _settings = new() { HostId = "host-1", DisplayName = "Test PC" };
    private Microsoft.AspNetCore.Builder.WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _app = CompanionApi.Build(_lifecycle, _settings, AppVersionInfo.From(typeof(CompanionApi).Assembly), port: 0);
        await _app.StartAsync();
        var address = _app.Urls.First();
        _http = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task Health_reports_host_status_matching_contract_shape()
    {
        _lifecycle.TryApply(new HostEvent.StartRequested());
        _lifecycle.TryApply(new HostEvent.BecameReady());

        var response = await _http.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("host-1", json.GetProperty("hostId").GetString());
        Assert.Equal("Test PC", json.GetProperty("displayName").GetString());
        Assert.Equal("ready", json.GetProperty("state").GetString());
        Assert.Equal(AppVersionInfo.CurrentApiVersion, json.GetProperty("apiVersion").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("activeSessionId").ValueKind);
        // sunshineReady is optional in the contract and unknown in Phase 1, so it must be omitted.
        Assert.False(json.TryGetProperty("sunshineReady", out _));
    }

    [Fact]
    public async Task Health_reports_active_session_while_streaming()
    {
        _lifecycle.TryApply(new HostEvent.StartRequested());
        _lifecycle.TryApply(new HostEvent.BecameReady());
        _lifecycle.TryApply(new HostEvent.SessionStarted("s-42"));

        var json = await _http.GetFromJsonAsync<JsonElement>("/api/v1/health");

        Assert.Equal("streaming", json.GetProperty("state").GetString());
        Assert.Equal("s-42", json.GetProperty("activeSessionId").GetString());
    }

    [Fact]
    public async Task Health_returns_503_with_api_error_when_offline()
    {
        var response = await _http.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("host_unavailable", json.GetProperty("code").GetString());
        Assert.True(json.GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public void Listens_on_loopback_only()
    {
        Assert.All(_app.Urls, u => Assert.True(
            Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.IsLoopback), u));
    }

    [Fact]
    public async Task Unknown_route_is_404()
    {
        var response = await _http.GetAsync("/api/v1/games");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
