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

Current state (Phase 1): a standalone Compose for TV shell (`com.lynk.tv`) with a D-pad navigable placeholder home screen, host state model, structured file logging, DataStore settings and a share-intent diagnostics export. The Moonlight fork is not merged yet.

## Build and test

```text
./gradlew :app:assembleDebug :app:testDebugUnitTest :app:lintDebug
```

Needs JDK 17 and Android SDK platform 37 (the Compose BOM is pinned to 2026.09.00 because newer ones need platform 37.1). `minSdk` is 24 because `tv-material` (23) and DataStore (24) require it; upstream Moonlight uses 21, so the fork must raise it. Focus tests run on Robolectric; a physical TV is still required for real validation.

## Moonlight integration plan

Per `docs/phase0.md`: fork `moonlight-stream/moonlight-android` (record the upstream commit here when merged), keep `nvstream`, `binding/input`, JNI and `Game` intact, and launch `Game` from new Compose activities through its intent extras. The fork brings GPL-3.0 obligations and NDK 29 (only NDK 27 is installed locally).

The `streaming/` module is optional and must not be assumed to exist before the Moonlight source feasibility spike. The initial implementation may be a maintained Moonlight Android fork with the product UX integrated into the app.
