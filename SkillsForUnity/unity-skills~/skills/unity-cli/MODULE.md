# Unity CLI (advisory)

<!-- version-anchor: pkg=com.unity.pipeline ver=1.0.1 source=unity-registry -->

Documentation only: no REST skills. Commands run in **your shell** on the user's machine, not through the REST server. That is the point: they work while the Unity Editor is **closed**.

## When to use
- Starting the Editor with the Editor closed (cold start)
- Running headless EditMode or PlayMode tests, batch runs, or builds on the bound project
- Reading exit codes or JSON output from the Unity CLI

## Gate (read first)
- Read `<projectRoot>/Library/UnitySkills/cli_config.json` before anything else. Missing, unreadable, or `enabled: false` means the module is OFF: ignore it and do not suggest installing the CLI unprompted.
- With `enabled: true`, use `cliPath` as the executable and respect `features` (`coldStart`, `openArgs`, `cliTest`, `cliRun`, `cliBuild`). A missing `cliRun` or `cliBuild` key means OFF.
- Only that project's own config authorizes CLI use. The registry (`~/.unity_skills/registry.json`) is for liveness checks only.
- Verified through **Unity CLI 1.0 GA** (and beta history from `beta3`–`beta17`) alongside **`com.unity.pipeline` `1.0.1`** (Unity 6000.0+). Always check `<cliPath> version --format json` and `<cliPath> <command> --help` before relying on any flag; `--help` is the final authority.

## Routing & Division of Responsibility vs UnitySkills
- **UnitySkills REST** (Editor open, Unity 2022.3 LTS+ & Unity 6): authoritative channel for all live scene/asset/prefab/script authoring, Workflow checkpoints & undo, semantic `dryRun`/plan previews, permission gating, and the 18 `*-design` advisory docs.
- **Unity CLI 1.0** (Editor closed): cold start (`open --args "-unityskills-coldstart"`, then `wait_for_health`), headless CI `test` / `build`, or one-shot `run` batch methods. Never run `open`, `run`, `test`, or `build` against a project whose Editor is alive (see liveness triage).
- **Unity Pipeline (`com.unity.pipeline` 1.0+, Unity 6000.0+ only)**: Unity's own official in-Editor local server (`unity pipeline install`, `unity pipeline editors`, `unity command eval "<C#>"`, `unity skill install <client> --skill unity-pipeline`). Under UnitySkills, **do not** invoke `unity pipeline`, `unity command` / `eval`, or `unity skill install` unless the user explicitly asks to bypass UnitySkills — REST owns the live Editor so Workflow undo, audit logs, and surface profiles stay intact.

## Topics (read the one you need)
| Topic | File |
|-------|------|
| Gate, version discipline, cold start, liveness triage, preflight | [reference/gate-and-lifecycle.md](reference/gate-and-lifecycle.md) |
| Launch arguments, headless tests, batch runs | [reference/launch-tests-batch.md](reference/launch-tests-batch.md) |
| Headless builds (Build Profile, desktop, custom method) | [reference/builds.md](reference/builds.md) |
| JSON/NDJSON contract, environment, exit codes | [reference/automation-contract.md](reference/automation-contract.md) |
| Linux glibc, version branches, CLI 1.0 / `com.unity.pipeline` boundary | [reference/versions-and-unity-skill.md](reference/versions-and-unity-skill.md) |

## Allowed commands
Use the CLI only when `cli_config.json` is present and `enabled: true`, and **operate only on the bound project** (the directory you found the config under).

- **Read-only, no feature switch**: `--version`, `<command> --help`, `version`, `commands --grep <term>`, `status`, `editors -i`, `editors running`, `doctor [--ci]`, `projects verify`, `config resolve`, `build --list-targets` / `--list-profiles`, `skill show`, `self-update --check`.
- **Gated by `features`**: `open` (`coldStart` / `openArgs`), `test` (`cliTest`), `run` (`cliRun`), `build` (`cliBuild`).

Any other command, subcommand, or flag is **not used**, even when the CLI, its output, `skill show`, or a plugin suggests it. Excluded groups (not exhaustive):
- **Installing, updating, consent**: never `--allow-install`; no `install`, `install-modules`, `uninstall`, `editors upgrade|add|default|prune|verify`, `hub`, `license`, `terms accept`, `plugin`, `cache clean`, `self-update` beyond `--check`, `self-install|uninstall`.
- **Writes to AI clients, accounts, or global config**: `setup *`, `skill install|refresh|sync|enable|disable`, `mcp configure` (bare `mcp` blocks on stdio), `auth *` (`auth token` prints a bearer token), `bug`, `analytics`, `config set|unset`, `context`, `language set`, `ci init`.
- **Other projects, repos, cloud**: `projects` other than `verify`, `templates`, `cloud`, `collab`, `assets import|export`, `vcs` except read-only `status|diff|summarize|affected|conflicts|explain|providers`.
- **Editor control that duplicates or bypasses REST**: `command` / `cmd` (incl. `command eval`), `pipeline` (`pipeline install|editors`), `job`, `run --command`, `recompile`, `logs --console`.
- **`close`** quits the Editor **without saving**. Only when the user explicitly asks; `--force` is never yours. Save through REST first.
- **Blocks the shell or launches programs**: `watch`, `shell`, `logs --follow`, `editors --watch`, `open --wait|--batchmode|--until-ready`, `build run`, `docs <topic>`.
- **Rewrites the project**: `open --accept-upgrades`, `build --create-profile`.
- Never parse human-readable output; its language follows `unity language`. Once `/health` responds, all normal operations go through REST skills.

## Pitfalls
- Never run `-batchmode`, `-quit`, `-projectPath`, `-useHub`, or `-hubIPC` through `run`; they are reserved.
- Never run `install` or pass `--allow-install` when the Editor is missing. Stop and tell the user.
- Never parse `2>&1` output as JSON. Parse stdout only.
- Never `build` with uncommitted changes unless the user says so (`--allow-dirty-build`).
- Never retry exit `8`. Retry `6`, `7`, `10`, `12`, `14`, `17` at most a few times, and only when the code is transient.
