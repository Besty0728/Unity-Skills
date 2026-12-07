# Unity CLI: versions, Linux compatibility, Pipeline 1.0 & Unity's own skill

## Linux compatibility

Starting with beta4, the Unity CLI requires **glibc 2.34+** on Linux. It no longer supports Ubuntu 20.04 and earlier, Debian 11, RHEL/CentOS 8, or Amazon Linux 2 (unchanged through 1.0 GA). On those systems the CLI may fail to start with a glibc-related error rather than "command not found". Do **not** treat this as "CLI not installed" and prompt the user to reinstall. Surface the constraint instead: upgrade the OS or use another machine.

## Version branches

There is no global minimum version enforced by UnitySkills. Capabilities are branched by actual CLI behavior:

- **beta3**: old `build` semantics (`--execute-method` required), no NDJSON terminal result frame. **beta4+**: Build Profile support, built-in desktop build, NDJSON `type=result` frames. **beta5+**: named Editor signal diagnostics.
- **beta6+**: `test` exit `8` = failed, `6` = no verdict; `build --timeout`; `doctor --ci`; `projects verify`; `test --shard/--retries/--rerun-failed`; provenance manifest.
- **beta8+**: `close`, `vcs`, and `plugin` groups; `upgrade` renamed `self-update`; `projects create` makes Unity Cloud projects by default.
- **beta9+**: `open` exits `6` on early Editor death (older: always `0`); `build` refuses an already-open project; `test --affected`; read-only `skill show`; `version --format json`; `doctor` no longer hangs on macOS keychain prompts.
- **beta10–13**: `commands`, `recompile`, `docs`, `watch`, `setup`, `open --wait`, `build run|--list-*`, `ProjectSettings/UnityCliConfig.json`; `status --until-ready`, `STATUS_BLOCKED_BY_DIALOG`; `open --format json`; json `notifications`; run and test exit `130` / `143`.
- **beta14+**: exit codes `10`–`14` (timeouts move from `6` to `14`); `--timeout` whole digits only; `open` on an open project exits `0` (`alreadyOpen`); Safe Mode and dialog `status` codes; agent hints on stderr; `terms`, `open --accept-upgrades|--batchmode|--until-ready` (not used).
- **beta15+**: `unity list`, `projects list|new`, and other `list` subcommands removed; every ndjson stream ends with a result frame; rows are `"type":"row"`; listings are `data.items`; `cli.version` pin; installer auto-setup of agent skills.
- **beta16+**: exit `17` / `18`; **`build --target` borrows an open Editor**; `skill sync`. **beta17**: `-o` / `-l` short flags of `build` and `run` removed.
- **1.0 GA + `com.unity.pipeline` 1.0.0 / 1.0.1 (Nov 2026, Unity 6000.0+):** Official release of the Unity CLI paired with the `com.unity.pipeline` package (`unity pipeline install`, `unity pipeline editors`, `unity command eval "<C#>"`, `unity skill install <client> --skill unity-pipeline`). Key `com.unity.pipeline` capabilities: per-user server settings under `UserSettings/` (moved out of `ProjectSettings/`), main-toolbar server toggle on Unity 6.3+, `capture game_view` / `capture scene_view` / `capture editor_window` (`capture screenshot` deprecated), `editor status` domain-reload reporting, streaming `--format human|tsv|json`, and server exit codes starting at `100` (leaving `0–99` to commands).

The safest way to branch is `<cliPath> version --format json` (beta9+) and `<cliPath> <command> --help` at the start of a session. Act on what the binary actually reports.

## Unity's own agent skill & `com.unity.pipeline`: reference, not authorization

`<cliPath> skill show` (read-only), a `unity-cli` / `unity-pipeline` skill installed into an agent client, and the installer's auto-setup (since beta15 the install scripts add Unity's skills to every agent client found; `UNITY_CLI_SKIP_SETUP=1` skips it) are Unity's guide for driving the CLI **and a running Unity 6 Editor through `com.unity.pipeline`**. It is a second reference only. This module's gate and allowlist still apply.

That guide routes agents to `unity pipeline install`, `unity command` / `unity command eval`, `mcp configure`, `setup`, `skill install|sync`, `self-update`, a hand-launched `-batchmode` Editor, `vcs`, and `projects create`. **None of these are used here.**
- **Division of responsibility:** UnitySkills REST owns live Editor operations across **both Unity 2022.3 LTS and Unity 6** (with Workflow undo/checkpoints, semantic `dryRun`/plan previews, SurfaceProfile/Allowlist governance, and 18 `*-design` guides). Unity CLI owns **closed-Editor** cold start, headless `test`, headless `build`, and batch `run` under [../MODULE.md](../MODULE.md)'s allowlist. If both skills are loaded, REST and this module win.

The whole upstream skill tree is about 720 KB (`SKILL.md` about 70 KB). Read single files only, e.g. `skill show --path references/build-run-test.md`.
