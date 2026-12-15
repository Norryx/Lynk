# Technology Stack — PC App and TV App

This document records the proposed MVP stack. Choices marked **validate** must be proven in a small technical spike before being treated as final.

## 1. Overall architecture

```text
┌─────────────────────────────────────┐
│ Android TV — tv-app                 │
│                                     │
│ Kotlin + Jetpack Compose for TV     │
│ TV launcher, discovery, pairing     │
│ WoL, game library, session UX       │
│ Moonlight streaming implementation │
│ Android gamepad input APIs          │
└──────────────────┬──────────────────┘
                   │ LAN
          HTTPS control API
          mDNS / DNS-SD discovery
          Moonlight streaming protocol
          UDP Wake-on-LAN
                   │
┌──────────────────▼──────────────────┐
│ Windows PC — pc-app                 │
│                                     │
│ .NET 10 LTS + WPF                   │
│ Setup wizard, tray/status UI        │
│ Host companion API                  │
│ Sunshine lifecycle/configuration   │
│ Game catalog and launch orchestration│
│ NVIDIA NVENC / supported encoder   │
└─────────────────────────────────────┘
```

There are two independently buildable applications. The root API contract is shared as a document, not as a shared runtime library.

## 2. PC application (`pc-app/`)

### Proposed stack

| Area | Choice | Reason |
|---|---|---|
| Runtime | .NET 10 LTS | Current LTS line, strong Windows support and long support window |
| Language | C# | Fits Windows integration and existing .NET ecosystem |
| Desktop UI | WPF | Mature Windows desktop framework; appropriate for setup wizard and tray companion |
| UI architecture | MVVM + CommunityToolkit.Mvvm | Testable view models and low boilerplate |
| App hosting | Microsoft.Extensions.Hosting | Dependency injection, configuration, logging and hosted background tasks |
| Local control API | ASP.NET Core Minimal API / Kestrel | Small authenticated API consumed by the TV app |
| Local persistence | SQLite | Host identity, paired devices, game catalog and user preferences |
| Logging | Microsoft.Extensions.Logging; Serilog if structured rolling files are needed | Diagnostics and support bundles |
| Discovery | DNS-SD/mDNS library (select after compatibility spike) | Automatic PC discovery on the LAN |
| Installer | WiX Toolset (evaluate current supported release) | Windows installer, prerequisites, firewall rules and component installation |
| Streaming host | Sunshine | Proven host implementation; do not reimplement capture/encoding |
| GPU encoding | Sunshine-selected hardware encoder; NVENC on supported NVIDIA GPUs | Hardware-accelerated encoding |

### Process model

**MVP recommendation:** start with a normal per-user Windows desktop/tray process that hosts the companion API and starts with the user's Windows session. Keep game launching in that interactive session.

Do not start by placing all logic in a Windows Service. Windows services run in Session 0 and cannot directly show a game in the user's interactive desktop. A service may be introduced later for a narrowly defined privileged/background task, with authenticated IPC to the per-user agent.

The setup wizard may request elevation only for operations that genuinely require it (installer actions, firewall rules or system configuration). Do not run the entire application permanently as administrator.

### PC responsibilities

- First-run setup and compatibility checks.
- Install, update, start and configure Sunshine through a controlled integration.
- Start the companion agent with Windows login.
- Expose an authenticated local control API.
- Advertise the host through local discovery.
- Provide stable host identity and pairing.
- Maintain game entries and launch metadata.
- Launch games in the interactive user session.
- Report host state and streaming readiness.
- Provide logs and diagnostics.
- Optionally request sleep/shutdown only after explicit user configuration.

### Sunshine integration boundary

Treat Sunshine as a separately versioned dependency, even if the PC installer automates its installation. Pin and test a known version. Do not silently overwrite an existing Sunshine installation or user configuration.

Before redistributing Sunshine or bundling its binaries, review its current license, notices, dependencies and distribution obligations. Provide a clear repair/uninstall path. Prefer documented configuration interfaces over editing undocumented internal files.

### PC persistence

SQLite is appropriate for structured local data:
- host identity;
- paired TV devices and revocable credentials;
- game catalog and launch configuration;
- user preferences;
- setup/diagnostic state.

Secrets must be protected using Windows DPAPI or an equivalent OS-backed secret store. Do not store pairing secrets as plaintext in a normal JSON settings file.

## 3. TV application (`tv-app/`)

### Proposed stack

| Area | Choice | Reason |
|---|---|---|
| Platform | Android TV / Google TV | Target living-room device |
| Runtime | Current supported Android SDK; set min SDK after target-device validation | Avoid excluding target TVs unnecessarily |
| Language | Kotlin | Native Android development |
| UI | Jetpack Compose for TV (verify current library/API status at implementation time) | Declarative, controller-first TV interface |
| Async | Kotlin Coroutines + Flow | Lifecycle-aware asynchronous state |
| Dependency injection | Hilt or manual DI | Use Hilt if app complexity justifies it |
| Preferences | Jetpack DataStore | Small settings and paired-host preferences |
| Structured local cache | Room, only if game/library cache needs it | Avoid unnecessary database complexity at the start |
| Discovery | Android NSD (`NsdManager`) with manual host fallback | Native DNS-SD discovery |
| Wake-on-LAN | Small Kotlin UDP magic-packet implementation | Simple, local and easy to test |
| Control API | OkHttp/Retrofit or Ktor client; choose one | Authenticated local API |
| Streaming | Reuse/fork Moonlight Android implementation | Proven protocol, decoder and input path |
| Video decoding | Existing Moonlight pipeline / Android MediaCodec | Hardware decode where supported |
| Gamepad | Android KeyEvent and MotionEvent APIs, mapped through Moonlight input layer | Reuse established controller forwarding |

### Streaming integration — major technical risk

Do not assume Moonlight Android is already packaged as a clean reusable library. Phase 0 must determine the least risky integration route:

1. **Preferred first experiment:** fork the Moonlight Android app and replace/extend its launcher and setup UX while preserving the working streaming implementation.
2. If a clean module boundary exists, extract/reuse the streaming module without destabilizing it.
3. If not, keep the fork as a maintained upstream-based app and isolate custom UI/orchestration code around it.

Do not rewrite the Moonlight streaming engine in Kotlin just to achieve a clean architecture. Keep a documented upstream commit/tag, track upstream changes, and preserve required license notices and source-offer obligations.

### TV responsibilities

- First-run welcome and automatic host discovery.
- Secure pairing and persistent host identity.
- PC status, wake and readiness states.
- Controller-first game library.
- Start selected game and connect to stream.
- Full-screen streaming and session overlay.
- Controller input forwarding.
- Reconnect, timeout and diagnostic UX.
- Stream settings and controller checks.

### TV UX requirements

- All core flows must work with a gamepad and standard TV remote.
- Visible focus indicator at all times.
- No hover-only controls.
- Avoid text entry except optional manual host fallback.
- Provide clear empty, searching, pairing, booting, ready, launching, connecting, streaming and error states.
- Respect Android TV lifecycle and foreground restrictions; streaming remains a foreground activity.

## 4. Local network and API

### Discovery

Use DNS-SD/mDNS to advertise a service such as `_lynk._tcp.local`. The service record should expose only what is needed to locate the companion API (port and a non-secret host identifier). Never publish credentials or sensitive machine details in discovery TXT records.

Discovery is best-effort. Routers, VLANs, guest networks, Wi-Fi client isolation and some access points can block multicast. Always provide manual IP/hostname entry and a retry path.

### Pairing

- TV requests a pairing challenge from the PC.
- Both apps display/confirm a short-lived code or equivalent challenge.
- PC user explicitly approves the TV.
- Exchange a per-device credential over an authenticated pairing flow.
- Store secrets with OS-backed protection on PC and Android Keystore-backed protection on TV.
- Allow revocation of a paired TV from the PC app.
- Rate-limit failed pairing attempts and expire unused challenges.

A six-digit code alone is not sufficient authentication if the protocol does not bind it to a short-lived challenge and the intended host. Design the pairing protocol before implementation.

### Control API

The companion API handles setup/status/game catalog/launch/session commands. It does not carry video or controller packets. Streaming remains on the Moonlight/Sunshine path.

- Bind only to trusted LAN interfaces as appropriate.
- Use TLS with a pairing-aware trust model; do not disable certificate validation globally.
- Authenticate every state-changing request.
- Do not expose the API or Sunshine to the public internet in MVP.
- Version the API from the beginning.
- Define explicit timeouts, idempotency and error codes.

See `host-api.openapi.yaml` for the initial contract.

## 5. Testing and quality

### PC
- Unit tests for game catalog, state machine, pairing and configuration.
- Integration tests for API and Sunshine lifecycle.
- Test standard user, elevated installer and Windows startup behavior.
- Verify game launches in the logged-in interactive session.

### TV
- Unit tests for state reducers, discovery and pairing.
- UI tests for D-pad/focus navigation.
- Test on a physical Android TV/Google TV device; emulator alone is insufficient.
- Test controller buttons, axes, triggers, rumble support and reconnect.

### End-to-end
- PC and TV on the same wired LAN.
- TV wired through an access point in bridge/AP mode.
- PC wired + TV Wi-Fi.
- Discovery blocked; manual IP fallback.
- PC sleeping and awake.
- Host startup delay and failure.
- Stream disconnect/reconnect.
- 1080p/60 FPS baseline; 4K later.

## 6. Build and repository strategy

- Keep `pc-app/` and `tv-app/` independently buildable.
- Use separate build pipelines and platform-specific dependencies.
- Keep API schema and product docs at repository root.
- Add CI after each app has a minimal buildable skeleton.
- Pin external streaming dependencies to tested versions/commits.
- Do not create a cross-platform shared code library for the MVP; the shared contract is enough.
