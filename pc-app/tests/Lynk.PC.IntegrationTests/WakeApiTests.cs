using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Lynk.PC.IntegrationTests;

public class WakeApiTests
{
    [Fact]
    public async Task Wake_data_needs_a_paired_tv_and_is_never_public()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();

        var anonymous = await f.Http.SendAsync(f.Authed("/api/v1/host/wake", null));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.DoesNotContain("mac", await f.Http.GetStringAsync("/api/v1/health"));

        // The test listens on loopback, which has no hardware address to offer.
        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();
        var paired = await f.Http.SendAsync(f.Authed("/api/v1/host/wake", credential));
        Assert.Equal(HttpStatusCode.NotFound, paired.StatusCode);
        Assert.Equal("wake_unavailable", (await paired.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
