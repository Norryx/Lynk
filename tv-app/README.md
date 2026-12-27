# Android apps: TV, phone and tablet

Controller-first Android TV launcher and Moonlight-based streaming client, and the same for phones and tablets.

| Module | What it is |
| --- | --- |
| `:app` | TV app (`com.lynk.tv`), Compose for TV |
| `:mobile` | Phone and tablet app (`com.lynk.mobile`), Material 3, on-screen controller when no gamepad is connected |
| `:core` | Everything both share except screens and texts; keeps the `com.lynk.tv` packages it had in the TV app |
| `:moonlight` | Upstream Moonlight Android with a short patch list |

## Planned responsibilities

- Discover and pair with a Windows host.
- Store host identity and credentials securely.
- Wake the PC and wait for host readiness.
- Display the game library.
- Launch a game and start the stream.
- Forward TV-paired controller input through Moonlight's existing input path.
- Show stream/session controls and diagnostics.

Current state (Phase 2): a standalone Compose for TV shell (`com.lynk.tv`) with a D-pad navigable home screen, host state model, structured file logging, DataStore settings, a share-intent diagnostics export, and the full pairing path:

- `discovery/`: NSD discovery of `_lynk._tcp` (queued resolves, API 34+ and legacy paths). Manual address entry is the fallback.
- `pairing/`: commit-reveal numeric-comparison pairing (`PairingFlow`, `PairingCrypto`), an OkHttp client that pins the host certificate fingerprint (`HostTls`; trust on first use only while pairing), and `PairedHostStore` which keeps the credential encrypted with an Android Keystore AES-GCM key.
- A 401 from the PC clears the pairing and returns the user to the connect flow; a changed certificate is reported, never trusted silently. If the PC changes address, it is rediscovered by host id.

Phase 3 adds `library/GameLibrary` and the Games screens: the list (loading, empty, error and retry states; initials tiles until the PC can send artwork), launch progress, and failure screens for busy PC, removed game, missing program, timeout and unreachable PC. A 401 anywhere clears the pairing and returns the user to the connect flow. Button focus rings are drawn from the real focus state (and the Surface's own ring and scaling are off) because the stock ring was missing on a button focused right after a screen swap on the real TV, and doubled on a D-pad-focused one.

Tests: pairing runs against a fake PC over real HTTPS (JDK `HttpsServer` plus okhttp-tls), including an impostor certificate. `forkEvery = 1` is set for unit tests because Robolectric installs Conscrypt JVM-wide, which breaks plain JDK TLS in the same JVM. The file-backed DataStore cannot be used repeatedly on Windows tests, so store tests use an in-memory DataStore.

## Build and test

```text
./gradlew :core:testDebugUnitTest
./gradlew :app:assembleDebug :app:testDebugUnitTest :app:lintDebug
./gradlew :mobile:assembleDebug :mobile:testDebugUnitTest :mobile:lintDebug
```

Needs JDK 17 and Android SDK platform 37 (the Compose BOM is pinned to 2026.09.00 because newer ones need platform 37.1). `minSdk` is 24 because `tv-material` (23) and DataStore (24) require it; upstream Moonlight uses 21, so the fork must raise it. Focus tests run on Robolectric; a physical TV is still required for real validation.

## Release build

```text
./gradlew :app:assembleRelease :mobile:assembleRelease -PlynkVersionCode=5 -PlynkVersionName=0.1.4
```

Signed when `tv-app/keystore.properties` (storeFile, storePassword, keyAlias, keyPassword; git-ignored) or the environment variables `LYNK_KEYSTORE`, `LYNK_KEYSTORE_PASSWORD`, `LYNK_KEY_ALIAS`, `LYNK_KEY_PASSWORD` exist, otherwise the APK is unsigned. Minification stays off: Moonlight's native and reflective code was not proven safe under R8. Raise `versionCode` with every release or the TV refuses to update in place.

## Moonlight module

`tv-app/moonlight/` is upstream `moonlight-stream/moonlight-android` (GPL-3.0, `moonlight/LICENSE.txt` kept) used as an Android library module. Its native sources are unchanged; the few Java changes are marked "Lynk". `nvstream`, the JNI core and the `Game` stream activity are used, and the Lynk shell starts `Game` through its intent extras. Only `moonlight/build.gradle` is patched, and the app manifest removes the module's launcher entry.

Pinned upstream: `https://github.com/moonlight-stream/moonlight-android` commit `c1836b55fabedc68242b3082858ac9ce69cf4176` (2026-12-15), `app/` directory. Submodules, copied in place with their `.git` metadata removed:

| Submodule | Commit |
| --- | --- |
| `moonlight-common-c` | `bf0fe07b3df9b1250c9627bbebe18c30c7b5118b` |
| `moonlight-common-c/enet` | `dc2b340ad5014bdda041b331a118410569475e04` |
| `moonlight-common-c/nanors` | `5438d0e7a3740edd3986b3d844a0988113bfa228` |

Patch list (all in `moonlight/build.gradle` unless noted):

1. `com.android.application` becomes `com.android.library`; `applicationId`, `versionName`, `versionCode`, `applicationIdSuffix`, the `bundle {}` block and minify are removed.
2. `minSdk` 21 becomes 24 (matches the shell). `ndkVersion` stays `29.0.14206865`.
3. The `root`/`nonRoot` flavors are replaced by the `nonRoot` settings inline (`ROOT_BUILD=false`, `PRODUCT_FLAVOR=nonRoot`). The root flavor only targets Android 8 and older.
4. `BuildConfig.APPLICATION_ID` (used by `PosterContentProvider`) does not exist in a library, so a `buildConfigField` supplies `com.lynk.tv`.
5. The prebuilt native dependencies (`moonlight-mobile-deps` v1, downloaded at build time into `tv-app/libs/`, git-ignored) are now verified against a pinned SHA-256 (`9e161ba6...f9e5`, equal to the digest GitHub publishes for the asset).
6. `app/src/main/AndroidManifest.xml`: removes the launcher intent filters of `com.limelight.PcView` so the TV has a single Lynk icon.
7. `settings.gradle.kts`: JitPack repository restricted to `com.github.cgutman` (ShieldControllerExtensions).
8. `Game.java` and `ControllerHandler.java`: attached controllers are announced to the host when the stream connects,
   not at their first input.

Updating upstream: re-copy `app/`, strip `.git`, reapply the patch list, rebuild, update the commits above. The module's manifest merges into the app: its network security config permits cleartext traffic for the whole app, not just the module (Moonlight talks plain HTTP to the host for pairing and server info). Lynk's own companion API is HTTPS only and pins the host certificate in code, but the platform no longer enforces that. Its `PcView`, `ShortcutTrampoline` and `PosterContentProvider` are set to `exported=false` in the app manifest. Review the merged manifest (`app/build/intermediates/merged_manifests`) when updating upstream.

Licensing: the TV app as a whole is distributed under GPL-3.0 because it contains Moonlight; keep upstream notices and offer the corresponding source with any binary.
