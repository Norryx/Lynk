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
    public async Task Only_one_device_gets_the_stream_and_the_other_cannot_touch_its_game()
    {
        var (f, tv, game) = await ReadyAsync();
        await using var _ = f;
        var phone = await new ApiFixture.TvSession(f).PairFullyAsync();
        Task<HttpResponseMessage> Post(string path, string token) => f.Http.SendAsync(f.Authed(path, token, HttpMethod.Post));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/api/v1/streaming/session", "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/v1/streaming/session", tv)).StatusCode);
        f.Streaming = true;

        foreach (var path in new[] { "/api/v1/streaming/session", $"/api/v1/games/{game.Id}/launch", $"/api/v1/games/{game.Id}/stop" })
        {
            var refused = await Post(path, phone);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("host_streaming_elsewhere", (await Json(refused)).GetProperty("code").GetString());
        }
        Assert.Empty(f.Launcher.Started);
        Assert.Empty(f.Stopper.Stopped);
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/v1/games/{game.Id}/stop", tv)).StatusCode);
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

    [Fact]
    public async Task A_hidden_game_is_not_listed_and_cannot_be_launched_by_id()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        await f.Games.SetHiddenAsync(game.Id, true);

        var list = await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)));
        Assert.Empty(list.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await Launch(f, token, game.Id)).StatusCode);
        Assert.Empty(f.Launcher.Started);

        await f.Games.SetHiddenAsync(game.Id, false);
        Assert.Single((await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task The_list_tells_the_tv_which_games_are_being_updated()
    {
        var (f, token, _) = await ReadyAsync();
        await using var _ = f;
        await f.Games.ImportAsync([new GameScanResult("steam", true, [
            new DiscoveredGame("steam", "7", "Rocket League", GameKind.Uri, "steam://rungameid/7", new GameUpdate(12)),
            new DiscoveredGame("steam", "8", "Hades", GameKind.Uri, "steam://rungameid/8"),
        ])]);

        var items = (await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items").EnumerateArray().ToList();

        var rocket = items.Single(i => i.GetProperty("title").GetString() == "Rocket League");
        Assert.True(rocket.GetProperty("updating").GetBoolean());
        Assert.Equal(12, rocket.GetProperty("updateProgress").GetInt32());
        Assert.False(items.Single(i => i.GetProperty("title").GetString() == "Hades").GetProperty("updating").GetBoolean());
    }

    [Fact]
    public async Task One_game_reports_its_update_state_read_at_that_moment()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        string Url() => $"/api/v1/games/{game.Id}";

        var idle = await Json(await f.Http.SendAsync(f.Authed(Url(), token)));
        Assert.False(idle.GetProperty("updating").GetBoolean());
        Assert.False(idle.GetProperty("updatePending").GetBoolean());

        f.Status.Updates[game.Id] = new GameUpdate(30);
        var running = await Json(await f.Http.SendAsync(f.Authed(Url(), token)));
        Assert.True(running.GetProperty("updating").GetBoolean());
        Assert.Equal(30, running.GetProperty("updateProgress").GetInt32());
        Assert.False(running.GetProperty("updatePaused").GetBoolean());

        f.Status.Updates[game.Id] = new GameUpdate(null, Pending: true);
        var pending = await Json(await f.Http.SendAsync(f.Authed(Url(), token)));
        Assert.False(pending.GetProperty("updating").GetBoolean());
        Assert.True(pending.GetProperty("updatePending").GetBoolean());
    }

    [Fact]
    public async Task Game_status_and_artwork_need_a_credential_and_hide_hidden_games()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        f.Artwork.Files[game.Id] = [1, 2, 3];

        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}/artwork", null))).StatusCode);

        await f.Games.SetHiddenAsync(game.Id, true);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}", token))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}/artwork", token))).StatusCode);
    }

    [Fact]
    public async Task Artwork_is_served_as_an_image_and_advertised_only_when_it_exists()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        var listBefore = (await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, listBefore.GetProperty("artworkUrl").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}/artwork", token))).StatusCode);

        f.Artwork.Files[game.Id] = [1, 2, 3];
        var url = (await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items")[0].GetProperty("artworkUrl").GetString();
        var response = await f.Http.SendAsync(f.Authed(url!, token));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal([1, 2, 3], await response.Content.ReadAsByteArrayAsync());
        Assert.False(url!.Contains("steam", StringComparison.OrdinalIgnoreCase) || url.Contains(':')); // an id only, never a path
    }

    [Fact]
    public async Task Controller_support_is_sent_in_the_list_and_for_one_game_and_is_null_when_unknown()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        async Task<JsonElement> Listed() => (await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, (await Listed()).GetProperty("controllerSupport").ValueKind);

        f.Controllers.Support[game.Id] = "partial";

        Assert.Equal("partial", (await Listed()).GetProperty("controllerSupport").GetString());
        var one = await Json(await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}", token)));
        Assert.Equal("partial", one.GetProperty("controllerSupport").GetString());
        Assert.False(one.GetProperty("desktop").GetBoolean());
        Assert.False(one.GetProperty("bigPicture").GetBoolean());
    }

    [Fact]
    public async Task Asking_for_the_stream_notes_the_game_as_played()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        async Task Begin(string query) => Assert.Equal(HttpStatusCode.OK,
            (await f.Http.SendAsync(f.Authed("/api/v1/streaming/session" + query, token, HttpMethod.Post))).StatusCode);
        async Task<JsonElement> Played() => (await Json(await f.Http.SendAsync(f.Authed($"/api/v1/games/{game.Id}", token)))).GetProperty("lastPlayedAt");

        await Begin("");
        await Begin("?game=unknown");
        Assert.Equal(JsonValueKind.Null, (await Played()).ValueKind);

        await Begin($"?game={game.Id}");
        Assert.InRange((await Played()).GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Big_picture_and_the_desktop_are_marked_so_a_device_can_keep_them_apart_from_the_games()
    {
        var (f, token, _) = await ReadyAsync();
        await using var _ = f;
        await f.Games.ImportAsync([new GameScanResult(GameEntry.BuiltInSource, true,
        [
            new(GameEntry.BuiltInSource, GameEntry.BigPictureId, "Steam Big Picture", GameKind.Uri, "steam://open/bigpicture"),
            new(GameEntry.BuiltInSource, GameEntry.DesktopId, "Windows desktop", GameKind.Desktop, ""),
        ])]);

        var items = (await Json(await f.Http.SendAsync(f.Authed("/api/v1/games", token)))).GetProperty("items").EnumerateArray().ToList();

        string[] Marked(string flag) => items.Where(i => i.GetProperty(flag).GetBoolean()).Select(i => i.GetProperty("title").GetString()!).ToArray();
        Assert.Equal(3, items.Count);
        Assert.Equal(["Steam Big Picture"], Marked("bigPicture"));
        Assert.Equal(["Windows desktop"], Marked("desktop"));

        async Task Begin(string flag) => await f.Http.SendAsync(f.Authed("/api/v1/streaming/session?game="
            + items.First(i => i.GetProperty(flag).GetBoolean()).GetProperty("id").GetString(), token, HttpMethod.Post));
        await Begin("bigPicture");
        Assert.Equal(0, f.DesktopCleared);
        await Begin("desktop");
        Assert.Equal(1, f.DesktopCleared);
    }

    [Fact]
    public async Task Stopping_a_game_needs_a_credential_and_reports_what_happened()
    {
        var (f, token, game) = await ReadyAsync();
        await using var _ = f;
        Task<HttpResponseMessage> Stop(string? t, string id) => f.Http.SendAsync(f.Authed($"/api/v1/games/{id}/stop", t, HttpMethod.Post));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Stop(null, game.Id)).StatusCode);
        Assert.Empty(f.Stopper.Stopped);
        Assert.Equal(HttpStatusCode.NotFound, (await Stop(token, "nope")).StatusCode);

        foreach (var (result, status) in new[] { (GameStopResult.Stopped, "stopped"), (GameStopResult.NotRunning, "not_running"), (GameStopResult.Unsupported, "unsupported") })
        {
            f.Stopper.Result = result;
            var response = await Stop(token, game.Id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(status, (await Json(response)).GetProperty("status").GetString());
        }

        f.Stopper.Result = GameStopResult.Failed;
        var failed = await Stop(token, game.Id);
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Equal("stop_failed", (await Json(failed)).GetProperty("code").GetString());

        await f.Games.SetHiddenAsync(game.Id, true);
        Assert.Equal(HttpStatusCode.NotFound, (await Stop(token, game.Id)).StatusCode); // a hidden game cannot be reached by id
    }
}
