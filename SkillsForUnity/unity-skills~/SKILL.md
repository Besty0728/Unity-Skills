---
name: unity-skills
description: Operate the Unity Editor through a local REST API — create, edit and batch-edit GameObjects, components, scripts, scenes, prefabs, assets and materials, run tests — and answer Unity design questions (architecture, script design, patterns) from bundled advisory docs. Use for any Unity Editor task or Unity design question, in any language.
compatibility: Unity 2022.3+/6000.x with the UnitySkills package (REST on localhost:8090-8100); Python 3 for the optional client
---

# Unity Skills

> Match requests by meaning; reply in the user's language. Docs are in English.

## Route first

- **Automate** via REST for actions, traversal, search, batch, counts or many objects.
- **Guide** via menus/Inspector if user acts or `surfaceProfile` is `guide` ([SKILL_GUIDE.md](SKILL_GUIDE.md)).
- **Advise** on design from [INDEX.md](skills/INDEX.md) without REST ([scriptdesign](skills/scriptdesign/MODULE.md), [architecture](skills/architecture/MODULE.md), [patterns](skills/patterns/MODULE.md)).

## Target the right Editor

Ports `8090`-`8100`: pin writes via `?expectProject=<project>`, `?expectInstance=<id>` or `X-Expect-Instance` (`409 INSTANCE_MISMATCH`).

Probe `GET /health` (`currentMode`, `surfaceProfile`, `dryRunPolicy`, `activeDesignDocs`, `instanceId`) **in the same shell command as your first read/schema**; recheck only after refused write, 409, 503/connection error or odd mode. `bypass` runs writes directly. `auto`/`approval` refuse `approvalBehavior:forbid` (`MODE_FORBIDDEN`: deletes, reloads, play mode, `scene:save`; user lifts via bypass/Allowlist). `auto` runs other writes directly; probe alone & ask first for >=5-object batches, prefab apply, scene-level, asset-overwriting or irreversible edits. `approval` gates `FullAuto` writes via grants (`MODE_RESTRICTED`) or Allowlist ([modes](references/protocol-operating-mode.md)).

Domain reload: 503/refused while `~/.unity_skills/registry.json` reads `reloading` -> retry same port, never another instance.

## Quick reference

Run **one inline Python `urllib.request` script per stage** (1: `/health` + reads + missing schema; 2: `/skills/batch` writes; 3: wait/verify) - never 1 `curl`/call, never locate `scripts/` or add `PYTHONPATH`. Print compact JSON of needed `result` fields/counts/samples (full only on error); never pretty-print schemas/large bodies.

`POST /skill/<name>` with JSON body (`action` for groups). Target by `name` or exact `path`/`entityId` (`parentPath`, `childPath`); skip lookups - wrong names return candidates.

| Call |
|---|
| `gameobject {action:"create", name, primitiveType, parentName, x/y/z, rotX/Y/Z, scaleX/Y/Z, space}` - pos/rot local unless `space:"world"`; scale local |
| `gameobject {action:"set_transform", name, posX/Y/Z, rotX/Y/Z, scaleX/Y/Z, localPosX/Y/Z}` - pos/rot world; scale/localPos local; omitted axes kept |
| `gameobject {action:"find", name, useRegex, component}` · `gameobject {action:"get_info", name}` |
| `batch_job {action:"query_objects", queryJson, sampleLimit}` - all X under Y in 1 call: `{"underPath":"Y","namePattern":"^Slot_","includeInactive":true}` |
| `gameobject {action:"set_parent", childName, parentName}` · `gameobject {action:"set_active", name, active}` |
| `gameobject {action:"delete", name}` · `asset {action:"delete", assetPath}` (dryRun first) |
| `component {action:"add", name, componentType}` |
| `component {action:"set", name, componentType, propertyName, value}` - vectors/colors `"1,2,3"`; refs `referenceName`/`referencePath`/`assetPath` |
| `component {action:"get", name, componentType, propertyName/propertyPath, includeChildren, includeHidden}` - C#/Inspector field (`[SerializeField]`; `includeChildren:true` expands `SerializedProperty` children; `includeHidden:true` hidden) |
| `material {action:"assign", name, materialPath}` · `scene {action:"save"}` |
| `script {action:"create", scriptName, folder, content}` - full source; runs directly; wait below |

## Discover signatures

Use the table directly - **never** fetch schemas for listed actions. Collect missing `resource:action` names into **one** full-notes GET (no `notes=0`): `GET /skills/schema?wire=v2&names=material:create,physics:material,scene:get_info` (`sharedParams` per resource). Unknown names -> `GET /skills/recommend?intent=<words>&wire=v2&includeSchema=true&schemaScope=top&topN=3` (repeat `intent=`, read `schemas[result.schemaRef]`, fetch missing actions once). Pass exact `methodName` to `component:get_methods` when known ([discovery](references/protocol-discovery.md)).

## Execute

`POST /skills/batch?expectProject=<project>` `{"steps":[{"skill":"gameobject","args":{"action":"create","name":"Rig"}},{"skill":"gameobject","args":{"action":"create","name":"Arm","parentName":"Rig"}}]}` - <=50 steps; ref earlier by name/`{"$ref":"$0.entityId"}`; stops on error unless `continueOnError:true`; `?mode=transactional` rolls back on error. Print `status`/`executed`/`failed` + needed read-backs ([batch](skills/batch/MODULE.md)).

**dryRun.** **Never** preview read-only calls/batches. With a table/recommend/schema signature, run writes directly (incl. transactional batches & `script:create`/`script:append`/`script:replace`; bad args run nothing and return dryRun report). DryRun (`?mode=dryRun&wire=v2`) **only** for deletes (`gameobject:delete`, `component:remove`, asset cleanup), other `mayTriggerReload` skills (`play_scenario:run`), non-transactional multi-step writes, `approval` mode or unsure signatures.

Never invent names; follow `suggestedFixes`. **Never** search/open `MODULE.md`, `references/*.md` or `scripts/unity_skills.py` unless schema `doc`, error/`recommendedDocs`/`suggestedDocs`, or `activeDesignDocs`/third-party dep needs its `*-design` doc ([index](skills/INDEX.md)) before writing C#.

**Undo**: `workflow {action:"restore", to:"last"}` or id/label from `workflow:list` ([workflow](skills/workflow/MODULE.md)).

## Verify from read-backs and Play Mode

Trust write read-backs (`position`, `valueSet`, `material`, `entityId`): **never** follow writes with per-object `component:get`/`gameobject:get_info`; re-read only missing fields/async results (`resolutionNotes`=ambiguity).

**`waitUrl` polling:** After script writes, `asset:refresh` (`compileTriggered:true`) or any job with `result.waitUrl`, GET `base+waitUrl` in Python, retrying `503`/connection errors across reloads while nonterminal or `waitTimedOut:true` until `status=="completed"`.

**Play Mode (`play_scenario:run`):** DryRun (`?mode=dryRun&wire=v2`), POST `/skill/play_scenario` `{"action":"run","executionMode":"play","timeoutSeconds":60,"steps":[...]}` (`steps`=JSON array; >=1 `assert`/`wait_condition`) & poll `result.waitUrl` in **one** script:
- `{"kind":"wait_frames","frames":2}` (`0` Edit) / `{"kind":"wait_seconds","seconds":0.5}`
- `{"kind":"read","skill":"component","args":{"action":"get",...}}` (for `assert`) / `{"kind":"invoke","skill":"component","args":{"action":"invoke","path":"...","componentType":"...","methodName":"...","executionMode":"play","arguments":[...]}}` (opt `parameterTypes`, `{"referencePath":"..."}`)
- `{"kind":"assert","expected":...,"select":"...","tolerance":0.01}` (prev step or ReadOnly `skill`/`args`; `select`=JSONPath; recursive `tolerance`) / `{"kind":"wait_condition","skill":"...","args":{...},"select":"...","expected":...,"tolerance":0.01}` (polls until match/timeout; absent target waits)

Check `resultData.passed`, `steps` (`actual`/`expected`/`passed`), `logWindow.complete` (brief on pass, full on fail). One pass after final edits; never re-run passing scenarios. More: [play_scenario](skills/editor/reference/play_scenario.md).

## Surface profile and errors

`surfaceProfile`: `guide`/`noSceneAuthoring` hide writes (`SURFACE_EXCLUDED`) - finish the rest, never retry/bypass ([profiles](references/protocol-operating-mode.md#surface-profile)). `MISSING_PACKAGE`: tell user. Codes/tools: [error codes](references/protocol-error-codes.md) · [observability](references/protocol-observability.md) · [unity-cli](references/protocol-unity-cli.md) · [windows](references/windows.md). Optional helper: `scripts/unity_skills.py`.
