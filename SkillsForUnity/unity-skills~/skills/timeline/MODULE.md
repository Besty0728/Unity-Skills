# Unity Timeline Skills

Create Timeline assets and PlayableDirectors, edit tracks and clips, and control Editor preview playback.

- Track, clip, binding, duration and playback actions target a scene GameObject carrying a PlayableDirector. `path` is a hierarchy path, not an `Assets/` asset path.
- `track` adds a track using `trackType` (`audio`, `animation`, `activation`, `control`, or `signal`). `remove_track` is a delete action and uses the delete permission gate.
- `duration` changes Timeline duration and director wrap mode. `playback` controls the Editor preview; it does not enter Play Mode.
- Signal tracks use SignalEmitter markers instead of clips. Animator state and parameter operations are in [animator](../animator/MODULE.md).

### timeline

Use `GET /skills/schema?names=timeline&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `create` | FullAuto | Create a new Timeline asset (.playable) and a scene PlayableDirector GameObject. |
| `get_info` | SemiAuto (read-only) | Get PlayableDirector info and list all output tracks in a Timeline (supports name/entityId/instanceId/path). |
| `track` | FullAuto | Add a track on a Timeline (trackType=audio / animation / activation / control / signal). |
| `remove_track` | NeverInSemi | Remove a track by name from a Timeline (NeverInSemi). |
| `clip` | FullAuto | Add a default clip to a track by trackName (SignalTrack holds SignalEmitter markers rather than clips). |
| `binding` | FullAuto | Bind a scene GameObject to a Timeline track (target given by bindingEntityId or bindingObjectName). |
| `playback` | FullAuto | Play, pause, or stop a Timeline in the Editor preview (mode='play' / 'pause' / 'stop', default 'play'). Does not enter Play Mode. |
| `duration` | FullAuto | Set a Timeline's fixed duration and optional PlayableDirector wrapMode (Hold, Loop, None). |
| `delete` | NeverInSemi | Delete a PlayableDirector GameObject and/or its Timeline asset (.playable) (NeverInSemi). |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
