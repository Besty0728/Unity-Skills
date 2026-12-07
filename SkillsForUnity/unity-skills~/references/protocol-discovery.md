# Protocol: Discovery and Wire Format

> The root `SKILL.md` "Everything else: one discovery call" is the condensed version of this page. Most tasks need one recommend call, or none when the root quick reference already has the skill.

## Default: one recommend call

`GET /skills/recommend?intent=<words>&includeSchema=true&topN=3&wire=v2` returns scored candidates with their parameter schemas.

- `topN` caps the candidates (default `10`, clamped `1`–`50`). Measured over 8 intents, `topN=3` cuts the answer by about 68% against the default, `wire=v2` by about 14%, both together by about 72%; a `topN=3&wire=v2` answer is typically 1–4 KB.
- Query strings split on `&` and on any `?` after the first, so a literal `?` (or `&`) inside a value, such as an intent, must be written `%3F` (`%26`).
- Several needs in one task: repeat `intent=` (`?intent=move+object&intent=light+color&includeSchema=true&topN=3&wire=v2`). Each intent is ranked on its own with the same `topN` / `includeSchema` / `wire`, and the answer becomes `{topN, includeSchema, …, intents:[{intent, expandedKeywords, totalMatches, results}]}`. A single distinct intent keeps the single-intent shape `{intent, expandedKeywords, topN, includeSchema, totalMatches, results}`.
- A result carries `name`, `description`, `category`, `score`, `semanticScore`, `confidence`, `matchedOn`, optional `telemetry` / `warnings`, and `schema` when `includeSchema=true`. `unavailable` (with `missingPackages`) marks a skill whose optional package is not installed: calling it answers `MISSING_PACKAGE`, so the marker already settles availability (while the package list is still loading, nothing is marked).
- Skills hidden by the surface profile are left out of the ranking. Under a profile other than `full` the envelope adds `surfaceProfile` and `surfaceProfileHint`: a skill missing from the results may be hidden rather than nonexistent.
- Some skills use `module_verb` names; multi-action skills such as `gameobject` and `component` use a required `action` body field and may accept batch `items`. The [module index](../skills/INDEX.md) lists every module, including the docs-only ones (`manual-*`, `*-design`, `unity-cli`).

## Exact signatures by name

`GET /skills/schema?names=a,b&wire=v2` returns only the named skills (~4–7 KB for two or three). The answer says `filtered:true`; a server that predates the filter ignores `names=` and returns the whole schema, so check it. For a multi-action skill, add `&action=<action>` to select one action. Its v2 schema groups `sharedParams` and `actions`; send the skill name in the URL and the action in the JSON body. Selector-like keys the filter grammar does not have (`skill`, `skills`, `name`, `id`, …) answer 400 `UNKNOWN_PARAM` pointing at `names=` / `q=`.

## Wider layers

| Layer | Endpoint | Size | Use when |
|---|---|---|---|
| directory | `GET /skills` | Smallest | Names by category only, to locate a module. |
| category | `GET /skills/schema?category=<Category>&wire=v2` | ~20–21 KB for GameObject / Component (v1 ~36–37 KB) | The task stays in one or two areas. |
| summary | `GET /skills?summary=1` | ~220 KB | Exploratory or cross-module work, when the cheaper layers left you unsure. |
| full schema | `GET /skills/schema?wire=v2` | Under 200 KB for built-in skills | Exact signatures and policies across all modules. |

All layers are server-cached with ETag / `304`; send `Accept-Encoding: gzip`. The sizes were measured on the 873-skill build and grow with the skill count and parameter notes.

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

The unfiltered `GET /skills/schema?wire=v2` adds `actionPolicies` at the top level. Each grouped action's `policy` indexes that array for its mode, flags, requirements and approval behavior. Its `params` indexes the skill's `actionParameters` array. Each row is `[name, type]` or `[name, type, default]`. `sharedParams` still applies to every action. `required` and `outputs` stay on the action, and the top-level `batchOutputs` applies when its policy has the `batchItems` flag.

Use `names=` or `category=` for inline action policies and parameter descriptions. Add `action=` when you need just one action.

## Session constants: `GET /skills/meta`

`GET /skills/meta?wire=v2` (~1 KB) holds the constants every skill shares: `categories`, `operationTypes`, `reservedBodyParameters` (`verbose`, `offset`, `limit`, `pageOffset`, `pageLimit`, `_confirm`, accepted by every skill), `schemaVersion` and `defaults`. The v1 answer (~11 KB) also inlines `workflowTrackedSkills`, which v2 leaves to each entry's `tracksWorkflow` flag. Fetch it when you need these lists; nothing requires it before other calls.

## Python client

`unity_skills.find_skills(intent, top_n=3, include_schema=True, wire="v2")` is the root doc's default call (the function's own defaults are `top_n=10`, `include_schema=False`, v1). `unity_skills.get_skill_schema()` fetches the **full** schema; prefer recommend or a scoped `GET /skills/schema`. `unity_skills.get_meta()` caches `/skills/meta` for the session. `unity_skills.search_skills("keyword")` greps the cached summary locally and returns only the matching `{name, category, description}` entries, so the ~180 KB summary stays out of your context. These are client functions, not skills: sending a helper name to `POST /skill/<name>` answers `SKILL_NOT_FOUND`.
