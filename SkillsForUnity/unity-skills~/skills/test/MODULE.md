# Unity Test Skills

Run and manage Unity Test Runner tests. Parameters come from the schema (`GET /skills/schema?names=<skill>&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## Use cases
- Running EditMode or PlayMode tests
- Discovering or listing tests
- Polling asynchronous test results
- Scaffolding test files

## Rules
- Test runs are asynchronous. `test:run`, `test:run_by_name`, `test:discover` and `test_create_*` return a `jobId` at once; poll with `test:result(jobId)` or `test:discovery_result(jobId)`.
- Unity Test Runner runs one job at a time; do not start another `test:run` while one is active.
- `test:run` and `test:run_by_name` in PlayMode enter Play Mode (`MayEnterPlayMode`).
- `test:create_template` and `test:create_playmode_template` write a `.cs` file and trigger domain reload; retry per the root protocol.
- `test:list` and `test:list_categories` return `pendingDiscovery=true` + `discoveryJobId` on cache miss; poll `test:discovery_result(jobId)`, then retry.
- For compile errors use `debug:compile_check` ([debug](../debug/MODULE.md)); to edit a test use [script](../script/MODULE.md).
- `test:smoke` uses transient probes (no workflow/batch pollution) and skips `MayTriggerReload` skills.
- When `assemblyNames` is omitted, `test:run` defaults `excludeSelfTests=true` and excludes `UnitySkills.Tests.*` assemblies if loaded (returning an error when no host tests exist).

## Pitfalls
- `test_run_all`, `test_create_template`, `test_get_status` and `test_run_async` do not exist. Use `test:run` / `test:run_by_name`, `test:create_template` / `test:create_playmode_template`, and `test:result`.
- In `test:list`, `count` is returned and `total` is discovered. In `test:discovery_result`, `count` is discovered and `returned` is in `tests`. Default `limit` (100) caps larger suites; check `truncated`.
- `test:cancel` is best effort: Unity Test Runner has no hard cancel.

## Skills

### test

#### test:run
Run tests asynchronously. Returns a `jobId` at once.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testMode | string | No | "EditMode" | `EditMode` or `PlayMode` |
| filter | string | No | - | Test filter passed to the runner |
| assemblyNames | string[] | No | - | Test assembly names (no `.dll`) for `Filter.assemblyNames` |
| categoryNames | string[] | No | - | NUnit category names for `Filter.categoryNames` |
| excludeSelfTests | bool | No | true | Exclude `UnitySkills.Tests.*` when `assemblyNames` omitted |

**Returns**: `{success, status, jobId, kind, testMode, filter, assemblyNames, categoryNames, excludeSelfTests, message}`

#### test:run_by_name
Run specific tests by class or method name.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testName | string | Yes | - | Test class or method name |
| testMode | string | No | "EditMode" | `EditMode` or `PlayMode` |

**Returns**: `{success, jobId, testName, testMode}`

#### test:result
Get the result of a test run.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| jobId | string | Yes | Job ID from `test:run` or `test:run_by_name` |

**Returns**: `{success, jobId, status, totalTests, passedTests, failedTests, skippedTests, inconclusiveTests, otherTests, failedTestNames, failedTestDetails, elapsedSeconds, resultSummary, error}`. Each entry in `failedTestDetails` has `name`, `resultState`, `message`, `stackTrace`, `durationSeconds` and `output`.

#### test:last_result
Get the most recent test run result.

**Parameters**: none.

**Returns**: `{jobId, status, total, passed, failed, skipped, inconclusive, other, failedNames}`

#### test:cancel
Cancel a running test job, best effort.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| jobId | string | Yes | Job ID to cancel |

**Returns**: `{success, jobId, status, cancelled, note, warnings}`

#### test:list
List tests through asynchronous discovery.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testMode | string | No | "EditMode" | `EditMode` or `PlayMode` |
| limit | int | No | null | Defaults to 100 when omitted. Max tests to return |

**Returns**: `{success, testMode, discoveryMode, count, total, truncated, tests, pendingDiscovery, discoveryJobId, discoveryStatus}`. `count` is the number returned; `total` is the number discovered.

#### test:list_categories
List test categories through asynchronous discovery. Same cache-miss pattern as `test:list`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testMode | string | No | "EditMode" | `EditMode` or `PlayMode` |

**Returns**: `{success, testMode, discoveryMode, count, categories, pendingDiscovery, discoveryJobId, discoveryStatus, note}`

#### test:discover
Start asynchronous discovery and return a discovery `jobId`. Use it when you want explicit control; otherwise `test:list` and `test:list_categories` start discovery on a cache miss.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testMode | string | No | "EditMode" | `EditMode` or `PlayMode` |

**Returns**: `{success, status, jobId, kind, testMode, message}`

#### test:discovery_result
Get the result of a discovery job.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| jobId | string | Yes | - | Discovery job ID |
| limit | int | No | null | Defaults to 100 when omitted. Max tests in the response |

**Returns**: `{success, jobId, status, testMode, discoveryMode, count, returned, truncated, tests, error}`. `count` is the discovered total; `returned` is the number in `tests`.

#### test:summary
Get the aggregated summary across all runs.

**Parameters**: none.

**Returns**: `{success, totalRuns, completedRuns, totalPassed, totalFailed, totalSkipped, totalInconclusive, totalOther, allFailedTests}`

#### test:smoke
Run a reusable smoke test across the registered skills.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| category | string | No | - | One `SkillCategory` name. An unknown name is rejected rather than tested as "all". |
| nameContains | string | No | - | Filter skills by partial name |
| excludeNamesCsv | string | No | - | Comma-separated skill names to exclude |
| executeReadOnly | bool | No | true | Execute safe read-only skills directly |
| includeMutating | bool | No | true | Include mutating skills through dryRun smoke testing |
| limit | int | No | null | Defaults to 0 when omitted. Max skills to inspect; 0 means all |
| runAsync | bool | No | true | Run as a job |
| chunkSize | int | No | 25 | Skills per chunk |
| failureItemLimit | int | No | 50 | Max failure entries reported |

**Returns**: `{success, totalSkills, executedCount, dryRunCount, failureCount, results}`

#### test:create_template
Create an EditMode test script template.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testName | string | Yes | - | Test class name |
| folder | string | No | null | Defaults to `Assets/Tests/Editor`. |

**Returns**: `{success, status, path, testName, jobId, serverAvailability}`. The `jobId` tracks the compile.

#### test:create_playmode_template
Create a PlayMode test script. Same behavior as `test:create_template`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| testName | string | Yes | - | Test class name |
| folder | string | No | null | Defaults to `Assets/Tests/Runtime`. |

**Returns**: `{success, status, path, testName, jobId, serverAvailability}`


Run the EditMode suite and poll with the job ID:

```
curl -s "http://localhost:<port>/skill/test?expectProject=<project>" -d '{"action":"run","testMode":"EditMode"}'
curl -s --retry 20 --retry-all-errors --retry-delay 2 "http://localhost:<port>/jobs/<jobId>?wait=60"
```
