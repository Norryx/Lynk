# Patched Sunshine (trial)

Stock Sunshine paces video packets for an assumed 1 Gbps link, which loses data in front of a TV with a 100 Mbit port.
`link-speed-pacing.patch` adds one setting to `sunshine.conf`:

```text
video_link_speed_mbps = 100   # default; 1000 behaves like stock Sunshine
```

- Source: https://github.com/SunshineStream/Sunshine at tag `v2026.914.233613` (commit `63d35f7`), GPL-3.0.
  The patch is under the same licence.
- Build: install the MSYS2 UCRT64 dependencies from Sunshine's `docs/building.md` and Node.js, clone with
  submodules, `git apply link-speed-pacing.patch`, then run `build.sh` (adjust its paths).
- Not distributed: Lynk still installs the official installer. Publishing a build requires publishing its source.
- PC app: Setup tab, "Network speed to the TV". Disabled when the installed host lacks the setting.
