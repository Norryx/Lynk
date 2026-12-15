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

Current state (Phase 2): a standalone Compose for TV shell (`com.lynk.tv`) with a D-pad navigable home screen, host state model, structured file logging, DataStore settings, a share-intent diagnostics export, and the full pairing path:

- `discovery/`: NSD discovery of `_lynk._tcp` (queued resolves, API 34+ and legacy paths). Manual address entry is the fallback.
- `pairing/`: commit-reveal numeric-comparison pairing (`PairingFlow`, `PairingCrypto`), an OkHttp client that pins the host certificate fingerprint (`HostTls`; trust on first use only while pairing), and `PairedHostStore` which keeps the credential encrypted with an Android Keystore AES-GCM key.
- A 401 from the PC clears the pairing and returns the user to the connect flow; a changed certificate is reported, never trusted silently. If the PC changes address, it is rediscovered by host id.

The Moonlight fork is not merged yet.

Phase 3 adds `library/GameLibrary` and the Games screens: the list (loading, empty, error and retry states; initials tiles until the PC can send artwork), launch progress, and failure screens for busy PC, removed game, missing program, timeout and unreachable PC. A 401 anywhere clears the pairing and returns the user to the connect flow. Button focus rings are drawn from the real focus state (and the Surface's own ring and scaling are off) because the stock ring was missing on a button focused right after a screen swap on the real TV, and doubled on a D-pad-focused one.

Tests: pairing runs against a fake PC over real HTTPS (JDK `HttpsServer` plus okhttp-tls), including an impostor certificate. `forkEvery = 1` is set for unit tests because Robolectric installs Conscrypt JVM-wide, which breaks plain JDK TLS in the same JVM. The file-backed DataStore cannot be used repeatedly on Windows tests, so store tests use an in-memory DataStore.

## Build and test

```text
./gradlew :app:assembleDebug :app:testDebugUnitTest :app:lintDebug
```

Needs JDK 17 and Android SDK platform 37 (the Compose BOM is pinned to 2026.09.00 because newer ones need platform 37.1). `minSdk` is 24 because `tv-material` (23) and DataStore (24) require it; upstream Moonlight uses 21, so the fork must raise it. Focus tests run on Robolectric; a physical TV is still required for real validation.

## Moonlight integration plan

Per `docs/phase0.md`: fork `moonlight-stream/moonlight-android` (record the upstream commit here when merged), keep `nvstream`, `binding/input`, JNI and `Game` intact, and launch `Game` from new Compose activities through its intent extras. The fork brings GPL-3.0 obligations and NDK 29 (only NDK 27 is installed locally).

The `streaming/` module is optional and must not be assumed to exist before the Moonlight source feasibility spike. The initial implementation may be a maintained Moonlight Android fork with the product UX integrated into the app.
