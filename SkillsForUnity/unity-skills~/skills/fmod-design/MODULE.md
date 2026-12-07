# FMOD for Unity - Design Rules

<!-- version-anchor: pkg=com.fmod.unity ver=2.03.0 source=manual note=fmod-portal -->

**Version scope:** **FMOD for Unity `2.02` & `2.03`** (2.03 sets minimum Unity to `2021.3 LTS` and adds configurable Path/GUID Event Linkage; no breaking scripting changes from `2.02` to `2.03`, whereas **`2.01 -> 2.02` replaced `[EventRef] string` with `EventReference`**).

Advisory module. UnitySkills intentionally provides **no** FMOD Bank/Studio binary authoring REST skills; integrate FMOD via `FMODUnity` and `FMOD.Studio` C# APIs.

## When to use

Load before writing or reviewing any of:
- Playing one-shot SFX (`RuntimeManager.PlayOneShot` / `PlayOneShotAttached`)
- Managing looping, parameterized, or interactive audio via `FMOD.Studio.EventInstance`
- Declaring Inspector-serialized FMOD event fields (`FMODUnity.EventReference`) or `StudioEventEmitter`
- Loading/unloading FMOD Banks asynchronously (`RuntimeManager.LoadBank` / `HasBankLoaded`)
- Binding 3D spatial attributes (`AttachInstanceToGameObject`, `To3DAttributes`) or modifying Buses / VCAs / Snapshots / Global Parameters

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **NEVER fall back to Unity's `AudioSource.PlayOneShot` / `AudioClip` when FMOD is installed** (and remove/disable Unity's built-in `AudioListener` in favor of `StudioListener` on the main camera/player). | Mixing Unity Audio and FMOD causes duplicate audio devices, broken volume buses/mixers, and double DSP/memory overhead (and breaks platform certification on consoles). |
| 2 | **Always declare event fields with `FMODUnity.EventReference`, NEVER the removed/obsolete `[FMODUnity.EventRef] string` attribute from FMOD ≤ 2.01.** Check `!eventRef.IsNull` before calling `RuntimeManager.CreateInstance(eventRef)` or `PlayOneShot(eventRef)`. | `[EventRef]` broke in FMOD 2.02+; string paths silently break whenever an audio designer renames or moves an event in FMOD Studio (whereas `EventReference` tracks both GUID and Path; 2.03 lets teams choose Path or GUID linkage). |
| 3 | **Every `FMOD.Studio.EventInstance` you create MUST be cleaned up with `stop(...)` + `release()`!**<br>• **Fire-and-forget parameterized event:** `inst.start(); inst.release();` (FMOD keeps playing until the event ends, then frees native memory automatically).<br>• **Managed/looping event:** call `inst.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT); inst.release();` in `OnDisable`/`OnDestroy` (and guard with `inst.isValid()`). | Unreleased `EventInstance` handles leak native C++ FMOD Studio voices until channel starvation silences the entire game. |
| 4 | **Prefer `RuntimeManager.PlayOneShot(eventRef, worldPos)` or `PlayOneShotAttached(eventRef, gameObject)` for simple non-looping SFX.** | Automatically creates, positions, starts, and releases the `EventInstance` in one call — zero handle-leak risk. Never use `PlayOneShot` for looping sounds (you have no handle to stop them!). |
| 5 | **Always set 3D attributes for spatialized `EventInstance`s BEFORE `start()`** via `inst.set3DAttributes(RuntimeUtils.To3DAttributes(transform))` (or `RuntimeManager.AttachInstanceToGameObject(inst, gameObject)` / `(inst, transform, rb)` for moving objects). | Calling `start()` before setting 3D attributes starts the first audio frame at world origin `(0,0,0)`, causing audible volume pops or distance-attenuation culling! |
| 6 | **Never call `setParameterByName` with wrong scope — distinguish local vs global parameters:**<br>• Local event parameter: `inst.setParameterByName("Intensity", value)`<br>• Global parameter: `RuntimeManager.StudioSystem.setParameterByName("CombatState", value)` (or labeled `setParameterByNameWithLabel`).<br>• Cache `PARAMETER_DESCRIPTION` / `PARAMETER_ID` for per-frame updates (`setParameterByID`) to avoid repeated string marshaling. | Calling `inst.setParameterByName` on a global parameter (or vice versa) returns `FMOD.RESULT.ERR_EVENT_NOTFOUND` and silently does nothing if you ignore `RESULT`. |
| 7 | **Check `FMOD.RESULT` on critical calls** (`CreateInstance`, `getBus`, `getVCA`, `setParameterByName`, `LoadBank`) — FMOD's low-level `FMOD.Studio` API returns `FMOD.RESULT` error codes instead of throwing C# exceptions (while `RuntimeManager` helpers may throw `EventNotFoundException` / `BankLoadException`). | Ignoring `FMOD.RESULT != FMOD.RESULT.OK` hides typos in parameter/bus/VCA paths. |
| 8 | **Handle asynchronous Bank loading properly (`RuntimeManager.LoadBank(bankName, loadSamples)` + `RuntimeManager.HasBankLoaded(bankName)` / `RuntimeManager.HaveAllBanksLoaded`).** On **WebGL / HTML5** and when using Addressables / AssetBundles (`LoadBank(TextAsset)`), banks **cannot** load synchronously before the first frame — wait for `HasBankLoaded` before playing events! | Triggering `CreateInstance` / `PlayOneShot` before `Master.strings` and the target bank finish loading throws `EventNotFoundException` or plays silence. |
| 9 | **Keep `StudioListener` attached to the active listener (Camera or Player Avatar — with optional Attenuation Object for third-person cameras), and avoid multiple unintended listeners.** | Missing `StudioListener` breaks 3D panning/attenuation; forgotten duplicate listeners across additive scenes skew spatial mix. |
| 10 | **Pausing & Scene Transitions:** Pause gameplay SFX via a dedicated FMOD **Bus** (`RuntimeManager.GetBus("bus:/SFX").setPaused(true)`) or a Pause **Snapshot** (`CreateInstance(pauseSnapshotRef)` -> `start()`), NOT by iterating individual `EventInstance`s or relying solely on `Time.timeScale = 0` (FMOD does not pause automatically when `Time.timeScale == 0`!). | `Time.timeScale = 0` leaves FMOD music/loops playing unless explicitly paused via Bus/Snapshot or `StudioEventEmitter` / `EventInstance.setPaused`. |

## Canonical Managed EventInstance Pattern

```csharp
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

public sealed class EngineAudio : MonoBehaviour
{
    [SerializeField] private EventReference engineLoop;
    private EventInstance _instance;

    private void OnEnable()
    {
        if (engineLoop.IsNull) return;
        _instance = RuntimeManager.CreateInstance(engineLoop);
        RuntimeManager.AttachInstanceToGameObject(_instance, gameObject);
        _instance.start();
    }

    public void SetRpm(float rpm)
    {
        if (_instance.isValid()) _instance.setParameterByName("RPM", rpm);
    }

    private void OnDisable()
    {
        if (!_instance.isValid()) return;
        _instance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        _instance.release();
        _instance.clearHandle();
    }
}
```

## Anti-Hallucination Pitfalls

- Do **not** write `[FMODUnity.EventRef] public string soundPath;` (obsolete since 2.02; use `EventReference`; run **FMOD -> Update Event References** to migrate legacy assets).
- Do **not** call `RuntimeManager.AttachInstanceToGameObject(inst, transform, rb)` without `using FMODUnity;` or forget `RuntimeManager.DetachInstanceFromGameObject(inst)` if reusing an instance across pooled objects.
- Do **not** forget to add `FMODUnity` (and `FMODUnityResonance` if using Resonance Audio) to your runtime `.asmdef` references.
- Do **not** expect `EventInstance.release()` alone to silence a looping sound immediately — always call `stop(...)` first.

## Routing to Other Modules

- Async bank preloading with Addressables / YooAsset → [addressables-design](../addressables-design/MODULE.md) / [yooasset-design](../yooasset-design/MODULE.md)
- Assembly definition references (`FMODUnity`) → [asmdef](../asmdef/MODULE.md)
- Scene audio service ownership & pooling → [architecture](../architecture/MODULE.md) / [patterns](../patterns/MODULE.md)
