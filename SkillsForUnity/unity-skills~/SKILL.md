---
name: unity-skills
description: Operate the Unity Editor via local REST API — create, edit and batch-edit GameObjects, components, scripts, scenes, prefabs, assets and materials, run tests — and answer Unity architecture/design questions in any language.
compatibility: Unity 2022.3+/6000.x with the UnitySkills package (REST on localhost:8090-8100); Python 3 for the optional client
---

# Unity Skills

> Match by meaning. Reply in the user's language.

Use REST for Editor work. Load [design docs](skills/INDEX.md) for advice; before C#, read [script design](skills/scriptdesign/MODULE.md) and `activeDesignDocs`/third-party `*-design` docs. Manual/`guide`: [menus](SKILL_GUIDE.md).

## Target the right Editor

Ports `8090`-`8100`: pin writes via `?expectProject=<project>`, `?expectInstance=<id>` or `X-Expect-Instance` (`409 INSTANCE_MISMATCH`).

Start with `GET /health?summary=1` (instanceId, currentMode, surfaceProfile, dryRunPolicy, editorFocused; adds activeDesignDocs/unityCli/pendingCount/domainReload/pendingScriptChanges if active). Recheck on refusal/409/503/odd mode; full `/health` for diagnostics. `bypass` runs writes directly. In `auto`/`approval`, `approvalBehavior:forbid` (deletes, reloads, Play Mode, `scene:save`) needs bypass/Allowlist; `auto` asks first on >=5-object batches, prefab apply, scene-level/irreversible edits or overwrites; `approval` gates FullAuto via grant/Allowlist ([modes](references/protocol-operating-mode.md)).

Domain reload: 503/refused while `~/.unity_skills/registry.json` reads `reloading` -> retry same port, never another instance.

## Quick reference

Use 1 inline Python `urllib.request` script per stage; print only requested values, errors & evidence.

**`POST /skill/<name>`** for all actions (JSON body, even reads). Target by `name`, `path` or `entityId`. Samples: `verbose:false` + `pageLimit`/`sampleLimit`/`limit`; check totals ([paging](references/protocol-operating-mode.md#token-level)).

Call listed actions directly. 1-field read = 1 POST after health. Absolute moves: send changed axes only, verify position (read first for relative).

| Call |
|---|
| `gameobject {action:"create",name,primitiveType,parentName,x/y/z,rotX/Y/Z,scaleX/Y/Z,space}` - pos/rot local unless `space:"world"`; scale local |
| `gameobject {action:"set_transform",name,posX/Y/Z,rotX/Y/Z,scaleX/Y/Z,localPosX/Y/Z}` - pos/rot world, scale/localPos local, omitted axes kept |
| `gameobject {action:"find",name,useRegex,component}` · `gameobject {action:"get_info",name}` |
| `batch_job {action:"query_objects",queryJson,sampleLimit}` - string `{"underPath":"Y","namePattern":"^Slot_","includeInactive":true}` |
| `gameobject {action:"set_parent",childName,parentName}` · `gameobject {action:"set_active",name,active}` |
| `gameobject {action:"delete",name}` · `asset {action:"delete",assetPath}` (dryRun first) |
| `component {action:"add",name,componentType}` |
| `component {action:"set",name,componentType,propertyName,value}` - vectors/colors `"1,2,3"`; refs `referenceName`/`referencePath`/`assetPath` |
| `component {action:"get",name,componentType,propertyName}` - 1 field; Inspector: propertyPath, includeChildren, includeHidden |
| `material {action:"create",name,shaderName,savePath}` · `material {action:"patch",path,baseColor:{r,g,b,a}}` |
| `material {action:"assign",name,materialPath}` · `material {action:"get_info",name,includeProperties:false}` |
| `light {action:"create",name,lightType,x,y,z,intensity,range}` · `scene {action:"save"}` |
| `camera {action:"create",name,x,y,z}` · `camera {action:"configure",name,fieldOfView,orthographic,orthographicSize}` |
| `ui {action:"create",type,name,parentPath,text,label,width,height,r,g,b,a}` · `ui {action:"configure",name,interactable}` |
| `ui {action:"add_layout",name,kind}` · `ui {action:"get_info",name}` |
| `script {action:"create",scriptName,folder,content}` - full source (bypass/Allowlist) · `script {action:"replace",scriptPath,find,replace}` - omit replace to delete |
| `asset {action:"refresh",forceRecompile}` - call once after external C# edits finish, then poll `waitUrl` |

## Discover signatures

Unknown params -> GET `/skills/schema?wire=v2&names=material:patch,physics:material` (read `sharedParams`). Pass known `methodName` to `component:get_methods`. Unknown actions -> GET `/skills/recommend?wire=v2&includeSchema=true&schemaScope=top&topN=3&intent=<need1>&intent=<need2>` (read `schemas[result.schemaRef]`; fetch missing via `/skills/schema`; [matches](references/protocol-discovery.md)). Add `notes=0` if familiar. Never search/open local `MODULE.md`, `references/*.md` or `scripts/unity_skills.py` unless cited by schema `doc`, errors/`recommendedDocs` or `activeDesignDocs`.

## Execute

Batch compatible steps (≤50); isolate reloads & scenarios; use `transactional` for undoable scene edits.

`POST /skills/batch?expectProject=<project>&mode=transactional&summary=1`
`{"steps":[{"skill":"gameobject","args":{"action":"create","name":"Rig"}},{"skill":"gameobject","args":{"action":"create","name":"Arm","parentEntityId":{"$ref":"$0.entityId"}}}]}`

Paths: `childPath`/`parentPath`; IDs: `entityId`/`parentEntityId` (use new path/ID after reparent). POST `?summary=1` trims validation (keeps `allowedParams`) & simple creates (ID/path, +`position` if parented).

Batches stop on error unless `continueOnError:true`. Check `status/executed/failed` & results; verify state after error/rollback (incl. disk on `rollbackReliability:"partial"`). Keep successes; fix failures via `suggestedFixes` ([batch](skills/batch/MODULE.md)).

**Preview** `?mode=dryRun&wire=v2` for deletes, approval, unsure calls, non-transactional multi-step writes & reloads (except known script create/append/replace or `asset:refresh`). Never preview reads; else run directly.

**Undo** `workflow {action:"restore", to:"last"}` or id/label from `workflow:list` ([workflow](skills/workflow/MODULE.md)).

## Verify from read-backs and Play Mode

Verify each outcome once via write receipts (`position`, `valueSet`, `material`, `entityId`); batch missing checks, explicit reads, `readBack:false` & `resolutionNotes`.

**Test discovery:** `test {action:"discover",testMode}`, then poll `test {action:"discovery_result",jobId,limit:1}` for `count` & first test (raise `limit` if needed; `test:list` may be cached).

**Jobs.** External shell/file C# edits stay silent (`pendingScriptChanges:true`, no mid-edit auto-compile): finish all edits, then call `asset {action:"refresh"}` once and poll `waitUrl` (if skipped, dependent skills trigger `503 COMPILING` with `details.waitUrl`). GET any `waitUrl` (`script:*`, `asset:refresh` `compileTriggered:true`, or `503` `details.waitUrl`; `&summary=1` for compile jobs only) across reloads/`waitTimedOut:true` until `terminal:true`. Check failures; GET `detailsUrl` for omitted data; reconcile unknown writes before retry ([jobs](references/protocol-observability.md)).

**Play Mode (bypass/Allowlist).** Always run both POSTs for `play_scenario:run`, even in bypass (`client.verify_scenario(scenario)` in Python):

1. POST `/skill/play_scenario?expectProject=<project>&mode=dryRun&wire=v2` with `{action:"run",executionMode,timeoutSeconds,steps}` (>=1 `assert`/`wait_condition`). Kinds: `wait_frames`/`wait_seconds`, `read`, `invoke`, `assert` (`{kind:"assert",skill,args,select,expected}`), `wait_condition` ([steps](skills/editor/reference/play_scenario.md)).
2. If valid & allowed, POST same body to `/skill/play_scenario?expectProject=<project>` once. Poll full job for logs or `&summary=scenario` for asserts. Check `resultData.passed`, `steps` (actual/expected/passed) & `logWindow.complete`; GET `detailsUrl` for logs. Never rerun passing scenarios.

## Surface profile and errors

`surfaceProfile` `guide`/`noSceneAuthoring` hides writes (`SURFACE_EXCLUDED`): finish the rest, never retry/bypass ([profiles](references/protocol-operating-mode.md#surface-profile)). `MISSING_PACKAGE`: tell user. Refs: [errors](references/protocol-error-codes.md) · [jobs](references/protocol-observability.md) · [cli](references/protocol-unity-cli.md) · [windows](references/windows.md) · `scripts/unity_skills.py`.
