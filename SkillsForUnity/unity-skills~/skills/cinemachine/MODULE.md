# Unity Cinemachine Skills

Create and tune Cinemachine Virtual Cameras, camera managers, target groups, extensions, impulse and the brain. Parameters come from the schema (`GET /skills/schema?category=Cinemachine&wire=v2`), which notes the non-obvious ones. Execution, dryRun and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating or tuning Cinemachine cameras
- Configuring follow, look-at and noise
- Building cinematic camera behavior

## Rules
- Gate: `cinemachine:get_info`, `cinemachine:list_components` and `cinemachine_rig:brain` are read-only and run under Approval. Every other skill is `FullAuto` and needs a grant.
- Delete-class skills are `MODE_FORBIDDEN` under Approval and Auto; only Bypass or an Allowlist hit runs them: `cinemachine:set_component`, `cinemachine_rig:target_group_remove`, `cinemachine_rig:remove_extension`. The gate is static, from the attribute flags, so it ignores the arguments: every `cinemachine:set_component` call is blocked, including `componentType="None"` and a switch to another component of the same stage ([operating mode](../../references/protocol-operating-mode.md)).
- `cinemachine:set_component` removes the stage's current pipeline component before it adds the requested one. `"None"` only removes it, and the same type is a no-op.
- Package: needs `com.unity.cinemachine` (2.x or 3.x). Without it every skill returns `MISSING_PACKAGE`; check with the `package_*` skills first.
- 2.x vs 3.x: a reflection adapter (`CinemachineAdapter` / `CinemachineSkills`) bridges both, so skills work on both. CM2 uses `CinemachineVirtualCamera`, CM3 `CinemachineCamera`; skills handle this. CM3 versions before `3.0.0-pre.5` changed core camera APIs and may fail from API drift. In compatibility code, use `Priority.Value` for CM3 priority access.
- Probe first: run `cinemachine:get_info` to see the fields the installed version exposes before choosing `propertyName`; `cinemachine:list_components` lists the component names.
- VCam targeting: `vcamName`, `instanceId`, `path` or `entityId` (preferred; the only id on Unity 6000.4+), at least one. Skills that address several objects prefix each identifier set (`group*`, `target*`, `vcam*`, `spline*`, `mixer*`, `child*`, `camera*`, `sequencer*`, `source*`).
- `CinemachineBrain` is added to the Main Camera on the first VCam creation; there is no add-brain skill.
- Higher priority wins activation; `cinemachine:set_active` forces SOLO by setting the highest priority.
- `cinemachine:body` and `cinemachine:aim` apply only the fields of the active component and fail with `warnings` listing the rest when none matches.
- Routing: basic Game Camera operations and the Scene View camera go to the [camera](../camera/MODULE.md) module; camera animation sequences go to [timeline](../timeline/MODULE.md) with a Cinemachine track.

## Pitfalls
- `cinemachine_create` does not exist: use `cinemachine:create` for virtual cameras.
- `cinemachine_set_target`, `cinemachine_set_follow` and `cinemachine_set_lookat` do not exist: use `cinemachine:set_targets`, which sets Follow and LookAt together.
- `cinemachine_add_brain` does not exist.
- Do not pick `CinemachineVirtualCamera` or `CinemachineCamera` by version; the skills handle both.
- `SEMANTIC_INVALID` (invalid `mode`, blend style, unresolved animator or bounding shape): fix per `validValues` or the message; nothing was written.

## Skills Overview

- VCam lifecycle and state: `cinemachine:create`, `cinemachine_rig:freelook`, `cinemachine:get_info`, `cinemachine:list_components`, `cinemachine:set_active`, `cinemachine:set_priority`, `cinemachine:set_targets` (Follow and LookAt together).
- Properties and pipeline: `cinemachine:configure`, `cinemachine:set_component`, `cinemachine:add_component` (deprecated), `cinemachine:set_lens`, `cinemachine:set_noise`, `cinemachine_rig:spline`, `cinemachine:body`, `cinemachine:aim`.
- Extensions and impulse: `cinemachine_rig:add_extension`, `cinemachine_rig:remove_extension`, `cinemachine_rig:configure_extension`, `cinemachine_rig:impulse_generate`, `cinemachine_rig:configure_impulse`.
- Brain: `cinemachine_rig:brain`, `cinemachine_rig:blend`, `cinemachine_rig:configure_brain`.
- Target groups: `cinemachine_rig:target_group`, `cinemachine_rig:target_group_add`, `cinemachine_rig:target_group_remove`.
- Camera managers: `cinemachine_rig:mixing`, `cinemachine_rig:mixing_weight`, `cinemachine_rig:clearshot`, `cinemachine_rig:state_driven`, `cinemachine_rig:state_instruction`, `cinemachine_rig:sequencer`, `cinemachine_rig:sequencer_instruction`, `cinemachine_rig:configure_manager`.

No batch variants exist in this module. Per-skill tables, item fields and return shapes: `reference/<skill_name>.md`, rarely needed because the schema notes the parameters.
