# Instructions for coding agents

## Project rules

- This repository contains exactly two application workspaces: `pc-app/` and `tv-app/`.
- Read `intent.md`, `tech-stack.md` and `plan.md` before implementing product behavior.
- Keep PC and TV builds independent. Do not add a shared runtime library unless a concrete need is demonstrated.
- Keep `host-api.openapi.yaml` in sync with all companion API changes.
- Do not invent a custom video streaming protocol. Reuse the pinned Moonlight/Sunshine stack.
- Do not assume Moonlight Android is a drop-in library. Follow the integration decision recorded after Phase 0.
- Do not silently replace an existing Sunshine installation or user configuration.
- Do not expose host-control endpoints to the public internet.
- Never treat Wake-on-LAN as authentication.
- Game launching must occur in the interactive Windows user session, not directly from Session 0.
- Do not introduce a custom virtual gamepad driver until tests show it is required.

## Workflow

1. Identify which app owns the change (`pc-app/` or `tv-app/`).
2. Read the relevant section of `plan.md`.
3. Keep changes scoped to that app unless the API contract changes.
4. Add/update tests for state transitions, pairing, discovery and error handling.
5. Update `host-api.openapi.yaml` when request/response behavior changes.
6. Record unresolved hardware assumptions instead of guessing.
7. Report build/test commands and any tests that could not be run.

## UX rules

- TV core flows must work with D-pad/gamepad and TV remote.
- Always provide visible focus.
- Provide loading, empty, retry and actionable error states.
- Do not require keyboard/mouse for the happy path.
- Do not expose Sunshine/Moonlight jargon to normal users unless shown in an advanced diagnostics screen.
