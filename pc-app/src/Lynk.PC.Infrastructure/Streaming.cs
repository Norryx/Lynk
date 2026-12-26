using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lynk.PC.Core;
using Microsoft.Extensions.Logging;

namespace Lynk.PC.Infrastructure;

/// <summary>
/// What Lynk knows about the streaming host it manages. Its existence with <see cref="Managed"/> true
/// is Lynk's claim of ownership: Lynk never changes the credentials or configuration of a streaming
/// host it did not install or was not explicitly asked to take over.
/// </summary>
public sealed record StreamingState(
    bool Managed = false,
    DateTimeOffset? ManagedSince = null,
    DateTimeOffset? ConfiguredAt = null,
    List<string>? AppUuids = null,
    int SettingsRevision = 0,
    int? LinkSpeedMbps = null,
    bool VirtualDisplay = false,
    bool TurnOffMonitor = false,
    string? VirtualDisplayId = null,
    string? AudioOutputId = null,
    string? AudioOutputName = null,
    string? AudioAppliedId = null,
    List<string>? ScreenSizes = null);

public sealed class StreamingStateStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public StreamingState Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<StreamingState>(File.ReadAllText(path), Options) ?? new StreamingState()
                : new StreamingState();
        }
        catch (JsonException)
        {
            return new StreamingState();
        }
    }

    public void Save(StreamingState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
        File.Move(temp, path, overwrite: true);
    }

    public StreamingState Update(Func<StreamingState, StreamingState> change)
    {
        var next = change(Load());
        Save(next);
        return next;
    }
}

/// <summary>
/// The admin account Lynk creates for the streaming host's own interface. The user never sees or
/// types it. The password is random and kept DPAPI-protected for the current user.
/// </summary>
public sealed class StreamingCredentialStore(string path)
{
    public const string UserName = "lynk";

    public string LoadOrCreatePassword()
    {
        if (File.Exists(path))
        {
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                // Unreadable (different user or damaged): a new password is created and applied by the next setup.
            }
        }

        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', 'x').Replace('/', 'y').TrimEnd('=');
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));
        File.Move(temp, path, overwrite: true);
        return password;
    }

    public string? TryLoadPassword()
    {
        if (!File.Exists(path)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

/// <summary>
/// Speed of the slowest link between this PC and the TV. The patched streaming host (pc-app/sunshine)
/// sends video at 80 % of it; the official one ignores the setting.
/// </summary>
public static class LinkSpeed
{
    public const string Option = "video_link_speed_mbps";
    public const int Default = 100;
    public const int Min = 10;
    public const int Max = 10000;

    public static int Clamp(int mbps) => Math.Clamp(mbps, Min, Max);

    /// <summary>The value in the host's configuration, or the patched host's default when it has none.</summary>
    public static int Read(string sunshineDirectory)
    {
        try
        {
            var conf = SunshineConfigurator.ConfigPath(sunshineDirectory);
            return File.Exists(conf) && int.TryParse(SunshineConfFile.GetOption(File.ReadAllText(conf), Option), out var mbps)
                ? Clamp(mbps)
                : Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Default;
        }
    }

    /// <summary>True when the installed host knows the option. The patched build reports the same version as the official one.</summary>
    public static bool IsSupported(string sunshineDirectory)
    {
        try
        {
            var exe = Path.Combine(sunshineDirectory, "sunshine.exe");
            return File.Exists(exe) && File.ReadAllBytes(exe).AsSpan().IndexOf(Encoding.ASCII.GetBytes(Option)) >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>Minimal editor for Sunshine's <c>name = value</c> config file that keeps every other line as it was.</summary>
public static class SunshineConfFile
{
    public static string RemoveOption(string text, string key)
    {
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        return string.Join(newline, text.Split(["\r\n", "\n"], StringSplitOptions.None).Where(line =>
        {
            var eq = line.IndexOf('=');
            return eq <= 0 || line.TrimStart().StartsWith('#') || line[..eq].Trim() != key;
        }));
    }

    public static string SetOption(string text, string key, string value)
    {
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Split(["\r\n", "\n"], StringSplitOptions.None).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1); // the trailing newline is re-added below
        var line = $"{key} = {value}";
        var found = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith('#')) continue;
            var eq = trimmed.IndexOf('=');
            if (eq > 0 && trimmed[..eq].Trim() == key)
            {
                if (!found) lines[i] = line;
                else lines.RemoveAt(i--); // a duplicate would make the effective value ambiguous
                found = true;
            }
        }

        if (!found)
        {
            lines.Add(line);
        }
        return string.Join(newline, lines) + newline;
    }

    public static string? GetOption(string text, string key)
    {
        foreach (var raw in text.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith('#')) continue;
            var eq = trimmed.IndexOf('=');
            if (eq > 0 && trimmed[..eq].Trim() == key) return trimmed[(eq + 1)..].Trim();
        }
        return null;
    }
}

public enum ConfigureResult
{
    Ok,
    NotAdministrator,
    NotManaged,
    SunshineMissing,
    CredentialsFailed,
    ConfigFailed,
    RestartFailed,
    ControllerDriverFailed,
    VirtualDisplayFailed,
}

/// <summary>
/// The one step that needs administrator rights, because the streaming host's files are writable only
/// by administrators and SYSTEM: set the admin account, restrict its web interface to this PC (it is
/// otherwise reachable from the whole home network, and until an account exists anyone there could
/// create it), and restart the service so both take effect. Everything else goes through its local API.
/// </summary>
public sealed class SunshineConfigurator(
    string sunshineDirectory,
    Func<string, string, CancellationToken, Task<int>> setCredentials,
    Func<CancellationToken, Task<bool>> restartService,
    ILogger? logger = null,
    int? linkSpeedMbps = null,
    Func<bool>? licensedGamepadDriver = null,
    string? audioOutputId = null,
    string? audioAppliedId = null)
{
    public static string ConfigPath(string sunshineDirectory) => Path.Combine(sunshineDirectory, "config", "sunshine.conf");

    public async Task<ConfigureResult> ConfigureAsync(string user, string password, CancellationToken cancellationToken = default)
    {
        var conf = ConfigPath(sunshineDirectory);
        if (!Directory.Exists(Path.GetDirectoryName(conf))) return ConfigureResult.SunshineMissing;

        var exit = await setCredentials(user, password, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            logger?.LogError("Setting the streaming host account failed with exit code {Code}", exit);
            return ConfigureResult.CredentialsFailed;
        }

        try
        {
            var current = File.Exists(conf) ? await File.ReadAllTextAsync(conf, cancellationToken).ConfigureAwait(false) : "";
            var next = SunshineConfFile.SetOption(current, "origin_web_ui_allowed", "pc");
            // No tray icon or desktop notifications: to an everyday user a program they did not choose to run looks unwanted.
            next = SunshineConfFile.SetOption(next, "system_tray", "disabled");
            // Stream the display at the resolution the TV asks for (and restore it afterwards) instead of scaling the
            // desktop's own, possibly ultrawide, resolution down. ensure_active leaves other displays alone; the host's
            // default (disabled) switches all of these display options off.
            next = SunshineConfFile.SetOption(next, "dd_configuration_option", "ensure_active");
            next = SunshineConfFile.SetOption(next, "dd_resolution_option", "auto");
            // Put the monitor back as soon as the TV disconnects (Back, TV switched off), not only when the app is closed;
            // otherwise the PC stays at the TV's resolution until the game is quit.
            next = SunshineConfFile.SetOption(next, "dd_config_revert_on_disconnect", "enabled");
            // Without its paid gamepad driver the host still waits for it at every start. Naming the free one skips
            // part of that. A choice already in the file, or a PC that has the paid driver, is left alone.
            if (SunshineConfFile.GetOption(next, "gamepad_driver") is null && !(licensedGamepadDriver ?? PaidGamepadDriverInstalled)())
            {
                next = SunshineConfFile.SetOption(next, "gamepad_driver", "vigembus");
            }
            // Only when the user chose one, so a value edited by hand is not overwritten.
            if (linkSpeedMbps is { } mbps) next = SunshineConfFile.SetOption(next, LinkSpeed.Option, LinkSpeed.Clamp(mbps).ToString(CultureInfo.InvariantCulture));
            next = ApplyAudioSink(next, audioOutputId, audioAppliedId);
            var temp = conf + ".lynk-tmp";
            await File.WriteAllTextAsync(temp, next, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(temp, conf, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogError(ex, "Could not update the streaming host configuration");
            return ConfigureResult.ConfigFailed;
        }

        return await restartService(cancellationToken).ConfigureAwait(false) ? ConfigureResult.Ok : ConfigureResult.RestartFailed;
    }

    /// <summary>
    /// Names the sound device the TV should hear. Without a choice, only an entry Lynk wrote earlier is removed;
    /// one the user put there by hand stays.
    /// </summary>
    public static string ApplyAudioSink(string text, string? chosenId, string? previousId)
    {
        if (chosenId is not null) return SunshineConfFile.SetOption(text, "audio_sink", chosenId);
        return previousId is not null && SunshineConfFile.GetOption(text, "audio_sink") == previousId
            ? SunshineConfFile.RemoveOption(text, "audio_sink")
            : text;
    }

    private static bool PaidGamepadDriverInstalled()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\libvirtualhid_broker");
        return key is not null;
    }

    /// <summary>
    /// Points the host at the virtual screen, or back at the real monitor when <paramref name="deviceId"/> is null.
    /// <paramref name="previousId"/> is the screen Lynk chose earlier; any other choice in the file is the user's.
    /// </summary>
    public async Task<ConfigureResult> ApplyScreenAsync(string? deviceId, bool turnOffMonitor, string? previousId,
        CancellationToken cancellationToken = default)
    {
        var conf = ConfigPath(sunshineDirectory);
        try
        {
            var current = File.Exists(conf) ? await File.ReadAllTextAsync(conf, cancellationToken).ConfigureAwait(false) : "";
            var next = current;
            if (deviceId is not null)
            {
                next = SunshineConfFile.SetOption(next, "output_name", deviceId);
                next = SunshineConfFile.SetOption(next, "dd_configuration_option", turnOffMonitor ? "ensure_only_display" : "ensure_primary");
            }
            else if (previousId is not null && SunshineConfFile.GetOption(next, "output_name") == previousId)
            {
                next = SunshineConfFile.RemoveOption(next, "output_name");
            }
            if (next == current) return ConfigureResult.Ok;
            var temp = conf + ".lynk-tmp";
            await File.WriteAllTextAsync(temp, next, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(temp, conf, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogError(ex, "Could not update the streaming host configuration");
            return ConfigureResult.ConfigFailed;
        }
        return await restartService(cancellationToken).ConfigureAwait(false) ? ConfigureResult.Ok : ConfigureResult.RestartFailed;
    }

    /// <summary>Runs <c>sunshine.exe --creds</c>. The password is on that process's command line only for its short life.</summary>
    public static async Task<int> RunCredentialsCommandAsync(string sunshineDirectory, string user, string password, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(Path.Combine(sunshineDirectory, "sunshine.exe"))
        {
            WorkingDirectory = sunshineDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add("--creds");
        info.ArgumentList.Add(user);
        info.ArgumentList.Add(password);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("sunshine.exe did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        return process.ExitCode;
    }

    public static async Task<bool> RestartServiceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var service = new ServiceController("SunshineService");
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop();
                await WaitAsync(service, ServiceControllerStatus.Stopped, cancellationToken).ConfigureAwait(false);
            }
            service.Start();
            await WaitAsync(service, ServiceControllerStatus.Running, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.ServiceProcess.TimeoutException)
        {
            return false;
        }
    }

    private static async Task WaitAsync(ServiceController service, ServiceControllerStatus status, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            service.Refresh();
            if (service.Status == status) return;
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        }
        throw new System.ServiceProcess.TimeoutException();
    }
}

public sealed record SunshineApiResult(bool Ok, int StatusCode, string? Body);

/// <summary>
/// Client for the streaming host's local web API (basic auth). It trusts exactly the certificate the
/// host generated (read from its credentials folder), never an arbitrary one.
/// </summary>
public sealed class SunshineClient : IDisposable
{
    public const int DefaultPort = 47990;
    public static readonly TimeSpan PinTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;

    public SunshineClient(Uri baseAddress, string user, string password, byte[] pinnedCertificateDer, HttpMessageHandler? handler = null)
    {
        var pin = SHA256.HashData(pinnedCertificateDer);
        _http = new HttpClient(handler ?? new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is not null && CryptographicOperations.FixedTimeEquals(SHA256.HashData(cert.RawData), pin),
        })
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan, // each call sets its own limit below
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));
    }

    /// <summary>Where the host keeps its public certificate. The folder also holds the private key, so only administrators can read it.</summary>
    public static string HostCertificatePath(string sunshineDirectory) => Path.Combine(sunshineDirectory, "config", "credentials", "cacert.pem");

    /// <summary>Reads a PEM certificate (the public part only). Null if missing, unreadable or not a certificate.</summary>
    public static byte[]? LoadCertificate(string pemPath)
    {
        try
        {
            if (!File.Exists(pemPath)) return null;
            using var cert = X509Certificate2.CreateFromPem(File.ReadAllText(pemPath));
            return cert.RawData;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    private async Task<SunshineApiResult> SendAsync(HttpMethod method, string path, JsonNode? body = null, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
            ct = limit.Token;
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            return new SunshineApiResult(response.IsSuccessStatusCode, (int)response.StatusCode,
                await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new SunshineApiResult(false, 0, null);
        }
    }

    /// <summary>True when the account works and the host answers on its local API.</summary>
    public async Task<bool> CheckAsync(CancellationToken ct = default) => (await GetAppsAsync(ct).ConfigureAwait(false)) is not null;

    public async Task<JsonArray?> GetAppsAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "/api/apps", null, ct).ConfigureAwait(false);
        if (!r.Ok || r.Body is null) return null;
        try { return (JsonNode.Parse(r.Body) as JsonObject)?["apps"] as JsonArray; }
        catch (JsonException) { return null; }
    }

    public async Task<bool> AddAppAsync(JsonObject app, CancellationToken ct = default)
    {
        var copy = (JsonObject)app.DeepClone();
        copy["index"] = -1;
        return (await SendAsync(HttpMethod.Post, "/api/apps", copy, ct).ConfigureAwait(false)).Ok;
    }

    public async Task<bool> ReplaceAppAsync(int index, JsonObject app, CancellationToken ct = default)
    {
        var copy = (JsonObject)app.DeepClone();
        copy["index"] = index;
        return (await SendAsync(HttpMethod.Post, "/api/apps", copy, ct).ConfigureAwait(false)).Ok;
    }

    public async Task<bool> DeleteAppAsync(int index, CancellationToken ct = default)
        => (await SendAsync(HttpMethod.Delete, $"/api/apps/{index}", null, ct).ConfigureAwait(false)).Ok;

    /// <summary>A pairing the host is waiting to finish: the client asked to pair and needs its PIN confirmed.</summary>
    public sealed record PendingPairing(string Id, string Address, string Name);

    public async Task<IReadOnlyList<PendingPairing>?> GetPendingPairingsAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "/api/pin", null, ct).ConfigureAwait(false);
        if (!r.Ok || r.Body is null) return null;
        try
        {
            var list = (JsonNode.Parse(r.Body) as JsonObject)?["pairings"] as JsonArray;
            return list?.OfType<JsonObject>()
                .Select(p => new PendingPairing((string?)p["id"] ?? "", (string?)p["address"] ?? "", (string?)p["name"] ?? ""))
                .Where(p => p.Id.Length > 0)
                .ToList();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Completes a pairing with the PIN a TV is showing. This host version needs the id of the pending pairing, so the
    /// request is matched by the TV's address. Returns false if no pairing from that address is waiting or the PIN is refused.
    /// </summary>
    public async Task<bool> SubmitPinAsync(string pin, string deviceName, string clientAddress, CancellationToken ct = default)
    {
        var pending = await GetPendingPairingsAsync(ct).ConfigureAwait(false);
        var match = pending?.FirstOrDefault(p => SameAddress(p.Address, clientAddress));
        return match is not null && await SubmitPinToAsync(match.Id, pin, deviceName, ct).ConfigureAwait(false);
    }

    /// <summary>Sends the PIN for one known pending pairing. The host holds the answer until the TV has finished its side.</summary>
    public async Task<bool> SubmitPinToAsync(string pairingId, string pin, string deviceName, CancellationToken ct = default)
    {
        var body = new JsonObject { ["pairing_id"] = pairingId, ["pin"] = pin, ["name"] = deviceName };
        // The host holds this response open until the TV has finished its side of the pairing exchange, which on a slow TV
        // takes far longer than a normal call, so it gets its own long timeout (the client-wide one is 10 s).
        var result = await SendAsync(HttpMethod.Post, "/api/pin", body, ct, PinTimeout).ConfigureAwait(false);
        if (!result.Ok || result.Body is null) return false;
        try { return (JsonNode.Parse(result.Body) as JsonObject)?["status"]?.GetValue<bool>() == true; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return false; }
    }

    /// <summary>Compares addresses as addresses, so "::ffff:10.0.0.5" and "10.0.0.5" are the same TV. Unparseable text never matches.</summary>
    public static bool SameAddress(string? a, string? b)
    {
        if (!System.Net.IPAddress.TryParse(a, out var x) || !System.Net.IPAddress.TryParse(b, out var y)) return false;
        if (x.IsIPv4MappedToIPv6) x = x.MapToIPv4();
        if (y.IsIPv4MappedToIPv6) y = y.MapToIPv4();
        return x.Equals(y);
    }

    /// <summary>A client the host trusts for streaming.</summary>
    public sealed record PairedClient(string Uuid, string Name);

    /// <summary>The clients the host trusts, or null if the host did not answer.</summary>
    public async Task<IReadOnlyList<PairedClient>?> GetClientsAsync(CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, "/api/clients/list", null, ct).ConfigureAwait(false);
        if (!r.Ok || r.Body is null) return null;
        try
        {
            var list = (JsonNode.Parse(r.Body) as JsonObject)?["named_certs"] as JsonArray;
            return list?.OfType<JsonObject>()
                .Select(c => new PairedClient((string?)c["uuid"] ?? "", (string?)c["name"] ?? ""))
                .Where(c => c.Uuid.Length > 0)
                .ToList() ?? [];
        }
        catch (JsonException) { return null; }
    }

    public async Task<bool> UnpairAsync(string uuid, CancellationToken ct = default)
        => (await SendAsync(HttpMethod.Post, "/api/clients/unpair", new JsonObject { ["uuid"] = uuid }, ct).ConfigureAwait(false)).Ok;

    /// <summary>
    /// Removes every host entry with this name. A second pairing of the same TV certificate would otherwise leave two
    /// entries and the host then refuses the TV until both are removed. Returns false if the host stopped answering.
    /// </summary>
    public async Task<bool> UnpairByNameAsync(string name, CancellationToken ct = default)
    {
        var clients = await GetClientsAsync(ct).ConfigureAwait(false);
        if (clients is null) return false;
        var ok = true;
        foreach (var c in clients.Where(c => c.Name == name))
        {
            ok &= await UnpairAsync(c.Uuid, ct).ConfigureAwait(false);
        }
        return ok;
    }

    /// <summary>
    /// Makes Sunshine's list match the catalog. Applies one change, re-reads the list (Sunshine re-sorts
    /// it on every save) and repeats until nothing is left to do. Returns false if the host stops answering.
    /// </summary>
    public async Task<bool> SyncAppsAsync(IReadOnlyList<GameEntry> games, IReadOnlySet<string> managedUuids, CancellationToken ct = default)
    {
        for (var i = 0; i < 500; i++)
        {
            var apps = await GetAppsAsync(ct).ConfigureAwait(false);
            if (apps is null) return false;
            var step = SunshineAppSync.NextStep(games, apps, managedUuids);
            if (step is null) return true;

            var ok = step.Action switch
            {
                AppSyncAction.Delete => await DeleteAppAsync(step.Index, ct).ConfigureAwait(false),
                AppSyncAction.Replace => await ReplaceAppAsync(step.Index, step.App!, ct).ConfigureAwait(false),
                _ => await AddAppAsync(step.App!, ct).ConfigureAwait(false),
            };
            if (!ok) return false;
        }
        return false;
    }

    public void Dispose() => _http.Dispose();
}
