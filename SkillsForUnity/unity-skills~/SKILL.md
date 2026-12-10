---
name: unity-skills
description: Operate the Unity Editor through a local REST API — create, edit and batch-edit GameObjects, components, scripts, scenes, prefabs, assets and materials, run tests — and answer Unity design questions (architecture, script design, patterns) from bundled advisory docs. Use for any Unity Editor task or Unity design question, in any language.
compatibility: Unity 2022.3+/6000.x with the UnitySkills package (REST on localhost:8090-8100); Python 3 for the optional client
---

# Unity Skills

> Docs are English-only: match requests by meaning in any language; reply in the user's language.

## Route first

- **Automate** — the user asked you to act, or it needs traversal, search, batch, exact numbers or many objects: drive the Editor via REST.
- **Guide** — the user wants to do it themselves, or `surfaceProfile` is `guide`: name menus and Inspector fields per [SKILL_GUIDE.md](SKILL_GUIDE.md).
- **Advise** — a design question that changes nothing: answer from its advisory doc ([scriptdesign](skills/scriptdesign/MODULE.md), [architecture](skills/architecture/MODULE.md), [patterns](skills/patterns/MODULE.md), all in the [module index](skills/INDEX.md)), no REST calls.

## Target the right Editor

Use ports `8090`–`8100`. Add `?expectProject=<project>` (productName or folder name) or the exact `?expectInstance=<instanceId>` to every write; a different Editor runs nothing (409 `INSTANCE_MISMATCH`).

`GET /health` has `currentMode`, `surfaceProfile`, `dryRunPolicy`, `instanceId`: probe it once in the same shell command as your first request (no extra call), then only after a refused write, 409, 503/refused connection or odd mode. `bypass` runs every write directly. Permission, not dryRun: `auto` and `approval` refuse skills whose schema has `approvalBehavior` `forbid` (deletes, reloads, play mode, high-risk writes such as `scene:save`) with `MODE_FORBIDDEN`; only the user lifts it (bypass or Allowlist). `auto` runs other writes directly, but confirm ≥5-object batches, prefab apply, scene-level, asset-overwriting or irreversible changes with the user first (probe alone before those); `approval` gates `FullAuto` writes behind single-shot grants (`MODE_RESTRICTED`; permanent: the user's Allowlist) → [operating mode](references/protocol-operating-mode.md).

During a domain reload the port answers 503 or refuses for seconds while its `~/.unity_skills/registry.json` entry reads `reloading`: retry it, never another instance.

## Quick reference

Skills take JSON at `POST /skill/<name>`. Save large responses locally and print just the needed `result` fields, counts or samples. Keep errors in full.
`curl -s "http://localhost:<port>/skill/gameobject?expectProject=<project>" -d '{"action":"set_transform","name":"Crate","posX":4,"posY":1.5,"posZ":-2}'`

Target objects by `name` or the exact `path`/`entityId` (likewise `parentPath`, `childPath`); skip lookup calls: a wrong name fails and returns candidates.

| Call |
|---|
| `gameobject {action:"create", name, primitiveType, parentName, x/y/z, rotX/Y/Z, scaleX/Y/Z, space}` — x/y/z, rot local to the parent unless `space:"world"`; scale local |
| `gameobject {action:"set_transform", name, posX/Y/Z, rotX/Y/Z, scaleX/Y/Z, localPosX/Y/Z}` — pos, rot world; scale, localPos local; omitted axes kept |
| `gameobject {action:"find", name, useRegex, component}` · `gameobject {action:"get_info", name}` |
| `batch_job {"action":"query_objects",queryJson, sampleLimit}` — every X under Y = one call, not per-object reads: queryJson `{"underPath":"Y","namePattern":"^Slot_","includeInactive":true}`; `sampleLimit` (20) caps `objects` |
| `gameobject {action:"set_parent", childName, parentName}` · `gameobject {action:"set_active", name, active}` |
| `gameobject {action:"delete", name}` · `asset {action:"delete", assetPath}` (dryRun first) |
| `component {action:"add", name, componentType}` |
| `component {action:"set", name, componentType, propertyName, value}` — vectors, colours `"1,2,3"`; references `referenceName`/`referencePath`/`assetPath` |
| `component {action:"get", name, componentType, propertyName/propertyPath}` up to 50 per batch |
| `material {action:"assign", name, materialPath}` · `scene {action:"save"}` |
| `script {action:"create", scriptName, folder, content}` — full source; wait below |

## Everything else: one discovery call

Use the quick reference and signatures already seen. For a known action missing its signature, use `GET /skills/schema?names=a&action=b&wire=v2`. Otherwise use `GET /skills/recommend?intent=<words>&wire=v2&includeSchema=true&schemaScope=top&topN=3`. Repeat `intent=` for several needs. Read `schemas[result.schemaRef]` for each first match. For another ranked action, fetch just its named signature. Send `action` in the body. [Discovery](references/protocol-discovery.md)

## Execute

`POST /skills/batch?expectProject=<project>` `{"steps":[{"skill":"gameobject","args":{"action":"create","name":"Rig"}},{"skill":"gameobject","args":{"action":"create","name":"Arm","parentName":"Rig"}}]}`. Up to 50 steps. Reference earlier objects by name or `{"$ref":"$0.entityId"}`. On success print top-level `status:"completed"`, `executed`, `failed:0` and needed read-backs from `results`. First failure skips later steps unless `continueOnError:true`. `?mode=transactional` rolls back on failure. [Batch](skills/batch/MODULE.md)

**dryRun.** If this table, recommend or schema gave you the signature this session, execute directly: a failed validation runs nothing and returns the dryRun report. Script writes (`script:create`/`script:append`/`script:replace`) execute directly too. DryRun first (`?mode=dryRun&wire=v2`) only for deletes (`operation` has `Delete`: including `gameobject:delete` and `component:remove`, asset/folder cleanup), every other `mayTriggerReload` skill, non-transactional multi-step batches, approval mode or when unsure.

Read `activeDesignDocs` on `/health` and `recommendedDocs` or `suggestedDocs` in responses. Before writing C# against a dependency such as HybridCLR, YooAsset or Input System, open its applicable `*-design` doc ([index](skills/INDEX.md)). Use exact signatures and `suggestedFixes`. Open other module docs when a schema has `doc` or a response names one.

**Undo**: `workflow {"action":"restore","to":"last"}` or an id/label from `workflow:list` → [workflow](skills/workflow/MODULE.md).

## Verify from the read-back

Use write read-backs (`position`, `valueSet`, `material` from `material:assign`). Re-read only missing fields and async results. `resolutionNotes` flags an ambiguous target. After a script write or `asset:refresh` with `compileTriggered:true`, GET the returned `result.waitUrl` on the same host. Retry that instance-bound GET across reloads and check the compile job succeeded before attaching components. With `base` set to the Editor URL and the response in `write.json`, run
`waitUrl=$(jq -er '.result.waitUrl' write.json) && curl -fsS --retry 20 --retry-all-errors --retry-delay 2 "$base$waitUrl" | jq '{status,error,resultSummary}'`

For Play Mode assertions, use one `play_scenario:run` with `wait_condition` or `assert` and a field selector. Use `json.dumps` for nested JSON strings. Read recorded values and log coverage. For synchronized samples or exact simulation timing, batch reads in a bounded loop and print measured fields. [Scenario example](skills/editor/reference/play_scenario.md)

## Surface profile and errors

`surfaceProfile` is the user's panel choice; `guide` and `noSceneAuthoring` hide some writes, which answer `SURFACE_EXCLUDED`. It is a boundary: do the rest of the task, never retry or route around it ([profiles](references/protocol-operating-mode.md#surface-profile)).

`MISSING_PACKAGE`: tell the user; installing is their call. Other codes → [error codes](references/protocol-error-codes.md).

Compile status, events, analytics → [observability](references/protocol-observability.md); closed Editor + opt-in Unity CLI → [unity-cli](references/protocol-unity-cli.md).

Windows (PowerShell / Git Bash): [windows](references/windows.md) rewrites these calls; or use `scripts/unity_skills.py`.
