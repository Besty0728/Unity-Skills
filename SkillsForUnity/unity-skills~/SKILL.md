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

Start with `GET /health?summary=1` (instanceId, currentMode, surfaceProfile, dryRunPolicy, editorFocused; adds activeDesignDocs/unityCli/pendingCount/domainReload when active). Recheck on refusal/409/503/odd mode; full `/health` for diagnostics. `bypass` runs writes directly. In `auto`/`approval`, `approvalBehavior:forbid` (deletes, reloads, Play Mode, `scene:save`) needs bypass/Allowlist. `auto` asks first for >=5-object batches, prefab apply, scene-level, overwrites or irreversible edits; `approval` gates FullAuto via grant/Allowlist ([modes](references/protocol-operating-mode.md)).

Domain reload: 503/refused while `~/.unity_skills/registry.json` reads `reloading` -> retry same port, never another instance.

## Quick reference

One inline Python `urllib.request` script per stage when available; print only requested values, errors and evidence.

**`POST /skill/<name>`** for all actions (JSON body, even reads). Target by `name`, `path` or `entityId`. For samples pass `verbose:false` + `pageLimit`/`sampleLimit`/`limit`; check totals and [paging](references/protocol-operating-mode.md#token-level).

Use listed signatures directly; skip redundant lookups. Single-field read = 1 POST after health. Absolute moves: send changed axes only and verify returned position (read first for relative moves).

| Call |
|---|
| `gameobject {action:"create",name,primitiveType,parentName,x/y/z,rotX/Y/Z,scaleX/Y/Z,space}` - pos/rot local unless `space:"world"`; scale local |
| `gameobject {action:"set_transform",name,posX/Y/Z,rotX/Y/Z,scaleX/Y/Z,localPosX/Y/Z}` - pos/rot world, scale/localPos local, omitted axes kept |
| `gameobject {action:"find",name,useRegex,component}` · `gameobject {action:"get_info",name}` |
| `batch_job {action:"query_objects",queryJson,sampleLimit}` - JSON string `{"underPath":"Y","namePattern":"^Slot_","includeInactive":true}` |
| `gameobject {action:"set_parent",childName,parentName}` · `gameobject {action:"set_active",name,active}` |
| `gameobject {action:"delete",name}` · `asset {action:"delete",assetPath}` (dryRun first) |
| `component {action:"add",name,componentType}` |
| `component {action:"set",name,componentType,propertyName,value}` - vectors/colors `"1,2,3"`; refs `referenceName`/`referencePath`/`assetPath` |
| `component {action:"get",name,componentType,propertyName}` - one field. Inspector: propertyPath, includeChildren, includeHidden |
| `material {action:"create",name,shaderName,savePath}` · `material {action:"patch",path,baseColor:{r,g,b,a}}` |
| `material {action:"assign",name,materialPath}` · `material {action:"get_info",name,includeProperties:false}` |
| `light {action:"create",name,lightType,x,y,z,intensity,range}` · `scene {action:"save"}` |
| `camera {action:"create",name,x,y,z}` · `camera {action:"configure",name,fieldOfView,orthographic,orthographicSize}` |
| `ui {action:"create",type,name,parentPath,text,label,width,height,r,g,b,a}` · `ui {action:"configure",name,interactable}` |
| `ui {action:"add_layout",name,kind}` · `ui {action:"get_info",name}` |
| `script {action:"create",scriptName,folder,content}` - full source, bypass or Allowlist |
| `script {action:"replace",scriptPath,find,replace}` - omitted replace deletes matches |

## Discover signatures

Unknown params -> GET `/skills/schema?wire=v2&names=material:patch,physics:material` (read `sharedParams`). Pass known `methodName` to `component:get_methods`. Unknown actions -> GET `/skills/recommend?wire=v2&includeSchema=true&schemaScope=top&topN=3&intent=<need1>&intent=<need2>` (read `schemas[result.schemaRef]`, fetch missing actions via `/skills/schema`, [matches](references/protocol-discovery.md)). Use `notes=0` only when familiar. Never search/open local `MODULE.md`, `references/*.md` or `scripts/unity_skills.py` unless directed by schema `doc`, errors/`recommendedDocs`, or `activeDesignDocs`.

## Execute

Group compatible steps (≤50). Separate reloads and scenarios. Use transactions for undoable scene edits.

`POST /skills/batch?expectProject=<project>&mode=transactional&summary=1`
`{"steps":[{"skill":"gameobject","args":{"action":"create","name":"Rig"}},{"skill":"gameobject","args":{"action":"create","name":"Arm","parentEntityId":{"$ref":"$0.entityId"}}}]}`

Use `childPath`/`parentPath` for paths, `entityId`/`parentEntityId` for IDs. After reparenting use the new path/ID. POST `?summary=1` shortens validation (keeps `allowedParams`) and simple creates (ID/path, plus `position` if parented).

Ordinary batches omit mode and stop on error unless `continueOnError:true`. Check `status/executed/failed` and results; verify state after failures/rollback (incl. disk if `rollbackReliability:"partial"`). Keep successes, fix failed/skipped via `suggestedFixes` ([batch](skills/batch/MODULE.md)).

**Preview** with `?mode=dryRun&wire=v2` for deletes, approval, uncertain signatures, non-transactional multi-step writes and reloads (except known script create/append/replace). Never preview reads. Otherwise execute directly if policy allows.

**Undo** `workflow {action:"restore", to:"last"}` or id/label from `workflow:list` ([workflow](skills/workflow/MODULE.md)).

## Verify from read-backs and Play Mode

Verify each outcome once. Use write receipts (`position`, `valueSet`, `material`, `entityId`). Batch missing checks, explicit reads, `readBack:false` and ambiguity (`resolutionNotes`).

**Fresh test discovery:** `test {action:"discover",testMode}`, then poll `test {action:"discovery_result",jobId,limit:1}` for `count` & first test (raise `limit` only if needed; `test:list` may be cached).

**Jobs.** After script edits, `asset:refresh` (`compileTriggered:true`) or any `result.waitUrl`, GET that URL; append `&summary=1` for compile jobs only. Retry GET across reloads or `waitTimedOut:true` until deadline or `terminal:true`. Check failures; GET `detailsUrl` for omitted evidence. Reconcile unknown writes before retrying ([jobs](references/protocol-observability.md)).

**Play Mode requires bypass or Allowlist.** For `play_scenario:run` always do both POSTs, even in bypass. In Python, `client.verify_scenario(scenario)` does both.

1. POST `/skill/play_scenario?expectProject=<project>&mode=dryRun&wire=v2` with `{action:"run",executionMode,timeoutSeconds,steps}` (>=1 `assert`/`wait_condition`). Kinds: `wait_frames`/`wait_seconds`, `read`, `invoke`, `assert` (`{kind:"assert",skill,args,select,expected}`), `wait_condition` ([steps](skills/editor/reference/play_scenario.md)).
2. Only if valid and allowed, POST identical body to `/skill/play_scenario?expectProject=<project>` once. Poll fully for logs, or `&summary=scenario` for assertions. Check `resultData.passed`, `steps` (actual/expected/passed) and `logWindow.complete`; GET `detailsUrl` for logs. Never rerun passing scenarios.

## Surface profile and errors

`surfaceProfile`: `guide`/`noSceneAuthoring` hide writes (`SURFACE_EXCLUDED`) - finish the rest, never retry/bypass ([profiles](references/protocol-operating-mode.md#surface-profile)). `MISSING_PACKAGE`: tell user. Codes/tools: [error codes](references/protocol-error-codes.md) · [observability](references/protocol-observability.md) · [unity-cli](references/protocol-unity-cli.md) · [windows](references/windows.md). Optional helper: `scripts/unity_skills.py`.
