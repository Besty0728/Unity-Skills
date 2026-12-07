# Unity Input System - Design Rules

<!-- version-anchor: pkg=com.unity.inputsystem ver=1.20.2 source=unity-registry -->

**Version scope:** `com.unity.inputsystem` **`1.20.2`** (2026-12-03, **requires Unity 6000.0+**) and **`1.7.0` – `1.19.0`** (Unity **2022.3 LTS** caps at **`1.19.0`**, 2026-02-24).

Advisory module. Always verify the installed `com.unity.inputsystem` version and Unity Editor version in `Packages/manifest.json` / `ProjectSettings/ProjectVersion.txt` before using 1.20.x-only features.

## When to use

Load before writing or reviewing any of:
- `.inputactions` assets, generated C# wrapper classes, or `InputActionReference` / `InputActionProperty` fields
- `PlayerInput` component setup, multiplayer `PlayerInputManager`, and notification behaviors
- Action callback phases (`started`, `performed`, `canceled`) and Interactions (`Hold`, `Tap`, `MultiTap`, `SlowTap`, `Press`)
- UI `EventSystem` integration (`InputSystemUIInputModule` vs legacy `StandaloneInputModule`)
- Rebinding (`PerformInteractiveRebinding`), control schemes, device hot-plugging, or Play Mode without Domain Reload

## Version Split (Unity 2022.3 LTS vs Unity 6)

| Version Range | Min Unity | Notable Capabilities & Changes |
|---------------|-----------|--------------------------------|
| `1.7.0` – `1.14.x` | 2021.3 / 2022.3 | Stable LTS baseline: `.inputactions` C# codegen, `PlayerInput`, `InputSystemUIInputModule`, `PerformInteractiveRebinding` |
| `1.16.0` – `1.19.0` | **2022.3 LTS** | Final minor line supporting Unity 2022.3 LTS (`1.19.0`, 2026-02-24) |
| **`1.20.0` – `1.20.2`** | **Unity 6000.0+** | Official **Fast Enter Play Mode (Domain Reload disabled)** support, reworked input consumption, dedicated focus events, improved Input Actions window unsaved-changes/VCS handling (`1.20.1`/`1.20.2`), Device Simulator touch fix |

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **Never write legacy `UnityEngine.Input.GetKey / GetAxis / mousePosition` when Active Input Handling is set to *Input System Package (New)*.** | Throws `InvalidOperationException` at runtime on every frame. Use `InputAction` (preferred) or `Keyboard.current` / `Mouse.current` / `Gamepad.current` (always null-checked!). |
| 2 | **Generated `.inputactions` C# wrapper classes MUST follow `Enable()` -> `Disable()` -> `Dispose()`.** Call `Enable()` in `OnEnable`, unsubscribe callbacks + `Disable()` in `OnDisable`, and **`Dispose()` in `OnDestroy`** (same for manually constructed `InputAction` / `InputActionMap` instances). | Skipping `Dispose()` leaks unmanaged/internal InputSystem state and keeps stale callbacks firing across scene loads and Play Mode restarts (especially with Domain Reload disabled). |
| 3 | **Prefer `InputActionReference` (serialized reference to a shared `.inputactions` asset) or a single central Input Reader ScriptableObject** over instantiating duplicate generated C# classes on every enemy/UI script. | Duplicate wrapper instances do not share runtime rebinding overrides unless you manually sync `SaveBindingOverridesAsJson()` / `LoadBindingOverridesFromJson()`. |
| 4 | **Know `PlayerInput`'s 4 Notification Behaviors — never mix callback signatures across modes:**<br>• `SendMessages` / `BroadcastMessages`: calls `void On<ActionName>(InputValue value)` via reflection (avoid in hot paths).<br>• `InvokeUnityEvents`: binds `void Handler(InputAction.CallbackContext ctx)` in Inspector (`UnityEvent`).<br>• **`InvokeCSharpEvents` (recommended for code):** subscribe `playerInput.onActionTriggered` or direct `playerInput.actions["Move"].performed += ...`. | Writing `OnMove(InputAction.CallbackContext ctx)` while `PlayerInput` is in `SendMessages` mode silently passes wrong type or fails to bind. |
| 5 | **Check callback phases (`started`, `performed`, `canceled`) carefully — do not read `ctx.ReadValue<T>()` blindly on all three:**<br>• `started`: press/interaction began (e.g., `Hold` started — **not yet completed!**).<br>• `performed`: action actually triggered (for `Value` actions like `Move`, fires on every value change; for `Hold`, fires once hold duration completes).<br>• `canceled`: button released or interaction aborted (`Move` returns `Vector2.zero` here!). | Treating `started` as a completed `Hold`, or forgetting to listen to `canceled` for continuous `Vector2` movement, causes sticky velocity or premature triggers. |
| 6 | **Button polling vs events:** For continuous movement, read `moveAction.ReadValue<Vector2>()` in `Update()` (or cache in `performed` + zero in `canceled`). For one-frame button edges in `Update()`, use `action.WasPressedThisFrame()` / `WasReleasedThisFrame()` / `IsPressed()` — **never** `triggered` when distinguishing press vs hold vs release. | `action.triggered` is true on any `performed` transition (including `PressAndRelease` release) and is easy to misread. |
| 7 | **UI `EventSystem` MUST use `InputSystemUIInputModule`, never `StandaloneInputModule`.** When an `EventSystem` has `StandaloneInputModule` under Input System Only, all uGUI clicks stop working. Assign the `UI` action map (`Navigate`, `Submit`, `Cancel`, `Point`, `Click`, `ScrollWheel`, `MiddleClick`, `RightClick`). | Leaving `StandaloneInputModule` causes `InvalidOperationException` and dead UI buttons. |
| 8 | **Action Map switching (`Gameplay` vs `UI`):** Disable `Gameplay` map and enable `UI` map when opening modal menus (or call `playerInput.SwitchCurrentActionMap("UI")`), and **never disable the shared `UI` map** if `InputSystemUIInputModule` shares the same `InputActionAsset` instance without cloning. | Disabling a shared asset's `UI` map locks the user out of pause menus. |
| 9 | **Always null-check `Keyboard.current`, `Mouse.current`, `Gamepad.current`, `Touchscreen.current`.** | On consoles, mobile, or headless/CI runs, one or more devices are `null`; unguarded `Gamepad.current.buttonSouth` throws `NullReferenceException`. |
| 10 | **Runtime rebinding (`PerformInteractiveRebinding`) MUST disable the target action first, dispose the `RebindingOperation` in `OnComplete` AND `OnCancel`, and re-enable the action.** Persist overrides via `asset.SaveBindingOverridesAsJson()`. | Calling `PerformInteractiveRebinding()` on an enabled action throws `InvalidOperationException`; leaking the operation leaks native memory. |

## Anti-Hallucination Pitfalls

- Do **not** forget to add `Unity.InputSystem` to your runtime `.asmdef` references.
- Do **not** attach `+=` lambda closures directly to `action.performed` if you need to unsubscribe in `OnDisable` — store a named method delegate (`action.performed -= OnJump;`).
- Do **not** edit the auto-generated `.cs` file produced by `.inputactions` "Generate C# Class" — Unity overwrites it on every asset change. Wrap it in a separate Input Reader class instead.
- Do **not** use `InputSystem.QueueStateEvent` / `InputSystem.AddDevice` in production gameplay scripts; virtual devices belong strictly in PlayMode tests or test harnesses and must be removed with `InputSystem.RemoveDevice` in teardown.

## Routing to Other Modules

- UI Toolkit World Space / Panel input setup → [uitoolkit-design](../uitoolkit-design/MODULE.md)
- Cinemachine 3.x `CinemachineInputAxisController` → [cinemachine-design](../cinemachine-design/MODULE.md)
- PlayMode testability & input seams → [testability](../testability/MODULE.md)
- Assembly definition setup → [asmdef](../asmdef/MODULE.md)
