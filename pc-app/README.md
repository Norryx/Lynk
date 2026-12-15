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
│   ├── LivingRoomStream.PC.App/          # WPF setup/tray UI
│   ├── LivingRoomStream.PC.Agent/        # per-user background agent + API
│   ├── LivingRoomStream.PC.Core/         # domain, state and interfaces
│   └── LivingRoomStream.PC.Infrastructure/ # Sunshine, discovery, storage, Windows APIs
├── tests/
│   ├── LivingRoomStream.PC.Core.Tests/
│   └── LivingRoomStream.PC.IntegrationTests/
├── installer/
└── README.md
```

This is the intended structure; create projects after Phase 0 confirms the integration boundaries.

## Initial build target

.NET 10 LTS, C#, WPF, MVVM. Keep game launching in the interactive user session. Do not create a Windows Service until a specific privileged/background requirement is proven.
