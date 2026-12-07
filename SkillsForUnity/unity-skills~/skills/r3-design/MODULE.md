# R3 (Cysharp Reactive Extensions) - Design Rules

<!-- version-anchor: pkg=com.cysharp.r3 ver=1.3.1 source=github-release repo=Cysharp/R3 -->

**Version scope:** Cysharp **R3 `1.3.1`** (`com.cysharp.r3`, released 2026-05-19; Unity 2022.3 LTS + Unity 6; `1.3.1` resolves Unity 6.2+ Editor `TreeView` deprecation with identical runtime API to `1.3.0`).

Advisory module. R3 is the modern replacement for UniRx built on .NET `TimeProvider` and zero/low-allocation pull-free reactive pipelines. Do **not** emit legacy UniRx APIs into an R3 project.

## When to use

Load before writing or reviewing any of:
- `Observable<T>` pipelines, `Subject<T>`, `ReactiveProperty<T>`, `ReadOnlyReactiveProperty<T>`, or `SerializableReactiveProperty<T>`
- Unity frame/time operators (`Observable.EveryUpdate`, `Observable.Timer`, `Observable.Interval`, `Debounce`, `ThrottleFirst`)
- `R3.Triggers` (`OnDestroyAsObservable`, `OnTriggerEnterAsObservable`, uGUI `button.OnClickAsObservable()`)
- Subscription lifetime management (`DisposableBag`, `CompositeDisposable`, `.AddTo(...)`, `.RegisterTo(destroyCancellationToken)`)
- Async operator integration (`SubscribeAwait`, `AwaitOperation`, UniTask interop) or UniRx -> R3 migration

## UniRx -> R3 Migration Reference (Hallucination Shield)

| Legacy UniRx (`using UniRx;`) | R3 (`using R3;`) | Critical Difference |
|-------------------------------|------------------|---------------------|
| `IObservable<T>` interface | **`Observable<T>` abstract class** | R3 does not inherit `System.IObservable<T>` (bridge via `.AsSystemObservable()` / `.ToObservable()` only at boundaries) |
| `IScheduler` / `Scheduler.MainThread` | **`TimeProvider`** / **`UnityTimeProvider`** (`Update`, `FixedUpdate`, `EarlyUpdate`, `PostLateUpdate`, `TimeUpdate`, `UpdateIgnoreTimeScale`, ...) & **`UnityFrameProvider`** | Pass `UnityTimeProvider` to time operators and `UnityFrameProvider` to frame operators; default in Unity is `UnityTimeProvider.Update` |
| `IObserver<T>.OnError(ex)` terminates stream | **`OnErrorResume(ex)`** (does **not** stop stream!) vs **`OnCompleted(Result.Failure(ex))`** (terminates stream) | Huge semantic shift! Unhandled `OnErrorResume` routes to `ObservableSystem.RegisterUnhandledExceptionHandler` |
| `Observable.Return(x)` | `Observable.Return(x)` | Same |
| `Observable.EveryUpdate()` | `Observable.EveryUpdate(UnityFrameProvider.Update)` (or default `Update`) | Accepts `UnityFrameProvider` + optional `CancellationToken` |
| `Throttle` (debounce in UniRx!) | **`Debounce`** (waits for quiet period) vs **`ThrottleFirst`** / **`ThrottleLast`** | R3 fixed UniRx's notorious `Throttle` naming confusion — never guess `Throttle` |
| `ObserveEveryValueChanged(x => ...)` | **`Observable.EveryValueChanged(target, x => ..., UnityFrameProvider.Update, ct)`** | Static method on `Observable` (not an extension on arbitrary `object` unless using `R3` Unity extensions) |
| `ReactiveCommand` / `IReadOnlyReactiveProperty<T>` | `ReactiveCommand` / `ReactiveCommand<T>` / `ReadOnlyReactiveProperty<T>` | `ReactiveProperty<T>` is `IDisposable` — **must be disposed**! |
| `CompositeDisposable` + `.AddTo(this)` | **`DisposableBag`** (zero-alloc struct!) + `.AddTo(ref bag)` or **`.RegisterTo(destroyCancellationToken)`** | Prefer `DisposableBag` or `RegisterTo(destroyCancellationToken)` over heap-allocating `CompositeDisposable` |
| `StartCoroutine` / `ToYieldInstruction` | `SubscribeAwait` / `FirstAsync(ct)` / `WaitAsync(ct)` / `ToUniTask(ct)` | First-class `ValueTask` / `CancellationToken` async support |

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **Every `Subscribe(...)` MUST bind its `IDisposable` lifetime** via `.RegisterTo(destroyCancellationToken)` (on Unity 2022.2+ `MonoBehaviour`), `.AddTo(ref _disposables)` (`DisposableBag` disposed in `OnDestroy`/`Dispose`), or `.AddTo(this)` (`R3` Unity extension). | Unbound subscriptions keep target closures alive forever, firing on destroyed `MonoBehaviour`s and leaking memory. |
| 2 | **Always dispose `ReactiveProperty<T>` and `Subject<T>` instances you own** (`_hp.Dispose()` or `_hp.AddTo(ref _bag)`). | `ReactiveProperty<T>` holds subscriber lists and completes observers on `Dispose()`; forgetting leaks subscribers across scene reloads. |
| 3 | **Never pass a closure capturing `this` into `Subscribe(...)` on hot paths when a state overload exists:** use `obs.Subscribe(this, static (value, self) => self.OnValue(value))` or `Where(state, static (x, s) => ...)`. | State-passing static lambdas eliminate per-subscription closure allocations. |
| 4 | **Understand R3's error model:** `OnErrorResume(Exception)` notifies subscribers **without terminating** the subscription; `OnCompleted(Result.Failure(ex))` **terminates** the stream. Register a global handler via `ObservableSystem.RegisterUnhandledExceptionHandler` at startup so `OnErrorResume` errors are never silently swallowed. | Assuming an exception automatically unsubscribes (UniRx behavior) causes zombie streams or missed errors. |
| 5 | **Use `UnityTimeProvider` for time-based operators (`Timer`, `Interval`, `Debounce`, `Delay`) and `UnityFrameProvider` for frame-based operators (`EveryUpdate`, `EveryValueChanged`, `ChunkFrame`).** Use `UnityTimeProvider.UpdateIgnoreTimeScale` for pause-menu UI timers. | `TimeProvider.System` runs on .NET thread-pool timers (off Unity's main thread!), crashing UnityEngine API calls inside `Subscribe`. |
| 6 | **Never use `async void` inside `Subscribe(async x => ...)` — use `SubscribeAwait(async (x, ct) => ..., AwaitOperation.Drop \| Switch \| Sequential \| Parallel \| ThrottleFirstLast)`.** | `async void` inside `Subscribe` loses cancellation, swallows/crashes exceptions, and creates overlapping race conditions on rapid button clicks (`AwaitOperation.Drop` prevents double-click bugs cleanly!). |
| 7 | **Expose `ReadOnlyReactiveProperty<T>` publicly (via `public ReadOnlyReactiveProperty<int> Hp => _hp;`), never raw mutable `ReactiveProperty<T>` or `Subject<T>`.** | Prevents external callers from calling `.Value = ...` or `.OnNext(...)` behind the owner's back. |
| 8 | **For Inspector-serialized reactive fields, use `SerializableReactiveProperty<T>`** (from `R3` Unity package), not plain `ReactiveProperty<T>`. | Plain `ReactiveProperty<T>` does not serialize cleanly in Unity's Inspector. |
| 9 | **Do not mix `UniRx` and `R3` in the same assembly without explicit aliases.** Both define `Observable`, `Subject<T>`, `ReactiveProperty<T>`, and `CompositeDisposable`. | Ambiguous type references cause `CS0104` compile errors across the codebase. |
| 10 | **Interop with UniTask:** R3 `FirstAsync` / `WaitAsync` return `Task`/`ValueTask`; convert with `.AsUniTask()` (from UniTask) or bridge `UniTask` into R3 via `Observable.FromAsync(async ct => await MyUniTask(ct))`. | Calling blocking `.Result` on main thread deadlocks Unity and fails on WebGL. |

## Anti-Hallucination Pitfalls

- Do **not** write `using UniRx;` or `Scheduler.MainThread` in an R3 project.
- Do **not** call `Subscribe` with `OnError` expecting stream termination — check `onErrorResume` vs `onCompleted: result => { if (result.IsFailure) ... }`.
- Do **not** forget to reference **`R3`** and **`R3.Unity`** in your runtime `.asmdef` (plus NuGet `R3` DLL via NuGetForUnity / UPM).
- Do **not** copy `DisposableBag` by value (`var bag = _bag;`) — it is a **mutable struct**; always pass by `ref` (`AddTo(ref _bag)`).

## Routing to Other Modules

- Async/await with UniTask & `PlayerLoopTiming` → [unitask-design](../unitask-design/MODULE.md) / [async](../async/MODULE.md)
- DI lifetime disposal (`IDisposable` services in VContainer) → [vcontainer-design](../vcontainer-design/MODULE.md)
- Performance & zero-alloc patterns → [performance](../performance/MODULE.md)
