# Unity Physics Skills

Query scene physics and configure gravity, physics materials and the layer collision matrix.

- Queries use world-space coordinates and do not advance physics simulation. Cast directions must be nonzero; radii and half-extents must be non-negative.
- Query `layerMask` is a bit mask (`-1` selects all layers), while `layer1` and `layer2` for `layer_collision` are indices 0-31; a supplied layer name overrides its corresponding index.
- In Edit Mode, `layer_collision` updates the current collision matrix and reads back `collisionEnabled`. To persist the change, use **File > Save Project**, which also saves other dirty project assets. In Play Mode, writes apply to the running session.
- `raycast` with `all=true` returns multiple hits. A hit reports `collider` and `objectName`; it does not use `hitObjectName`.
- `material` creates a material or assigns one to a Collider. Read-only or unowned package folders are rejected before creation. Add Rigidbody and Collider components through [component](../component/MODULE.md).

### physics

Use `GET /skills/schema?names=physics&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `raycast` | SemiAuto (read-only) | Cast a ray in world space and return the first hit (all=false) or all penetrating hits sorted by distance (all=true). |
| `spherecast` | SemiAuto (read-only) | Sweep a sphere along a world direction and return the first hit. |
| `boxcast` | SemiAuto (read-only) | Sweep an axis-aligned box along a world direction and return the first hit. |
| `overlap` | SemiAuto (read-only) | Check for colliders overlapping a sphere (shape='sphere', requires radius) or box volume (shape='box', halfExtentX/Y/Z). |
| `get_gravity` | SemiAuto (read-only) | Read the global gravity vector. |
| `gravity` | FullAuto | Get (mode='get') or set (mode='set') global Physics.gravity (auto-inferred: 'set' when x/y/z provided, else 'get'). |
| `material` | FullAuto | Create a PhysicsMaterial/PhysicMaterial asset (mode='create') or assign one to a GameObject's Collider (mode='set', supports name/entityId/instanceId/path; auto-inferred from materialPath when mode omitted). |
| `get_layer_collision` | SemiAuto (read-only) | Read whether two named or indexed physics layers collide. |
| `layer_collision` | FullAuto | Get (mode='get') or set (mode='set') whether two layers collide in the Physics layer collision matrix (supports layer1/layer2 indices 0-31 or layer1Name/layer2Name; auto-inferred from enableCollision when mode omitted). |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
