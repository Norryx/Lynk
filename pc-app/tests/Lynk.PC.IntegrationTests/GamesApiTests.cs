using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Lynk.PC.Core;

namespace Lynk.PC.IntegrationTests;

public class GamesApiTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<(ApiFixture F, string Token, GameEntry Game)> ReadyAsync()
    {
        var f = await ApiFixture.StartAsync();
        f.Running();
        var token = await new ApiFixture.TvSession(f).PairFullyAsync();
        var (game, _) = await f.Games.AddAsync("Notepad", GameKind.Executable, @"C:\Windows\notepad.exe");
        return (f, token, game!);
    }

    private static Task<HttpResponseMessage> Launch(ApiFixture f, string token, string id, HttpContent? body = null)
    {
        var req = f.Authed($"/api/v1/games/{id}/launch", token, HttpMethod.Post);
        req.Content = body;
        return f.Http.SendAsync(req);
    }

    private static async Task<JsonElement> Poll(ApiFixture f, string token, string launchId, string until)
    {
        for (var i = 0; i < 100; i++)
        {
            var json = await Json(await f.Http.SendAsync(f.Authed($"/api/v1/launches/{launchId}", token)));
            if (json.GetProperty("state").GetString() == until) return json;
            await Task.Delay(20);
        }
        throw new TimeoutException("launch did not reach " + until);
    }

    [Fact]
    public async Task Games_and_launch_need_a_credential()
    {
        var (f, _, game) = await ReadyAsync();
        await using var _ = f;

        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed("/api/v1/games", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed("/api/v1/games", new string('0', 64)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Launch(f, "wrong", game.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed("/api/v1/launches/x", null))).StatusCode);
        Assert.Empty(f.Launcher.Started);
    }

    [Fact]
    public async Task List_returns_titles_and_flags_but_never_paths()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;

        var response = await f.Http.SendAsync(f.Authed("/api/v1/games", token));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = JsonDocument.Parse(text).RootElement.GetProperty("items")[0];
        Assert.Equal(game.Id, item.GetProperty("id").GetString());
        Assert.Equal("Notepad", item.GetProperty("title").GetString());
        Assert.True(item.GetProperty("launchable").GetBoolean());
        Assert.DoesNotContain("notepad.exe", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Windows", text);
    }

    [Fact]
    public async Task Empty_catalog_is_an_empty_list_not_an_error()
    {
        await using var f = await ApiFixture.StartAsync();
        f.Running();
        var token = await new ApiFixture.TvSession(f).PairFullyAsync();

        var json = await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)));

        Assert.Equal(0, json.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Launch_walks_launching_then_running_and_starts_only_the_catalog_entry()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;

        var response = await Launch(f, token, game.Id);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await Json(response);
        var id = accepted.GetProperty("launchId").GetString()!;
        Assert.Equal("launching", accepted.GetProperty("state").GetString());

        f.Launcher.Gate.SetResult(new LaunchOutcome.Started());
        var done = await Poll(f, token, id, "running");

        Assert.Equal(JsonValueKind.Null, done.GetProperty("errorCode").ValueKind);
        Assert.Equal(game, f.Launcher.Started.Single());
    }

    [Fact]
    public async Task Launch_ignores_any_path_or_command_in_the_request()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        var evil = new StringContent(
            """{"path":"C:\\Windows\\System32\\cmd.exe","cmd":"calc.exe","target":"calc.exe","gameId":"other","args":"/c whoami"}""",
            Encoding.UTF8, "application/json");

        var response = await Launch(f, token, game.Id, evil);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var started = Assert.Single(f.Launcher.Started);
        Assert.Equal(@"C:\Windows\notepad.exe", started.Target);
        Assert.Equal(game.Id, started.Id);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("calc.exe")]
    [InlineData("..%2F..%2Fx")]
    [InlineData("steam://rungameid/1")]
    public async Task Launch_by_anything_other_than_a_catalog_id_is_404_and_starts_nothing(string id)
    {
        var (f, token, _) = await ReadyAsync();
        await using var _ = f;

        var response = await Launch(f, token, Uri.EscapeDataString(id));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(f.Launcher.Started);
    }

    [Fact]
    public async Task Removed_game_cannot_be_launched()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        await f.Games.RemoveAsync(game.Id);

        var response = await Launch(f, token, game.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("game_not_found", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Second_launch_while_one_is_starting_is_409_host_busy()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        Assert.Equal(HttpStatusCode.Accepted, (await Launch(f, token, game.Id)).StatusCode);

        var second = await Launch(f, token, game.Id);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var json = await Json(second);
        Assert.Equal("host_busy", json.GetProperty("code").GetString());
        Assert.True(json.GetProperty("retryable").GetBoolean());
        Assert.Single(f.Launcher.Started);
    }

    [Fact]
    public async Task Launch_is_refused_while_the_host_is_not_ready()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        f.Lifecycle.TryApply(new HostEvent.Failed("x", "broken"));

        var response = await Launch(f, token, game.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("host_not_ready", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_failed_start_is_reported_with_its_code()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        var id = (await Json(await Launch(f, token, game.Id))).GetProperty("launchId").GetString()!;

        f.Launcher.Gate.SetResult(new LaunchOutcome.Failed(LaunchErrorCodes.Failed));
        var done = await Poll(f, token, id, "failed");

        Assert.Equal("launch_failed", done.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Unknown_launch_id_is_404()
    {
        var (f, token, _) = await ReadyAsync();
        await using var _ = f;

        var response = await f.Http.SendAsync(f.Authed("/api/v1/launches/nope", token));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("launch_not_found", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Revoked_device_loses_access_to_games()
    {
        var (f, token, _) = await ReadyAsync();
        await using var _ = f;
        f.Devices.Remove(f.Devices.List().Single().Id);

        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed("/api/v1/games", token))).StatusCode);
    }
}
