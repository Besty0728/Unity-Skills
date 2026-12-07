# UniTask - Design Rules

<!-- version-anchor: pkg=com.cysharp.unitask ver=2.5.11 source=github-release repo=Cysharp/UniTask -->

**Version scope:** UniTask **2.5.11** (`com.cysharp.unitask@2.5.11`, released 2026-05-19; Unity 2018.4 baseline, verified with Unity 2022.3 LTS and Unity 6). Read the sub-doc named in the routing table before writing async code.

Advisory module. Every rule is distilled from Cysharp UniTask source (`2.5.10` / `2.5.11`; `2.5.11` resolves Unity 6.2+ `TreeView` deprecation in the Editor tracker window with zero runtime API changes). Each rule cites a concrete file/line so reasoning is auditable.

## When to use

Load before writing or reviewing any of:
- Any `async UniTask` / `async UniTask<T>` / `async UniTaskVoid` method signature
- `.Forget()`, `.AttachExternalCancellation(token)`, `.SuppressCancellationThrow()` chaining
- `UniTask.Yield`, `UniTask.NextFrame`, `UniTask.Delay`, `UniTask.WaitForEndOfFrame`, `UniTask.WaitForFixedUpdate`
- `UniTask.WaitUntil`, `UniTask.WaitWhile`, `UniTask.WaitUntilValueChanged`, `UniTask.WaitUntilCanceled`
- `UniTask.WhenAll`, `UniTask.WhenAny`, `UniTask.WhenEach`
- `UniTask.SwitchToMainThread`, `UniTask.SwitchToThreadPool`, `UniTask.Run`
- `AsyncOperation.ToUniTask()`, `UnityWebRequest.SendWebRequest().ToUniTask()`, `Coroutine.ToUniTask()`
- `this.GetCancellationTokenOnDestroy()`, `GetAsyncStartTrigger()`, and other `AsyncTrigger*` extensions
- `UniTaskCompletionSource` / `UniTaskCompletionSource<T>` manual completion sources
- `IUniTaskAsyncEnumerable<T>` / `UniTaskAsyncEnumerable` / `AsyncReactiveProperty<T>` / `Channel<T>`
- WebGL-specific async code paths where `Task.Run` / `SwitchToThreadPool` are forbidden

## Critical Rule Summary

| # | Rule | Source anchor |
|---|------|---------------|
| 1 | `UniTask` is a `readonly partial struct` (value type). Once awaited, its `IUniTaskSource` is recycled; awaiting the same `UniTask` variable twice throws. Use `.Preserve()` to obtain a memoized copy safe for multiple awaits. | `UniTask.cs:34`, `UniTask.cs:103-113` |
| 2 | A returned `UniTask` must be `await`ed, `.Forget()`ed, or `.AttachExternalCancellation(token)`ed. Orphan UniTasks silently route exceptions to `UniTaskScheduler.UnobservedTaskException`. | `UniTaskScheduler.cs:13`, `UniTaskVoid.cs:11-17` |
| 3 | `PlayerLoopTiming` defines **16** timing slots (2020.2+; **14** on older Unity). Default `UniTask.Yield()` / `UniTask.Delay` uses `PlayerLoopTiming.Update`. Mixing `LastPostLateUpdate` with legacy `WaitForEndOfFrame` coroutines changes observed frame ordering. | `PlayerLoopHelper.cs:71-99` |
| 4 | `UniTask.Delay(int ms, DelayType, PlayerLoopTiming, CancellationToken, bool cancelImmediately)` accepts `DelayType.DeltaTime / UnscaledDeltaTime / Realtime`. Prefer `DelayType` over the legacy `bool ignoreTimeScale` overload. | `UniTask.Delay.cs:12-20,147-165` |
| 5 | `this.GetCancellationTokenOnDestroy()` is defined for `MonoBehaviour`, `GameObject`, and `Component` in `AsyncTriggerExtensions` (on Unity 2022.2+, `MonoBehaviour.destroyCancellationToken` is also built-in). Plain C# classes do **not** have it and must own a `CancellationTokenSource` explicitly. | `Triggers/AsyncTriggerExtensions.cs:14,22,28` |
| 6 | `UniTask.WhenAll(params UniTask[])` and `IEnumerable<UniTask>` are zero-alloc for UniTask-native tasks. `WhenAny` returns a `(winnerIndex, result)` tuple for `UniTask<T>`. | `UniTask.WhenAll.cs:12,22,31,41`, `UniTask.WhenAny.cs` |
| 7 | `AsyncOperation.ToUniTask(IProgress<float>, PlayerLoopTiming, CancellationToken)` is the canonical adapter. Directly `await`ing an `AsyncOperation` leaks progress callbacks if you also hook `operation.completed += ...`. | `UnityAsyncExtensions.cs` |
| 8 | `UniTaskCompletionSource` / `<T>` `TrySetResult` / `TrySetException` / `TrySetCanceled` return `false` (never throw) after the first terminal transition. | `UniTaskCompletionSource.cs:573,610,754,792` |
| 9 | `UniTask.SwitchToThreadPool()` and `UniTask.Run(...)` compile on all platforms but **throw `NotSupportedException` at runtime on WebGL**. Guard with `#if !UNITY_WEBGL || UNITY_EDITOR` or use cooperative `UniTask.Yield()`. | `UniTask.Threading.cs:57` |
| 10 | Returning `async UniTaskVoid` is the fire-and-forget idiom allowing `await` inside the method (`async void` cannot return `UniTask`). | `UniTaskVoid.cs:11-17`, `UniTask.Factory.cs:112-131` |

## Sub-doc Routing

| Sub-doc | When to read |
|---------|--------------|
| [BASICS.md](BASICS.md) | `UniTask` vs `Task`, struct semantics, `UniTaskVoid`, zero-alloc state machine |
| [PLAYERLOOP.md](PLAYERLOOP.md) | 16-value `PlayerLoopTiming` table, Yield/NextFrame/Delay/WaitForEndOfFrame/WaitForFixedUpdate, `DelayType` |
| [CANCELLATION.md](CANCELLATION.md) | `CancellationToken`, `GetCancellationTokenOnDestroy`, `AttachExternalCancellation`, `CancelAfterSlim`, `AddTo` |
| [COMPOSITION.md](COMPOSITION.md) | `WhenAll`, `WhenAny`, `WhenEach`, `Forget`, `SuppressCancellationThrow`, `ContinueWith`, timeouts |
| [CONVERSION.md](CONVERSION.md) | `AsyncOperation.ToUniTask`, `UnityWebRequest`, `IEnumerator`, `Task.AsUniTask`, `UniTask.AsTask`, `ToCoroutine` |
| [ASYNCENUMERABLE.md](ASYNCENUMERABLE.md) | `IUniTaskAsyncEnumerable<T>`, `AsyncReactiveProperty<T>`, `Channel<T>`, `EveryValueChanged`, `Publish` |
| [TRIGGERS.md](TRIGGERS.md) | `AsyncTriggerBase`, `GetAsyncStartTrigger`, `GetAsyncDestroyTrigger`, `OnCollisionEnterAsync`, `OnClickAsync` |
| [PITFALLS.md](PITFALLS.md) | 30 concrete hallucination & runtime pitfalls |

## Routing to Other Modules

- Choosing `UniTask` vs `Awaitable` vs `Task` vs coroutines → [async](../async/MODULE.md)
- Reactive streams (`R3` + `ToUniTask` interop) → [r3-design](../r3-design/MODULE.md)
- DOTween `ToUniTask` bridge → [dotween-design](../dotween-design/MODULE.md)
- YooAsset / Addressables async handles → [yooasset-design](../yooasset-design/MODULE.md) / [addressables-design](../addressables-design/MODULE.md)
- Performance & Asmdef → [performance](../performance/MODULE.md) / [asmdef](../asmdef/MODULE.md)

## Version Scope

Targets **UniTask 2.5.11** (2026-05-19). Key 2.5.x notes:
- **2.5.11**: Fixed `TreeView` deprecation warning on Unity 6.2+ (`#706`); runtime surface identical to `2.5.10`.
- `WaitForEndOfFrame(MonoBehaviour coroutineRunner)` is required on Unity < 2023.1; on 2023.1+ / Unity 6 a parameterless overload is available (`#if UNITY_2023_1_OR_NEWER`, `UniTask.Delay.cs:78-103`).
- `UniTask.WhenEach` exists in newer 2.5.x builds; check installed version before using on older 2.x pins.

When in doubt, read the cited source — not your memory.
