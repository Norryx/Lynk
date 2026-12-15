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

Phase 1 scaffolding exists for all of these projects. Sunshine integration, pairing and discovery are not implemented yet.

## Build and run

```text
dotnet build Lynk.PC.slnx
dotnet test  Lynk.PC.slnx
dotnet run --project src/Lynk.PC.App
```

The app is a per-user WPF window with a tray icon. It serves `GET /api/v1/health` on `127.0.0.1:47600` (loopback only until Phase 2). Settings, logs and diagnostics bundles are under `%LOCALAPPDATA%\Lynk`. Settings are written atomically with a `.bak` fallback and contain no secrets.

## Initial build target

.NET 10 LTS, C#, WPF, MVVM. Keep game launching in the interactive user session. Do not create a Windows Service until a specific privileged/background requirement is proven.
