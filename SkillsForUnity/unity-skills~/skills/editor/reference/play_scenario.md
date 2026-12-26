# play_scenario action reference

## play_scenario:play_capture
Enter Play Mode, observe errors for `durationSeconds` (default 10, range 1–300), optionally capture the Game View, then exit. Returns a Job whose result includes `healthy`, `observedFrames`, error aggregates, `stoppedEarly`, and `screenshotPath`. Check that frames advanced. If no frames advanced, inspect `healthReason` and check whether Play Mode was paused. With background keep-alive enabled the capture temporarily enables `Application.runInBackground` and restores the prior value on exit.

## play_scenario:run
`play_scenario:run` takes `steps` (JSON array or JSON array string, 1–100 entries), `executionMode` (`play` default or explicit `edit`), and `timeoutSeconds` (1–600, default 60). It returns a persisted `run_scenario` job. At least one `assert` or `wait_condition` is required. DryRun validates structure and step skill metadata without entering Play Mode or invoking code; each actual step still goes through SkillRouter with its own permissions. Invocation steps currently accept only `component` (`action:"invoke"`); other lifecycle-changing skills and nested scenarios are rejected. The timeout counts from when the scenario starts running; entering Play Mode first has its own 300-second limit. A scenario that must enter Play Mode is rejected at once while scripts have compile errors.

Step forms:

- `{"kind":"invoke","skill":"component","args":{"action":"invoke",...}}`: call once and await its job. Use the same executionMode in invocation args as the scenario.
- `{"kind":"read","skill":"component","args":{"action":"get",...}}`: run a skill declared ReadOnly and retain its result.
- `{"kind":"assert","expected":42,"select":"returnValue","tolerance":0.01}`: compare the previous result; alternatively supply a ReadOnly `skill` and `args` to read immediately. `select` is an optional JSONPath relative to response data. Missing paths fail even when expected is null. Numeric tolerance applies recursively to matching arrays/objects.
- `{"kind":"wait_frames","frames":2}` or `{"kind":"wait_seconds","seconds":0.5}`: wait without blocking the Editor. Frames use the actual Play frame counter; seconds use wall-clock time. A paused Play Mode cannot advance a frame wait, and Edit Mode frame waits should be zero.
- `{"kind":"wait_condition","skill":"component","args":{"action":"get",...},"select":"...","expected":true}`: repeat a ReadOnly observation until it matches or the scenario deadline expires. An absent GameObject addressed by name or hierarchy path keeps the wait pending, so the condition can observe a later spawn. Ambiguous targets, stale IDs, invalid arguments and permission refusals fail immediately.
- `{"kind":"ui_interact","args":{"operation":"click","name":"PlayButton"}}`: dispatch a live UI interaction. Pass `uiDocument` and `elementName` for UI Toolkit.
- `{"kind":"input","args":{"device":"Keyboard","control":"space","holdFrames":2}}`: queue virtual hardware input and wait for release and device cleanup.
- `{"kind":"capture_frame","args":{}}`: save the current Game View PNG synchronously. Camera screenshot arguments and `annotate` also apply. Pass `filmstripPath="Assets/…/evidence.png"` on the scenario with four to eight capture steps to compose the saved frames at the end. The job returns `resultData.filmstrip`.

A scenario started from Edit Mode enters Play Mode and exits afterward. A scenario started in Play Mode preserves that mode. It temporarily enables `Application.runInBackground`, restoring its original value on success, failure or cancellation. Domain reload during Play entry/exit resumes lifecycle cleanup; an already-dispatched invocation is interrupted without replay. Arbitrary calls are high risk and have no Undo or atomicity promise.

Poll the job until terminal. `resultData.passed` is true only after assertion success, no runtime Error/Exception/Assert logs and complete log coverage. `steps` includes `actual`, `expected`, `tolerance` and `passed`; `logWindow` and `compilation` retain evidence (`stackTrace` only on Error/Exception/Assert entries). Error/Exception/Assert rows are searched across the whole window, so the number of ordinary logs does not matter; `failureLogWindow` holds those rows. On a condition timeout, `resultData.lastConditionActual` retains the latest nonmatching value or the full lookup error when available. Runtime errors, missing log coverage, pending compilation, exceptions and timeouts fail verification. Cancellation or timeout does not guarantee arbitrary user code has stopped. Fix source outside the scenario, wait for compile+reload, then explicitly submit a new verification job; never silently replay a failed invocation.

### Build a request and read its evidence

This request waits for three direct children under a known parent. Replace `Demo/Output` with its exact hierarchy path. Encode `queryJson` once. Keep `steps` as an array so the same file works with REST and `editor.verify_scenario`.

```bash
python3 - 'Demo/Output' > scenario.json <<'PY'
import json
import sys

query = {"parentPath": sys.argv[1], "includeInactive": True}
steps = [{
    "kind": "wait_condition",
    "skill": "batch_job",
    "args": {
        "action": "query_objects",
        "queryJson": json.dumps(query),
        "sampleLimit": 1,
    },
    "select": "totalMatched",
    "expected": 3,
}]
print(json.dumps({"action": "run", "timeoutSeconds": 15, "steps": steps}))
PY
```

For REST, first POST `scenario.json` to `/skill/play_scenario?mode=dryRun&wire=v2` on the pinned Editor, even in bypass. Check `valid` and `authorization.allowed`. If permitted, POST the identical body once to `/skill/play_scenario` with any required tokens. Follow `result.waitUrl` on that Editor and save the terminal response as `scenario-result.json`. Keep the complete response on failure.

```bash
jq 'if .resultData.passed == true then
      {status, passed: .resultData.passed, logCoverage: .resultData.logWindow.complete,
       steps: [.resultData.steps[] | {index, actual, expected, passed}]}
    else . end' scenario-result.json
```

For the AI client's finite compile → scenario → repair → rerun loop, use [Runtime verification and bounded repair](../../../references/protocol-runtime-verification.md). The shipped helper accepts a caller-supplied repair callback and enforces at most three repairs and a thirty-minute budget. Optional CLI/SDK users can also run a saved scenario file via `scripts/unity_skills.py --scenario case.json --result-file result.json` or `editor.verify_scenario(case, result_file=path)`.

### Reusable Regression Scenario Suite (`*.scenario.json`)

Committed regression scenarios can live under `Tests/Scenarios/*.scenario.json` with optional metadata fields (`schemaVersion`, `name`, `description`, `tags`) alongside standard `play_scenario:run` fields (`executionMode`, `timeoutSeconds`, `captureOnFailure`, `steps`). The Python CLI strips local metadata fields automatically before posting to `/skill/play_scenario`.

- Scaffold a starter scenario: `python3 scripts/unity_skills.py --init-scenario Tests/Scenarios/smoke.scenario.json`
- Run a full suite (optional `--tag` filter and CI exit code): `python3 scripts/unity_skills.py --scenario-dir Tests/Scenarios [--tag regression] [--result-file report.json]`
- When `captureOnFailure` is enabled (default `true` for Play Mode scenarios), a failing Play Mode run automatically saves a failure frame under `Library/UnitySkills/visual-evidence/<jobId>_failure.png` and reports it in `resultData.failureEvidence`.

## play_scenario:input_simulate

Queue input while Play Mode is running with the Input System active. Set `device` to `Keyboard`, `Mouse` or `Gamepad`, and provide the control path such as `space`, `leftButton`, `position`, `scroll`, `leftStick` or `leftTrigger`. Buttons and axes use `value` (defaults to 1). Vector2 controls use `x` and `y`. A mouse button can also take `x` and `y` in bottom-left screen pixels.

Choose `holdFrames` (default 1) or `holdMs`. Poll the returned `waitUrl` until the virtual device has been removed. If the device events are routed away from the player, the job fails and prompts you to check the Game view focus and Input System focus settings. Bindings must listen to the virtual device, for example by using an unpaired InputAction. If the project uses only Legacy Input Manager, use `ui_runtime:interact` for UI or `component:invoke` for a gameplay method.
