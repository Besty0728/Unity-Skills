### dotween

Exact request schemas are available through `GET /skills/schema?names=dotween&wire=v2`. Each action is sent to `POST /skill/dotween` in the JSON body.

#### add

Add one DOTweenAnimation to a GameObject and configure all core fields.
**Parameters:** `target` / `animationType` / `endValueV3?` / `endValueFloat?` / `endValueColor?` / `endValueV2?` / `endValueString?` / `endValueRect?` / `duration=1` / `ease="OutQuad"` / `loops=1` / `loopType="Yoyo"` / `delay=0` / `isRelative=false` / `isFrom=false` / `autoPlay=true` / `autoKill=true` / `id?`

Shared numeric/enum contract of the three add skills, checked before anything is added: `duration > 0`, `loops` is -1 (infinite) or >= 1, `delay >= 0`, and `animationType` / `ease` / `loopType` must be members of the enums the installed DOTween declares (a misspelled `ease` used to be ignored silently).

#### add_batch

Add the same animation to multiple GameObjects.
**Parameters:** `targetsJson` (JSON string array) + all params of dotween:add.

#### stagger

Batch-add with incrementing delay — UI cascade entrance pattern.
**Parameters:** `targetsJson` / `animationType` / `endValueV3?` / `endValueFloat?` / `endValueColor?` / `endValueV2?` / `duration=0.5` / `ease="OutBack"` / `loops=1` / `loopType="Yoyo"` / `baseDelay=0` / `staggerDelay=0.1` / `isFrom=true` / `autoPlay=true` / `autoKill=true`
`baseDelay` and `staggerDelay` must both be >= 0; a negative one is rejected up front rather than clamped away by DOTween after the fact.

#### set_duration

Change `duration` on an existing DOTweenAnimation. Parameters: `target`, `animationIndex=0`, `duration` (**required**, > 0).

#### set_ease

Change ease on an existing DOTweenAnimation. Parameters: `target`, `animationIndex=0`, `ease="OutQuad"`, `easeCurveJson?`. `easeCurveJson` wins when both are sent; an unparseable curve is rejected rather than quietly falling back to `ease`.

#### set_loops

Change loops count and/or loopType. Parameters: `target`, `animationIndex=0`, `loops?` (-1 = infinite, otherwise >= 1), `loopType?`. Send at least one of `loops` / `loopType` — omitting both is refused instead of resetting loops to 1, and sending only one leaves the other as it is.

#### configure

Generic setter for DOTweenAnimation fields except `duration/ease/easeType/easeCurve/loops/loopType`; use dedicated skills for those. `fieldName` and `fieldValue` are both required — pass an explicit `""` to clear a string field.

#### get_info

Read all serialized fields of one DOTweenAnimation. Parameters: `target`, `animationIndex=0`.

#### list

List DOTweenAnimation components on a target or across the scene. Parameters: `target?`, `recursive=false`. `animationIndex` is the component's position on its own GameObject, which is exactly the index the setters/remover take — pass it straight through.

#### copy

Copy all fields from `sourceTarget[sourceIndex]` to a new DOTweenAnimation on `destTarget`. Fields that could not be copied are listed in `skippedFields`.

#### remove

Remove one DOTweenAnimation component by index.
