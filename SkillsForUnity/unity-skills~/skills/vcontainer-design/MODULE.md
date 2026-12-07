# VContainer - Design Rules

<!-- version-anchor: pkg=jp.hadashikick.vcontainer ver=1.19.0 source=github-release repo=hadashiA/VContainer -->

**Version scope:** VContainer **`1.19.0`** (`jp.hadashikick.vcontainer`, released 2026-07-01; supports `[1.14.0, 2.0.0-0)`, Unity 2022.3 LTS + Unity 6).

Advisory module. Covers `LifetimeScope` hierarchy, container registrations, `EntryPoints`, prefab/scene injection, and the Roslyn `VContainerSourceGenerator`.

## When to use

Load before writing or reviewing any of:
- `LifetimeScope.Configure(IContainerBuilder builder)` installers and parent/child scope hierarchies (`RootLifetimeScope`)
- Service registrations (`Register`, `RegisterInstance`, `RegisterEntryPoint`, `RegisterComponent*`, `RegisterFactory`, Keyed registrations)
- Runtime prefab spawning with DI (`IObjectResolver.Instantiate(...)`)
- Pure-C# lifecycle services (`IStartable`, `IAsyncStartable`, `ITickable`, `IFixedTickable`, `ILateTickable`, `IDisposable`)
- `[Inject]` constructors/methods/fields and IL2CPP source-generator configuration (`VContainerSettings`)

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **NEVER `new` a container-managed service or `GameObject.Instantiate` a DI-dependent prefab directly.** Resolve services via constructor injection (or `IObjectResolver.Resolve<T>` / factory delegates), and spawn prefabs via **`IObjectResolver.Instantiate(prefab, ...)`**. | Directly calling `new` bypasses DI, skips `IDisposable` tracking, and breaks singletons; `GameObject.Instantiate` leaves `[Inject]` dependencies `null` on spawned `MonoBehaviour`s. |
| 2 | **Prefer constructor injection on plain C# classes (`[Inject]` optional on single public ctor, required when multiple ctors exist) and `[Inject] public void Construct(...)` method injection on `MonoBehaviour`s** (which cannot have constructors). | Field injection hides dependencies and complicates unit testing; `MonoBehaviour` `[Inject]` runs **before `Start()`** (and after `Awake()` for `Instantiate`, or during `LifetimeScope.Awake` for scene objects). |
| 3 | **Understand `LifetimeScope` hierarchy & `Parent` lookup:** A child `LifetimeScope` resolves bindings from itself first, then walks up to its `Parent` (or global `RootLifetimeScope` configured in `VContainerSettings`). Use `LifetimeScope.EnqueueParent(parentScope)` / `LifetimeScope.Enqueue(builder => ...)` when loading additive scenes dynamically. | Circular parent references or missing `Parent` references throw `VContainerException` (`No such registration`). Never put two `RootLifetimeScope` instances in scenes manually — configure the prefab in `VContainerSettings`. |
| 4 | **Use `EntryPoints` for pure C# game loops (`IInitializable`, `IPostInitializable`, `IStartable`, `IAsyncStartable`, `ITickable`, `IFixedTickable`, `ILateTickable`, `IDisposable`)** via `builder.RegisterEntryPoint<T>()` (or `builder.UseEntryPoints(ep => ep.Add<T>())`). | Avoids creating empty "Manager" `MonoBehaviour`s just to get `Update()`/`Start()`. Note: `1.19.0` fixed `RegisterEntryPoint` overwriting a custom `RegisterEntryPointExceptionHandler` (`#804`). |
| 5 | **Choose the right `Lifetime` (`Singleton`, `Scoped`, `Transient`):**<br>• `Lifetime.Singleton`: one instance per **declaring** `LifetimeScope` (shared by child scopes).<br>• `Lifetime.Scoped`: one instance **per scope** (each child scope gets its own instance!).<br>• `Lifetime.Transient`: new instance on every resolve (not tracked for disposal unless scoped; avoid for `IDisposable` unless owner disposes it). | Confusing `Singleton` vs `Scoped` in parent scopes causes unexpected duplicate state in child scenes. |
| 6 | **Scene component registration (`RegisterComponentInHierarchy<T>`, `RegisterComponent(serializedField)`, `RegisterComponentOnNewPrefab`) vs `AutoInjectGameObjects`:**<br>• `RegisterComponent*` registers an existing/prefab `MonoBehaviour` **into the container** so other classes can depend on it (and injects it).<br>• `LifetimeScope.autoInjectGameObjects` injects a scene GameObject tree **without** registering its components as resolvable services. | Putting a component only in `autoInjectGameObjects` will fail if another class tries to inject `T`; calling `RegisterComponentInHierarchy<T>` fails if the object is inactive unless configured or serialized directly. |
| 7 | **Never inject `IObjectResolver` everywhere (Service Locator anti-pattern).** Inject concrete interfaces or `Func<TParam, TResult>` factories (`builder.RegisterFactory<...>`) instead; reserve `IObjectResolver` for spawners/factories that call `resolver.Instantiate(...)`. | Passing `IObjectResolver` hides true class dependencies and degrades testability. |
| 8 | **Keyed registrations (`WithKey(...)` + `[Key(...)]`):** Supported on `Register`, `RegisterInstance`, and Unity `RegisterComponent*` (`1.19.0` fixed `RegisterComponent` with `Keyed` throwing exceptions, `#842`). | Using untyped string keys without constants leads to runtime resolution misses. |
| 9 | **Enable and honor `VContainerSourceGenerator` for IL2CPP / mobile / WebGL builds.** Source generation eliminates runtime reflection/Expression compilation (`IL2CPP` friendly, zero JIT). Mark injected classes `public` (or ensure generator visibility) and use `[Inject]` explicitly when using private members or `[InjectIgnore]` to skip reflection/gen. (`1.19.0` made the incremental generator skip unchanged outputs and fixed duplicate type emission, `#852`/`#857`.) | Without source generation on IL2CPP, reflection-based injection slows startup and risks `ExecutionEngineException` if constructors are stripped by Managed Code Stripping. |
| 10 | **Do NOT call `LifetimeScope.Build()` multiple times or resolve services inside `Awake()` of a `MonoBehaviour` that relies on a scene `LifetimeScope` unless Script Execution Order guarantees `LifetimeScope` runs first** (`VContainer` sets `LifetimeScope` execution order to `-5000`, so `Awake` of standard scripts runs *after* `LifetimeScope.Awake`, **provided** `autoRun` is true and no script has order `< -5000`). | Scripts with custom negative execution order `< -5000` run `Awake()` before `[Inject]` has populated their fields, causing `NullReferenceException`. |

## Anti-Hallucination Pitfalls

- Do **not** hallucinate Zenject/Extenject APIs (`DiContainer`, `MonoInstaller`, `Container.Bind<T>().To<U>().AsSingle()`, `ProjectContext`) inside a VContainer project! VContainer uses `LifetimeScope`, `IContainerBuilder`, `builder.Register<U>(Lifetime.Singleton).As<T>()`, and `VContainerSettings.rootLifetimeScopePrefab`.
- Do **not** forget to add `VContainer` to your runtime `.asmdef` references.
- Do **not** register `ScriptableObject` assets with `Register<MySO>(...)` (which tries to `new` it!) — use `builder.RegisterInstance(mySoAsset)` instead.
- Do **not** forget that `IAsyncStartable.StartAsync(CancellationToken)` requires **UniTask** (`VCONTAINER_UNITASK_INTEGRATION`) or standard `Task` depending on project defines; `CancellationToken` cancels automatically when the `LifetimeScope` is destroyed.

## Routing to Other Modules

- Pure-C# class roles (Installer / Presenter / Service) → [script-roles](../script-roles/MODULE.md)
- Async entry points (`IAsyncStartable` + UniTask) → [unitask-design](../unitask-design/MODULE.md)
- Reactive `IDisposable` cleanup with R3 → [r3-design](../r3-design/MODULE.md)
- Unit testing injected pure-C# services → [testability](../testability/MODULE.md)
- Assembly definition boundaries → [asmdef](../asmdef/MODULE.md)
