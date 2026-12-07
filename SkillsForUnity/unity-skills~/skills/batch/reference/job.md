### job

Exact request schemas are available through `GET /skills/schema?names=job&wire=v2`. Each action is sent to `POST /skill/job` in the JSON body.

#### cancel

Cancel a UnitySkills job, if its kind supports cancellation.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `jobId` | string | Yes | - | Job identifier |

**Returns**: `{success, jobId, status, resultSummary, warnings}`; an unknown `jobId` fails.

#### list

List recent UnitySkills jobs.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | int | No | null | Max jobs returned. Defaults to `20` when omitted |

**Returns**: `{success, count, jobs: [{jobId, kind, status, progress, currentStage, startedAt, updatedAt, resultSummary, workflowId, reportId, canCancel}]}`.

#### logs

Get structured logs for a UnitySkills job.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `jobId` | string | Yes | - | Job identifier |
| `limit` | int | No | null | Max log entries returned. Defaults to `100` when omitted |

Also exposed as HTTP `GET /jobs/{id}/logs?limit=N` (server clamps `limit` to `[1, 500]`) and Python `client.get_job_logs(job_id, limit)`. This lightweight route bypasses the skill router but still runs through the main-thread queue.

**Returns**: `{success, jobId, status, logs: [{timestamp, level, stage, message, code}]}`.

#### progress

Get fine-grained progress events for a job by incremental polling: pass the previous `totalCount` as the next `offset` to fetch only new events.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `jobId` | string | Yes | - | Job identifier |
| `offset` | int | No | 0 | Skip first N events (use previous `totalCount` for incremental polling) |

Also exposed as HTTP `GET /jobs/{id}/progress` and Python `client.get_job_progress(job_id, offset)`; all three share one response shape.

**Returns**: `{jobId, status, totalCount, offset, events: [{timestamp (ms), progress, stage, description}], terminal}`.

**An empty `events[]` is not a malfunction.** Per-item progress exists only for batch-executor jobs (`rename` / `set_property` / `replace_material` / `set_render_layer` / `cleanup_temp_objects` / `fix_missing_scripts` / `standardize_naming`), which emit one event every `progressGranularity` items because only they own a countable item list. Other kinds emit at most coarse lifecycle events (queued, stage change, terminal), and `test_discovery` emits **none at all**: `totalCount: 0` there means "no progress stream", not "stuck". For those, watch `status` via `GET /jobs/{id}`.

#### status

Get the status of an asynchronous UnitySkills job. Prefer `GET /jobs/{id}` (or `?wait=<s>`), which skips the main-thread skill queue.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `jobId` | string | Yes | - | Job identifier |
| `includeDetails` | bool | No | false | Inline the full result payload as `details` instead of `resultAvailable` / `resultHint` |

Built for repeated polling, so **the job's result payload is not inlined by default** (v2.7+): a completed test or compile job can carry tens of KB, and polling used to resend all of it every call. Instead you get two fields:

- **`resultAvailable`** (bool): whether a payload exists at all.
- **`resultHint`** (string, `null` when `resultAvailable` is false): where to fetch it: `test:result(jobId)` for `kind: "test"`, `test:discovery_result(jobId)` for `kind: "test_discovery"`, `batch_job:report(reportId=...)` for any job that produced a `reportId` (the hint quotes the id), and for every other kind a note to re-call with `includeDetails=true`, which is then the only route to that payload.

The **`details` key is still present either way**: it is `null` unless you asked for it, so reading `response["details"]` gives null rather than a missing-key error. Set `includeDetails=true` on the one call where you want the data, never in the polling loop.

**Returns**: `{jobId, status, progress, currentStage, resultAvailable, resultHint, details, ...}`.

#### wait

Wait for a job to finish or until `timeoutMs` elapses. **Blocks the Unity main thread** while waiting, so `timeoutMs` is clamped server-side to `[0, 2000]`: a 10000/60000 request waits at most 2 s. Prefer `GET /jobs/{id}?wait=<s>` (up to 120 s), which waits on the HTTP thread and only probes the main thread every 0.5 s.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `jobId` | string | Yes | - | Job identifier |
| `timeoutMs` | int | No | 2000 | Wait timeout in milliseconds; clamped to `[0, 2000]` |
| `includeDetails` | bool | No | false | Inline the full result payload as `details` instead of `resultAvailable` / `resultHint` |

Job kinds that advance through Unity's own engine loop rather than this plugin's pump (`compile`, `package`, `test`, `playmode`, `play_capture`, `project:project:project:build_player`) cannot progress while this thread is blocked: the compiler and domain reload, PackageManager requests, TestRunner callbacks, the PlayMode state machine and BuildPipeline all need the main thread free. For those kinds `job:wait` **does not enter a wait loop**: it returns the current snapshot at once with `waitNotSupported: true` and a `hint`. Self-driven kinds (batch-executor jobs such as `rename` / `set_property` / `replace_material` / `set_render_layer` / `cleanup_temp_objects` / `fix_missing_scripts` / `standardize_naming`, and `test_smoke`) still block up to the clamped timeout, since each tick advances them.

For engine-driven jobs use `GET /jobs/{id}?wait=<s>`, poll `GET /jobs/{id}` every 200-500 ms, or long-poll `GET /events`. `GET /jobs/{id}` skips the main-thread skill queue (light lane, drained every frame, exempt from the frame budget) but is still answered by the main thread between frames, so it stalls while a long operation holds that thread; `GET /events` is a pure HTTP-thread long poll that never enters the main-thread queue.

**Returns**: the `job:status` fields plus `terminal` (bool) and `waitNotSupported` (bool); `hint` only when `waitNotSupported` is true. Like `job:status` it reports `resultAvailable` + `resultHint` and leaves `details` null unless `includeDetails=true`.
