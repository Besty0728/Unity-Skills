# Cinemachine - Design Rules

<!-- version-anchor: pkg=com.unity.cinemachine ver=3.1.8 source=unity-registry -->

**Version scope:** `com.unity.cinemachine` **3.1.x** primary (validated through **`3.1.8`**, 2026-11-23, Unity 2022.3+ & Unity 6; requires `com.unity.splines 2.0+`) and **2.10.x LTS** (latest **`2.10.7`**, 2026-03-17, Unity 2022.3+).

Advisory module. Always inspect `Packages/manifest.json` (or `CinemachineBrain` namespace) first to determine whether the project uses **Cinemachine 3.x** (`using Unity.Cinemachine;`) or **Cinemachine 2.x** (`using Cinemachine;`). Never mix 2.x and 3.x types in the same script.

## When to use

Load before writing or reviewing any of:
- Virtual camera creation, priority switching, blending, or `CinemachineBrain` configuration
- Follow/LookAt targeting, FreeLook / orbital cameras, third-person / first-person rigs, or 2D follow cameras
- Camera shake via `CinemachineImpulseSource` / `CinemachineImpulseListener` or Perlin noise
- `CinemachineConfiner2D` / `CinemachineConfiner3D`, `CinemachineTargetGroup`, `CinemachineMixingCamera`, `CinemachineClearShot`, or Spline Dolly cameras
- Migrating scripts or scenes from Cinemachine 2.x to 3.x

## 2.x -> 3.x Full Class, Namespace & Property Rename Map

| Cinemachine 2.x (`using Cinemachine;`) | Cinemachine 3.x (`using Unity.Cinemachine;`) | Critical Note |
|----------------------------------------|----------------------------------------------|---------------|
| `namespace Cinemachine` | `namespace Unity.Cinemachine` | Assembly changed from `Cinemachine` to `Unity.Cinemachine` |
| `CinemachineVirtualCamera` | `CinemachineCamera` | Body/Aim/Noise are **sibling MonoBehaviours** on the same GameObject, no longer hidden sub-components |
| `CinemachineFreeLook` | `CinemachineCamera` + `CinemachineOrbitalFollow` + `CinemachineRotationComposer` (+ optional `CinemachineFreeLookModifier`) | `CinemachineFreeLook` was **removed** in 3.x |
| `CinemachineTransposer` | `CinemachineFollow` | `FollowOffset` (not `m_FollowOffset`) |
| `CinemachineFramingTransposer` | `CinemachinePositionComposer` | `CameraDistance`, `Composition.ScreenPosition` |
| `CinemachineOrbitalTransposer` | `CinemachineOrbitalFollow` | Pair with `CinemachineInputAxisController` for user input |
| `CinemachineComposer` | `CinemachineRotationComposer` | Aim component on same GameObject |
| `CinemachinePOV` | `CinemachinePanTilt` | Pair with `CinemachineInputAxisController` |
| `CinemachineTrackedDolly` + `CinemachineSmoothPath` | `CinemachineSplineDolly` + `UnityEngine.Splines.SplineContainer` | Uses `com.unity.splines` directly |
| `Cinemachine3rdPersonFollow` | `CinemachineThirdPersonFollow` | Renamed spelling (`3rd` -> `Third`) |
| `CinemachineBasicMultiChannelPerlin` | `CinemachineBasicMultiChannelPerlin` | Same name, now sibling component; `AmplitudeGain` / `FrequencyGain` (no `m_` prefix) |
| `CinemachineInputProvider` | `CinemachineInputAxisController` | Drives `IInputAxisOwner` components cleanly with Input System |
| `vcam.Follow` / `vcam.LookAt` | `cam.Target.TrackingTarget` / `cam.Target.LookAtTarget` (with `CustomLookAtTarget = true`) | `cam.Follow` / `cam.LookAt` convenience wrappers exist on `CinemachineCamera`, but `Target` struct is canonical |
| `vcam.Priority = 20;` | `cam.Priority.Value = 20;` (or `cam.Priority = 20;` implicit `PrioritySettings`) | Setting `Priority.Enabled = true` is implicit when assigning `int` |
| `vcam.m_Lens.FieldOfView` | `cam.Lens.FieldOfView` | All public serialized fields dropped the `m_` prefix in 3.x |
| `vcam.GetCinemachineComponent<T>()` | `cam.GetComponent<T>()` (or `GetCinemachineComponent(CinemachineCore.Stage)`) | Because pipeline components are standard sibling components in 3.x |
| `CinemachineCore.Instance.ActiveBrainCount` | `CinemachineBrain.ActiveBrainCount` | Static API moved off `CinemachineCore.Instance` |
| `ICinemachineCamera` | `ICinemachineCamera` (in `Unity.Cinemachine`) | Same interface name, new namespace |

## Critical Rule Summary

| # | Rule | Applies To |
|---|------|------------|
| 1 | **Never manipulate `Camera.main.transform` directly** when a `CinemachineBrain` is active on that Camera — `CinemachineBrain` overwrites position, rotation, and lens every update. Move or blend a `CinemachineCamera` (or add a `CinemachineCameraOffset` extension) instead. | 2.x & 3.x |
| 2 | **Only one `CinemachineBrain` per Unity `Camera`.** Match `CinemachineBrain.UpdateMethod` (`SmartUpdate` / `FixedUpdate` / `LateUpdate`) to your target's movement loop (e.g., `FixedUpdate` for `Rigidbody` interpolation mismatches) to prevent camera jitter. | 2.x & 3.x |
| 3 | **In 3.x, pipeline stages are ordinary sibling `MonoBehaviour` components** on the `CinemachineCamera` GameObject (`Body`, `Aim`, `Noise`). Use `gameObject.AddComponent<CinemachineFollow>()` / `GetComponent<T>()` — never call 2.x's `AddCinemachineComponent<T>()` on 3.x. | 3.x |
| 4 | **Use `CinemachineCamera.Prioritize()` (3.x) or toggle `Priority` / `enabled`** to switch active cameras cleanly; avoid toggling `GameObject.SetActive` mid-blend unless you want an immediate cut/interrupt. | 2.x & 3.x |
| 5 | **Call `confiner.InvalidateBoundingShapeCache()` (3.x) / `InvalidateCache()` (2.x)** whenever you resize or swap a `CinemachineConfiner2D` `Collider2D` at runtime. (Do not call obsolete `CinemachineConfiner.InvalidatePathCache()`, which had an infinite-recursion bug fixed only in `3.1.8`.) | 2.x & 3.x |
| 6 | **Impulses require BOTH a source and a listener:** attach `CinemachineImpulseSource` to the event emitter (call `GenerateImpulse()` / `GenerateImpulseWithVelocity(...)`) AND add `CinemachineImpulseListener` as an extension on every `CinemachineCamera` that should shake. Use `ImpulseDefinition.ImpulseShape` / fixed signals (`3.1.8` docs) instead of legacy raw noise assets. | 2.x & 3.x |
| 7 | **Teleporting a follow target requires calling `cam.OnTargetObjectWarped(target, positionDelta)`** (or `CinemachineCore.OnTargetObjectWarped`) so damping does not swoosh across the level. | 2.x & 3.x |
| 8 | **Custom blending rules live on `CinemachineBlenderSettings` assigned to `CinemachineBrain.CustomBlends`**, not hardcoded coroutines lerping camera transforms. | 2.x & 3.x |
| 9 | **Input System integration in 3.x uses `CinemachineInputAxisController`** (do not reference 2.x `CinemachineInputProvider` or legacy `Input.GetAxis` when Active Input Handling is Input System Only). | 3.x |
| 10 | **2-to-3 Upgrade Safety (`3.1.8`):** Save all modified scenes before running the Cinemachine 2-to-3 upgrader; `3.1.8` also fixed orbital jerk with `InheritPosition` + damping, Unity 6000.4 obsolete Find APIs, and `CinemachineCore` static reset during `SubsystemRegistration` (Fast Enter Play Mode safe). | 3.x |

## Anti-Hallucination Pitfalls

- Do **not** write `using Cinemachine;` in a 3.x project (or `using Unity.Cinemachine;` in a 2.x project) — check `Packages/manifest.json` first.
- Do **not** hallucinate `CinemachineFreeLook` or `m_Lens` / `m_FollowOffset` field names in 3.x scripts.
- Do **not** forget to add `Unity.Cinemachine` (3.x) or `Cinemachine` (2.x) to your runtime `.asmdef` references.
- Do **not** leave `CinemachineTargetGroup` members with `weight = 0` or `radius = 0` when expecting framing bounds to include them.

## Routing to Other Modules

- Editor REST camera & rig setup → [cinemachine](../cinemachine/MODULE.md)
- Input actions for `CinemachineInputAxisController` → [inputsystem-design](../inputsystem-design/MODULE.md)
- Assembly definition references → [asmdef](../asmdef/MODULE.md)
