# Unity Particle Skills

Built-in `ParticleSystem` (Shuriken) components in open scenes and prefab instances via `particle` (discovery, inspection, diagnosis, atomic authoring) and `particle_control` (transient runtime playback). **Visual Effect Graph is out of scope** (never touches `VisualEffect` or `.vfx`). Parameters: `GET /skills/schema?names=particle,particle_control&wire=v2` (or `&action=<act>`) and `particle` (`action:"capabilities"`) for module fields, units, ranges, and limits. Execution/dryRun rules: [SKILL.md](../../SKILL.md). Value shapes, recipes, budgets, and field tables: [REFERENCE.md](REFERENCE.md).

## When to use
- Creating or tuning Shuriken effects (fire, smoke, sparks, rain, snow, explosions, dust)
- Patching modules, bursts, renderer materials/sorting, or sub-emitter chains (single or `items` batch)
- Diagnosing invisible, pink, misconfigured, or expensive particle systems
- Previewing live playback: play, pause, stop, fast-forward simulation, or immediate emission

## Rules
- **Targets**: single-object actions accept `entityId` (preferred; only id on 6000.4+), `name`, `path`, `instanceId`. Missing id returns `TARGET_NOT_FOUND` (no fallback).
- **Workflow**: (1) `particle` (`action:"capabilities"`, optional `module`) once per session; (2) `create` (stopped, `playOnAwake=false`, default material, `rotX=-90`), `find`, or `add_system`; (3) `configure`, `set_renderer`, `set_bursts`, `set_sub_emitters`; (4) verify via returned `state`, `get_module`, or `analyze`; (5) preview via `particle_control` (`action:"simulate"`), then `stop` before writing again.
- **Patch contract**: `configJson` is `{"schemaVersion": 1, "system"?: {...}, "modules"?: {"<module>": {...}}}` (`set_renderer`: `{"schemaVersion": 1, "renderer": {...}}`); `burstsJson` / `subEmittersJson` replace the full list (`[]` clears). Omitted fields stay; `false`/`0` apply; curves, gradients, vectors, colors, and asset refs replace whole. Invalid/unknown/duplicate fields reject the entire call with per-path `problems`.
- **Disabled modules & axes**: writes never enable modules automatically (stored with warning). Axis flags (`startSize3D`, `startRotation3D`, `separateAxes`) pick uniform vs per-axis fields; X/Y/Z triplets share one curve mode.
- **Preconditions**: writes need Edit Mode and a **stopped** system (never stopped implicitly; Scene preview counts as playing). Reads always answer. Remove systems with `component` (`action:"remove"`) or `gameobject` (`action:"delete"`).
- **Batches (`items`)**: `particle` writes are atomic (<= 100 items, one per target); `get_info` is non-atomic. `particle_control` validates all items first (runs nothing if any is invalid), then runs in order without rollback (`executedCount`; resend only failed items). No two items may reach the same system.
- **Playback**: `particle_control` is `FullAuto`, low risk, `TracksWorkflow=false`, `SkipAutoPresnapshot=true`, `undoable: false`, never toggles Play Mode, refused in `POST /skills/batch?mode=transactional` (400), and refused (except `pause`) for `stopAction != None`, collision/trigger callbacks, or active `OnParticleUpdateJobScheduled` scripts.
- **Simulate & units**: `simulate` caps at 300 steps, 10 systems, 100000 `maxParticles`; pass `runAsync:true` above the inline limit (`GET /jobs/{id}`). `startRotation*` is radians; `rotationOverLifetime/BySpeed` & `orbital*` are rad/s; `shape.rotation/angle/arc` & `noise.rotationAmount` are degrees. In Edit Mode `play` does not advance time — use `simulate`. Never retry `emit` blindly; check `particleCount` via `get_info` first.

### particle

Unified Shuriken skill dispatched by required `action` (`capabilities`, `find`, `get_info`, `get_module`, `get_renderer`, `get_bursts`, `get_sub_emitters`, `analyze`, `create`, `add_system`, `configure`, `set_renderer`, `set_bursts`, `set_sub_emitters`). Schema: `GET /skills/schema?names=particle&action=<act>&wire=v2`.

| Action | Mode | Batch `items` | Purpose & Key Parameters |
|--------|------|---------------|--------------------------|
| `capabilities` | SemiAuto (RO) | No | Contract, fields, units, ranges, limits; optional `module` |
| `find` | SemiAuto (RO) | No | List open-scene systems; `root*`, `includeInactive`, `limit`, `offset` |
| `get_info` | SemiAuto (RO) | Yes (non-atomic) | Playback, Main summary, module flags, renderer, `burstCount`; `includeModules` |
| `get_module` | SemiAuto (RO) | No | Read one `module` (req) in `configJson` shape |
| `get_renderer` | SemiAuto (RO) | No | Read `ParticleSystemRenderer` in `set_renderer` shape |
| `get_bursts` | SemiAuto (RO) | No | Read burst list with `duration` and `loop` |
| `get_sub_emitters` | SemiAuto (RO) | No | Read sub-emitter list, broken refs (`missing:true`), enabled flag |
| `analyze` | SemiAuto (RO) | No | Static diagnosis of one system, `root*`, or open scenes; `thresholdsJson`, `limit` |
| `create` | FullAuto | Yes (atomic) | New GameObject + ParticleSystem + Renderer; `name`, `x/y/z`, `rotX/Y/Z`, `space`, `parent*`, `configJson` |
| `add_system` | FullAuto | Yes (atomic) | Add ParticleSystem + Renderer to object without one; `configJson` |
| `configure` | FullAuto | Yes (atomic) | Partial `configJson` (req) patch over `system` and `modules` |
| `set_renderer` | FullAuto | Yes (atomic) | Partial `configJson` (req) patch over `renderer` (shared assets) |
| `set_bursts` | FullAuto | Yes (atomic) | Replace bursts via `burstsJson` (req, max 8; `[]` clears) |
| `set_sub_emitters` | FullAuto | Yes (atomic) | Replace sub-emitters via `subEmittersJson` (req, max 16, cycle-checked) |

### particle_control

Unified transient runtime playback skill dispatched by required `action` (`play`, `pause`, `stop`, `emit`, `simulate`). Shared locators: `entityId`, `instanceId`, `path`, `name`. Schema: `GET /skills/schema?names=particle_control&action=<act>&wire=v2`.

| Action | Mode | Batch `items` | Purpose & Key Parameters |
|--------|------|---------------|--------------------------|
| `play` | FullAuto | Yes (non-atomic) | Start playback (`withChildren`) |
| `pause` | FullAuto | Yes (non-atomic) | Pause keeping particles (`withChildren`) |
| `stop` | FullAuto | Yes (non-atomic) | Stop (`stopBehavior`: `StopEmittingAndClear` default or `StopEmitting`, `withChildren`) |
| `emit` | FullAuto | Yes (non-atomic) | Emit `count` (req, 1-10000) particles now (not idempotent) |
| `simulate` | FullAuto | Yes (non-atomic) | Fast-forward `seconds` (req); `restart`, `withChildren`, `fixedTimeStep`, `runAsync` |

**DO NOT** (retired names and hallucinations):
- Retired `particle_create`, `particle_configure`, `particle_find_all`, `particle_get_capabilities`, `particle_set_renderer`, `particle_set_bursts`, `particle_set_sub_emitters`, `particle_analyze`, `particle_play`, `particle_stop`, `particle_simulate`, `particle_emit`, `*_batch` -> use `particle` or `particle_control` with `action` (and `items`).
- `particle_set_emission_rate` / `particle_set_color` / `particle_set_size` -> `particle` (`action:"configure"`, `configJson.modules.<module>`).
- `particle_clear` / `particle_restart` / `particle_preview` -> `particle_control` (`action:"stop"` or `action:"simulate"`, `restart:true`).
- Avoid `component` (`action:"set"`) on ParticleSystem modules. Undo does not revert `particle_control`.

**Elsewhere**: materials/shaders -> `material` / `shader`; prefabs -> `prefab`; object transforms/deletion -> `gameobject`.

## Common Errors

| Error | Fix |
|-------|-----|
| `SEMANTIC_INVALID` | Fix paths in `problems` (see `capabilities`), stop via `particle_control` (`action:"stop"`), exit Play Mode, pass `runAsync:true` for heavy runs, or remove playback from transactional batches. |
| `TYPE_MISMATCH` / `INVALID_JSON` | Send valid JSON with unique keys and types from `capabilities`. |
| `TARGET_NOT_FOUND` | Locate via `particle` (`action:"find"`), retry with `entityId`, or add via `add_system`. |
| `MISSING_PACKAGE` | Built-in `com.unity.modules.particlesystem` is disabled; ask the user first. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
