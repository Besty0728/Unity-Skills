# Unity NavMesh Skills

Bake or clear navigation data, query paths and positions, and configure NavMesh agents and obstacles.

- `bake` is synchronous and blocks the Editor, potentially for a long time on large scenes. Re-bake after relevant scene geometry changes.
- `clear` is a delete action and cannot be undone. `calculate_path` returns `valid=true` only for `PathComplete`; `PathPartial` can still return corners, and failure may report `NoPath`.
- `agent` and `obstacle` use `mode` `add` or `set`; `area_cost` takes an area index 0-31 and non-negative cost.

### navmesh

Use `GET /skills/schema?names=navmesh&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `bake` | FullAuto | Bake the scene NavMesh synchronously (LongRunning: blocks the Editor main thread on large scenes). |
| `clear` | NeverInSemi | Clear all baked NavMesh data in the scene (NeverInSemi; cannot be undone). |
| `calculate_path` | SemiAuto (read-only) | Calculate a NavMesh path between two world points. valid is true only for PathComplete; PathPartial still returns corners with valid=false. |
| `sample_position` | SemiAuto (read-only) | Find the nearest point on the NavMesh within maxDistance of (x, y, z). |
| `agent` | FullAuto | Add (mode='add') or configure (mode='set') a NavMeshAgent on a GameObject (auto-inferred: 'set' when any property is given, else 'add'). |
| `obstacle` | FullAuto | Add (mode='add') or configure (mode='set') a NavMeshObstacle on a GameObject (auto-inferred: 'set' when shape/size/carving is given, else 'add'). |
| `area_cost` | FullAuto | Set traversal cost (>= 0) for a NavMesh area index (0-31). |
| `get_settings` | SemiAuto (read-only) | Get default NavMesh build settings (agentRadius, agentHeight, agentSlope, agentClimb). |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
