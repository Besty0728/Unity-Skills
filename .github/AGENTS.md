# .github/ — CI Workflows & Verification Scripts Guide

Auto-loaded when working under `.github/`.

## Python environment note

- On macOS dev machines, Homebrew `python3` may not include `PyYAML`, while `/usr/bin/python3` does. Run YAML-parsing gates (`check_skill_frontmatter.py`, `skill_inventory.py`, `.github/scripts/tests`) with `/usr/bin/python3` (or any Python with `PyYAML` installed). Always pass `-B` when running tests to avoid stray `__pycache__`.

## All 9 static & script gates

Run from the repository root:

```bash
python3 .github/scripts/check_code_architecture.py .
python3 .github/scripts/build_code_graph.py . --check
/usr/bin/python3 .github/scripts/check_skill_frontmatter.py .
/usr/bin/python3 .github/scripts/skill_inventory.py .
python3 .github/scripts/check_locales.py .
python3 .github/scripts/check_meta_files.py .
python3 .github/scripts/check_project_version.py .
python3 .github/scripts/sync_project_skills.py .
/usr/bin/python3 -B -m unittest discover -s .github/scripts/tests -p 'test_*.py'
```

## Script invariants & anchor contracts

- **`check_code_architecture.py` & `.github/code-size-baseline.json`**: enforces tiered line caps (800 lines for UI/Core/Services/Workflow/Versioning; 1,000 for Skill Facades) and 4 boundary/encoding guards. Keep `code-size-baseline.json` at `{}` — never add new legacy exemptions.
- **`build_code_graph.py` & `query_graph.py`**: zero-dependency C# structural indexer + EditMode test mapper + Tarjan SCC cycle detector outputting `docs/code-graph.json` (v2 compact format) and `docs/architecture-graph.md` (`--write` / `--check`), paired with `query_graph.py` for compact (~25-line) slice/impact/`-testFilter` lookups.
- **`skill_inventory.py` (`COUNT_ANCHORS`)**: recursively scans `SkillsForUnity/Editor/Skills/` for `UnitySkillAttribute.cs` and `*Skills*.cs`, checks C# ↔ `MODULE.md` parity, and verifies/syncs exact count anchors in `AGENTS.md`, `README.md`, and `README_CN.md`. Never reword anchor phrases in `AGENTS.md` without updating both `COUNT_ANCHORS` and `SkillCountDocsTests.cs`.
- **`check_project_version.py`**: validates version alignment across `SkillsLogger.cs` (`Editor/Skills/Core/SkillsLogger.cs`), `package.json`, `unity_skills.py`, `AGENTS.md` (`| Version | X.Y.Z |`), and `.github/SECURITY.md`.
- **`check_skill_frontmatter.py`**: enforces `SKILL.md` byte cap (`≤ 8,192 B`), `description` (`≤ 250` chars), `compatibility` (`≤ 500` chars), body (`≤ 500` lines), zero BOM, `agents/openai.yaml` validity, bans `SKILL.md` under `unity-skills~/skills/`, and when root `skills.sh.json` is present validates its `./` `paths` plus `metadata.internal: true` on all maintainer skills and `unity-skills-eval~`.
- **`optional-package-floors.json` & `nunit_floors.py`**: tracks per-module minimum passed tests for optional-package fixtures; bump floors whenever adding real optional-package coverage.
- **Encoding**: scripts under `.github/scripts/` use UTF-8 with BOM and end with a blank line + `# Producer:Betsy\n`.
