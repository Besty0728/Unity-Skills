# UnitySkills — instructions for AI agents developing this repo

Audience: agents editing this repository. Agents *calling* the REST API read `SkillsForUnity/unity-skills~/SKILL.md` instead — that file is the shipped protocol doc (8,192-byte hard cap; new content goes under `references/`) and the authoritative spec for operating modes, permissions, batch/diff semantics and observability. Read it before changing anything the client sees.

| Field | Value |
|------|----|
| Version | 3.5.2 |
| Stack | C# Unity Editor plugin (UPM `com.besty.unity-skills`) + Python client |
| Unity | 2022.3+, verified on 6000.x |
| License | MIT |

## System overview

`AI agent → unity_skills.py → HTTP localhost:8090-8100 → SkillsHttpServer (producer-consumer) → SkillRouter (reflects [UnitySkill]) → 62 *Skills.cs / 58 SkillCategory / 71 skills`. `WorkflowManager` = persistent undo/rollback, `RegistryService` = multi-instance discovery. 62 vs 58: `BatchSkills.cs`, `DiagnoseSkills.cs`, `RenderDebugSkills.cs` and `UiRuntimeSkills.cs` share existing categories. The per-category table lives in `README.md`. Use `/skillcheck` to sync counts.

- `SkillsForUnity/Editor/Skills/` holds `Core/`, `Workflow/`, `Services/`, and `Modules/{Scene,Rendering,UI,Animation,Assets,Packages}/` (`*Skills.cs` ×62 primary facades + domain `partial` slices), indexed in `docs/architecture-graph.md` & `docs/code-graph.json` (query slices, impact & EditMode tests via `python3 .github/scripts/query_graph.py <TypeOrFile>`).
- `SkillsForUnity/unity-skills~/`: shipped template (`SKILL.md`, `agents/openai.yaml`, `scripts/unity_skills.py`, `skills/` with 95 module docs: 56 REST + 39 advisory, `references/`). 39 advisory modules under `unity-skills~/skills/` are documentation only: no REST skills, no C# stub, ever.

## Scoped guides — load before editing a subsystem

Developer instructions are split by area so sessions only load what they touch. Non-UPM areas carry native sub-directory `AGENTS.md` files; UPM package rules live under `docs/dev/` so they never ship inside `SkillsForUnity/` or require Unity `.meta` files.

| Editing path | Read first | Primary check(s) |
|---|---|---|
| `SkillsForUnity/Editor/Skills/**` | `docs/dev/skills-and-architecture.md` | `check_code_architecture.py`, `build_code_graph.py --write`, `/skillcheck` |
| `SkillsForUnity/Editor/UI/**`, `Editor/Locales/**`, `Editor/Versioning/**` | `docs/dev/editor-ui-and-locales.md` | `check_locales.py`, `UISkillsFontTests`, `SelfUpdateBoundaryTests` |
| `SkillsForUnity/Tests/**`, `unity-skills~/**`, `unity-skills-eval~/**`, `.claude/skills/**`, `.agents/skills/**` | `docs/dev/testing-and-packaging.md` | `check_skill_frontmatter.py`, `check_meta_files.py`, `sync_project_skills.py` |
| `eval/**` | `eval/AGENTS.md` (auto-loaded) | `PYTHONDONTWRITEBYTECODE=1 PYTHONPATH=eval /usr/bin/python3 -B -m unittest discover -s eval/tests -p 'test_*.py'` |
| `.github/**` | `.github/AGENTS.md` (auto-loaded) | `/usr/bin/python3 -B -m unittest discover -s .github/scripts/tests -p 'test_*.py'` |

## Repo-wide hard invariants

- **Threading**: the HTTP thread only enqueues; the Unity main thread drains the queue in `EditorApplication.update` (≤20/tick). Zero `UnityEngine.*`/`UnityEditor.*` calls off the main thread. `GET /health` and `GET /jobs/{id}` serve lock-free immutable snapshots directly from the HTTP thread (`?live=1` forces a main-thread read).
- **Security boundary**: no auth + wildcard CORS is intentional (loopback bind is the accepted boundary). Never report "add auth / tighten CORS / validate Origin" as a finding.
- **Worker & startup discipline**: every `[InitializeOnLoad]` static constructor, `[InitializeOnLoadMethod]`, and `AssetPostprocessor` callback starts with `if (ImportWorkerGate.IsWorkerProcess) return;` (`RegistryService` computes pure identity fields first; `ImportWorkerGateTests` enforces it). Normal launch / domain reload prints exactly one Info line; extra startup diagnostics are Verbose, and Warnings require a real failed action.
- **Architecture ratchet**: production `.cs` files obey tiered line caps enforced by `.github/scripts/check_code_architecture.py` (UI / Core / Service / Versioning ≤ 800 lines; Skill Facades ≤ 1,000 lines) with `.github/code-size-baseline.json` kept at `{}`. Regenerate `docs/code-graph.json` & `docs/architecture-graph.md` via `python3 .github/scripts/build_code_graph.py . --write` after C# structural edits.
- **Constants, logging, prefs, compatibility**: version comes only from `SkillsLogger.Version` (bump only via `/updateversion`). Log only via `SkillsLogger.*` (never `Debug.Log*`). EditorPrefs keys start with `UnitySkills_`. Wrap Unity 6 APIs in `#if UNITY_6000_0_OR_NEWER` / `#else`. Namespaces: `UnitySkills` (features), `UnitySkills.Internal` (helpers).
- **Comments, encoding, `.meta`, file tail**: source comments are English (Chinese only when quoting UI copy, an upstream message, or a localization key; Chinese inside product string literals stays). `.cs` and non-shipped `.py` are UTF-8 **with BOM** (`unity-skills~/scripts/unity_skills.py` starts with its shebang); `.md` / `.uxml` / `.uss` / `.meta` have **no BOM**. Every script ends with a blank line + `// Producer:Betsy` (`# Producer:Betsy` in Python) + newline. A new `.meta` is a byte copy of a sibling's full `.meta` with a fresh uuid4 GUID.
- **Maintainer skills & git flow**: edit `.claude/skills/<name>/SKILL.md` then run `python3 .github/scripts/sync_project_skills.py . --write` to mirror into `.agents/skills/`. Develop on `beta`; `main` is linear with no merge commits; never merge Star History commits into `beta`; never move or republish a released tag. Domain reload making the server briefly unreachable (503/504) is expected — do not hide it.
