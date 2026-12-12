# Skills, Core, Workflow, Services & Architecture Guide

Load this guide before editing `SkillsForUnity/Editor/Skills/**` or refactoring C# architecture.

## Directory layout & boundaries

- `Skills/Core/`: HTTP server (`SkillsHttpServer*.cs`), reflection router (`SkillRouter*.cs`), `UnitySkillAttribute.cs`, error/result helpers (`SkillErrorResponse.cs`, `SkillErrorCode.cs`, `SkillResultHelper.cs`), `SkillsLogger.cs` (single source of `Version`), mode/audit/confirmation/dry-run services, `AdvisoryRouter*.cs`, `ClientProcessResolver*.cs`, `EditorBackgroundKeepAlive*.cs`, `RegistryService.cs`, `GameObjectFinder*.cs`, `Validate.cs`, `SkillsCommon.cs`, `BatchExecutor.cs` + `BatchPersistence.cs`, `Localization.cs`, `SkillMisnomers*.cs`.
- `Skills/Workflow/`: `WorkflowManager*.cs`, `WorkflowStore.cs`, `WorkflowFileStore.cs`, `WorkflowModels.cs`, `WorkflowSkills.cs`.
- `Skills/Services/`: `SkillPlanningService*.cs` (`/plan` + `dryRun`), `SkillInstaller*.cs`, `AgentInstructionService.cs`, `UnityCliService*.cs`, `AsyncJobService*.cs`, `ConsoleLogHistoryService*.cs`, `EditorChangeTrackerService*.cs`, `VisualCaptureService*.cs`, `InputSimulationService.cs`, `SkillTelemetryService*.cs`, `SerializedPropertySkillUtility*.cs`, `PrefabAssetEditor*.cs`, `RenderPipelineSkillsCommon.cs`, reflection helpers (`ShaderGraph`, `Behavior`, `DOTween`, `XR`).
- `Skills/Modules/{Scene,Rendering,UI,Animation,Assets,Packages}/`: primary `*Skills.cs` facades and domain `partial` slices (`*Skills.<Area>.cs`).

### Architecture guardrails (`check_code_architecture.py`)

- **Hard line caps**: `UI` / `Core` / `Services` / `Workflow` / `Versioning` ≤ **800 lines**; Skill Facades (`Modules/**`) ≤ **1,000 lines**. Soft-cap warnings start at 450/500 lines. Keep `.github/code-size-baseline.json` empty (`{}`) — never add new baseline waivers.
- **4 structural guards**:
  - `VersioningBoundary`: only `Editor/Versioning/` may reference `LocalGitSync` or `GitCliRunner`.
  - `UiToSkillLayering`: `Editor/UI/` must not call `*Skills` facades directly (use shared Services like `RenderPipelineSkillsCommon`).
  - `PureMathIsolation`: `*Math.cs` helpers stay free of `UnityEditor` / `UIElements` / `SkillsLogger` couplings.
  - `EncodingTailGuard`: UTF-8 BOM + trailing `// Producer:Betsy` across production `.cs`.
- **Partial-class rule**: static fields with initializers, static constructors, and `[InitializeOnLoad]` stay in the primary file of each `partial` class so initialization order remains deterministic.
- **Code graph**: before editing a multi-file `partial` type or high-fan-in module, query slices, 1–2 hop impact, SCC cycles, and targeted EditMode `-testFilter` via `python3 .github/scripts/query_graph.py <TypeOrFile>` (also `--skill <name>`, `--depth 2`, `--hotspots`, `--cycles`, `--json`). After adding, splitting, or moving C# files, run `python3 .github/scripts/build_code_graph.py . --write` and verify with `--check`.

## Authoring REST Skills

```csharp
[UnitySkill("skill_name", "First sentence is for the AI; mention parameters.",
    Category = SkillCategory.GameObject, Operation = SkillOperation.Create, // combine with |
    Tags = new[] { "primitive" }, Outputs = new[] { "instanceId", "path" },
    TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium")]      // low/medium/high
public static object SkillName(string name, float x = 0f) { ... }
```

- **Metadata**: `name`, `description`, `Category`, `Operation` are required; fill `Tags`, `Outputs` (subset of actual return keys), `TracksWorkflow = true` on writers, and risk flags (`MutatesScene`, `MayTriggerReload`, `MayEnterPlayMode`, …) truthfully.
- **Permissions**: `Mode` defaults to `FullAuto`; declare `SemiAuto` only for pure reads with zero side effects. `Operation.Delete`, `MayEnterPlayMode`, `MayTriggerReload`, or `RiskLevel = "high"` auto-classify as `NeverInSemi`. Never write authorization logic inside a skill — gating, audit, allowlists and confirmation tokens are framework concerns.
- **Errors & validation**: return `SkillErrorResponse.Build(code, msg, ...)` for business errors (structured `errorCode` / `suggestedFixes` / `retryStrategy`); only unknown framework faults may throw. Validate inputs with `if (Validate.Required(x, "x") is object err) return err;`.
- **Undo & Workflow**: writers register Unity `Undo` and call `WorkflowManager.SnapshotXxx(...)` when `TracksWorkflow = true`. `SnapshotType` = `Modified` / `Created` / `Deleted` / `Moved` / `Setting`; settings restore via `WorkflowSettingRestorerRegistry`; file + `.meta` blobs are content-addressed (`fileHash`/`metaFileHash`, schemaVersion 5); cleanup never deletes referenced blobs; limit `0` = unlimited.
- **Batching**: prefer resource actions + `POST /skills/batch`; when a skill implements internal batching, use `BatchExecutor.Execute<TItem>(items, perItem, idFn)`.
- **Module docs & misnomers**:
  - New module = `SkillCategory` entry + `XxxSkills.cs` + `unity-skills~/skills/<module>/MODULE.md` (no frontmatter; never name it `SKILL.md`), then run `/skillcheck`.
  - Register multi-skill workflow rules in `SkillModuleDocs` only when parameters, descriptions, or error responses cannot carry them.
  - Register commonly invented/retired wrong names in `SkillMisnomers` (`SkillMisnomers.TablePart1.cs` / `TablePart2.cs` using `map["old"] = ("skill", "action");`). Keys must not be registered skills; values must be valid skills/actions (`SkillMisnomersTests`).

## Optional packages & render pipelines

- Optional-package modules (ProBuilder, XR, Netcode, YooAsset, DOTween, PrimeTween, Behavior, HybridCLR, Addressables, QFramework) detect presence and return `MISSING_PACKAGE` when absent.
- URP-family modules (Volume / PostProcess / Decal / URP) compile to same-named `NoURP()` stubs when `com.unity.render-pipelines.universal` is missing.
- **QFramework** has no UPM package: detect via reflected anchor type and never declare `RequiresPackages`.
- Package code requiring a built-in Unity module (e.g. NGO `NetworkRigidbody2D` needs `physics2d`) must mirror the package's `COM_UNITY_MODULES_*` `versionDefines`, or projects without that module fail to compile the entire package.

## Shared helpers — do not reimplement

| Need | Use | Avoid |
|---|---|---|
| Find GameObject | `GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId)`; every `instanceId` / `xInstanceId` param or batch field needs its `entityId` / `xEntityId` twin (`EntityIdCoverageGuardTests`) | `GameObject.Find` |
| Validate params | `Validate.Required` / `Validate.RequiredJsonArray` | hand-written if-chains |
| Batch execution | `BatchExecutor.Execute<T>` | manual loops |
| JSON | `SkillsCommon.JsonSettings` (Newtonsoft) | `JsonUtility`, ad-hoc settings |
| Optional packages | `XxxReflectionHelper.cs` + `DOTweenPresenceDetector` pattern | direct optional type refs |
| Async jobs | `AsyncJobService` / `BatchJobService` | custom `Task` / `Thread` |
| Scene-wide query | `FindHelper.FindAll<T>()` | `FindObjectsOfType` |
| Rewrite `Library/UnitySkills` state | `LibraryStateFile.Write` / `WriteAllText` (temp + rename) / `AppendLines` | `File.WriteAllText` over live file |
