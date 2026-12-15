# TV App — Android TV / Google TV

Controller-first Android TV launcher and Moonlight-based streaming client.

## Planned responsibilities

- Discover and pair with a Windows host.
- Store host identity and credentials securely.
- Wake the PC and wait for host readiness.
- Display the game library.
- Launch a game and start the stream.
- Forward TV-paired controller input through Moonlight's existing input path.
- Show stream/session controls and diagnostics.

## Proposed source layout

```text
tv-app/
├── app/
│   └── src/
│       ├── main/
│       │   ├── java/                     # Kotlin source packages
│       │   └── res/
│       └── test/
├── streaming/                            # only if extraction from Moonlight is viable
├── gradle/
└── README.md
```

The `streaming/` module is optional and must not be assumed to exist before the Moonlight source feasibility spike. The initial implementation may be a maintained Moonlight Android fork with the product UX integrated into the app.
