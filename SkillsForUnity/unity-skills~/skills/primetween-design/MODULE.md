# PrimeTween - Design Rules

<!-- version-anchor: pkg=com.kyrylokuzyk.primetween ver=1.5.3 source=manual note=asset-store -->

**Version scope:** PrimeTween **1.5.3** (`com.kyrylokuzyk.primetween`, late Oct/Nov 2026; Pro `1.5.2-pro` / `1.5.3`). Its package supports Unity 2018.4+, while UnitySkills maintains a **Unity 2022.3+** baseline. Note: the OpenUPM mirror stalled at `1.3.3`; newer releases distribute via Unity Asset Store / GitHub releases. Always verify the installed version before relying on 1.5.x overloads or Pro features.

Advisory module. Rules are grounded in `com.kyrylokuzyk.primetween` (`1.4.6` source anchors + `1.5.0`–`1.5.3` release notes).

## When to use

Load before writing or reviewing:
- `Tween.Position`, `LocalPosition`, `EulerAngles`, `LocalEulerAngles`, `Scale`, `Alpha`, `Color`, `MaterialPropertyBlock*`, `Custom`, `Delay`, or `Shake*` calls
- `Sequence.Create`, `Chain`, `Group`, `Insert`, `ChainCallback`, `ChainWaitWhile` / `ChainWaitUntil`, or sequence cycles
- `Tween.Stop`, `Complete`, `StopAll`, `CompleteAll`, `PausedAll`, progress, `timeScale`, or manual update control
- `OnComplete`, `OnUpdate`, zero-allocation target/struct-payload callback overloads, `SetCancellationToken`, or destroyed-target handling
- `await tween`, `ToYieldInstruction`, serialized `TweenSettings`, `PrimeTweenConfig`, or Pro `TweenAnimation` components

## Critical Rule Summary

| # | Rule | Source anchor |
|---|------|---------------|
| 1 | PrimeTween uses static `Tween` factories returning a **struct handle**. A completed or stopped `Tween` handle is dead and non-reusable; create a new tween to replay or reverse. | `Runtime/Tween.cs:53,256-264` |
| 2 | Sequence composition uses **`Chain`** (sequential), **`Group`** (parallel with previous item), and **`Insert`** (absolute-time overlap) — do **not** hallucinate DOTween's `Append`/`Join`. | `Runtime/Sequence.cs:154,193,202` |
| 3 | Configure `cycles`, `cycleMode`, `ease`, `updateType`, and `useUnscaledTime` in `Sequence.Create(...)`, not via DOTween-style fluent setters. | `Runtime/Sequence.cs:108` |
| 4 | Avoid closure allocations by passing explicit targets (`OnComplete(this, target => ...)`) or **1.5.0+ struct-payload overloads** (`Tween.Custom<T, TPayload>`, `Tween.Delay<T, TPayload>`, `Sequence.ChainCallback/InsertCallback<T, TPayload>`, payload ≤ 16 bytes in 1.5.1+). Explicit targets also auto-suppress callbacks if the target is destroyed. | `Runtime/Tween.cs:365-382`; `1.5.0`–`1.5.1` release notes |
| 5 | PrimeTween has **no `SetLink` API** (unlike DOTween). PrimeTween detects destroyed Unity targets and warns via `PrimeTweenConfig`; own the handle (or call `Tween.StopAll(onTarget: this)` / pass a `CancellationToken`) in `OnDisable`/`OnDestroy`. | `Runtime/Internal/PrimeTweenManager.cs:870-880`; `Runtime/PrimeTweenConfig.cs:56-87` |
| 6 | `await tween` and `ToYieldInstruction()` allocate async state machines / coroutines. For allocation-sensitive paths, compose with `Sequence` (including `1.5.0+` `ChainWaitWhile` / `ChainWaitUntil`). | `Runtime/Internal/AsyncAwaitSupport.cs`; `1.5.0` release notes |
| 7 | Use serializable `TweenSettings` and `TweenSettings<T>` for Inspector-authored parameters; in **1.5.1+**, pass optional `getCurrentValue` to `Tween.Custom(settings, ...)` to enable `startFromCurrent`. | `Runtime/TweenSettings.cs:25-54`; `1.5.1` release notes |
| 8 | `PrimeTweenConfig` is static runtime configuration (capacity, default ease/update type, `defaultCancellationMode` in 1.5.0+, and readable `warn*` getters in 1.5.0+), **not** a `Resources` ScriptableObject asset. | `Runtime/PrimeTweenConfig.cs:25-101` |

## 1.5.0 – 1.5.3 Delta & Pitfalls

- **Zero-alloc struct payloads (`1.5.0` / `1.5.1`):** `Tween.Custom<T, TPayload>`, `Tween.Delay<T, TPayload>`, and `Sequence.ChainCallback/InsertCallback<T, TPayload>` accept an unmanaged/struct payload (**up to 16 bytes** as of `1.5.1`) with zero heap allocation.
- **Sequence wait steps (`1.5.0`):** `Sequence.ChainWaitWhile(predicate)` and `Sequence.ChainWaitUntil(predicate)` pause a sequence without coroutines; inspect `sequence.isWaiting` to check suspension state.
- **Sequence completion & infinite tweens (`1.5.0`):** `sequence.Complete()` now honors `cycles` and `cycleMode` instead of only completing the active cycle; completing an infinite tween (`cycles == -1`) no longer corrupts the interpolation factor.
- **Cancellation mode (`1.5.0`):** `.SetCancellationToken(token, cancellationMode)` and `PrimeTweenConfig.defaultCancellationMode` control whether token cancellation stops or immediately completes the tween/sequence. **Call `SetCancellationToken()` on the `Sequence` itself, never on child tweens.**
- **Material Property Blocks (`1.5.1`):** `Tween.MaterialPropertyBlock*` accepts an optional `materialIndex` for multi-material `Renderer` components and no longer overwrites sibling texture scale/offset properties.
- **PrimeTween Pro (`1.5.2-pro` / `1.5.3`):** `TweenAnimation` supports additive blending via `AnimationType.Overlapping`, and `.Trigger()` resets associated animations (including additive ones) back to initial values. Do **not** assume Pro-only types (`TweenAnimation`, `AnimationType.Overlapping`) exist in free PrimeTween installs.

## Routing to Other Modules

- Async control flow or cancellation policy → [async](../async/MODULE.md) and [unitask-design](../unitask-design/MODULE.md)
- Inspector-authored `TweenSettings` fields → [inspector](../inspector/MODULE.md)
- Tween-heavy performance analysis → [performance](../performance/MODULE.md)
- Addressables-loaded targets or scene lifetime → [addressables-design](../addressables-design/MODULE.md)
