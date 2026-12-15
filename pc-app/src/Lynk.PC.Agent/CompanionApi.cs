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
    string? ActiveSessionId);

/// <summary>
/// The per-user companion API. Phase 1 serves only <c>GET /api/v1/health</c>, bound to loopback over
/// plain HTTP. Binding to a LAN interface needs TLS and authenticated pairing first (Phase 2).
/// </summary>
public static class CompanionApi
{
    public const string ApiPrefix = "/api/v1";

    /// <summary>Builds a web application hosted inside the caller's process (no Windows Service).</summary>
    /// <param name="port">Loopback port to listen on; 0 picks a free port.</param>
    public static WebApplication Build(
        HostLifecycleManager lifecycle,
        AppSettings settings,
        AppVersionInfo version,
        int port = ApiDefaults.Port,
        Action<ILoggingBuilder>? configureLogging = null)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(version);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Listen(System.Net.IPAddress.Loopback, port);
        });
        builder.Logging.ClearProviders();
        configureLogging?.Invoke(builder.Logging);

        var app = builder.Build();
        MapEndpoints(app, lifecycle, settings, version);
        return app;
    }

    internal static void MapEndpoints(IEndpointRouteBuilder routes, HostLifecycleManager lifecycle,
        AppSettings settings, AppVersionInfo version)
    {
        var api = routes.MapGroup(ApiPrefix);
        api.MapGet("/health", () =>
        {
            var snapshot = lifecycle.Current;
            var apiState = snapshot.State.ToApiName();
            if (apiState is null)
            {
                // Offline is never reported; if the agent is answering while Offline, it is mid-shutdown.
                return Results.Json(
                    new { code = "host_unavailable", message = "Host is not running.", retryable = true },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Json(new HostStatusDto(
                settings.HostId,
                settings.DisplayName,
                apiState,
                version.ApiVersion,
                SunshineReady: null,
                ActiveSessionId: snapshot.ActiveSessionId));
        });
    }
}
