# Spine (spine-unity) - Design Rules

<!-- version-anchor: pkg=com.esotericsoftware.spine.spine-unity ver=4.3.124 source=github-package-json repo=EsotericSoftware/spine-runtimes ref=4.3 path=spine-unity/Assets/Spine/package.json -->

**Version scope:** `com.esotericsoftware.spine.spine-unity` **`4.2.x`** (latest `4.2.121`, Unity 2018.3–6000.1) and **`4.3.x`** (latest **`4.3.124`** + `spine-csharp 4.3.44`, Unity 6 / `6000.3+` URP RenderGraph). Always check the installed `package.json` version (or `SkeletonAnimation` base type) before writing code — **4.2 and 4.3 have major component and C# pose API breaks**.

Advisory module. UnitySkills intentionally provides **no** Spine skeleton-rig authoring REST skills; inspect/drive Spine via `SkeletonAnimation` / `SkeletonGraphic` C# APIs.

## When to use

Load before writing or reviewing any of:
- Playing, queueing, mixing, or clearing Spine animations (`AnimationState.SetAnimation` / `AddAnimation` / `SetEmptyAnimation`)
- Choosing between `SkeletonAnimation` (world/scene) and `SkeletonGraphic` (UGUI `Canvas`)
- Subscribing to `AnimationState` / `TrackEntry` lifecycle events (`Start`, `Interrupt`, `End`, `Complete`, `Dispose`, `Event`)
- Composing runtime `Skin`s (`Skin.AddSkin`), changing attachments, or overriding materials (`SkeletonRendererCustomMaterials` / `CustomSlotMaterials`)
- Upgrading a Spine project from `4.2` to `4.3` or deploying on Unity 6 URP RenderGraph

## Version Difference Matrix (spine-unity 4.2 vs 4.3)

| Area | spine-unity 4.2 (`4.2.121`) | spine-unity 4.3 (`4.3.124`) |
|------|-----------------------------|-----------------------------|
| Component architecture | `SkeletonAnimation` **inherits** from `SkeletonRenderer` (single combined component) | **Component split:** `SkeletonAnimation` is decoupled from `SkeletonRenderer` (two sibling components — animation controller feeds renderer). Existing 4.2 prefabs/scripts require migration! |
| Core C# bone/slot/constraint API | Direct property access on `Bone` / `Slot` / constraints; `Skeleton.UpdateWorldTransform(Skeleton.Physics.Update)` | **New `spine-csharp` pose system** — update custom bone/slot/constraint scripting to the 4.3 pose API before migrating components |
| Threading & mesh generation | Main-thread synchronous update & mesh building | **Native multithreaded animation & mesh generation** (toggleable in Spine Preferences; zero-alloc main-thread updates; event callbacks automatically marshaled back to main thread) |
| Dependencies | `com.esotericsoftware.spine.spine-csharp 4.2.0` | `com.esotericsoftware.spine.spine-csharp 4.3.44` + **`com.unity.2d.sprite 1.0.0`** |
| Unity 6 / URP RenderGraph | Built for pre-RenderGraph URP; may need URP shader/pass workarounds on 6000.2+ | **Full Unity 6 / URP RenderGraph alignment** (updated URP Spine shaders & render hooks, Tint Black support) |
| Exported skeleton version | Must match Spine Editor **4.2.x** | Must re-export all skeletons from Spine Editor **4.3.x** (runtime versions never cross-load!) |

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **NEVER mix Unity's `Animator` / `AnimationClip` API with `SkeletonAnimation` or `SkeletonGraphic`.** Spine playback is driven exclusively by `skeletonAnimation.AnimationState` (`Spine.AnimationState`), NOT `GetComponent<Animator>().Play(...)` (unless the project explicitly chose `SkeletonMecanim`). | Calling `Animator.Play` fails or fights Spine's own `AnimationState` updates. |
| 2 | **Choose `SkeletonAnimation` for world-space 2D/3D objects (`MeshRenderer`), and `SkeletonGraphic` for UGUI `Canvas` UI (`CanvasRenderer`).** Never place `SkeletonAnimation` inside a `Canvas` expecting `RectMask2D` / UI sorting to work, and never put `SkeletonGraphic` outside a `Canvas`. | `SkeletonAnimation` ignores `Canvas` masking/layout; `SkeletonGraphic` renders nothing without a `Canvas`. (Note: `SkeletonGraphic` defaults to single-material/single-atlas unless `allowMultipleCanvasRenderers = true`.) |
| 3 | **Never call `AnimationState.SetAnimation(0, "run", true)` every frame inside `Update()`.** Setting the same animation each frame resets `TrackTime` to `0` and locks the character on frame 0! Check `state.GetCurrent(0)?.Animation?.Name == targetName` or drive transitions from state changes. | Freezes animation on pose 0 and spams `Start`/`Interrupt`/`End` events every frame. |
| 4 | **Always unsubscribe `AnimationState` / `TrackEntry` delegates (`Start`, `Interrupt`, `End`, `Complete`, `Dispose`, `Event`) on `OnDisable`/`OnDestroy` (or use `TrackEntry` one-shot handlers cleaned up on `Dispose`).** | Retaining closures on `AnimationState.Complete` or `Event` leaks destroyed listeners and fires callbacks after the owner is disabled/destroyed. Also: **`Complete` fires on EVERY loop iteration**, while **`End` fires when the entry is cleared/interrupted** — do not confuse them! |
| 5 | **Use `SetEmptyAnimation(trackIndex, mixDuration)` (not `ClearTrack(trackIndex)`) to smoothly blend out higher-track additive/overlay animations** (e.g., track 1 shooting over track 0 idle/run). | `ClearTrack` snaps bones back abruptly and leaves keyed properties stuck in the last applied pose unless `Skeleton.SetSlotsToSetupPose()` / `SetBonesToSetupPose()` is called. |
| 6 | **Never mutate the shared `SkeletonData` skins directly when combining modular outfits at runtime.** Allocate a new `var combined = new Skin("runtime-custom");`, call `combined.AddSkin(data.FindSkin(part))`, apply via `skeleton.SetSkin(combined); skeleton.SetSlotsToSetupPose(); animationState.Apply(skeleton);`. | Mutating a `SkeletonData` skin corrupts every other character instance sharing that `SkeletonDataAsset`. |
| 7 | **Use `SkeletonRendererCustomMaterials` or `renderer.CustomSlotMaterials[slot] = mat` for per-slot material/shader swaps — never overwrite `MeshRenderer.sharedMaterials` directly.** | `SkeletonRenderer` rebuilds `MeshRenderer.sharedMaterials` from atlas pages every mesh update, wiping manual `MeshRenderer` material changes. |
| 8 | **Match Premultiplied Alpha (PMA) vs Straight Alpha between Spine texture export, Unity Texture Importer (`sRGB` / `Alpha Is Transparency`), and Spine shader (`_STRAIGHT_ALPHA_INPUT`).** | Mismatched PMA/Straight Alpha settings produce dark halos/fringes around sprite edges. |
| 9 | **Flip characters via `skeleton.ScaleX = -1f` (not `transform.localScale.x = -1f` when using normal maps / lighting / physics constraints, or keep scale uniform).** | Negative `Transform.localScale` inverts triangle winding / normals on lit URP shaders and can break `BoxCollider2D` / physics constraints. |
| 10 | **Spine Editor export major.minor MUST match `spine-unity` runtime major.minor exactly (`4.2` <-> `4.2`, `4.3` <-> `4.3`).** | Loading a 4.2 `.skel.bytes`/`.json` in a 4.3 runtime fails import/deserialization immediately. |

## Anti-Hallucination Pitfalls

- Do **not** assume `SkeletonAnimation` inherits from `SkeletonRenderer` in `4.3+` — check `GetComponent<SkeletonRenderer>()` separately on 4.3 projects.
- Do **not** use string lookups in tight loops; cache `[SpineAnimation]`, `[SpineSlot]`, `[SpineBone]`, `[SpineSkin]`, `[SpineEvent]` string fields or pre-resolved `Animation` / `EventData` references from `SkeletonData`.
- Do **not** forget to add `spine-unity` and `spine-csharp` to your runtime `.asmdef` references.
- Do **not** modify `Skeleton` bones before `AnimationState` applies unless you hook **`UpdateLocal`** / **`UpdateWorld`** / **`UpdateComplete`** callbacks on `ISkeletonAnimation` — direct `Update()` bone edits get overwritten by `AnimationState.Apply`.

## Routing to Other Modules

- Assembly definition references (`spine-unity`, `spine-csharp`) → [asmdef](../asmdef/MODULE.md)
- Unity 6 URP RenderGraph & ShaderGraph rules → [shadergraph-design](../shadergraph-design/MODULE.md)
- Performance review of multi-skeleton draw calls & batching → [performance](../performance/MODULE.md)
