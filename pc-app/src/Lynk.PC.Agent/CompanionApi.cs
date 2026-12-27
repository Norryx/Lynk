using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using Lynk.PC.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Agent;

/// <summary>Wire shape of <c>HostStatus</c> in host-api.openapi.yaml.</summary>
public sealed record HostStatusDto(
    string HostId,
    string DisplayName,
    string State,
    string ApiVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SunshineReady,
    string? ActiveSessionId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxVideoHeight = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SleepAllowed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ScreenReady = null);

public sealed record PairingStartDto(string? DeviceName, string? Commit, string? ClaimSecretHash, string? DeviceType = null);
public sealed record PairingRevealDto(string? TvNonce);
public sealed record PairingClaimDto(string? ClaimSecret);
public sealed record StreamPairingDto(string? Pin);

/// <summary>Everything the API needs from the host application.</summary>
public sealed record CompanionApiOptions(
    HostLifecycleManager Lifecycle,
    AppSettings Settings,
    AppVersionInfo Version,
    X509Certificate2 Certificate,
    PairingService Pairing,
    DeviceAuthenticator Authenticator,
    GameCatalog Games,
    IGameStatusReader GameStatus,
    IGameArtwork Artwork,
    IGameStopper GameStopper,
    LaunchService Launches,
    IStreamPairing StreamPairing,
    IPAddress ListenAddress,
    int Port = ApiDefaults.Port,
    Func<IPAddress?, WakeTarget?>? Wake = null,
    IGameControllerSupport? Controllers = null,
    Func<int?>? MaxVideoHeight = null,
    PcSleep? Sleep = null,
    DeviceActivity? Activity = null,
    StreamGate? Gate = null,
    Func<string, ScreenSize, bool>? ReportScreen = null,
    Action? ClearDesktop = null);

/// <summary>
/// The per-user companion API, HTTPS only with the host identity certificate. Requests from
/// non-private remote addresses are refused. Only /health and the pairing calls are public;
/// everything else needs a paired device credential.
/// </summary>
public static class CompanionApi
{
    public const string ApiPrefix = "/api/v1";
    private const string DeviceItem = "lynk.device";
    public const int NetworkTestBytes = 8 * 1024 * 1024;

    public static WebApplication Build(CompanionApiOptions o, Action<ILoggingBuilder>? configureLogging = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 4096;
            k.Listen(o.ListenAddress, o.Port, listen => listen.UseHttps(o.Certificate));
        });
        builder.Logging.ClearProviders();
        configureLogging?.Invoke(builder.Logging);

        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (!NetworkFilter.IsAllowed(ctx.Connection.RemoteIpAddress))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next();
        });
        MapEndpoints(app, o);
        return app;
    }

    internal static IResult Error(int status, string code, string message, bool retryable = false)
        => Results.Json(new { code, message, retryable }, statusCode: status);

    private static void MapEndpoints(IEndpointRouteBuilder routes, CompanionApiOptions o)
    {
        HostStatusDto Status()
        {
            var s = o.Lifecycle.Current;
            return new HostStatusDto(o.Settings.HostId, o.Settings.DisplayName, s.State.ToApiName() ?? "error",
                o.Version.ApiVersion, null, s.ActiveSessionId);
        }

        var api = routes.MapGroup(ApiPrefix);

        api.MapGet("/health", () =>
            o.Lifecycle.Current.State.ToApiName() is null
                ? Error(StatusCodes.Status503ServiceUnavailable, "host_unavailable", "Host is not running.", retryable: true)
                : Results.Json(Status()));

        var pairing = api.MapGroup("/pairing/challenges");

        pairing.MapPost("", (PairingStartDto body, HttpContext ctx) =>
        {
            var remote = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var (started, error) = o.Pairing.Start(body.DeviceName, body.Commit, body.ClaimSecretHash, remote, body.DeviceType);
            if (started is null) return Failure(error!.Value);
            return Results.Json(
                new { challengeId = started.ChallengeId, pcNonce = started.PcNonceHex, expiresAt = started.ExpiresAt },
                statusCode: StatusCodes.Status201Created);
        });

        pairing.MapPost("/{id}/reveal", (string id, PairingRevealDto body) =>
            o.Pairing.Reveal(id, body.TvNonce) switch
            {
                PairingOutcome.Ok => Results.NoContent(),
                PairingOutcome.Failed f => Failure(f.Error),
                _ => Failure(PairingError.NotFound),
            });

        pairing.MapPost("/{id}/claim", (string id, PairingClaimDto body) =>
            o.Pairing.Claim(id, body.ClaimSecret) switch
            {
                PairingOutcome.Pending => Results.Json(new { status = "pending" }, statusCode: StatusCodes.Status202Accepted),
                PairingOutcome.Approved a => Results.Json(new { status = "approved", credential = a.Credential, hostId = o.Settings.HostId }),
                PairingOutcome.Failed f => Failure(f.Error),
                _ => Failure(PairingError.NotFound),
            });

        var authed = api.MapGroup("").AddEndpointFilter(async (ctx, next) =>
        {
            var header = ctx.HttpContext.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..].Trim() : null;
            var device = o.Authenticator.Authenticate(token);
            if (device is null) return Error(StatusCodes.Status401Unauthorized, "unauthorized", "A valid device credential is required.");
            ctx.HttpContext.Items[DeviceItem] = device;
            o.Activity?.Record(device.Id, ctx.HttpContext.Connection.RemoteIpAddress);
            return await next(ctx);
        });

        // A phone or tablet adds the size of its own screen and learns whether the PC can stream exactly that.
        authed.MapGet("/host/status", (HttpContext ctx, string? screen) => Results.Json(
            Status() with
            {
                MaxVideoHeight = o.MaxVideoHeight?.Invoke(),
                SleepAllowed = o.Sleep?.Allowed,
                ScreenReady = ScreenSize.TryParse(screen, out var size) ? o.ReportScreen?.Invoke(CallerId(ctx), size) : null,
            }));

        // No body: there is nothing to choose. The permission is set on the PC only.
        authed.MapPost("/host/sleep", () => (o.Sleep?.Request() ?? SleepOutcome.NotAllowed) switch
        {
            SleepOutcome.Accepted => Results.Json(new { status = "sleeping" }, statusCode: StatusCodes.Status202Accepted),
            SleepOutcome.Busy => Error(409, "host_busy", "A game is starting or a TV is streaming.", retryable: true),
            _ => Error(403, "sleep_not_allowed", "Putting the PC to sleep from a TV is turned off on the PC."),
        });

        // Only for a paired TV: /health and /host/status must not carry the hardware address.
        authed.MapGet("/host/wake", (HttpContext ctx) =>
            o.Wake?.Invoke(ctx.Connection.LocalIpAddress) is { } w
                ? Results.Json(new { mac = w.Mac, broadcast = w.Broadcast })
                : Error(404, "wake_unavailable", "The PC cannot tell which network adapter to wake."));

        // The TV sees ids, titles and flags only; never the path or link behind a game.
        object GameBody(GameEntry g, GameUpdate? update, bool? running = null, bool closing = false) => new
        {
            id = g.Id,
            title = g.Title,
            launchable = o.Games.IsLaunchable(g),
            lastPlayedAt = g.LastPlayedAt,
            artworkUrl = o.Artwork.Has(g) ? $"{ApiPrefix}/games/{g.Id}/artwork" : null,
            updating = update is { Pending: false },
            updatePending = update is { Pending: true },
            updatePaused = update is { Paused: true },
            updateProgress = update?.Percent,
            running,
            closing,
            controllerSupport = o.Controllers?.Of(g),
            desktop = g.Kind == GameKind.Desktop,
            bigPicture = g.IsBigPicture,
        };

        authed.MapGet("/games", () => Results.Json(new
        {
            items = o.Games.VisibleGames.Select(g => GameBody(g, o.Games.UpdateOf(g.Id))),
        }));

        // One game with its update state read from the launcher's files right now (the list uses the last scan).
        authed.MapGet("/games/{gameId}", (string gameId) =>
            o.Games.Find(gameId) is { } g
                ? Results.Json(GameBody(g, o.GameStatus.Read(g), o.GameStopper.IsRunning(g), o.GameStopper.IsClosing(g)))
                : Error(404, "game_not_found", "That game is not on the PC any more."));

        static string CallerId(HttpContext ctx) => ((PairedDevice)ctx.Items[DeviceItem]!).Id;
        static IResult StreamingElsewhere() =>
            Error(409, "host_streaming_elsewhere", "The PC is streaming to another device.", retryable: true);

        // Closes the game's programs on the PC. The streaming host cannot: a launcher-started game is not its child.
        authed.MapPost("/games/{gameId}/stop", async (string gameId, HttpContext ctx, CancellationToken ct) =>
        {
            if (o.Games.Find(gameId) is not { } g) return Error(404, "game_not_found", "That game is not on the PC any more.");
            if (o.Gate?.Allows(CallerId(ctx)) == false) return StreamingElsewhere();
            return await o.GameStopper.StopAsync(g, ct).ConfigureAwait(false) switch
            {
                GameStopResult.Stopped => Results.Json(new { status = "stopped" }),
                GameStopResult.NotRunning => Results.Json(new { status = "not_running" }),
                GameStopResult.Unsupported => Results.Json(new { status = "unsupported" }),
                _ => Error(502, "stop_failed", "The game did not close.", retryable: true),
            };
        });

        authed.MapGet("/games/{gameId}/artwork", (string gameId, HttpContext ctx) =>
        {
            var file = o.Games.Find(gameId) is { } g ? o.Artwork.Load(g) : null;
            if (file is null) return Error(404, "artwork_not_found", "There is no picture for that game.");
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(file.Bytes, file.ContentType);
        });

        // No request body is read: the program to start comes from the PC catalog, never from the caller.
        authed.MapPost("/games/{gameId}/launch", (string gameId, HttpContext ctx) =>
        {
            if (o.Gate?.Allows(CallerId(ctx)) == false) return StreamingElsewhere();
            var (status, rejection) = o.Launches.Start(gameId);
            return rejection switch
            {
                LaunchRejection.None => Results.Json(LaunchBody(status!), statusCode: StatusCodes.Status202Accepted),
                LaunchRejection.GameNotFound => Error(404, "game_not_found", "That game is not on the PC any more."),
                LaunchRejection.Busy => Error(409, "host_busy", "A game is already starting or streaming.", retryable: true),
                _ => Error(409, "host_not_ready", "The PC is not ready yet.", retryable: true),
            };
        });

        // The TV's address comes from the connection, never from the body, so a TV cannot complete someone else's pairing.
        authed.MapPost("/streaming/pairing", async (StreamPairingDto body, HttpContext ctx, CancellationToken ct) =>
        {
            if (!StreamPairingPin.IsValid(body.Pin)) return Error(400, "invalid_pin", "The PIN must be four digits.");
            var remote = ctx.Connection.RemoteIpAddress;
            if (remote is null || ctx.Items[DeviceItem] is not PairedDevice device) return Error(400, "invalid_request", "The request is malformed.");

            return await o.StreamPairing.PairAsync(device, body.Pin!, remote, ct).ConfigureAwait(false) switch
            {
                StreamPairingOutcome.Paired => Results.Json(new { status = "paired" }),
                StreamPairingOutcome.Unavailable => Error(503, "streaming_unavailable", "Streaming is not ready on the PC.", retryable: true),
                StreamPairingOutcome.NoPairingRequest => Error(504, "pairing_request_missing", "The TV did not start its side of the pairing in time.", retryable: true),
                StreamPairingOutcome.PinRefused => Error(422, "pin_refused", "The streaming host did not accept the PIN."),
                _ => Error(409, "pairing_busy", "Another TV is being set up for streaming.", retryable: true),
            };
        });

        // The device asks right before it connects to the streaming host, which itself would let several devices in.
        authed.MapPost("/streaming/session", async (string? game, HttpContext ctx) =>
        {
            if (o.Gate?.TryBegin(CallerId(ctx)) == false) return StreamingElsewhere();
            // A streamed game is started by the streaming host, so this is where Lynk learns that it is played.
            if (o.Games.Find(game) is { } played)
            {
                try { await o.Games.MarkPlayedAsync(played.Id, DateTimeOffset.UtcNow).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a failed note must not stop the stream */ }
                if (played.Kind == GameKind.Desktop) o.ClearDesktop?.Invoke();
            }
            return Results.Json(new { status = "granted" });
        });

        // Fixed size and one at a time: it only lets a paired TV time the link, it is not a general download.
        var networkTest = new SemaphoreSlim(1, 1);
        authed.MapGet("/network/test", async (HttpContext ctx, CancellationToken ct) =>
        {
            if (!await networkTest.WaitAsync(0, ct).ConfigureAwait(false))
            {
                await Error(409, "test_busy", "A network check is already running.", retryable: true).ExecuteAsync(ctx).ConfigureAwait(false);
                return;
            }
            try
            {
                var chunk = new byte[64 * 1024];
                Random.Shared.NextBytes(chunk);
                ctx.Response.ContentType = "application/octet-stream";
                ctx.Response.ContentLength = NetworkTestBytes;
                for (var sent = 0; sent < NetworkTestBytes; sent += chunk.Length)
                {
                    await ctx.Response.Body.WriteAsync(chunk, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                networkTest.Release();
            }
        });

        authed.MapGet("/launches/{launchId}", (string launchId) =>
            o.Launches.Get(launchId) is { } s
                ? Results.Json(LaunchBody(s))
                : Error(404, "launch_not_found", "Unknown launch."));
    }

    private static object LaunchBody(LaunchStatus s) => new
    {
        launchId = s.LaunchId,
        gameId = s.GameId,
        state = LaunchStatus.StateName(s.State),
        errorCode = s.ErrorCode,
    };

    private static IResult Failure(PairingError error) => error switch
    {
        PairingError.InvalidRequest => Error(400, "invalid_request", "The request is malformed."),
        PairingError.RateLimited => Error(429, "rate_limited", "Too many pairing attempts. Try again shortly.", retryable: true),
        PairingError.NotFound => Error(404, "pairing_not_found", "Unknown pairing challenge."),
        PairingError.CommitMismatch => Error(400, "commit_mismatch", "The revealed value does not match the commitment."),
        PairingError.AlreadyRevealed => Error(409, "pairing_already_revealed", "The challenge was already revealed."),
        PairingError.Expired => Error(410, "pairing_expired", "The pairing request expired."),
        PairingError.Rejected => Error(410, "pairing_rejected", "The pairing request was rejected on the PC."),
        PairingError.WrongSecret => Error(401, "unauthorized", "Wrong claim secret."),
        PairingError.AlreadyClaimed => Error(409, "pairing_already_claimed", "The credential was already collected."),
        _ => Error(500, "internal_error", "Unexpected error."),
    };
}

/// <summary>Only loopback and private-network peers may talk to the API.</summary>
public static class NetworkFilter
{
    public static bool IsAllowed(IPAddress? address)
    {
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }
        return false;
    }
}
