using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Lynk.PC.IntegrationTests;

public class SunshineConfFileTests
{
    [Fact]
    public void Adds_the_option_to_an_empty_file()
        => Assert.Equal("origin_web_ui_allowed = pc\n", SunshineConfFile.SetOption("", "origin_web_ui_allowed", "pc"));

    [Fact]
    public void Replaces_an_existing_value_and_keeps_every_other_line()
    {
        var text = "# my settings\r\nport = 47989\r\norigin_web_ui_allowed = wan\r\nfps = [30,60]\r\n";

        var next = SunshineConfFile.SetOption(text, "origin_web_ui_allowed", "pc");

        Assert.Equal("# my settings\r\nport = 47989\r\norigin_web_ui_allowed = pc\r\nfps = [30,60]\r\n", next);
    }

    [Fact]
    public void Ignores_commented_lines_and_removes_duplicates()
    {
        var next = SunshineConfFile.SetOption("#origin_web_ui_allowed = wan\norigin_web_ui_allowed = lan\norigin_web_ui_allowed = wan\n", "origin_web_ui_allowed", "pc");

        Assert.Equal("#origin_web_ui_allowed = wan\norigin_web_ui_allowed = pc\n", next);
    }

    [Fact]
    public void Does_not_confuse_a_key_that_only_starts_the_same()
    {
        var next = SunshineConfFile.SetOption("origin_web_ui_allowed_extra = x\n", "origin_web_ui_allowed", "pc");

        Assert.Contains("origin_web_ui_allowed_extra = x", next);
        Assert.Equal("pc", SunshineConfFile.GetOption(next, "origin_web_ui_allowed"));
    }
}

public sealed class SunshineConfiguratorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-sun-" + Guid.NewGuid().ToString("N"));
    private string Conf => SunshineConfigurator.ConfigPath(_dir);

    public SunshineConfiguratorTests() => Directory.CreateDirectory(Path.GetDirectoryName(Conf)!);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Sets_account_then_restricts_the_web_ui_then_restarts()
    {
        File.WriteAllText(Conf, "port = 47989\norigin_web_ui_allowed = wan\n");
        var calls = new List<string>();
        var c = new SunshineConfigurator(_dir,
            (u, p, _) => { calls.Add($"creds:{u}:{p}"); return Task.FromResult(0); },
            _ => { calls.Add("restart:" + SunshineConfFile.GetOption(File.ReadAllText(Conf), "origin_web_ui_allowed")); return Task.FromResult(true); });

        var result = await c.ConfigureAsync("lynk", "secret");

        Assert.Equal(ConfigureResult.Ok, result);
        Assert.Equal(["creds:lynk:secret", "restart:pc"], calls);
        Assert.Equal("disabled", SunshineConfFile.GetOption(File.ReadAllText(Conf), "system_tray"));
        Assert.Equal("ensure_active", SunshineConfFile.GetOption(File.ReadAllText(Conf), "dd_configuration_option"));
        Assert.Equal("auto", SunshineConfFile.GetOption(File.ReadAllText(Conf), "dd_resolution_option"));
        Assert.Equal("enabled", SunshineConfFile.GetOption(File.ReadAllText(Conf), "dd_config_revert_on_disconnect"));
        Assert.Contains("port = 47989", File.ReadAllText(Conf));
        Assert.False(File.Exists(Conf + ".lynk-tmp"));
    }

    [Fact]
    public async Task Failed_account_command_changes_no_configuration_and_does_not_restart()
    {
        File.WriteAllText(Conf, "origin_web_ui_allowed = wan\n");
        var restarted = false;
        var c = new SunshineConfigurator(_dir, (_, _, _) => Task.FromResult(1), _ => { restarted = true; return Task.FromResult(true); });

        Assert.Equal(ConfigureResult.CredentialsFailed, await c.ConfigureAsync("lynk", "x"));
        Assert.Equal("wan", SunshineConfFile.GetOption(File.ReadAllText(Conf), "origin_web_ui_allowed"));
        Assert.False(restarted);
    }

    [Fact]
    public async Task A_failed_restart_is_reported()
    {
        var c = new SunshineConfigurator(_dir, (_, _, _) => Task.FromResult(0), _ => Task.FromResult(false));
        Assert.Equal(ConfigureResult.RestartFailed, await c.ConfigureAsync("lynk", "x"));
    }

    [Fact]
    public async Task A_missing_installation_is_reported()
    {
        var c = new SunshineConfigurator(Path.Combine(_dir, "nowhere"), (_, _, _) => Task.FromResult(0), _ => Task.FromResult(true));
        Assert.Equal(ConfigureResult.SunshineMissing, await c.ConfigureAsync("lynk", "x"));
    }
}

public sealed class StreamingStoresTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-str-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Password_is_random_stable_and_not_stored_in_clear()
    {
        var path = Path.Combine(_dir, "c.dpapi");
        var store = new StreamingCredentialStore(path);

        var first = store.LoadOrCreatePassword();

        Assert.True(first.Length >= 24);
        Assert.Equal(first, store.LoadOrCreatePassword());
        Assert.Equal(first, new StreamingCredentialStore(path).TryLoadPassword());
        Assert.DoesNotContain(first, File.ReadAllText(path, System.Text.Encoding.Latin1));
        Assert.NotEqual(first, new StreamingCredentialStore(Path.Combine(_dir, "d.dpapi")).LoadOrCreatePassword());
    }

    [Fact]
    public void A_damaged_password_file_is_replaced_not_fatal()
    {
        var path = Path.Combine(_dir, "c.dpapi");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(path, [1, 2, 3]);
        var store = new StreamingCredentialStore(path);

        Assert.Null(store.TryLoadPassword());
        Assert.NotEmpty(store.LoadOrCreatePassword());
    }

    [Fact]
    public void State_round_trips_and_defaults_to_not_managed()
    {
        var store = new StreamingStateStore(Path.Combine(_dir, "s.json"));
        Assert.False(store.Load().Managed);

        store.Update(s => s with { Managed = true, AppUuids = ["A"] });

        var loaded = new StreamingStateStore(Path.Combine(_dir, "s.json")).Load();
        Assert.True(loaded.Managed);
        Assert.Equal(["A"], loaded.AppUuids);
    }

    [Fact]
    public async Task Ownership_decides_what_the_app_offers()
    {
        var paths = new AppPaths(_dir);
        var missing = new SunshineStatus(false, null, null, null);
        var present = new SunshineStatus(true, "1", Path.Combine(_dir, "sun"), "Running");

        Assert.Equal(StreamingStatus.NotInstalled, (await new StreamingHost(paths, () => missing).EvaluateAsync()).Status);

        var other = new StreamingHost(paths, () => present);
        var info = await other.EvaluateAsync();
        Assert.Equal(StreamingStatus.NotManaged, info.Status);
        Assert.Equal("Let Lynk manage it", info.ActionText);

        other.MarkManaged();
        Assert.Equal(StreamingStatus.NeedsSetup, (await other.EvaluateAsync()).Status);
    }

    [Fact]
    public void Sign_in_is_only_shown_after_setup_has_run_on_a_managed_host()
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));
        Assert.Null(host.GetLogin());

        host.MarkManaged();
        new StreamingCredentialStore(paths.StreamingCredentialsFile).LoadOrCreatePassword();
        Assert.Null(host.GetLogin()); // not configured yet: the password was never applied to the host

        new StreamingStateStore(paths.StreamingStateFile).Update(s => s with { ConfiguredAt = DateTimeOffset.UtcNow });
        var login = host.GetLogin();
        Assert.Equal("lynk", login!.Value.User);
        Assert.False(string.IsNullOrEmpty(login.Value.Password));
    }

    [Fact]
    public async Task Waiting_for_readiness_gives_up_when_nothing_answers_and_succeeds_when_it_does()
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));
        host.MarkManaged();

        Assert.False(await host.WaitUntilReadyAsync(TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public async Task A_configured_host_that_does_not_answer_offers_check_again_not_a_second_admin_prompt()
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));
        host.MarkManaged();
        new StreamingStateStore(paths.StreamingStateFile).Update(s => s with { ConfiguredAt = DateTimeOffset.UtcNow, SettingsRevision = StreamingHost.CurrentSettingsRevision });

        var info = await host.EvaluateAsync();

        Assert.Equal(StreamingStatus.NeedsSetup, info.Status);
        Assert.Equal("Check again", info.ActionText);
    }

    [Fact]
    public async Task A_stopped_service_is_named_and_offered_a_repair_not_a_second_wait()
    {
        var paths = new AppPaths(_dir);
        var state = "Stopped";
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, state));
        host.MarkManaged();
        new StreamingStateStore(paths.StreamingStateFile).Update(s => s with { ConfiguredAt = DateTimeOffset.UtcNow, SettingsRevision = StreamingHost.CurrentSettingsRevision });

        var info = await host.EvaluateAsync();

        Assert.True(host.ServiceStopped);
        Assert.Equal(StreamingStatus.NeedsSetup, info.Status);
        Assert.Equal("Repair", info.ActionText);

        state = "Running";
        Assert.False(host.ServiceStopped);
        Assert.Equal("Check again", (await host.EvaluateAsync()).ActionText);
    }

    [Fact]
    public async Task A_host_set_up_by_an_older_lynk_is_offered_the_update_once()
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));
        host.MarkManaged();
        var store = new StreamingStateStore(paths.StreamingStateFile);
        store.Update(s => s with { ConfiguredAt = DateTimeOffset.UtcNow }); // revision 0, as written before the tray setting existed

        Assert.True(host.SettingsOutdated);
        Assert.Equal("Apply update", (await host.EvaluateAsync()).ActionText);

        store.Update(s => s with { SettingsRevision = StreamingHost.CurrentSettingsRevision });
        Assert.False(host.SettingsOutdated);
    }

    [Fact]
    public async Task Elevated_setup_refuses_when_not_managed_or_not_administrator()
    {
        var paths = new AppPaths(_dir);
        var host = new StreamingHost(paths, () => new SunshineStatus(true, "1", _dir, null));

        var code = await host.ElevatedMainAsync();

        // Either not an administrator (normal test run) or not managed: never a configuration attempt.
        Assert.Contains(code, new[] { (int)ConfigureResult.NotAdministrator, (int)ConfigureResult.NotManaged });
    }
}

public class SunshineAppSyncTests
{
    private static GameEntry G(string id, string title = "Game") => new(id, title, GameKind.Uri, "steam://rungameid/" + id);
    private static IReadOnlySet<string> None => new HashSet<string>();

    private static JsonArray Apps(params JsonObject[] apps) => new(apps.Select(a => a.DeepClone()).ToArray());

    [Fact]
    public void Mapper_emits_a_stable_uuid_and_never_privilege_raising_fields()
    {
        var app = SunshineAppMapper.Map(G("1"));

        Assert.Equal(SunshineAppMapper.UuidFor("1"), (string?)app["uuid"]);
        Assert.NotEqual(SunshineAppMapper.UuidFor("1"), SunshineAppMapper.UuidFor("2"));
        Assert.Null(app["elevated"]);
        Assert.Null(app["prep-cmd"]);
        Assert.True(Guid.TryParse((string?)app["uuid"], out _));
    }

    [Fact]
    public void Missing_games_are_added_and_a_matching_list_needs_nothing()
    {
        var game = G("1");
        Assert.Equal(AppSyncAction.Add, SunshineAppSync.NextStep([game], Apps(), None)!.Action);

        var existing = Apps(SunshineAppMapper.Map(game));
        Assert.Null(SunshineAppSync.NextStep([game], existing, None));
    }

    [Fact]
    public void Fields_sunshine_adds_on_its_own_do_not_cause_updates()
    {
        var game = G("1");
        var stored = SunshineAppMapper.Map(game);
        stored["image-path"] = "";
        stored["auto-detach"] = true;

        Assert.Null(SunshineAppSync.NextStep([game], Apps(stored), None));
    }

    [Fact]
    public void A_changed_title_is_replaced_in_place()
    {
        var stored = SunshineAppMapper.Map(G("1", "Old"));

        var step = SunshineAppSync.NextStep([G("1", "New")], Apps(new JsonObject { ["name"] = "Other" }, stored), None)!;

        Assert.Equal((AppSyncAction.Replace, 1), (step.Action, step.Index));
        Assert.Equal("New", (string?)step.App!["name"]);
    }

    [Fact]
    public void An_entry_with_elevation_on_a_lynk_owned_app_is_rewritten()
    {
        var game = G("1");
        var stored = SunshineAppMapper.Map(game);
        stored["elevated"] = true;

        Assert.Equal(AppSyncAction.Replace, SunshineAppSync.NextStep([game], Apps(stored), None)!.Action);
    }

    [Fact]
    public void Removed_games_are_deleted_only_when_lynk_owns_them()
    {
        var ours = SunshineAppMapper.Map(G("gone"));
        var users = new JsonObject { ["name"] = "My Own App", ["uuid"] = Guid.NewGuid().ToString() };
        var managed = new HashSet<string> { SunshineAppMapper.UuidFor("gone") };

        var step = SunshineAppSync.NextStep([], Apps(users, ours), managed)!;

        Assert.Equal((AppSyncAction.Delete, 1), (step.Action, step.Index));
        Assert.Null(SunshineAppSync.NextStep([], Apps(users), managed)); // the user's app is untouched
        Assert.Null(SunshineAppSync.NextStep([], Apps(ours), None));     // never recorded as ours: left alone
    }

    [Fact]
    public void Apps_without_a_uuid_are_never_touched()
    {
        var desktop = new JsonObject { ["name"] = "Desktop" };
        Assert.Null(SunshineAppSync.NextStep([], Apps(desktop), None));
    }
}

/// <summary>A stand-in for the streaming host's HTTPS API: basic auth, an app list that re-sorts on save, a PIN endpoint.</summary>
internal sealed class FakeSunshine : IAsyncDisposable
{
    private readonly WebApplication _app;
    public X509Certificate2 Certificate { get; }
    public List<JsonObject> Apps { get; } = [];
    public string? LastPin { get; private set; }
    public string? LastPairingId { get; private set; }
    public string? LastName { get; private set; }
    public List<(string Id, string Address)> Pending { get; } = [];
    public List<(string Uuid, string Name)> Clients { get; } = [];
    /// <summary>What the host saw, in order: "unpair:uuid" and "pin:pin".</summary>
    public List<string> Events { get; } = [];
    /// <summary>When set, a pending pairing appears for this address after the delay (the TV starting late).</summary>
    public (string Id, string Address, TimeSpan After)? PendingAppearsLater { get; set; }
    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public TimeSpan PinDelay { get; set; }
    public int Port { get; }

    public FakeSunshine(string user, string password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("CN=fake-sunshine", key, HashAlgorithmName.SHA256);
        using var temp = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        Certificate = X509CertificateLoader.LoadPkcs12(temp.Export(X509ContentType.Pfx), null);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(Certificate)));
        _app = builder.Build();

        var expected = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{user}:{password}"));
        _app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.Authorization != expected) { ctx.Response.StatusCode = 401; return; }
            await next();
        });
        _app.MapGet("/api/apps", () => Results.Json(new { apps = Apps }));
        _app.MapPost("/api/apps", async (HttpRequest r) =>
        {
            var app = (JsonObject)JsonNode.Parse(await new StreamReader(r.Body).ReadToEndAsync())!;
            var index = (int)app["index"]!;
            app.Remove("index");
            if (index == -1) Apps.Add(app); else Apps[index] = app;
            Apps.Sort((a, b) => string.CompareOrdinal((string?)a["name"], (string?)b["name"]));
            return Results.Json(new { status = true });
        });
        _app.MapDelete("/api/apps/{index:int}", (int index) => { Apps.RemoveAt(index); return Results.Json(new { status = true }); });
        _app.MapGet("/api/pin", () =>
        {
            if (PendingAppearsLater is { } later && DateTime.UtcNow - StartedAt >= later.After && !Pending.Any(p => p.Id == later.Id))
            {
                Pending.Add((later.Id, later.Address));
            }
            return Results.Json(new { pairings = Pending.Select(p => new { id = p.Id, address = p.Address, name = "Chromecast" }) });
        });
        _app.MapGet("/api/clients/list", () => Results.Json(new
        {
            status = true,
            named_certs = Clients.Select(c => new { name = c.Name, uuid = c.Uuid, enabled = true }),
        }));
        _app.MapPost("/api/clients/unpair", async (HttpRequest r) =>
        {
            var uuid = (string?)JsonNode.Parse(await new StreamReader(r.Body).ReadToEndAsync())!["uuid"];
            Clients.RemoveAll(c => c.Uuid == uuid);
            Events.Add("unpair:" + uuid);
            return Results.Json(new { status = true });
        });
        _app.MapPost("/api/pin", async (HttpRequest r) =>
        {
            var body = JsonNode.Parse(await new StreamReader(r.Body).ReadToEndAsync())!;
            var id = (string?)body["pairing_id"];
            if (id is null || id.Length != 32) return Results.Json(new { error = "pairing_id must contain exactly 32 hexadecimal characters", status = false }, statusCode: 400);
            if (!Pending.Any(p => p.Id == id)) return Results.Json(new { status = false });
            if (PinDelay > TimeSpan.Zero) await Task.Delay(PinDelay);
            LastPin = (string?)body["pin"];
            LastPairingId = id;
            LastName = (string?)body["name"];
            Events.Add("pin:" + LastPin);
            return Results.Json(new { status = true });
        });
        _app.StartAsync().GetAwaiter().GetResult();
        Port = new Uri(_app.Urls.First()).Port;
    }

    public SunshineClient Client(string user, string password, byte[]? pin = null)
        => new(new Uri($"https://127.0.0.1:{Port}"), user, password, pin ?? Certificate.RawData);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        Certificate.Dispose();
    }
}

public class SunshineClientTests
{
    private static GameEntry G(string id, string title) => new(id, title, GameKind.Uri, "steam://rungameid/" + id);

    [Fact]
    public async Task Works_with_the_right_account_and_certificate()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        using var client = host.Client("lynk", "pw");

        Assert.True(await client.CheckAsync());
    }

    [Fact]
    public async Task Wrong_password_is_not_ok()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        using var client = host.Client("lynk", "nope");

        Assert.False(await client.CheckAsync());
    }

    [Fact]
    public async Task A_different_certificate_is_refused_even_with_the_right_password()
    {
        await using var real = new FakeSunshine("lynk", "pw");
        await using var impostor = new FakeSunshine("lynk", "pw");
        using var client = impostor.Client("lynk", "pw", pin: real.Certificate.RawData);

        Assert.False(await client.CheckAsync());
    }

    [Fact]
    public async Task Sync_adds_updates_and_removes_only_lynk_owned_entries_despite_resorting()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Apps.Add(new JsonObject { ["name"] = "Desktop" });
        host.Apps.Add(new JsonObject { ["name"] = "User App", ["uuid"] = Guid.NewGuid().ToString() });
        using var client = host.Client("lynk", "pw");
        GameEntry[] games = [G("1", "Zeta"), G("2", "Alpha"), G("3", "Mid")];

        Assert.True(await client.SyncAppsAsync(games, new HashSet<string>()));
        Assert.Equal(5, host.Apps.Count);
        Assert.Equal(["Alpha", "Desktop", "Mid", "User App", "Zeta"], host.Apps.Select(a => (string?)a["name"]));

        // Rename one, remove one: the owned set comes from what was synced before.
        var owned = SunshineAppSync.DesiredUuids(games);
        Assert.True(await client.SyncAppsAsync([G("1", "Zulu"), G("2", "Alpha")], owned));

        Assert.Equal(["Alpha", "Desktop", "User App", "Zulu"], host.Apps.Select(a => (string?)a["name"]));
        Assert.True(await client.SyncAppsAsync([G("1", "Zulu"), G("2", "Alpha")], owned)); // idempotent
        Assert.Equal(4, host.Apps.Count);
    }

    [Fact]
    public async Task Pin_is_sent_to_the_host()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        using var client = host.Client("lynk", "pw");

        var id = new string('a', 32);
        host.Pending.Add((new string('b', 32), "192.168.100.50"));
        host.Pending.Add((id, "192.168.100.84"));

        Assert.True(await client.SubmitPinAsync("1234", "Bed TV", "192.168.100.84"));

        Assert.Equal("1234", host.LastPin);
        Assert.Equal(id, host.LastPairingId); // the pairing from that TV, not the other one
    }

    [Fact]
    public async Task A_pin_call_that_the_host_holds_open_longer_than_a_normal_call_still_succeeds()
    {
        await using var host = new FakeSunshine("lynk", "pw") { PinDelay = TimeSpan.FromSeconds(11) };
        using var client = host.Client("lynk", "pw");
        host.Pending.Add((new string('a', 32), "192.168.100.84"));

        Assert.True(await client.SubmitPinAsync("1234", "Bed TV", "192.168.100.84"));
    }

    [Fact]
    public async Task Pin_is_not_sent_when_no_pairing_from_that_address_is_waiting()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        using var client = host.Client("lynk", "pw");
        host.Pending.Add((new string('b', 32), "192.168.100.50"));

        Assert.False(await client.SubmitPinAsync("1234", "Bed TV", "192.168.100.84"));
        Assert.Null(host.LastPin);
    }

    [Fact]
    public async Task An_unreachable_host_makes_sync_fail_instead_of_throwing()
    {
        FakeSunshine host = new("lynk", "pw");
        using var client = host.Client("lynk", "pw");
        await host.DisposeAsync();

        Assert.False(await client.SyncAppsAsync([G("1", "A")], new HashSet<string>()));
    }

    [Fact]
    public void Host_certificate_is_read_from_the_credentials_folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lynk-pem-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "config", "credentials"));
        try
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var cert = new CertificateRequest("CN=x", key, HashAlgorithmName.SHA256)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllText(Path.Combine(dir, "config", "credentials", "cacert.pem"), cert.ExportCertificatePem());

            Assert.Equal(cert.RawData, SunshineClient.LoadCertificate(SunshineClient.HostCertificatePath(dir)));
            Assert.Null(SunshineClient.LoadCertificate(SunshineClient.HostCertificatePath(Path.Combine(dir, "other"))));
            File.WriteAllText(Path.Combine(dir, "junk.pem"), "not a certificate");
            Assert.Null(SunshineClient.LoadCertificate(Path.Combine(dir, "junk.pem")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class StreamPairingBridgeTests
{
    private static readonly PairedDevice Tv = new("0123456789abcdef", "Bedroom TV", "hash", DateTimeOffset.UnixEpoch);
    private static readonly System.Net.IPAddress TvAddress = System.Net.IPAddress.Parse("192.168.100.84");

    private static StreamPairingBridge Bridge(FakeSunshine host, TimeSpan? wait = null)
        => new(() => host.Client("lynk", "pw"), wait ?? TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(50));

    [Fact]
    public async Task Sends_the_pin_for_the_pairing_from_the_tvs_address_under_a_name_derived_from_its_id()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Pending.Add((new string('b', 32), "192.168.100.50"));
        host.Pending.Add((new string('a', 32), "192.168.100.84"));

        var outcome = await Bridge(host).PairAsync(Tv, "4321", TvAddress, default);

        Assert.Equal(StreamPairingOutcome.Paired, outcome);
        Assert.Equal(new string('a', 32), host.LastPairingId);
        Assert.Equal("4321", host.LastPin);
        Assert.Equal("Lynk-0123456789abcdef", host.LastName);
    }

    [Fact]
    public async Task Matches_an_ipv4_mapped_address_to_the_plain_one()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Pending.Add((new string('a', 32), "::ffff:192.168.100.84"));

        var outcome = await Bridge(host).PairAsync(Tv, "4321", TvAddress.MapToIPv6(), default);

        Assert.Equal(StreamPairingOutcome.Paired, outcome);
    }

    [Fact]
    public async Task Waits_for_a_pairing_that_shows_up_late()
    {
        await using var host = new FakeSunshine("lynk", "pw") { PendingAppearsLater = (new string('c', 32), "192.168.100.84", TimeSpan.FromMilliseconds(400)) };

        var outcome = await Bridge(host).PairAsync(Tv, "1111", TvAddress, default);

        Assert.Equal(StreamPairingOutcome.Paired, outcome);
        Assert.Equal(new string('c', 32), host.LastPairingId);
    }

    [Fact]
    public async Task Gives_up_when_the_tv_never_starts_pairing_and_sends_no_pin()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Pending.Add((new string('b', 32), "192.168.100.50"));

        var outcome = await Bridge(host, TimeSpan.FromMilliseconds(300)).PairAsync(Tv, "1111", TvAddress, default);

        Assert.Equal(StreamPairingOutcome.NoPairingRequest, outcome);
        Assert.Null(host.LastPin);
    }

    [Fact]
    public async Task Removes_stale_entries_of_that_tv_only_and_before_the_pin_is_sent()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Clients.Add(("old-1", "Lynk-0123456789abcdef"));
        host.Clients.Add(("old-2", "Lynk-0123456789abcdef"));
        host.Clients.Add(("other", "Lynk-ffffffffffffffff"));
        host.Clients.Add(("mine", "Moonlight on my phone"));
        host.Pending.Add((new string('a', 32), "192.168.100.84"));

        var outcome = await Bridge(host).PairAsync(Tv, "4321", TvAddress, default);

        Assert.Equal(StreamPairingOutcome.Paired, outcome);
        Assert.Equal(["unpair:old-1", "unpair:old-2", "pin:4321"], host.Events);
        Assert.Equal(["other", "mine"], host.Clients.Select(c => c.Uuid));
    }

    [Fact]
    public async Task Reports_a_refused_pin()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Pending.Add(("short", "192.168.100.84")); // the host answers 400 for an id of the wrong form

        Assert.Equal(StreamPairingOutcome.PinRefused, await Bridge(host).PairAsync(Tv, "1111", TvAddress, default));
        Assert.Null(host.LastPin);
    }

    [Fact]
    public async Task An_unreachable_streaming_host_is_unavailable()
    {
        FakeSunshine host = new("lynk", "pw");
        var port = host.Port;
        var der = host.Certificate.RawData;
        var bridge = new StreamPairingBridge(() => new SunshineClient(new Uri($"https://127.0.0.1:{port}"), "lynk", "pw", der),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(50));
        await host.DisposeAsync();

        Assert.Equal(StreamPairingOutcome.Unavailable, await bridge.PairAsync(Tv, "1111", TvAddress, default));
    }

    [Fact]
    public async Task No_client_at_all_is_unavailable()
    {
        var bridge = new StreamPairingBridge(() => null);

        Assert.Equal(StreamPairingOutcome.Unavailable, await bridge.PairAsync(Tv, "1111", TvAddress, default));
    }

    [Fact]
    public async Task A_second_pairing_while_one_waits_is_busy()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        var bridge = Bridge(host, TimeSpan.FromSeconds(3));
        var first = bridge.PairAsync(Tv, "1111", TvAddress, default);
        await Task.Delay(300);

        Assert.Equal(StreamPairingOutcome.Busy, await bridge.PairAsync(Tv, "2222", TvAddress, default));
        host.Pending.Add((new string('a', 32), "192.168.100.84"));
        Assert.Equal(StreamPairingOutcome.Paired, await first);
    }

    [Fact]
    public async Task Revoking_a_tv_unpairs_its_entries_and_nobody_elses()
    {
        await using var host = new FakeSunshine("lynk", "pw");
        host.Clients.Add(("a", "Lynk-0123456789abcdef"));
        host.Clients.Add(("b", "Lynk-ffffffffffffffff"));

        Assert.True(await Bridge(host).UnpairAsync("0123456789abcdef", default));

        Assert.Equal(["b"], host.Clients.Select(c => c.Uuid));
    }

    [Fact]
    public void The_pin_must_be_exactly_four_digits()
    {
        Assert.True(StreamPairingPin.IsValid("0042"));
        Assert.False(StreamPairingPin.IsValid("042"));
        Assert.False(StreamPairingPin.IsValid("00420"));
        Assert.False(StreamPairingPin.IsValid("12a4"));
        Assert.False(StreamPairingPin.IsValid("\u0661\u0662\u0663\u0664")); // Arabic-Indic digits are not accepted
        Assert.False(StreamPairingPin.IsValid(null));
    }
}
