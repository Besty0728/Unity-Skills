---
name: unity-skills
description: Operate the Unity Editor through a local REST API — create, edit and batch-edit GameObjects, components, scripts, scenes, prefabs, assets and materials, run tests — and answer Unity design questions (architecture, script design, patterns) from bundled advisory docs. Use for any Unity Editor task or Unity design question, in any language.
compatibility: Unity 2022.3+/6000.x with the UnitySkills package (REST on localhost:8090-8100); Python 3 for the optional client
---

# Unity Skills

> Match requests by meaning and reply in the user's language. Docs are in English.

## Route first

- **Automate** via REST when asked to act or when traversal, search, batch, exact counts or many objects matter.
- **Guide** with menus and Inspector fields if the user wants to act or `surfaceProfile` is `guide`. [SKILL_GUIDE.md](SKILL_GUIDE.md)
- **Advise** on design questions from the [module index](skills/INDEX.md) without REST. [Script design](skills/scriptdesign/MODULE.md) · [Architecture](skills/architecture/MODULE.md) · [Patterns](skills/patterns/MODULE.md)

## Target the right Editor

Use ports `8090`–`8100`. Add `?expectProject=<project>` (productName or folder name) or the exact `?expectInstance=<instanceId>` to every write; a different Editor runs nothing (409 `INSTANCE_MISMATCH`).

Probe `GET /health` in your first tool command for `currentMode`, `surfaceProfile`, `dryRunPolicy` and `instanceId`. Recheck after a refused write, 409, 503/refused connection or odd mode. `bypass` runs writes directly. `auto` and `approval` refuse actions with `approvalBehavior:forbid` (`MODE_FORBIDDEN`, e.g. deletes, reloads, play mode, `scene:save`); the user can lift this via bypass or Allowlist. `auto` runs other writes directly. Probe separately and ask first for ≥5-object batches, prefab apply, scene-level, asset-overwriting or irreversible changes in `auto`. In `approval`, `FullAuto` writes need single-use grants (`MODE_RESTRICTED`) or the user's Allowlist. [Operating mode](references/protocol-operating-mode.md)

During a domain reload the port answers 503 or refuses for seconds while its `~/.unity_skills/registry.json` entry reads `reloading`: retry it, never another instance.

## Quick reference

Send JSON to `POST /skill/<name>` with `action` for groups. Save large responses locally. Print needed `result` fields, counts or samples and full errors.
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
| `component {action:"get", name, componentType, propertyName/propertyPath}` — public C# member / Inspector field (including private `[SerializeField]`). Use `includeHidden:true` for hidden Inspector fields. |
| `material {action:"assign", name, materialPath}` · `scene {action:"save"}` |
| `script {action:"create", scriptName, folder, content}` — full source; wait below |

## Discover signatures

Reuse the quick reference and signatures already seen. For one known action use `GET /skills/schema?names=a&action=b&wire=v2`. For several use `python3 scripts/unity_skills.py --port PORT --signatures component:get scene:get_info` with the script under this skill's directory. To find actions use `GET /skills/recommend?intent=<words>&wire=v2&includeSchema=true&schemaScope=top&topN=3`. Repeat `intent=` for multiple needs and read `schemas[result.schemaRef]` for each first match. Fetch other actions by name. [Discovery](references/protocol-discovery.md)

## Execute

`POST /skills/batch?expectProject=<project>` `{"steps":[{"skill":"gameobject","args":{"action":"create","name":"Rig"}},{"skill":"gameobject","args":{"action":"create","name":"Arm","parentName":"Rig"}}]}`. Up to 50 steps. Reference earlier objects by name or `{"$ref":"$0.entityId"}`. On success print top-level `status:"completed"`, `executed`, `failed:0` and needed read-backs from `results`. First failure skips later steps unless `continueOnError:true`. `?mode=transactional` rolls back on failure. [Batch](skills/batch/MODULE.md)

**dryRun.** If this table, recommend or schema gave you the signature this session, execute directly: a failed validation runs nothing and returns the dryRun report. Script writes (`script:create`/`script:append`/`script:replace`) execute directly too. DryRun first (`?mode=dryRun&wire=v2`) only for deletes (`operation` has `Delete`: including `gameobject:delete` and `component:remove`, asset/folder cleanup), every other `mayTriggerReload` skill, non-transactional multi-step batches, approval mode or when unsure.

Read `activeDesignDocs` on `/health` and `recommendedDocs` or `suggestedDocs` in responses. Open the applicable `*-design` doc before writing C# against a dependency ([index](skills/INDEX.md)). When schema `doc` or a response names a module or reference, read the section for the workflow you need. Find headings with `rg -n '^#{1,4} ' FILE` and read the relevant lines. Follow `suggestedFixes`.

**Undo**: `workflow {"action":"restore","to":"last"}` or an id/label from `workflow:list` → [workflow](skills/workflow/MODULE.md).

## Verify from the read-back

Use write read-backs (`position`, `valueSet`, `material`); re-read only missing fields and async results. `resolutionNotes` flags an ambiguous target. After a script write or `asset:refresh` with `compileTriggered:true`, GET `result.waitUrl` on the same host through reloads. Repeat while the job is nonterminal (including `waitTimedOut:true`). Require `completed` before attaching or running the new script. With `base` set to the Editor URL and `write.json` holding the response, run
`waitUrl=$(jq -er '.result.waitUrl' write.json) && curl -fsS --retry 20 --retry-all-errors --retry-delay 2 "$base$waitUrl" | jq '{status,waitTimedOut,error,resultSummary}'`

In Play Mode, use `play_scenario:run` with `kind:"wait_condition"` or `kind:"assert"` and a field selector. Use `json.dumps` for nested JSON strings. Read recorded values and log coverage. For synchronized samples or exact timing, batch reads in a bounded loop and print measured fields. [Scenario example](skills/editor/reference/play_scenario.md)

## Surface profile and errors

`surfaceProfile` is the user's panel choice; `guide` and `noSceneAuthoring` hide some writes, which answer `SURFACE_EXCLUDED`. It is a boundary: do the rest of the task, never retry or route around it ([profiles](references/protocol-operating-mode.md#surface-profile)).

`MISSING_PACKAGE`: tell the user; installing is their call. Other codes → [error codes](references/protocol-error-codes.md).

Compile status, events, analytics → [observability](references/protocol-observability.md); closed Editor + opt-in Unity CLI → [unity-cli](references/protocol-unity-cli.md).

Windows (PowerShell / Git Bash): [windows](references/windows.md) rewrites these calls; or use `scripts/unity_skills.py`.
