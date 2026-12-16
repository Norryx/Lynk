# Lynk

A local-first PC-to-TV gaming environment. The project contains two cooperating applications:

- `pc-app/` — Windows companion and host manager.
- `tv-app/` — Android TV launcher and streaming client.

The goal is a console-like experience: install both apps, pair them on the home network, select a game from the TV, and play.

## Product principles

1. **Local-first:** core discovery, pairing, wake-up, game launch and streaming work on the home network without an account or cloud service.
2. **No streaming reinvention:** use Sunshine as the PC host and reuse/adapt Moonlight's proven streaming implementation.
3. **TV-first UX:** the TV is the primary interface and must be fully usable with a gamepad or remote.
4. **Low-friction setup:** automatic discovery and secure pairing; manual network configuration is only a fallback.
5. **Honest compatibility:** test real Android TV hardware, controllers, GPU encoders and network topologies before promising support.

## Documentation

- [intent.md](intent.md) — product intent, audience, goals and non-goals.
- [tech-stack.md](tech-stack.md) — proposed technology choices for both applications.
- [plan.md](plan.md) — updated development plan, phases, risks and acceptance criteria.
- [AGENTS.md](AGENTS.md) — working agreements for coding agents and contributors.
- [host-api.openapi.yaml](host-api.openapi.yaml) — initial contract for TV-to-PC companion communication.

## Repository layout

```text
lynk/
├── pc-app/                 # Windows application only
│   └── README.md
├── tv-app/                 # Android TV application only
│   └── README.md
├── intent.md
├── tech-stack.md
├── plan.md
├── AGENTS.md
├── host-api.openapi.yaml
└── README.md
```

The two apps are independently buildable and testable. Shared product documentation and the host API contract live at the repository root; no shared runtime code is required for the MVP.

## Current status

Phase 1 (foundations) is implemented: both apps build and test independently, the PC app shows a status window and tray icon, and the TV app shows a D-pad navigable placeholder home screen. Phase 0 hardware validation was skipped on purpose and is still pending; see [docs/phase0.md](docs/phase0.md). Nothing streams yet.

## Playing smoothly

- Use a network cable for both the PC and the TV, or 5 GHz Wi-Fi for the TV. 2.4 GHz gives a soft, uneven picture.
- Start with **20 Mbps, 60 FPS** in Picture quality. 1080p and 1440p with AV1 at these values can run cleanly; raise one thing at a time.
- A higher bitrate can lose video data when the TV has a 100 Mbit port and the PC a 1 Gbit one; the TV then warns about a slow connection. Lower the bitrate, or in Windows set the PC adapter's **Speed & Duplex** to **100 Mbps Full Duplex** (this also limits the PC's internet; set it back to **Auto Negotiation** afterwards). With the adapter at 100 Mbps, 1440p at 50 Mbps has run cleanly. 30 FPS lost more data than 60.
- Keep the TV's system software up to date. Some TCL TVs freeze for a while after a stream; if that happens, wait and do not press the power button.

## Build and test

```text
pc-app/   dotnet test Lynk.PC.slnx          (.NET 10 SDK)
tv-app/   ./gradlew :app:assembleDebug :app:testDebugUnitTest :app:lintDebug   (JDK 17)
contract  npx @redocly/cli@2 lint host-api.openapi.yaml && node .github/scripts/check-contract-sync.mjs
```
