# Protocol: Unity CLI & Pipeline Integration

> Unity CLI integration is opt-in (v2.3+, updated for **Unity CLI 1.0.0 GA & `com.unity.pipeline` 1.0.1**). Most sessions only need UnitySkills REST.

## Discovery & Gate

- **When REST `/health` is reachable**: read its `unityCli` field (`{ bound, cliVersion, pipelineInstalled, pipelineVersion, features }`) for zero-cost capability discovery.
- **When REST is unreachable**: check `<projectRoot>/Library/UnitySkills/cli_config.json` (helpers: `unity_skills.get_cli_config()` and `unity_skills.get_cli_capabilities()`). **Only if** the file exists with `enabled: true` has the user bound Unity CLI for that project — then read `skills/unity-cli/MODULE.md`.

`cli_config.json` stores `schemaVersion`, `enabled`, `cliPath`, `cliVersion`, `projectPath`, `editorVersion`, `boundAt`, `pipelineInstalled` (bool), `pipelineVersion` (string, `""` if absent), and `features`:
- Core lifecycle flags: `coldStart`, `openArgs`, `cliTest`, `cliRun`, `cliBuild`
- Opt-in CLI 1.0 flags (all default `false`; missing key = `false`):
  - `assetsInspect` — offline read-only `.unitypackage` inspection (`unity assets inspect <file.unitypackage> --format json --non-interactive`)
  - `pipelineReadEval` — strictly read-only C# probe (`unity command eval "<C#>" --format json --non-interactive`, zero reload; requires Unity 6 + `pipelineInstalled: true` + `features.pipelineReadEval: true`)
  - `playerDebug` — runtime inspection of standalone Development Players & MPPM virtual players (`unity command --runtime <player>` / `--instance <mppm>`; requires Unity 6 + `pipelineInstalled: true` + `features.playerDebug: true`)

## Coexistence & Safety Boundary (Unity Hub "Use Unity CLI" / `com.unity.pipeline`)

UnitySkills REST always owns live Editor authoring, scene/asset/project writes, Workflow Undo/checkpoints, semantic `dryRun`/plan previews, permission gating, and audit logs. **ALL writes must go through UnitySkills REST**, even when `com.unity.pipeline` is installed. Opt-in Unity CLI 1.0 capabilities only fill complementary gaps:
1. Closed-Editor lifecycle: cold start (`open`), headless `test` / `build`, and one-shot `run`.
2. Offline `.unitypackage` inspection via `assets inspect` (`features.assetsInspect`).
3. Zero-reload read-only `command eval` probes (`features.pipelineReadEval`) — zero scene/asset/project mutations.
4. Standalone Development Player & Multiplayer Play Mode virtual player inspection via `command --runtime` / `--instance` (`features.playerDebug`).
5. Out-of-process `status` / `doctor` diagnostics when the Editor main thread is blocked by dialogs or Safe Mode.

## Cold Start & Liveness Triage (When REST Is Unreachable)

1. Triage liveness via the UnitySkills registry (`~/.unity_skills/registry.json` → is the project entry's `pid` alive? alive → Domain Reload window, keep waiting; not alive → continue).
2. Cross-check with `<cliPath> editors running --format json --non-interactive` (a sandboxed shell may see nothing — an empty list is not proof).
3. Check `Library/UnityLockfile` if the registry is inconclusive.
4. Only if none of the above show a live Editor for this project: run the read-only preflight (`<cliPath> editors -i --format json`, `doctor --ci --format json` — exit `6` stop, `7` retryable — and `projects verify "<projectPath>" --format json` — exit `6` = project broken, detection only), then cold-start with `<cliPath> open "<projectPath>" --args "-unityskills-coldstart" --format json --non-interactive` (`--args` is ONE quoted string), then `unity_skills.wait_for_health()` until REST is ready.
5. If `wait_for_health` times out, diagnose before relaunching: `<cliPath> status --format json --non-interactive --project-path "<projectPath>"` and relay `errors[0].code` (`STATUS_BLOCKED_BY_DIALOG*`, `STATUS_SAFE_MODE`) to the user — never answer dialogs or accept terms/upgrades yourself.

`unity status` alone is **NOT authoritative** — it misses editors without `com.unity.pipeline`. `open` on an already-open project exits `0` with `data.alreadyOpen: true` and does not deliver the marker. Never `build` while the Editor is alive (`build --target` borrows the open Editor and switches its build target).

Use the project path from the directory where you found `cli_config.json`, not the stale `projectPath` field stored inside it. If the file is absent or `enabled: false`, Unity CLI is off for this project — ignore it completely and never suggest installing it unprompted. Only the commands on the allowlist in `skills/unity-cli/MODULE.md` are used; Unity's `unity skill show` guide is reference, not authorization.

## Scripting Environment & Diagnostics

Capture stdout and stderr separately (failures write a JSON envelope to stdout; never `2>&1`). Recommended env vars: `UNITY_NON_INTERACTIVE=1`, `UNITY_FORMAT=json`, `UNITY_NO_BANNER=1`, `UNITY_NO_PAGER=1`, `UNITY_NO_UPDATE_CHECK=1`, `UNITY_NO_AGENT_HINTS=1` (relay hints, never execute them), `UNITY_NO_CRASH_REPORT=1`, `UNITY_NO_CLI_INVOKED_TELEMETRY=1`.

For exit codes (`test`: `8` failed, `6` no verdict; `14` timeout; `17`/`18` busy/blocked Editor; `9`/`15`/`16`; unknown code → stop and report, `<cliPath> --help` lists them), signal diagnostics (`SIGSEGV/SIGILL/SIGTRAP/SIGFPE/SIGBUS`), and NDJSON terminal-frame handling, see `skills/unity-cli/MODULE.md`. The binary's `--help` is always the final authority.
