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

Phase 2 is implemented: HTTPS companion API with a self-signed identity certificate (DPAPI-protected), numeric-comparison pairing approved in the WPF window, device revocation, mDNS advertisement (`dnsapi.dll`), and setup checks (Sunshine detection, compatibility report, consent-gated installer). Phase 3 adds the game library: a catalog (`%LOCALAPPDATA%\Lynk\games.json`) managed on the Game library page, `GET /games`, `POST /games/{id}/launch` and `GET /launches/{id}` (contract 0.3.0). Contract 0.4.0 adds `POST /streaming/pairing`, which completes the streaming host pairing with the PIN the TV generated (no typing).

Launching is direct, not through Sunshine: the per-user process starts the program or hands an allow-listed launcher link (Steam, Epic, GOG, Ubisoft, EA, Battle.net) to the shell, so the game appears on the signed-in desktop. The TV sends only a game id; paths and links exist only in the PC catalog, are validated when added and again before launch (absolute local `.exe`/`.lnk`, no UNC paths, no scripts), and the launch request body is never read. "Running" means the program is alive after a 3 s grace period or exited with code 0, or the shell accepted the link; it does not mean a window is visible. `SunshineAppMapper` maps entries to Sunshine `apps.json` fields but writes nothing: launching through Sunshine belongs to Phase 4, when streaming and a pinned Sunshine exist.

Deviations and open points:
- Paired devices are stored in a DPAPI-protected JSON file, not SQLite (no query need yet).
- The Sunshine installer is pinned to one release (see `Distribution.cs`): MSI downloaded from the official release, SHA-256 checked, run elevated through msiexec after consent. It never replaces an existing install.
- The controller driver (ViGEmBus 1.22.0, BSD-3-Clause, retired by its author) is downloaded and SHA-256 checked inside the elevated setup step, only when none is installed.
- mDNS registration was verified only against the real Android TV (NSD found the PC). Other clients are untested.

## Window

Overview (pairing requests, readiness checks, streaming setup), Game library, TVs and power, About. Under TVs and
power: "Start Lynk when Windows starts" and "Allow the TV to put this PC to sleep", both off by default.

## Build and run

```text
dotnet build Lynk.PC.slnx
dotnet test  Lynk.PC.slnx
dotnet run --project src/Lynk.PC.App
```

The app is a per-user WPF window with a tray icon. It serves the companion API over HTTPS on port 47600, restricted to private-network clients. The Windows firewall needs an inbound rule for TCP 47600 (Private profile, local subnet) or the TV cannot connect. Settings, logs and diagnostics bundles are under `%LOCALAPPDATA%\Lynk`. Settings are written atomically with a `.bak` fallback and contain no secrets.

## Release packaging

```text
powershell -File installer\build.ps1 -Version 0.1.1
```

Add `-TvApk` and `-MobileApk` with signed release APKs to include the Android apps; "Add device" then installs the one that fits the device over network debugging. Without them the user picks the APK. Google's adb is not shipped (its licence forbids passing it on): Lynk uses one already on the PC or downloads it from Google after the user agrees.

Writes a self-contained publish folder, a zip and an MSI to `installer/out` (git-ignored). With both APKs it also writes `installer/out/release`: the files to attach to a GitHub release, including the source of the current commit and SHA-256 checksums. The MSI is per machine (WiX 5, pinned as a local tool in `dotnet-tools.json`): it installs to `Program Files\Lynk`, adds a Start menu shortcut and a Windows Firewall rule for TCP 47600 (Private profile, local subnet), and upgrades older versions in place. It does not install Sunshine; the app does that with the user's consent. The MSI and exe are not code-signed yet, so Windows SmartScreen will warn. The install and uninstall of the MSI were not exercised on a clean PC.

## Initial build target

.NET 10 LTS, C#, WPF, MVVM. Keep game launching in the interactive user session. Do not create a Windows Service until a specific privileged/background requirement is proven.
