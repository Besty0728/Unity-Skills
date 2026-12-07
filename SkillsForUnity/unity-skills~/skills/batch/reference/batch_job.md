### batch_job

Exact request schemas are available through `GET /skills/schema?names=batch_job&wire=v2`. Each action is sent to `POST /skill/batch_job` in the JSON body.

#### execute

Execute a previously previewed batch operation by `confirmToken`. Large operations return a `jobId`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `confirmToken` | string | Yes | - | Token from a preview or fixer call; single use, expires after 1 hour |
| `runAsync` | bool | No | true | Run as async job |
| `chunkSize` | int | No | 100 | Batch execution chunk size (clamped to 1-200) |
| `progressGranularity` | int | No | 10 | Emit a `progressEvent` every N items processed |

`runAsync: true` (the default) or an item count above `chunkSize` returns `{success, status: "accepted", jobId, workflowId, totalItems, message}` at once; wait on the job, then read `batch_job:report`. Only the inline path (`runAsync: false` **and** items ≤ `chunkSize`) blocks, and its wait is bounded: `50ms` per item with a `5s` floor and a hard **`30s` ceiling** (the shared main-thread wait cap: the inline wait spin-sleeps on the main thread, so it may never freeze the Editor for as long as the item count would imply). It returns `{success, status, jobId, reportId, workflowId, resultSummary, error}`; when the ceiling hits first the job is still running, so `success: false` with a non-`completed` `status` and the `jobId` is **not** a failure: carry on with `GET /jobs/{id}` / `job:status`, and prefer `runAsync: true` for anything big.

An unknown or expired token fails ("Call preview again"). Under the `guide` surface profile the preview still succeeds and returns its diff, plus a `surfaceExclusion` object (`manualDoc`, `hint`, `blockedSkill`, `blockedBy`, `surfaceProfile`, `category`) warning that execution will be refused; `batch_job:execute` (and `batch_job:retry_failed`) on a token minted for a GameObject / Component / Material operation then returns `SURFACE_EXCLUDED` with `surfaceProfile`, `category`, `operation`, `manualDoc`, `userControlled` and `hint` at the top level (not under `details`); the refusal does not consume the token, so after the user switches back to `full` the same token still executes, no new preview needed.

#### preview_rename

Preview renaming the queried objects.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `mode` | string | No | "prefix" | `prefix`, `suffix`, `replace` (literal, case-sensitive `search` → `replacement`) or `regex_replace` (`regexPattern` → `regexReplacement`); another value is rejected with `validValues` |
| `prefix` | string | No | null | Prefix to add |
| `suffix` | string | No | null | Suffix to add |
| `search` | string | No | null | Plain text search term |
| `replacement` | string | No | null | Plain text replacement |
| `regexPattern` | string | No | null | Regex search pattern |
| `regexReplacement` | string | No | null | Regex replacement text |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

Each mode needs its input: `prefix`, `suffix`, `search` or `regexPattern` missing → `MISSING_PARAM` naming it (`replacement` / `regexReplacement` may be empty: the match is removed); an invalid `regexPattern` → `SEMANTIC_INVALID`. Both are checked before anything is queried, so no token is minted.

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], warnings?, surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`.

#### preview_replace_material

Preview replacing Renderer materials across the queried objects.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `materialPath` | string | Yes | - | Replacement material asset path (assigned as each Renderer's `sharedMaterial`) |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`. Same builder as `project_optimize:replace_material`.

#### preview_set_property

Preview setting one component property or field across the queried objects.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `componentType` | string | Yes | - | Target component type |
| `propertyName` | string | Yes | - | C# property or field name |
| `value` | string | No | null | Literal value |
| `referencePath` | string | No | null | Scene reference path |
| `referenceName` | string | No | null | Scene reference object name |
| `referenceEntityId` | string | No | - | Scene object entity ID for a reference member (or the exact component); outranks referencePath and referenceName |
| `assetPath` | string | No | null | Asset reference path |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

Value source precedence and encodings are those of `component` (`action:"set"`) (`assetPath` > reference > `value`). Objects without the component, without the member, with an unconvertible value, or already holding the value are skipped and counted in `skipReasons`.

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`.

#### query_assets

Query project assets by type, folder, file-name pattern and label (read-only).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `searchFilter` | string | No | null | Raw Unity AssetDatabase filter string |
| `folder` | string | No | "Assets" | Search root folder |
| `typeFilter` | string | No | null | Asset type (prefix `t:` optional, e.g. `Texture2D`) |
| `namePattern` | string | No | null | Regex for the file name without extension; ignores case unless `caseSensitive` (inline `(?-i)` also works) |
| `labelFilter` | string | No | null | Asset label (prefix `l:` optional) |
| `maxResults` | int | No | 200 | Max results returned |
| `caseSensitive` | bool | No | false | `true` makes `namePattern` match case exactly |

**Returns**: `{success, count, totalMatched, truncated, summary, filter, folder, assets: [{path, name, type, guid}]}`. `count` stops at `maxResults`; `totalMatched` is every asset that passed the filters, `namePattern` included, and `truncated` is `true` when `maxResults` cut the list (the `summary` then reads `showing N of M`). An invalid `namePattern` regex fails the call.

#### query_components

Query objects by component with the unified batch filters (read-only); `componentType` narrows the result.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object (keys as in `batch_job:query_objects`) |
| `componentType` | string | No | null | Optional component type constraint (overrides the query's `componentType`); an unknown type is rejected with `similarTypes` |
| `sampleLimit` | int | No | null | Max sample objects returned. Defaults to `20` when omitted |

**Returns**: `{success, count, totalMatched, truncated, summary, query, objects: [{name, entityId, instanceId, path, components}], warnings?}` (`components` = type names). `count` stops at `queryJson.limit`; `totalMatched` is every match before that cap and `truncated` is `true` when it cut the list. `queryJson` is validated, and `name` / `namePattern` / `caseSensitive` behave, as in `batch_job:query_objects`.

#### query_objects

Query GameObjects with the unified batch filters (read-only).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object; null = every scene object (inactive ones only with `includeInactive`) |
| `sampleLimit` | int | No | null | Max sample objects returned. Defaults to `20` when omitted |

`queryJson` keys (ANDed): `name` (substring), `namePattern` (.NET regex), `path` / `parentPath` (exact), `underPath` (descendants at any depth, not the node itself; with `parentPath` both must hold), `entityId`, `instanceId`, `tag`, `layer`, `active`, `isStatic`, `componentType`, `sceneName`, `prefabSource`, `includeInactive` (false), `caseSensitive` (false), `limit` (500).

**Case**: `name` and `namePattern` ignore case by default, so `"namePattern":"^Cube_"` also matches `cube_1` and `CUBE_2`. `"caseSensitive":true` matches case exactly; inside a pattern, .NET's inline `(?-i)` (case-sensitive from there on) and `(?i)` work whatever the flag says. `path`, `parentPath`, `underPath` and `sceneName` always ignore case.

Every skill taking `queryJson` validates it before querying or minting a token: malformed JSON, an unknown key (closest key suggested), an invalid `namePattern`, an unregistered `tag` or an unknown `layer` / `componentType` is rejected as `SEMANTIC_INVALID` with `parameter` `queryJson` / `queryJson.<key>` and `validValues` / `similarTypes`, instead of silently matching everything or nothing. `active: false` implies `includeInactive: true` (noted in `warnings`).

**Returns**: `{success, count, totalMatched, truncated, summary, query, objects: [{name, entityId, instanceId, path, scene, tag, layer, activeSelf, activeInHierarchy, componentCount}], warnings?}`. `count` is the number of matches found, stopping at `queryJson.limit`; `totalMatched` is every match before that cap and `truncated` is `true` when the cap cut the list (raise `limit` to cover the rest; the `summary` then reads `Matched N of M ...`). `objects` is a sample of at most `sampleLimit`, which never sets `truncated`. `query` echoes the parsed filter, `caseSensitive` included.

#### report

Get a batch execution report by `reportId`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `reportId` | string | Yes | - | Batch report identifier |

**Returns**: `{success, reportId, kind, status, summary, createdAt, workflowId, jobId, rollbackAvailable, query, operation, totals, failureGroups, items}`; failed items can be rerun with `batch_job:retry_failed(reportId)`.

#### report_list

List recent batch reports.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | int | No | 20 | Max reports returned |

**Returns**: `{success, count, reports}`, newest first, one summary per report (`reportId`, `kind`, ...); open one with `batch_job:report`.

#### retry_failed

Re-run only the failed items of a previous batch execution report.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `reportId` | string | Yes | - | Prior batch report ID to resume from |
| `runAsync` | bool | No | true | Whether to run asynchronously (returns `jobId`) |
| `chunkSize` | int | No | 100 | Chunk size per retry batch (clamped to 1-200) |

**Returns**: `{jobId, retryCount, originalReportId, ...}`; `retryCount: 0` when nothing failed. A report without enough operation context fails ("Re-run the original preview first"). Subject to the same surface-profile check as `batch_job:execute`.
