# Lynk — Development Plan

> Updated: 2026-12-15  
> Product direction: two-app, local-first PC-to-TV gaming environment.  
> Repository layout: `pc-app/` and `tv-app/`, with shared docs and API contract at root.

## 1. Product vision

Build a console-like experience for playing PC games on Android TV. The user installs one app on Windows and one on TV, pairs them locally, then uses the TV as the main interface to wake the PC, choose a game and stream it.

The differentiator is not a new streaming protocol. It is the integrated experience around proven streaming technology:

**Install → discover → pair → wake → choose a game → play.**

Core features must work on the local network without account registration or cloud services.

## 2. Repository structure

```text
lynk/
├── pc-app/                 # Windows PC application
│   └── README.md
├── tv-app/                 # Android TV application
│   └── README.md
├── intent.md
├── tech-stack.md
├── plan.md
├── AGENTS.md
├── host-api.openapi.yaml
└── README.md
```

Each app has its own source tree, build tooling, tests and release pipeline. Do not couple the two apps through shared runtime code.

## 3. Architecture

```text
                         LOCAL NETWORK
┌──────────────────────────────────┐      ┌─────────────────────────────────┐
│ tv-app/ Android TV                │      │ pc-app/ Windows                 │
│                                  │      │                                 │
│ Compose TV launcher              │      │ .NET 10 + WPF setup/tray app    │
│ Host discovery + pairing         │◄────►│ Companion API + host discovery  │
│ Wake-on-LAN                      │      │ Sunshine lifecycle/config       │
│ Game library + session UX        │      │ Game catalog + launch agent     │
│ Moonlight streaming integration  │      │ Sunshine streaming host         │
│ Android gamepad input            │      │ Hardware encoding (NVENC etc.)  │
└──────────────────────────────────┘      └─────────────────────────────────┘

Control plane: versioned authenticated HTTPS API
Discovery: DNS-SD/mDNS, manual IP fallback
Wake: UDP Wake-on-LAN
Media/input plane: Moonlight/Sunshine protocol
```

### Main architectural decisions

1. **Sunshine is the Windows streaming host.**
2. **Moonlight Android is the streaming foundation.** Fork/extend it first if clean module reuse is not practical. Do not build a custom streaming protocol.
3. **PC companion API is separate from the streaming protocol.** It handles pairing, status, game metadata and launch orchestration only.
4. **TV is the primary UX.** It must be usable from a couch with a gamepad or TV remote.
5. **Local-first.** No cloud account, relay or public endpoint in MVP.
6. **PC game launch must run in the interactive Windows user session.** Do not assume a Session 0 Windows Service can launch a visible game.
7. **Discovery is best-effort.** mDNS plus manual IP/hostname fallback.
8. **Security by design.** Pairing is authenticated; WoL is not authentication.

## 4. First-run onboarding — critical product flow

### Happy path

1. User installs and opens PC app.
2. PC app checks Windows version, GPU/encoder availability, network and prerequisites.
3. PC app installs/configures a tested Sunshine version with explicit user consent and license compliance.
4. PC companion starts with the user's Windows session and advertises the host over DNS-SD/mDNS.
5. User installs and opens TV app.
6. TV searches for compatible PCs and shows their friendly names.
7. User selects the PC. A short-lived pairing challenge is shown on both devices.
8. User confirms the same code on TV and PC.
9. TV and PC establish a trusted relationship and store credentials securely.
10. TV runs a connectivity/streaming readiness test and controller check.
11. TV displays the game library.

The normal path must not ask the user to know or manually enter an IP address, port, Sunshine setting or MAC address.

### Fallback path

If discovery fails:
- show a short explanation ("Devices may be on isolated networks");
- offer retry and manual IP/hostname entry;
- provide a PC-side "Show connection details" screen;
- run a connection test and explain actionable next steps.

If WoL cannot be configured automatically:
- guide the user through BIOS/UEFI and NIC settings;
- allow WoL to be marked unsupported while still allowing play when PC is awake.

### Onboarding principles

- Ask for administrator approval only when required.
- Never silently replace an existing Sunshine installation or its configuration.
- Do not require account creation.
- Explain why a permission is needed.
- Show progress with meaningful states, not indefinite spinners.
- Offer a "Skip for now" route for optional WoL/controller checks.

## 5. PC app — scope

### Responsibilities

- Setup wizard and compatibility diagnostics.
- Manage Sunshine installation/configuration/lifecycle.
- Start companion agent with Windows login.
- Advertise host over local discovery.
- Secure pairing and device revocation.
- Host status endpoint.
- Game catalog and launch configuration.
- Launch games in the interactive user session.
- Logs, troubleshooting and optional post-session power policy.

### MVP (P0)

- Windows installer and first-run wizard.
- Detect OS, GPU and supported hardware encoder.
- Install or configure a pinned Sunshine version after user consent.
- Start Sunshine and companion agent reliably.
- Show host status: `offline`, `starting`, `ready`, `streaming`, `error`.
- Advertise host using DNS-SD/mDNS.
- Pair TV using a short-lived authenticated challenge.
- Expose versioned authenticated companion API.
- Show at least one manually configured game.
- Launch the game through Sunshine's supported application configuration.
- Export local diagnostics.

### Later (P1/P2)

- Import games from Steam/Epic/GOG and common library manifests.
- Artwork and metadata.
- Multiple TV clients and revocation UI.
- Advanced stream profiles.
- Optional sleep/shutdown after inactivity.
- Guided WoL configuration and verification.
- Update/repair flow for Sunshine and PC app.

## 6. TV app — scope

### Responsibilities

- TV-first welcome, discovery and pairing.
- Store paired PC identity and credentials securely.
- Wake PC when configured.
- Wait for Windows and Sunshine readiness.
- Display game library and favorites.
- Start game and connect to Moonlight stream.
- Decode stream using existing Moonlight/MediaCodec path.
- Forward Android gamepad input.
- Display stream overlay and connection diagnostics.

### MVP (P0)

- Android TV app shell and navigation.
- Automatic discovery and manual host fallback.
- Pairing flow.
- Saved host reconnect.
- PC status and wake action.
- Game library with at least one game.
- Launch and stream one configured game.
- Gamepad input from a controller paired to TV.
- Disconnect and return to library.
- 1080p/60 FPS target on validated hardware.

### Later (P1/P2)

- Favorites and recently played.
- Artwork/metadata.
- Multiple PCs.
- Stream quality profiles and statistics.
- Controller diagnostics and reconnect.
- Optional sleep/shutdown controls.
- 4K/60 FPS where the full hardware/network path supports it.

## 7. Sunshine and Moonlight integration

### Sunshine (PC)

- Pin a tested release/version.
- Automate install/configuration only after license and redistribution review.
- Use documented application configuration and lifecycle mechanisms.
- Keep the user's existing configuration safe.
- Avoid exposing Sunshine's control interfaces to untrusted networks.
- Verify game launch works in the user's interactive desktop session.

### Moonlight (TV)

Phase 0 must answer whether the best implementation is:
- a maintained fork of Moonlight Android with custom onboarding/library UX; or
- a reusable streaming module integrated into a new TV shell.

Do not assume the streaming implementation is a drop-in Android library. Preserve upstream attribution and comply with the applicable license and dependency notices. Track the upstream commit/tag and document the update process.

## 8. Local network, discovery and pairing

### Discovery
- Advertise a DNS-SD/mDNS service from PC.
- TV discovers compatible hosts through Android NSD.
- Service records expose only API port and non-secret host identity.
- Manual IP/hostname is always available as fallback.
- Handle multicast blocked by VLAN, guest network, AP isolation or router configuration.

### Pairing and security
- Short-lived challenge, rate limiting and explicit PC approval.
- Pairing code must be bound to the host and a time-limited challenge.
- Exchange per-device credentials over an authenticated channel.
- Store PC secrets using Windows DPAPI or equivalent.
- Store TV secrets using Android Keystore-backed encryption.
- Allow device revocation.
- Authenticate all state-changing companion API calls.
- TLS trust must be pairing-aware; never disable certificate validation globally.
- Do not expose companion API or Sunshine to the public internet in MVP.
- WoL packet is only a wake signal, never proof of identity.

## 9. Wake-on-LAN

### Desired behavior
When TV app opens and the paired PC is unavailable, the user can choose "Wake PC" or have the app attempt wake according to settings. The TV sends a magic packet, then polls the companion host until ready.

### Requirements
- Prefer Ethernet on PC.
- Record MAC address and network configuration during setup.
- Guide BIOS/UEFI and NIC settings when required.
- Test wake from sleep first; shutdown/S5 is optional and hardware-dependent.
- Handle timeout, retries and useful diagnostics.
- Do not claim WoL is universally supported.
- The host companion must start automatically once Windows user session is available; if the host must be available before login, validate a supported Sunshine/service configuration without breaking interactive game launch.

## 10. Gamepad strategy

- Pair controller directly to Android TV over Bluetooth or USB where supported.
- Capture Android gamepad events and forward through Moonlight's existing input implementation.
- Validate buttons, sticks, triggers, rumble, disconnect and reconnect.
- Test Xbox and DualSense on the target TV.
- Avoid a custom Windows virtual gamepad driver unless real testing proves the existing input path inadequate.
- Do not promise universal controller compatibility before hardware tests.

## 11. Streaming and performance targets

Initial baseline:
- 1080p / 60 FPS.
- Hardware encoding on PC where supported.
- Hardware decoding on TV where supported.
- PC on Ethernet recommended.
- TV on Ethernet or reliable 5 GHz Wi-Fi.
- Provide conservative default bitrate and later quality presets.

Measure:
- capture/encode latency;
- network RTT, jitter and packet loss;
- decode latency;
- dropped frames and frame pacing;
- controller input-to-host delay.

4K/60 FPS is a later target, not an MVP guarantee. Do not claim zero latency.

## 12. Development phases

### Phase 0 — Feasibility and integration spike (must happen first)

Goal: prove streaming, controller, discovery, wake and host integration on actual hardware before building the full product.

Tasks:
- Install Sunshine on the Windows PC.
- Install Moonlight on the target Android TV.
- Stream a real game at 1080p/60 FPS.
- Test Xbox and DualSense paired directly to the TV.
- Verify controller input reaches the game.
- Test WoL from sleep and document the exact supported state.
- Confirm Sunshine can launch a configured game in the interactive Windows session.
- Inspect Moonlight Android source structure and identify fork/module strategy.
- Review Moonlight and Sunshine licenses and distribution requirements.
- Test DNS-SD/mDNS discovery between PC and TV on the intended network.
- Validate PC-to-AP-to-TV topology; confirm AP bridge mode and no client isolation.
- Draft and test a minimal authenticated pairing/control API.

Exit criteria:
- Target TV streams stably at 1080p/60.
- TV-paired controller works.
- Sunshine launches at least one game.
- WoL wakes PC from at least one supported state, or limitation is documented.
- PC and TV can discover one another, or fallback UX is proven.
- Moonlight integration strategy is selected based on source inspection.
- No blocking licensing issue remains unresolved.

### Phase 1 — Repository and app foundations

- Create the monorepo with `pc-app/` and `tv-app/`.
- Create independent build/test pipelines.
- Add API contract at root and validate it in CI.
- Create minimal PC app shell and TV app shell.
- Implement shared host lifecycle state model on each side.
- Add structured logging and crash-safe settings.
- Add version metadata and diagnostic export.

Exit criteria:
- Both applications build independently.
- TV displays a placeholder home screen with D-pad navigation.
- PC app launches and shows a basic status window/tray icon.
- API contract is versioned.

### Phase 2 — Setup, discovery and secure pairing

- PC setup wizard and compatibility report.
- Managed Sunshine install/configuration with consent and repair path.
- PC DNS-SD advertisement.
- TV discovery and manual fallback.
- Pairing challenge and approval.
- Secure credential storage and device revocation.
- Authenticated API status endpoint.

Exit criteria:
- Fresh installation on both devices can discover and pair without manually entering an IP address on a normal home LAN.
- Manual fallback works.
- Rejected/expired pairing cannot issue commands.

### Phase 3 — Game library and launch

- PC game catalog model and manual game entry.
- TV library UI with artwork placeholders, favorites later.
- API list-games endpoint.
- Launch command and launch-state reporting.
- Sunshine application mapping.
- Error handling for launch timeout/failure.

Exit criteria:
- User can select a configured game on TV and launch it on PC without touching PC keyboard/mouse.

### Phase 4 — Wake, streaming and session lifecycle

- TV WoL sender and PC setup guidance.
- Boot/host readiness polling and timeouts.
- Integrate Moonlight streaming implementation.
- Gamepad forwarding and reconnect.
- Return-to-library flow.
- Basic session diagnostics.

Exit criteria:
- User can open TV app, wake supported sleeping PC, launch a game, stream and play with TV-paired controller, then return to library.

### Phase 5 — Daily-use reliability and polish

- Retry/backoff and clear error states.
- Controller diagnostics.
- Stream quality settings and statistics.
- Sunshine repair/update workflow.
- PC and TV installers/release packaging.
- Logs and exportable diagnostics.
- Accessibility, focus navigation and TV remote behavior.

Exit criteria:
- Repeated sessions work reliably without manual PC intervention on the validated hardware/network setup.

### Phase 6 — Later enhancements

- Automatic game imports from common launchers.
- Artwork and metadata.
- Multiple PCs and TVs.
- Multiple controllers/local co-op.
- Optional post-session sleep/shutdown.
- 4K/60 FPS profiles.
- Remote streaming only as a separate security/networking project.
- Android phones and tablets (built, not yet tried on a real device), later Tizen (proposal): [docs/more-devices-plan.md](docs/more-devices-plan.md).

The screen mockups are broken into work slices for phases 4 to 6 in [docs/ui-phases.md](docs/ui-phases.md).

## 13. MVP exclusions

Do not build yet:
- custom video codec or streaming protocol;
- cloud accounts, subscription system or relay servers;
- public-internet remote access;
- universal automatic game discovery;
- custom virtual gamepad driver without evidence it is needed;
- achievements, social features or statistics;
- web clients (Android phones and tablets were added on 2026-12-26).

## 14. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Moonlight code is not a clean reusable library | Start with a fork and replace UX incrementally; decide after source spike |
| License obligations complicate distribution | Review licenses and notices before bundling or distributing binaries |
| Sunshine install/config changes user setup | Pin versions, request consent, preserve existing config, provide repair/uninstall |
| PC companion not available before login | Validate host startup model; separate service and interactive launcher if needed |
| Windows Session 0 cannot launch visible games | Keep launch orchestration in interactive user session |
| mDNS blocked by network | Manual IP fallback and actionable network diagnostics |
| WoL unsupported from shutdown | Support sleep as baseline; document hardware-dependent behavior |
| TV decoder/controller varies by vendor | Test actual TV and controller early |
| AP/router isolates clients | Require same reachable LAN; detect and explain where possible |
| Android TV background restrictions | Keep streaming foreground-only; persist pairing and settings |

## 15. Definition of done — first public-quality demo

- Fresh PC install completes guided setup.
- Fresh TV install discovers PC automatically on a normal home LAN.
- User securely pairs devices without account creation.
- TV shows PC status and at least one game.
- TV wakes PC from a validated sleep state.
- TV launches the selected game.
- Stream runs at 1080p/60 on target hardware.
- Controller paired to TV controls the game.
- User can end the session and return to library.
- Manual network fallback and meaningful diagnostics exist.
- No cloud account or public endpoint is required.

## 16. Reference links

- Moonlight Android: https://github.com/moonlight-stream/moonlight-android
- Moonlight docs: https://github.com/moonlight-stream/moonlight-docs/wiki/Setup-Guide
- Sunshine: https://github.com/LizardByte/Sunshine
- Sunshine docs: https://docs.lizardbyte.dev/projects/sunshine/latest/
- Android TV: https://developer.android.com/training/tv
- Android game controller input: https://developer.android.com/games/sdk/game-controller
- Android MediaCodec: https://developer.android.com/reference/android/media/MediaCodec
- .NET: https://dotnet.microsoft.com/
- WPF: https://learn.microsoft.com/dotnet/desktop/wpf/
