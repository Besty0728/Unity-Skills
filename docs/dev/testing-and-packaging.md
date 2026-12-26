# Testing, Shipped Skills Packaging & Release Guide

Load this guide before editing `SkillsForUnity/Tests/**`, `SkillsForUnity/unity-skills~/**`, `SkillsForUnity/unity-skills-eval~/**`, `.claude/skills/**`, or preparing a release.

## Unity EditMode & Optional-Package tests (`SkillsForUnity/Tests/`)

- **No side-effect regression tests**: never write a test whose failure mode installs a package, compiles scripts, or enters Play Mode (a red guard would mutate the dev project — test such guards through an internal seam, or not at all).
- **Version gating**: gate Unity-version-specific tests with `#if UNITY_6000_4_OR_NEWER` or `Assert.Ignore`, **never `Assume`** — an `Inconclusive` result exits Unity's batch test runner non-zero and breaks CI with zero failed tests.
- **Optional-package fixtures**: real optional-package coverage lives in `Tests/Editor/OptionalPackages/` (one fixture per module inheriting `OptionalPackageTestBase`, calling skills by name, reading state back by reflection, ignored when probe package is absent). Each module has a passed-test floor in `.github/optional-package-floors.json`; new optional modules must add both a fixture and a floor.
- **Targeted `-testFilter` lookup**: run `python3 .github/scripts/query_graph.py <TypeOrFile>` (or `--skill <name>`) to list mapped EditMode fixtures and get a ready-to-paste Unity `-testFilter` string before running a full suite.
- **Key architectural guard suites** (keep green on both Unity 2022.3 LTS and Unity 6):
  - `ImportWorkerGateTests` — ensures every editor entry point gates `ImportWorkerGate.IsWorkerProcess`.
  - `EntityIdCoverageGuardTests` — verifies every `instanceId` / `xInstanceId` has an `entityId` / `xEntityId` twin.
  - `SkillCountDocsTests` — matches live registry counts against `AGENTS.md`, `README.md`, and `README_CN.md`.
  - `SkillInstallSyncTests` & `AgentInstructionServiceTests` — cover the 6 built-in quick-install targets (12 tool×scope entries) and Kimi `.kimi-code/skills/` + legacy `.kimi/skills/` migration.
  - `UISkillsFontTests`, `SkillsLocalizationTests`, `SelfUpdateBoundaryTests`, `SkillMisnomersTests`.

## Shipped skill templates (`unity-skills~/` & `unity-skills-eval~/`)

- `SkillsForUnity/unity-skills~/SKILL.md`: **≤ 8,192 bytes**, no BOM, frontmatter `description` **≤ 250 chars** (zero truncation across 2026 agents), body ≤ 500 lines, valid `name` regex, `compatibility` ≤ 500 chars. Put deep protocol material (including first-run `bootstrap.md`) in `references/`.
- `SkillsForUnity/unity-skills-eval~/SKILL.md`: must include `disable-model-invocation: true` and `metadata.internal: true` so daily Unity work and default `npx skills add` never surface evaluation runs.
- Root `skills.sh.json` (`{"paths": ["./SkillsForUnity"]}`, no BOM) exposes `unity-skills` to Vercel `npx skills add`; all maintainer skills (`.claude/skills/*` → `.agents/skills/*`) and `unity-skills-eval~` must keep `metadata.internal: true` (enforced by `check_skill_frontmatter.py` and mirrored by `sync_project_skills.py`).
- Both packages ship Codex metadata in `agents/openai.yaml`.
- Module docs under `unity-skills~/skills/<module>/MODULE.md` must have **no YAML frontmatter** and must **never be named `SKILL.md`** (agent scanners register every `SKILL.md` as a top-level skill; `check_skill_frontmatter.py` rejects violations).
- Shipped `unity-skills~/scripts/unity_skills.py` starts with `#!/usr/bin/env python3` (no BOM) and is **Python 3.9+ stdlib-only** (zero third-party dependencies). All other repo `.py` and `.cs` files use UTF-8 with BOM and end with a blank line + `// Producer:Betsy` (`# Producer:Betsy`) + newline.
- `.meta` hygiene: always byte-copy a sibling's full `.meta` (trailing spaces + final newline preserved) and replace only the `guid:` with a fresh uuid4. Hand-written two-line `.meta` files get rewritten by Unity 2022 on import, dirtying git-clone installs and blocking local self-update.

## Maintainer skills & release flow

Maintainer workflows live in `.claude/skills/<name>/SKILL.md` and mirror into `.agents/skills/<name>/SKILL.md`. Edit `.claude/skills/` only, then run:

```bash
python3 .github/scripts/sync_project_skills.py . --write
```

- `/skillcheck` — C# ↔ `skills/*/MODULE.md` consistency audit (`skill_inventory.py`) + `--sync-counts` across `AGENTS.md`, `README.md`, `README_CN.md`. Run after adding, renaming, or removing any skill/action.
- `/metacheck` — `.meta` pairing, duplicate GUID, third-party blacklist, and pseudo-GUID audit (`check_meta_files.py`).
- `/updateversion <MAJOR.MINOR.PATCH>` — bumps declared version anchors (plus `.github/SECURITY.md` supported versions on minor/major bumps) and writes `CHANGELOG.md`; verify with `check_project_version.py`. Never global search-and-replace version numbers.
- `/release [version]` — candidate matrix → linear `beta`→`main` sync (no merge commits, dropping `main`-only Star History commits) → annotated tag `vX.Y.Z` → stable GitHub Release. Never move or republish a released tag; fix forward with a new version.
