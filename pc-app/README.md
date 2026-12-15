# PC App — Windows

Windows companion, setup wizard and host manager.

## Planned responsibilities

- Check Windows/GPU/network compatibility.
- Install or configure a pinned Sunshine version with user consent.
- Run the companion agent and advertise the host on the local network.
- Pair/revoke Android TV clients.
- Maintain game metadata and launch configurations.
- Launch games in the logged-in interactive Windows session.
- Expose the authenticated local control API.

## Proposed source layout

```text
pc-app/
├── src/
│   ├── Lynk.PC.App/          # WPF setup/tray UI
│   ├── Lynk.PC.Agent/        # per-user background agent + API
│   ├── Lynk.PC.Core/         # domain, state and interfaces
│   └── Lynk.PC.Infrastructure/ # Sunshine, discovery, storage, Windows APIs
├── tests/
│   ├── Lynk.PC.Core.Tests/
│   └── Lynk.PC.IntegrationTests/
├── installer/
└── README.md
```

Phase 2 is implemented: HTTPS companion API with a self-signed identity certificate (DPAPI-protected), numeric-comparison pairing approved in the WPF window, device revocation, mDNS advertisement (`dnsapi.dll`), and setup checks (Sunshine detection, compatibility report, consent-gated installer). Game catalog and launch are Phase 3.

Deviations and open points:
- Paired devices are stored in a DPAPI-protected JSON file, not SQLite (no query need yet).
- The Sunshine installer is inert: `Distribution.PinnedSunshine` is `null` until a release and its licence are pinned. It never replaces an existing install.
- mDNS registration was verified only against the real Android TV (NSD found the PC). Other clients are untested.

## Build and run

```text
dotnet build Lynk.PC.slnx
dotnet test  Lynk.PC.slnx
dotnet run --project src/Lynk.PC.App
```

The app is a per-user WPF window with a tray icon. It serves the companion API over HTTPS on port 47600, restricted to private-network clients. The Windows firewall needs an inbound rule for TCP 47600 (Private profile, local subnet) or the TV cannot connect. Settings, logs and diagnostics bundles are under `%LOCALAPPDATA%\Lynk`. Settings are written atomically with a `.bak` fallback and contain no secrets.

## Initial build target

.NET 10 LTS, C#, WPF, MVVM. Keep game launching in the interactive user session. Do not create a Windows Service until a specific privileged/background requirement is proven.
