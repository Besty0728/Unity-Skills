# eval/ — Evaluation Harness & Task Pack Guide

Auto-loaded when working under `eval/`.

## Layout

- `eval/cli.py` & `eval/selftest3.py`: maintainer CLI (`selftest3`, `gate3`, plus v1 `setup-check`/`probe`/`run`/`suite`/`estimate`/`report`).
- `eval/harness/`: runner, solver driver, fixture/journal/verify helpers, host adapters (`claude`, `codex`, `agy`).
- `eval/pack/private/`: task builders & verifiers (separate from public prompts under `SkillsForUnity/Evaluation~/pack/`).
- `eval/pack/solutions/`: reference solutions, ≥ 5 targeted negatives, and alternative solutions per task.
- `eval/tests/`: offline unit & integration suites (`runner/`, `e2e/test_offline.py`, `e2e/test_live.py`, `test_*.py`).

## Running offline tests (hard rules)

Always run the offline suite with **both** `PYTHONDONTWRITEBYTECODE=1` (`-B`) and `PYTHONPATH=eval`:

```bash
PYTHONDONTWRITEBYTECODE=1 PYTHONPATH=eval /usr/bin/python3 -B -m unittest discover -s eval/tests -p 'test_*.py'
```

- **Why `-B` / `PYTHONDONTWRITEBYTECODE=1`**: `eval/tests/runner/test_runner_cli.py::test_no_bytecode_is_written` asserts zero `__pycache__` directories inside `SkillsForUnity/Evaluation~/`. Running tests without `-B` writes bytecode into `Evaluation~/usk_eval` and makes that test fail.
- **Why `PYTHONPATH=eval`**: `test_codex_isolation.py` imports `from harness import subject`.
- `eval/tests/e2e/test_live.py` skips unless `USK_EVAL_E2E_PROJECT` (and `USK_EVAL_E2E_PORT`) are set against a live Unity Editor.

## Coupling with C# Skills layout

- `eval/tests/runner/legacy_surface.py` validates frozen 3.0.4 offline surfaces against the current C# registry and `SkillMisnomers`.
- It recursively scans `SkillsForUnity/Editor/Skills/` for `*Skills*.cs` (`[UnitySkill]` + `[SkillAction]`) and `SkillMisnomers*.cs` (supporting both `{ "old", ("skill", "action") }` and `map["old"] = ("skill", "action")`). If you change how `SkillMisnomers` or `[UnitySkill]` declarations are formatted, update `legacy_surface.py` and verify `runner.test_pack_oc4`, `runner.test_pack_oc6`, and `runner.test_pack_os2`.

## Hygiene

- Keep `eval/runs/` scratch artifacts untracked and clean; never commit temporary session logs or `__pycache__`.
- New Python files in `eval/` follow repo convention: UTF-8 with BOM and trailing blank line + `# Producer:Betsy\n`.
