### primetween

Exact request schemas are available through `GET /skills/schema?names=primetween&wire=v2`. Each action is sent to `POST /skill/primetween` in the JSON body.

#### check

Report whether PrimeTween is installed, its package version, assembly and visible core types.
**Parameters:** None.

#### inspect

Read the global runtime values exposed by `PrimeTweenConfig`.
**Parameters:** None.

#### discover_factories

List the public static methods of one PrimeTween API type.
**Parameters:** `typeName="Tween"` (one of Tween, Sequence, Shake, PrimeTweenConfig), `methodPrefix?`, `limit=100`.

#### generate_script

Create a Transform-focused PrimeTween MonoBehaviour that owns its `Tween` and stops it on disable.
**Parameters:** `className`, `folder="Assets/Scripts/PrimeTween"`, `namespaceName?`, `tweenKind="LocalPosition"`, `duration=1`, `ease="OutQuad"`, `cycles=1`, `cycleMode="Restart"`, `autoPlay=true`.

#### generate_sequence

Create a PrimeTween MonoBehaviour that chains and groups supported Transform tweens with `Sequence`.
**Parameters:** `className`, `folder="Assets/Scripts/PrimeTween"`, `namespaceName?`, `tweenKind="Scale"`, `duration=0.2`, `ease="OutBack"`, `cycles=1`, `sequenceCycleMode="Restart"`, `autoPlay=true`, `stepsJson?`.

`stepsJson` is a JSON array of `{ "op": "Chain" | "Group", "tweenKind": "Scale", "duration": 0.2 }`.
