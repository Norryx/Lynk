using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Lynk.PC.Agent;
using Lynk.PC.Core;
using Lynk.PC.Infrastructure;
using Microsoft.AspNetCore.Builder;

namespace Lynk.PC.IntegrationTests;

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class MemoryStore : IPairedDeviceStore
{
    private readonly List<PairedDevice> _d = [];
    public IReadOnlyList<PairedDevice> List() => _d.ToList();
    public void Add(PairedDevice device) => _d.Add(device);
    public bool Remove(string deviceId) => _d.RemoveAll(x => x.Id == deviceId) > 0;
    public bool Rename(string deviceId, string name)
    {
        var i = _d.FindIndex(x => x.Id == deviceId);
        if (i < 0) return false;
        _d[i] = _d[i] with { Name = name };
        return true;
    }
    public PairedDevice? FindByCredentialHash(string h) => _d.FirstOrDefault(x => x.CredentialHash == h);
}

internal sealed class MemoryGameStore : IGameStore
{
    public List<GameEntry> Saved { get; private set; } = [];
    public Task<IReadOnlyList<GameEntry>> LoadAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GameEntry>>(Saved.ToList());
    public Task SaveAsync(IReadOnlyList<GameEntry> games, CancellationToken ct = default) { Saved = games.ToList(); return Task.CompletedTask; }
}

/// <summary>Records what it was asked to start and finishes when the test says so.</summary>
internal sealed class FakeLauncher : IGameLauncher
{
    public List<GameEntry> Started { get; } = [];
    public TaskCompletionSource<LaunchOutcome> Gate { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task<LaunchOutcome> LaunchAsync(GameEntry game, CancellationToken ct)
    {
        Started.Add(game);
        return Gate.Task.WaitAsync(ct);
    }
}

/// <summary>Live update state per game id, set by the test.</summary>
internal sealed class FakeStatus : IGameStatusReader
{
    public Dictionary<string, GameUpdate?> Updates { get; } = [];
    public GameUpdate? Read(GameEntry game) => Updates.GetValueOrDefault(game.Id);
}

internal sealed class FakeControllers : IGameControllerSupport
{
    public Dictionary<string, string> Support { get; } = [];
    public string? Of(GameEntry game) => Support.GetValueOrDefault(game.Id);
}

internal sealed class FakeArtwork : IGameArtwork
{
    public Dictionary<string, byte[]> Files { get; } = [];
    public bool Has(GameEntry game) => Files.ContainsKey(game.Id);
    public GameArtworkFile? Load(GameEntry game) => Files.TryGetValue(game.Id, out var b) ? new GameArtworkFile(b, "image/jpeg") : null;
}

internal sealed class FakeStopper : IGameStopper
{
    public GameStopResult Result { get; set; } = GameStopResult.Stopped;
    public List<string> Stopped { get; } = [];
    public bool? Running { get; set; }
    public bool? IsRunning(GameEntry game) => Running;
    public bool IsClosing(GameEntry game) => false;
    public Task<GameStopResult> StopAsync(GameEntry game, CancellationToken cancellationToken = default)
    {
        Stopped.Add(game.Id);
        return Task.FromResult(Result);
    }
}

/// <summary>Records what the bridge was asked and answers with a chosen outcome.</summary>
internal sealed class FakeStreamPairing : IStreamPairing
{
    public StreamPairingOutcome Outcome { get; set; } = StreamPairingOutcome.Paired;
    public List<(PairedDevice Device, string Pin, IPAddress Address)> Calls { get; } = [];
    public List<string> Unpaired { get; } = [];

    public Task<StreamPairingOutcome> PairAsync(PairedDevice device, string pin, IPAddress tvAddress, CancellationToken ct)
    {
        Calls.Add((device, pin, tvAddress));
        return Task.FromResult(Outcome);
    }

    public Task<bool> UnpairAsync(string deviceId, CancellationToken ct)
    {
        Unpaired.Add(deviceId);
        return Task.FromResult(true);
    }
}

/// <summary>A real Kestrel host on loopback with a real identity certificate, and a TV-side HTTP client.</summary>
internal sealed class ApiFixture : IAsyncDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lynk-api-" + Guid.NewGuid().ToString("N"));
    private readonly WebApplication _app;

    public HostLifecycleManager Lifecycle { get; } = new();
    public FakeTime Time { get; } = new();
    public MemoryStore Devices { get; } = new();
    public PairingService Pairing { get; }
    public MemoryGameStore GameStore { get; } = new();
    public GameCatalog Games { get; }
    public FakeLauncher Launcher { get; } = new();
    public LaunchService Launches { get; }
    public FakeStreamPairing StreamPairing { get; } = new();
    public FakeStatus Status { get; } = new();
    public FakeArtwork Artwork { get; } = new();
    public FakeStopper Stopper { get; } = new();
    public FakeControllers Controllers { get; } = new();
    public int? MaxVideoHeight { get; set; }
    public bool SleepAllowed { get; set; }
    public bool SleepBusy { get; set; }
    /// <summary>Counts instead of sleeping: a test must never suspend the PC.</summary>
    public int Slept { get; private set; }
    public PcSleep Sleep { get; private set; } = null!;
    public bool Streaming { get; set; }
    public DeviceScreens Screens { get; } = new();
    public bool ScreenReady { get; set; }
    public int DesktopCleared { get; private set; }
    public X509Certificate2 Certificate { get; }
    public byte[] Fingerprint { get; }
    public HttpClient Http { get; }
    /// <summary>Fingerprint of the certificate the client actually saw during the TLS handshake.</summary>
    public byte[]? SeenFingerprint { get; private set; }

    private ApiFixture(PairingOptions? options)
    {
        Certificate = new IdentityCertificateStore(Path.Combine(_dir, "id.pfx.dpapi")).LoadOrCreate();
        Fingerprint = IdentityCertificateStore.Fingerprint(Certificate);
        Pairing = new PairingService(Fingerprint, Devices, Time, options);
        Games = new GameCatalog(GameStore, _ => true);
        Launches = new LaunchService(Games, Launcher, () => Lifecycle.Current.State, timeout: TimeSpan.FromSeconds(5));
        Sleep = new PcSleep(() => SleepAllowed, () => SleepBusy, () => Slept++, _ => Task.CompletedTask);
        _app = CompanionApi.Build(new CompanionApiOptions(
            Lifecycle, new AppSettings { HostId = "host-1", DisplayName = "Test PC" },
            AppVersionInfo.From(typeof(CompanionApi).Assembly), Certificate, Pairing,
            new DeviceAuthenticator(Devices), Games, Status, Artwork, Stopper, Launches, StreamPairing, IPAddress.Loopback, Port: 0, Controllers: Controllers, MaxVideoHeight: () => MaxVideoHeight, Sleep: Sleep,
            Gate: new StreamGate(() => Streaming, Time),
            ReportScreen: (id, size) => { Screens.Record(id, size); return ScreenReady; },
            ClearDesktop: () => DesktopCleared++));

        var handler = new HttpClientHandler
        {
            // Pairing trusts any certificate and records its fingerprint, like the TV does.
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
            {
                SeenFingerprint = SHA256.HashData(cert!.RawData);
                return true;
            },
        };
        Http = new HttpClient(handler);
    }

    public static async Task<ApiFixture> StartAsync(PairingOptions? options = null)
    {
        var f = new ApiFixture(options);
        await f._app.StartAsync();
        f.Http.BaseAddress = new Uri(f._app.Urls.First());
        return f;
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        Certificate.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    public void Running()
    {
        Lifecycle.TryApply(new HostEvent.StartRequested());
        Lifecycle.TryApply(new HostEvent.BecameReady());
    }

    /// <summary>Plays the TV side of pairing over HTTPS. Stops before approval unless told otherwise.</summary>
    public sealed class TvSession(ApiFixture f)
    {
        public byte[] TvNonce { get; } = RandomNumberGenerator.GetBytes(16);
        public byte[] ClaimSecret { get; } = RandomNumberGenerator.GetBytes(32);
        public string? ChallengeId { get; private set; }
        public byte[]? PcNonce { get; private set; }

        public async Task<HttpResponseMessage> StartAsync(string name = "Bedroom TV")
        {
            var response = await f.Http.PostAsJsonAsync("/api/v1/pairing/challenges", new
            {
                deviceName = name,
                commit = PairingCrypto.Sha256Hex(TvNonce),
                claimSecretHash = PairingCrypto.Sha256Hex(ClaimSecret),
            });
            if (response.StatusCode == HttpStatusCode.Created)
            {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                ChallengeId = json.GetProperty("challengeId").GetString();
                PcNonce = Convert.FromHexString(json.GetProperty("pcNonce").GetString()!);
            }
            return response;
        }

        public Task<HttpResponseMessage> RevealAsync(byte[]? nonce = null)
            => f.Http.PostAsJsonAsync($"/api/v1/pairing/challenges/{ChallengeId}/reveal",
                new { tvNonce = Convert.ToHexStringLower(nonce ?? TvNonce) });

        public Task<HttpResponseMessage> ClaimAsync()
            => f.Http.PostAsJsonAsync($"/api/v1/pairing/challenges/{ChallengeId}/claim",
                new { claimSecret = Convert.ToHexStringLower(ClaimSecret) });

        /// <summary>The code as the TV computes it: with the fingerprint it saw on the wire.</summary>
        public string TvCode() => PairingCrypto.ComputeCode(f.SeenFingerprint!, PcNonce!, TvNonce);

        public async Task<string> PairFullyAsync()
        {
            (await StartAsync()).EnsureSuccessStatusCode();
            (await RevealAsync()).EnsureSuccessStatusCode();
            Assert.True(f.Pairing.Approve(ChallengeId!));
            var claim = await ClaimAsync();
            claim.EnsureSuccessStatusCode();
            var json = await claim.Content.ReadFromJsonAsync<JsonElement>();
            return json.GetProperty("credential").GetString()!;
        }
    }

    public HttpRequestMessage Authed(string path, string? token, HttpMethod? method = null)
    {
        var req = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        if (token is not null) req.Headers.Authorization = new("Bearer", token);
        return req;
    }
}
