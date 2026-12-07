# DOTween - Design Rules

<!-- version-anchor: pkg=com.demigiant.dotween ver=1.3.045 source=manual note=asset-store -->

**Version scope:** DOTween **1.3.045** (`DOTween.Version`, `DOTween.cs:38`, released 2026-10-12; DOTween Pro **1.0.435**; minimum Unity **2022.3+**). Earlier 1.2.x / 1.3.015 remain source-compatible for most APIs; the Modules system requires post-1.2.0 source.

Advisory module. Core rules are source-anchored to Demigiant DOTween (`_DOTween.Assembly/DOTween/` and `bin/Modules/`), updated through **1.3.045 / Pro 1.0.435**.

## When to use

Load before writing or reviewing any of:
- `DOTween.Init(...)` bootstrap, `DOTweenSettings` configuration, `SetTweensCapacity` adjustments
- Shortcut calls: `.DOMove / .DORotate / .DOScale / .DOColor / .DOFade / .DOShake* / .DOPath / .DOPunch*`
- `DOTween.Sequence()` + `.Append / .Join / .Insert / .Prepend / .AppendInterval / .PrependInterval / .AppendCallback`
- `.SetEase / .SetDelay / .SetLoops / .SetAutoKill / .SetLink / .SetId / .SetTarget / .SetUpdate / .SetRelative / .SetRecyclable / .SetSpeedBased`
- `.OnStart / .OnUpdate / .OnStepComplete / .OnComplete / .OnKill / .OnPlay / .OnPause / .OnRewind`
- `.AsyncWaitForCompletion / .AsyncWaitForKill / .AsyncWaitForRewind` and UniTask `tween.ToUniTask(...)`
- `DOTween.Kill(target, complete)` / `DOTween.KillAll()`, Safe Mode debugging, and Module / ASMDEF generation

## Critical Rule Summary

| # | Rule | Source anchor |
|---|------|---------------|
| 1 | `DOTween.Init(recycleAllByDefault, useSafeMode, logBehaviour)` returns `IDOTweenInit` for `.SetCapacity(...)`. Otherwise Auto-init runs on first tween (`AutoInit` at `DOTween.cs:236`). `DOTween.Version` is a public const string. | `DOTween.cs:38,227,236,243` |
| 2 | Every tween is driven by a single `[DOTween]` `DontDestroyOnLoad` MonoBehaviour (`DOTweenComponent`). Never destroy it manually — `DOTween.Clear(destroy: true)` is the only supported teardown. | `DOTweenComponent.cs:268-270`, `DOTween.cs:311` |
| 3 | **Default `autoKill = true`**: completed tweens are killed immediately. Subsequent `.Restart()`/`.Kill()`/`.Complete()` calls become no-ops (Safe Mode) or `NullReferenceException` (Safe Mode off). Pass `.SetAutoKill(false)` for reusable tweens. | `DOTween.cs:49`, `TweenSettingsExtensions.cs:39,49` |
| 4 | **Safe Mode is ON by default** (`useSafeMode = true`): exceptions from destroyed targets are caught and logged per `safeModeLogBehaviour` (default: Warning). Temporarily disable Safe Mode while hunting missing-link bugs. | `DOTween.cs:49,51` |
| 5 | `SetLink(gameObject, LinkBehaviour)` binds tween lifetime to a GameObject (default `LinkBehaviour.KillOnDestroy`). Always attach `SetLink` on scene/prefab-owned tweens so teardown does not rely on Safe Mode. | `TweenSettingsExtensions.cs:91,103`, `LinkBehaviour.cs` |
| 6 | `SetTarget(object target)` is required for `DOTween.Kill(target)` / `DOTween.KillAll(target)`. Shortcut extensions (`.DOMove`, `.DOFade`, etc.) set target automatically; manual `DOTween.To(...)` does **not**. | `TweenSettingsExtensions.cs:116`, `DOTween.cs:884,892` |
| 7 | `Sequence.Append(t)` runs after previous; `Join(t)` runs in parallel with previous; `Insert(float atPosition, t)` places at absolute time; `Prepend(t)` shifts existing items forward. | `TweenSettingsExtensions.cs:499,508,517,528` |
| 8 | `AsyncWaitForCompletion / Kill / Rewind` live in `DOTweenModuleUnityVersion.cs` (generated module). If Modules / ASMDEFs have not been generated via **Tools -> Demigiant -> DOTween Utility Panel**, module shortcuts & async methods do not compile. | `bin/Modules/DOTweenModuleUnityVersion.cs:216,230,244` |
| 9 | UniTask's `tween.ToUniTask(TweenCancelBehaviour, CancellationToken)` (in UniTask's `External/DOTween/`) is preferred over `AsyncWaitForCompletion`; `TweenCancelBehaviour` has 9 explicit cancellation modes. | UniTask `DOTweenAsyncExtensions.cs:14-27,54` |
| 10 | `Ease` has **38 entries** (36 user-facing + 2 internal: `INTERNAL_Zero`, `INTERNAL_Custom`). Do not pass internal enum values manually. | `Ease.cs:9-53` |

## 1.3.045 & Pro 1.0.435 Delta (2026-10-12)

- **Minimum Unity version**: bumped to **Unity 2022.3+** (both manual download and Asset Store).
- **`DOTWEENPRO` scripting define**: automatically added when DOTween Pro is present — safe to gate Pro-only code with `#if DOTWEENPRO`.
- **Independent time consistency**: `SetUpdate(isIndependentUpdate: true)` now uses Unity's internal `unscaledTime` so every independent tween evaluates identically within the same frame.
- **Unity 6000.6 meta workaround**: Asset Store `1.3.045` includes a workaround for Unity 6000.6 occasionally skipping `.meta` auto-updates.
- **Upgrade trap (from DOTween `< 1.2.815` or Pro `< 1.0.405`)**: DOTween Pro owners must upgrade **DOTween Pro first** from the Asset Store (never overwrite standalone DOTween over an old Pro install). After importing, **close and reopen Unity without Safe Mode**, then run **Tools -> Demigiant -> DOTween Utility Panel -> Setup DOTween**.

## Sub-doc Routing

| Sub-doc | When to read |
|---------|--------------|
| [BASICS.md](BASICS.md) | `DOTween.Init`, driver GameObject, `DOTweenSettings`, Modules, Safe Mode, capacity |
| [TWEEN.md](TWEEN.md) | `Tween` base class, `Tweener` vs `Sequence`, `autoKill`, playback lifecycle |
| [SEQUENCE.md](SEQUENCE.md) | `Append` / `Join` / `Insert` / `Prepend` / intervals / callbacks / nesting |
| [SHORTCUTS.md](SHORTCUTS.md) | `.DOMove` / `.DOAnchorPos` / `.DORotate` / `.DOScale` / `.DOColor` / `.DOFade` / `.DOPath` / `.DOShake*` |
| [EASE.md](EASE.md) | Full `Ease` enum, `SetEase` overloads, Flash / Elastic / Back overshoot |
| [LIFETIME.md](LIFETIME.md) | `SetAutoKill` / `SetLink` / `SetRecyclable` / `SetId` / `SetTarget` / `Kill` / pooling |
| [INTEGRATION.md](INTEGRATION.md) | DOTween + UniTask, Coroutine, Addressables lifetime, Netcode replay |
| [PITFALLS.md](PITFALLS.md) | 30 concrete hallucination & runtime pitfalls |

## Routing to Other Modules

- Async integration → [unitask-design](../unitask-design/MODULE.md) / [async](../async/MODULE.md) · Performance → [performance](../performance/MODULE.md) · Asmdef → [asmdef](../asmdef/MODULE.md) · Addressables prefab lifetime → [addressables-design](../addressables-design/MODULE.md)

When in doubt, read the cited sub-doc or installed DOTween source — not memory.
