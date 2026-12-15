# Protocol: Discovery and Wire Format

> If the root quick reference already covers the action, use it directly. [Discover signatures](../SKILL.md#discover-signatures)

## Default: one recommend call

`GET /skills/recommend?intent=<words>&includeSchema=true&topN=3&wire=v2&schemaScope=top` returns ranked candidates and the full signature of the first action of the first result for each intent. Read it at `schemas[result.schemaRef]`. Repeat `intent=` in the same call to rank each need separately and share signatures across results. Single-intent results are in `results`, multi-intent results in `intents[].results`. If the leading group has no matched action, the `schemas` map may be empty. Request another ranked action by name.

- `topN` caps candidates per intent (default 10, range 1–50). Encode literal `?` and `&` inside query values as `%3F` and `%26`.
- Use `schemaScope=shared` for complete signatures of all matched actions. Multiple intents return `schemas[result.schemaRef]`. A single distinct intent returns inline `result.schema`.
- With `includeSchema=true`, v2 uses `schemaScope=matched` by default. Grouped schemas retain `sharedParams` and the complete signatures of the `matchedActions`, in rank order. If the intent matches the group but yields no specific action, look up its actions by name. Set `schemaScope=full` to request all visible actions in each recommended group, or use a named schema query below.
- A result carries `name`, `description`, `category`, `score`, `semanticScore`, `confidence`, `matchedOn`, and optional `telemetry` / `warnings`. `unavailable: "missing_package"` and `missingPackages` describe a missing dependency of the top matched action or the skill itself. For groups, `unavailableActions` maps each affected matched action to its missing packages. A package status probe may still answer. The scorer marks only packages confirmed missing.
- Skills hidden by the surface profile are left out of the ranking. Under a profile other than `full` the envelope adds `surfaceProfile` and `surfaceProfileHint`: a skill missing from the results may be hidden rather than nonexistent.
- Some skills use `module_verb` names; multi-action skills such as `gameobject` and `component` use a required `action` body field and may accept batch `items`. The [module index](../skills/INDEX.md) lists every module, including the docs-only ones (`manual-*`, `*-design`, `unity-cli`).

### Familiar recommendation signatures

Keep the default descriptions when discovering unfamiliar parameters. For known conventions, `GET /skills/recommend?intent=create+cube&intent=change+rigidbody+mass&wire=v2&includeSchema=true&topN=3&notes=0` omits action and parameter descriptions without changing the ranked results, skill descriptions, matched actions, types, defaults, required fields, policies or outputs. It also works with `schemaScope=top`, `shared` and `full`. Omit `notes=0` to restore the explanations. Older Editors can ignore this option. Python callers may pass `find_skills(intents, top_n=3, include_schema=True, wire="v2", notes=False)`.

## Exact signatures by name

- Query a known action with `GET /skills/schema?names=component&action=set&wire=v2`. The response contains `sharedParams` and the single action descriptor. Use the skill name in the URL and `action` in the JSON body.
- `GET /skills/schema?names=asset,scene&action=get_info&wire=v2` applies one action filter to both resources. For different actions, use `GET /skills/schema?names=component:get,component:set,scene:get_info&wire=v2`. This returns the same action descriptors and includes shared fields once per resource. A bare resource includes all its visible actions. Unknown or hidden selections are omitted. The Python client also accepts `--signatures component:get scene:get_info` (optional `--no-notes`) and reports missing selections individually.
- Full parameter descriptions are returned by default. When you already know how to use the parameters and only need types/defaults, optionally add `&notes=0` to a named v2 schema request (`GET /skills/schema?names=component:get,component:set&wire=v2&notes=0`): it omits skill, action and parameter descriptions and skill tags while keeping parameter types, defaults, required fields, outputs, module docs, package requirements and permissions. Omit `notes=0` whenever you need value conventions, examples or usage rules.
- Prefer one mixed `names=resource:action,...` query for known signatures; it returns each resource's `sharedParams` once. Python `get_skill_signatures()` does this by default and chunks only when the query limit requires it. With notes enabled, `full=True` keeps the original action-grouped GETs and envelopes. The default output merges actions by resource. Selector or network errors are reported per selector and never trigger an unfiltered schema fetch.
- Get a known skill's action names with `GET /skills/schema?names=component&summary=true&wire=v2`. For all signatures within known skills use `GET /skills/schema?names=a,b&wire=v2`. Check `filtered:true` to confirm the server applied the selector.
- When reading a schema in a script, print only the action names or the signatures your next steps need. When inspecting a large skill result, read its `result` field and print counts, selected fields, or a few samples. A `batch_job:query_objects` call returns its sample as `result.objects`.
- Unsupported selector keys such as `skill`, `skills`, `name`, or `id` answer 400 `UNKNOWN_PARAM` pointing to `names=` / `q=`.

## Wider layers

| Layer | Endpoint | Use when |
|---|---|---|
| directory | `GET /skills` | Locate a resource by category. |
| category | `GET /skills/schema?category=<Category>&wire=v2` | The task stays in one or two areas. |
| summary | `GET /skills?summary=1&wire=v2` | Explore descriptions across modules. |
| full schema | `GET /skills/schema?wire=v2` | Inspect signatures and policies across all visible modules. |

Size varies with the build and visible actions. Send `Accept-Encoding: gzip` and reuse a returned ETag with `If-None-Match` for the same request.

## Wire format v2 (`?wire=v2`)

`?wire=v2` slims `?full=1`, `/skills/schema` (full, `category=` or `names=`), a filtered `/skills`, `/skills/recommend`, `/skills/meta`, dryRun and `/skills/batch` — never bare `GET /skills`. v1 stays the default.

- A **`flags`** array replaces v1's six booleans and adds v2-only `longRunning`: `readOnly`, `tracksWorkflow`, `mutatesScene`, `mutatesAssets`, `mayTriggerReload`, `mayEnterPlayMode`, `longRunning`. An absent flag is false.
- **Omitted means default**: `riskLevel` appears only when it is not `"low"`, `supportsDryRun` only when it is `false`, and null members are dropped, so an absent key is never null.
- `recommendedDocs` may name relevant advisory docs; `/health` may report `activeDesignDocs` for installed packages, including version drift. Script writes and console errors may return `suggestedDocs`. Follow these paths when provided.
- For an action with `batchItems`, `batchOutputs` lists the batch response envelope; `outputs` describes the individual result.
- A **`doc`** string on a skill entry is the module doc path relative to the skill root, present only when that module has multi-skill workflow rules a schema cannot express. Read that doc before chaining the module's skills; most entries have no `doc`.
- Every v2 response carries a **`defaults`** block (`{"riskLevel":"low","supportsDryRun":true}`) and a `metaUrl`; take the rule from the payload.
- A v2 dryRun keeps every verdict field (`valid`, `validation`, `impact`, `authorization`, `steps`, `changes`) and slims the echo: `skill` shrinks to name, category, operation, mode, riskLevel, longRunning and flags, and `parameters` lists only what you sent plus required parameters still missing. Its `note` says what `valid:true` proves: no validation errors (`warnings` never block); for a skill without a semantic planner it adds that the target was not looked up, so `valid:true` does not prove the object exists.
- On `/skills/batch`, a dry run returns v2 step payloads; executed steps return the skills' own results either way.

### Full v2 schema

The unfiltered `GET /skills/schema?wire=v2` adds `actionPolicies` at the top level. Each grouped action's `policy` indexes that array for its mode, flags, requirements and approval behavior. Its `params` indexes the skill's `actionParameters` array. Each row is `[name, type]` or `[name, type, default]`. `sharedParams` still applies to every action. `required` and `outputs` stay on the action. When its policy has the `batchItems` flag, use the action's `batchOutputs` if present, otherwise use the top-level `batchOutputs`.

Use `names=` or `category=` for inline action policies and parameter descriptions. Add `action=` when you need just one action.

## Session constants: `GET /skills/meta`

`GET /skills/meta?wire=v2` (~1 KB) holds the constants every skill shares: `categories`, `operationTypes`, `reservedBodyParameters` (`verbose`, `offset`, `limit`, `pageOffset`, `pageLimit`, `_confirm`, accepted by every skill), `schemaVersion` and `defaults`. The v1 answer (~11 KB) also inlines `workflowTrackedSkills`, which v2 leaves to each entry's `tracksWorkflow` flag. Fetch it when you need these lists; nothing requires it before other calls.

## Python client

```sh
python3 scripts/unity_skills.py --port 8090 --signatures component:get component:set scene:get_info
```

Use the installed script's path and selected Editor port (add `--expect-instance <id>` to pin). The command and `unity_skills.get_skill_signatures([...])` return v2 `skills` entries in compact JSON (pass `--no-notes` or `notes=False` only for parameters already understood). Each resource includes shared parameters; each action keeps required and optional parameters, notes, outputs, policies and batch constraints. Pass a bare name for a standalone skill or all visible actions of a group. Use `--full-signatures` or `full=True` for the original scoped response envelopes. Partial answers include per-selector `errors`; the CLI exits nonzero.

`unity_skills.find_skills(intent, top_n=3, include_schema=True, wire="v2", schema_scope="top")` is the root doc's default call (the function's own defaults are `top_n=10`, `include_schema=False`, v1). `unity_skills.get_skill_schema()` fetches the **full** schema; prefer recommend or a scoped `GET /skills/schema`. `unity_skills.get_meta()` caches `/skills/meta` for the session. `unity_skills.search_skills("keyword")` greps the cached summary locally and returns only the matching `{name, category, description}` entries, so the ~180 KB summary stays out of your context. These are client functions, not skills: sending a helper name to `POST /skill/<name>` answers `SKILL_NOT_FOUND`.
