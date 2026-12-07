# Unity Editor Skills

Observe and control the Unity Editor without parsing scene YAML: play mode, selection, undo and redo, change tracking, state and menu items. Parameters come from the schema (`GET /skills/schema?category=Editor&wire=v2`), never from a skill's name. Execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Reading persistent scene or file changes
- Driving play mode
- Inspecting runtime state
- Executing menu items

## Rules
- Play-mode skills are NeverInSemi: `editor:play`, `play_scenario:play_capture`, `editor:stop`, `editor:pause` and `play_scenario:run` (`MayEnterPlayMode`). `editor:execute_menu` is also NeverInSemi because reload-triggering items (`Assets/Refresh`, `Assets/Reimport All`) reload the domain. Under Approval and Auto they return `MODE_FORBIDDEN`, and the grant flow does not apply. `editor:stop` is exempt from `503 COMPILING` while compilation is deferred during Play Mode (still subject to mode/allowlist gates).
- Resume or file watching: when changes are reported, or the AI resumes after the user edited Unity, call `editor:change_journal` before reading `.unity` YAML. `dropped=true` means `since` is older than the 500-entry window (`retention`); rebuild context with `scene_context` or `scene_diff`.
- Check `editor:get_state` before play-mode work. Changes made during Play Mode are lost on exit.
- `editor:play`, `play_scenario:play_capture`, `editor:step` and `play_scenario:run` return jobs; poll `job:status`. Never `job:wait` on a job that depends on `EditorApplication.update` ticks: it blocks the main thread those ticks need.
- `editor:select` and `editor:inspect_playmode` take one of `name`, `entityId`, `instanceId` or `path`; prefer `entityId`. `editor:context` returns entityIds for batch work.
- `editor:undo` and `editor:redo` make experiments reversible.
- Pause on error belongs to the console module: `console:pause_on_error` ([console](../console/MODULE.md)).
- Routing: compilation check to `debug:compile_check` (debug); console errors to `console:get_errors`; scene save to `scene_save` (scene).

## Pitfalls
- `editor:execute_menu` needs the exact menu path. A miss returns `Menu item not found or failed: <path>`, which the router reports as `TARGET_NOT_FOUND`; verify with `gameobject` (`action:"find"`), `scene_get_hierarchy` or the path spelling.
- `SKILL_ERROR` with `Already in play mode`, `Not in play mode`, or a frame-step job already active: enter or exit play mode first, or wait for the step job.
- `editor_run` does not exist: use `editor:play`.
- `editor_compile` and `editor_recompile` do not exist: use `debug:force_recompile`.
- `editor_save` does not exist: use `editor:execute_menu` with menuPath `"File/Save"`.

## Skills Overview

| Group | Skills |
|---|---|
| Play mode | `editor:play`, `play_scenario:play_capture`, `editor:stop`, `editor:pause`, `editor:step`, `editor:inspect_playmode` |
| Verification | `play_scenario:run` (reads, assertions, waits, UI, input, and frame evidence) and `play_scenario:input_simulate` (virtual devices). Repair loop in [runtime verification](../../references/protocol-runtime-verification.md). |
| Selection and undo | `editor:select`, `editor:selection`, `editor:undo`, `editor:redo` |
| State and changes | `editor:context`, `editor:change_journal`, `editor:get_state`, `editor:tags`, `editor:layers` |
| Menu | `editor:execute_menu` |

Detailed action arguments and examples are in [Editor controls](reference/editor.md) and [Play Mode scenarios](reference/play_scenario.md).

### editor

Inspect state and selection, read editor changes, and control Play Mode.

### play_scenario

Run a scenario or capture a bounded Play Mode window.
