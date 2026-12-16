using System.Net;
using System.Net.Http.Headers;
using Lynk.PC.Agent;

namespace Lynk.PC.IntegrationTests;

public sealed class NetworkTestTests
{
    [Fact]
    public async Task Only_a_paired_tv_gets_the_test_data_and_it_has_a_fixed_size()
    {
        await using var f = await ApiFixture.StartAsync();

        var anonymous = await f.Http.GetAsync("/api/v1/network/test");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var credential = await new ApiFixture.TvSession(f).PairFullyAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/network/test");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        var response = await f.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(CompanionApi.NetworkTestBytes, (await response.Content.ReadAsByteArrayAsync()).Length);
    }
}
