# HTTP skill batches

## Build a request

An **HTTP endpoint, not a skill**: never send `skills_batch` to `POST /skill/<name>`. It runs up to 50 ordinary skill calls in order inside one main-thread job, each through the full single-skill pipeline (validation, permission gate, its own Undo group, audit): one round trip and one main-thread wake-up instead of N, the biggest saving once there are 3+ writes.

```json
POST /skills/batch
{
  "steps": [
    {"skill": "gameobject", "args": {"action": "create", "name": "Cube", "primitiveType": "Cube"}},
    {"skill": "component", "args": {"action": "add", "entityId": {"$ref": "$0.entityId"}, "componentType": "Rigidbody"}}
  ],
  "continueOnError": false
}
```

| Body field | Default | Meaning |
|---|---|---|
| `steps` | required | `{skill, args}` objects, in order. More than 50 → `400 SEMANTIC_INVALID`; split the call. |
| `continueOnError` | `false` | `false` = stop at the first failure; `true` = record it and keep going. |
| `params` | none | Values for `{"$param":"name"}` or `{"$param":"name","default":X}` nodes in args; static, resolved before `$ref`; a missing slot without default fails that step. |

- **`$ref`**: an args object whose only key is `$ref`, `{"$ref":"$N.path"}`, is replaced by the value at `path` (e.g. `entityId`, `results[0].path`; bare `$N` = the whole result) in the result of earlier successful step `N` (0-based). Only structured args are scanned, never strings. A ref that cannot resolve (forward, failed step, no match) fails its step with `SEMANTIC_INVALID`. Refer to created objects through `$ref` (`entityId`, any version; the instanceId before 6000.4), not by name: a same-named existing object may win a name lookup.

When step 0 creates a parent, use `"parentEntityId":{"$ref":"$0.entityId"}` in the child's args. Use `parentName` only with a name. An ordinary batch can leave the parent in place if child creation fails. Inspect the affected hierarchy before retrying to avoid duplicate parents.

## Choose a mode

`?mode=dryRun` (the batch dryRun gate) validates every step, executes nothing and never halts; a step may name an object or component an earlier step adds (a warning notes skipped live checks) and `$ref` args get a structural check only (`refsValidated`). `?mode=transactional` is all-or-nothing with Undo rollback, rejected up front (`400`) for `continueOnError:true` or a step it cannot undo (unknown skill, may reload, invoke/scenario, particle playback). `?diff=1` adds a net `sceneDiff`; `?wire=v2` slims dryRun step payloads; `expectInstance` / `expectProject` work as on `/skill`. `?mode=plan` is not supported. `mode` / `dryRun` may sit in the body instead: each key resolves query-first and a blank value counts as absent. Any key outside these (body: `steps`, `params`, `continueOnError`, `mode`, `dryRun`) is `400 UNKNOWN_PARAM`.

## Read the response

Read-only batches execute directly without preview. For large responses, extract only the needed `results[i].result` fields in your script or save the full JSON locally (CLI users can also pass `--result-file <path>` to `scripts/unity_skills.py --batch`).

HTTP `200` whenever the batch ran; only a rejected request (bad body, >50 steps, unknown mode or key) is `4xx`.

```json
{"status":"partial","mode":"execute","dryRun":false,"executed":2,"failed":1,
 "results":[{"index":0,"skill":"...","status":"success","result":{...}},
            {"index":1,"skill":"...","status":"error","error":{"errorCode":"...","error":"..."}},
            {"index":2,"skill":"...","status":"skipped"}]}
```

- `status`: `completed` (nothing failed), `partial`, or `rolled_back` (transactional: executed steps become `rolled_back`, asset-writing ones flagged `rollbackReliability:"partial"`). `mode` / `dryRun` echo what actually ran; every entry carries `index` and `skill`.
- **Partial failure**: `success` steps are applied; the failed step's Undo-recorded changes are reverted; `skipped` steps never ran. Resend only the fixed failed step and the skipped ones, never the successful ones.
- **Authorization always interrupts**, `continueOnError` notwithstanding: a `MODE_RESTRICTED` / `CONFIRMATION_REQUIRED` step halts the batch and returns its full payload (grant token included); complete the grant, then resubmit the remaining steps.

## Optional compact responses

The default response and dryRun response keep their existing shapes. Opt into `?summary=1` on `POST /skill/<name>` or `/skills/batch` only when the caller will inspect a compact receipt. On a known parameter-validation error, the server removes the repeated long parameter table while preserving the error code, offending parameter, lightweight `allowedParams` list (for `UNKNOWN_PARAM`), validation details, fixes and retry guidance; `details.signatureRef.endpoint` points to the full v2 signature. Other error shapes stay complete.

For executed batches, summary mode reduces only an unambiguous simple successful `gameobject:create` result (no custom transform, warning, `resolutionNotes`, or async continuation) to `{entityId,path}` (plus `position` when created under a parent so inherited world placement stays verifiable). Ambiguity alerts (`resolutionNotes`) are preserved on the batch step entry and prevent compaction. The original results remain available while later `$ref` values resolve. Reads, other writes, failed steps, dryRun, and rolled-back results keep their normal evidence; transactional rollback and `rollbackReliability` are unchanged. The SDK exposes this opt-in as `execute_batch(..., summary=True)`.

The SDK also accepts `execute_batch(..., wire="v2")` to preview using the compact v2 dryRun envelope. Omit `wire` to preserve the v1 default; this option does not change execution results or the dryRun verdict.

Use `batch_job:execute(confirmToken)` to commit one previewed bulk operation across its targets. `POST /skills/batch` composes calls over arbitrary targets. Pass `confirmToken` in the `args` of any `batch_job:execute` step.

## Wait for an async job

When a skill or step returns a `jobId` (async execution, tests, compiles), wait with `GET /jobs/{id}?wait=<s>` (up to 120 s; answers once the job is terminal, with `resultData`; `waitTimedOut:true` = GET it again; a `503` during a domain reload = repeat the same URL) or poll `GET /jobs/{id}`. The snapshot API keeps each read short. `job:wait` blocks the main thread for up to 2 s.
