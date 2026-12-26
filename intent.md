# Product Intent — Lynk

## 1. One-sentence intent

Turn a Windows gaming PC into a living-room console: install one app on the PC and one on Android TV, pair them locally, then launch and play PC games from the couch without needing a keyboard or mouse.

## 2. The problem

Existing PC-to-TV streaming solutions can provide excellent streaming quality, but setup and daily use may expose too much technical complexity:
- users may need to understand separate host and client applications;
- pairing, host discovery, game configuration and Wake-on-LAN can be confusing;
- a streaming client is not necessarily a complete TV-oriented gaming home screen;
- the user may need to visit the PC to prepare or recover a session.

Lynk should hide as much of this complexity as possible behind a guided setup and a polished controller-first TV interface.

## 3. Target experience

### First-time setup

1. User installs the Windows PC app.
2. PC app checks system compatibility and prepares the streaming host.
3. User installs the Android TV app.
4. TV app automatically discovers the PC on the same local network.
5. User confirms a short pairing code shown on both devices.
6. Apps run connectivity, streaming and controller checks.
7. TV displays the available game library.

Target: a non-technical user should not need to manually install or configure Sunshine, enter IP addresses, configure ports, or understand streaming terminology in the happy path.

### Everyday use

1. User opens Lynk on the TV.
2. The TV reconnects to the saved PC.
3. If the PC is sleeping and WoL is configured, the TV sends a wake packet.
4. The app waits for Windows and the host to become ready.
5. User selects a game.
6. PC launches the game in the interactive Windows user session.
7. TV starts the stream and forwards gamepad input.
8. User exits the game and returns to the TV library.

## 4. Product pillars

### A. Console-like UX
- Designed for a 10-foot TV experience.
- Every primary action works with a gamepad or TV remote.
- Large artwork, readable typography, clear focus states and predictable navigation.
- Clear loading, booting, reconnecting and error states.

### B. Frictionless setup
- Automatic local-network discovery using DNS-SD/mDNS where supported.
- Secure one-time pairing.
- PC-side setup wizard that checks prerequisites and configures supported components.
- Manual IP/hostname entry as a fallback, not the default.
- Actionable diagnostics instead of raw technical errors.

### C. Reliable PC lifecycle
- PC online/offline/booting/ready state.
- Wake-on-LAN support where hardware and network permit it.
- Automatic host readiness detection.
- Game launch and stream lifecycle management.
- Optional sleep/shutdown policy after a session, disabled by default.

### D. Proven streaming
- Sunshine is the Windows streaming host.
- Moonlight's implementation/protocol is reused or adapted; do not create a custom video transport for the MVP.
- Hardware encoding and decoding are preferred.
- Quality and latency are measured on real hardware.

### E. Local-first and private
- No account required.
- No cloud dependency for core features.
- Pairing credentials and host identity are stored locally and securely.
- No public internet exposure of the host-control API.
- Diagnostic data stays local unless the user explicitly exports it.

## 5. Target users

Primary:
- PC gamers who want to play from a couch on an Android TV / Google TV.
- Users who value a console-like experience and do not want to manage streaming infrastructure manually.

Secondary:
- Users with more than one PC or TV who want a simple local streaming hub.
- Users who already use Sunshine/Moonlight but want a more integrated launcher and setup flow.

## 6. MVP goals

The MVP is successful when a user can:
- install the PC and TV apps;
- discover and securely pair the devices on the same LAN;
- complete a compatibility check;
- see at least one configured game on the TV;
- wake a supported sleeping PC;
- launch the game from the TV;
- stream at 1080p/60 FPS on the target hardware;
- play with a controller paired to the TV;
- exit and return to the TV library.

## 7. Non-goals for MVP

- Building a new video/audio streaming protocol.
- Replacing Steam, Epic, GOG or other game stores.
- Guaranteed Wake-on-LAN from every shutdown state or every Wi-Fi adapter.
- Cloud accounts, subscriptions, remote relay or public-internet streaming.
- Universal automatic game detection across every launcher.
- Custom virtual gamepad drivers unless the existing Moonlight/Sunshine input path proves insufficient.
- Social features, achievements, friends, chat or game statistics.
- Browser clients. (Android phones and tablets were added after the MVP.)

## 8. Product promises and constraints

We can promise a guided, local-first setup flow. We cannot promise that every PC can be woken from full shutdown: WoL depends on motherboard firmware, NIC, standby power, Windows settings and network topology.

We can aim for low latency, but must not claim zero latency. Real performance depends on capture/encoding, network, TV decoding, frame pacing and controller path.

We must validate the exact Android TV model and controller combinations. Android TV devices differ in decoder support, Bluetooth behavior, background process limits and network discovery behavior.

## 9. Product positioning

Lynk is not intended to beat Moonlight at video streaming quality. It is a user experience and orchestration layer around a proven streaming stack.

The differentiator is the complete journey:

**Install → discover → pair → wake → choose a game → play.**

The user should not need to know what Sunshine, Moonlight, NVENC, mDNS or Wake-on-LAN mean.
