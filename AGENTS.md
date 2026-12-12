# UnitySkills — instructions for AI agents developing this repo

Audience: agents editing this repository. Agents *calling* the REST API read `SkillsForUnity/unity-skills~/SKILL.md` instead — that file is the shipped protocol doc (8,192-byte hard cap; new content goes under `references/`) and the authoritative description of operating modes, permission endpoints, batch/diff semantics and observability. Read it before touching anything the client sees.

| Field | Value |
|------|----|
| Version | 3.5.0 |
| Stack | C# Unity Editor plugin (UPM `com.besty.unity-skills`) + Python client |
| Unity | 2022.3+, verified on 6000.x |
| License | MIT |

## Architecture

`AI agent → unity_skills.py → HTTP localhost:8090-8100 → SkillsHttpServer (producer-consumer) → SkillRouter (reflects [UnitySkill]) → 62 *Skills.cs / 58 SkillCategory / 71 skills`. `WorkflowManager` = persistent undo/rollback, `RegistryService` = multi-instance discovery. 62 vs 58: `BatchSkills.cs`, `DiagnoseSkills.cs`, `RenderDebugSkills.cs` and `UiRuntimeSkills.cs` share existing categories. The per-category table lives in `README.md`. Use `/skillcheck` to sync counts.

- **Threading (hard rule)**: the HTTP thread only enqueues; the Unity main thread drains the queue from `EditorApplication.update`. Zero `UnityEngine.*`/`UnityEditor.*` calls off the main thread.
- **GET `/health` and GET `/jobs/{id}`** serve lock-free immutable snapshots (`HealthSnapshot` / `ImmutableJobSnapshot` + `WaitSnapshotChange`) directly from the HTTP thread without entering the main-thread queue (`?live=1` forces a main-thread read). All mutating / live-query requests go through the main-thread queue (≤20 per tick).
- **No auth + wildcard CORS is intentional** (loopback bind is the accepted boundary). Do not report "add auth / tighten CORS / validate Origin" as a security finding.
- Optional-package modules (ProBuilder, XR, Netcode, YooAsset, DOTween, PrimeTween, Behavior, HybridCLR, Addressables, QFramework) detect their dependency and return `MISSING_PACKAGE`; URP-family modules (Volume/PostProcess/Decal/URP) compile to same-named `NoURP()` stubs without `com.unity.render-pipelines.universal`. QFramework has no UPM package, so detection is by reflected anchor type and it must not declare `RequiresPackages`.
- Optional-package behavior is tested for real in `Tests/Editor/OptionalPackages/`: one fixture per module on `OptionalPackageTestBase` (skills called by name, state read back by reflection, fixture ignored when the probe skill's package is missing), with per-module floors of passed tests in `.github/optional-package-floors.json`; a new optional module adds a fixture and a floor. Package code that needs a built-in module (NGO's `NetworkRigidbody2D` needs physics2d) mirrors the package's `COM_UNITY_MODULES_*` versionDefines, or a project without that module fails to compile the whole package.
- 39 advisory modules under `unity-skills~/skills/` are documentation only: no REST skills, no C# stub, ever.

Key files (`SkillsForUnity/Editor/`):
- `Skills/` (organized into 4 subdirectories; every production `.cs` obeys tiered line caps enforced by `.github/scripts/check_code_architecture.py` and indexed in `docs/architecture-graph.md` & `docs/code-graph.json`):
  - `Skills/Core/`: `SkillsHttpServer*.cs`, `SkillRouter*.cs`, `UnitySkillAttribute.cs`, `SkillErrorResponse.cs` + `SkillErrorCode.cs` + `SkillResultHelper.cs`, `SkillsLogger.cs` (single source of `Version`), `SkillsModeManager*.cs`, `SkillsAuditLog.cs`, `ConfirmationTokenService.cs`, `DryRunPolicyService.cs`, `AdvisoryRouter*.cs`, `ClientProcessResolver*.cs`, `EditorBackgroundKeepAlive*.cs`, `RegistryService.cs`, `GameObjectFinder*.cs`, `Validate.cs`, `SkillsCommon.cs`, `BatchExecutor.cs` + `BatchPersistence.cs`, `Localization.cs`, `SkillMisnomers*.cs`.
  - `Skills/Workflow/`: `WorkflowManager*.cs`, `WorkflowStore*.cs`, `WorkflowFileStore.cs`, `WorkflowModels.cs`, `WorkflowSkills.cs`.
  - `Skills/Services/`: `SkillPlanningService*.cs` (/plan + dryRun engine), `SkillInstaller*.cs`, `AgentInstructionService.cs`, `UnityCliService*.cs`, `AsyncJobService*.cs`, `ConsoleLogHistoryService*.cs`, `EditorChangeTrackerService*.cs`, `VisualCaptureService*.cs`, `InputSimulationService.cs`, `SkillTelemetryService*.cs`, `SerializedPropertySkillUtility*.cs`, `PrefabAssetEditor*.cs`, `RenderPipelineSkillsCommon.cs`, `ShaderGraphReflectionHelper*.cs`, `BehaviorReflectionHelper*.cs`, `DOTweenReflectionHelper.cs`, `XRReflectionHelper.cs`.
  - `Skills/Modules/{Scene,Rendering,UI,Animation,Assets,Packages}/`: `*Skills.cs` ×62 primary facades (and domain `partial` slices `*Skills.<Area>.cs`). Static fields with initializers, static constructors, and `[InitializeOnLoad]` stay in the primary file of each partial class.
- `Locales/{en,zh-CN,ru}.json`: all UI strings.
- `Versioning/`: self-update (`LocalGitSync*.cs`, `LocalSelfUpdateService*.cs`, `GitCliRunner.cs`). Only files here may name `LocalGitSync` / `GitCliRunner`; the UI uses `LocalSelfUpdateService` (`Check` / `Start`, `ShortSha`, `MaxListedEntries`, the `LocalUpdate*` result types), enforced by `SelfUpdateBoundaryTests` and `check_code_architecture.py`.
- `UI/`: `UnitySkillsWindow.{cs,uxml,uss}`, `UnitySkillsAuditWindow.cs`, `Controllers/*.cs` (including `TokenSliderCodexMath.cs` pure math module), `Tabs/*.uxml`, `EditorUiScheduler.cs`, `ShortcutActions.cs`, `UISkillsFontIncrementalUpdater.cs`, `AuditLogWindow`, `AllowlistPickerWindow`, `UnityCliWindow`.
- `SkillsForUnity/unity-skills~/`: shipped template — `SKILL.md` (≤8,192 B, `description` ≤250 chars), `agents/openai.yaml`, `scripts/unity_skills.py`, `skills/` (95 module docs: 56 REST + 39 advisory), `references/` (protocol docs, `windows.md` PowerShell / Git Bash guide).

## Rules

### Editor UI — UI Toolkit only
- No IMGUI (`OnGUI`, `EditorGUILayout`, `GUILayout`, `OnInspectorGUI`). New UI = `.cs + .uxml + .uss` in `Editor/UI/`, loaded via `Packages/com.besty.unity-skills/Editor/UI/...` path constants; in `CreateGUI()` add the USS then `CloneTree`; query nodes with `rootVisualElement.Q<T>("name")`.
- Periodic refresh only via `EditorUiScheduler.RepeatSafe(element, ms, body)`. Never bare `schedule.Execute().Every()` mutating the tree (issue #44: throws during repaint and loops) and never `EditorApplication.update` polling. Expensive data refreshes on tab activation / button / value change, not on the tick.
- One controller per UXML subtree: `XxxController(VisualElement root, EditorWindow owner)`; the window only assembles. New tab = `Tabs/X.uxml` (+ `.meta` with fresh GUID) + `Controllers/XTabController.cs` + one `MainTabDefinition` appended to `UnitySkillsWindow.MainTabs`. Copy `HistoryTabController`, the smallest complete example.
- `[MenuItem("Window/UnitySkills")]` is a leaf and must stay the only item under that prefix (Unity swallows a leaf that coexists with a submenu). Secondary panels open via in-panel buttons + shortcuts only.
- Shortcuts: a `[Shortcut]` static method in `Editor/UI/ShortcutActions.cs` plus a `Commands` entry; unbound by default; bindings live in ShortcutManager, not EditorPrefs.
- Styling only via USS classes and `var(--color-*)` tokens from `UnitySkillsWindow.uss` `:root` (add a `.unity-theme-light` value for every new color). Visibility via `UiVisibility.SetVisible(element, bool)`, never `style.display` or inline `display:none` in UXML. Inline styles only for runtime-computed values (font asset, viewport-derived width, data-driven flexGrow, loaded textures).
- No emoji icons (Unity 2022 editor font cannot render them); use USS geometry or `UISkillsEditorIcons`.
- Settled topbar decisions (2026-09-06), not regressions: status dot visible at every width; settings gear pinned top-right; narrow-mode bulb is vector geometry.

### Skills
```csharp
[UnitySkill("skill_name", "First sentence is for the AI; mention parameters.",
    Category = SkillCategory.GameObject, Operation = SkillOperation.Create, // combine with |
    Tags = new[] { "primitive" }, Outputs = new[] { "instanceId", "path" },
    TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium")]      // low/medium/high
public static object SkillName(string name, float x = 0f) { ... }
```
- Required: name, description, `Category`, `Operation`. Strongly recommended: `Tags`, `Outputs`; `TracksWorkflow=true` on writers; risk flags (`MutatesScene`, `MayTriggerReload`, `MayEnterPlayMode`, …) filled truthfully — `Outputs` must be a subset of what the method actually returns.
- `Mode` defaults to `FullAuto`; declare `SemiAuto` only for pure reads with zero side effects. `Operation.Delete`, `MayEnterPlayMode`, `MayTriggerReload`, or `RiskLevel="high"` auto-classify as NeverInSemi. Permission gating, audit, allowlists and confirmation tokens are framework concerns driven by metadata — never write authorization logic inside a skill.
- Business errors return `SkillErrorResponse.Build(code, msg, ...)` (structured `errorCode` / `suggestedFixes` / `retryStrategy`); only unknown framework errors may throw.
- Validation: `if (Validate.Required(x, "x") is object err) return err;`.
- Writers register Undo and call `WorkflowManager.SnapshotXxx(...)` when `TracksWorkflow=true`. `SnapshotType` = Modified/Created/Deleted/Moved/Setting; settings restore through `WorkflowSettingRestorerRegistry`; file + `.meta` are content-addressed (`fileHash`/`metaFileHash`, schemaVersion 5); cleanup never deletes referenced blobs; limit `0` = unlimited.
- Provide `xxx` and `xxx_batch` pairs; batch uses `BatchExecutor.Execute<TItem>(items, perItem, idFn)`.
- New module: `SkillCategory` enum entry + `XxxSkills.cs` + `unity-skills~/skills/<module>/MODULE.md` (no frontmatter; never name a file `SKILL.md` under `unity-skills~/skills/`, since discovery scanners register every `SKILL.md` as its own skill and `check_skill_frontmatter.py` enforces it); reflection discovers the methods. Run `/skillcheck` afterwards.
- Never write a regression test whose failure mode installs a package, compiles scripts or enters Play Mode: a regressed guard would change the project running the test (round6: a red run of a `package_install_cinemachine` guard installed Cinemachine into the dev project). Test such guards through an internal seam, or not at all.
- Gate version-specific tests with `#if UNITY_6000_4_OR_NEWER` or `Assert.Ignore`, never `Assume`: an Inconclusive result makes the command-line test run exit non-zero, so CI fails with no failed test.
- When a module doc holds multi-skill workflow rules that no parameter, description or error response can carry, register its category in `SkillModuleDocs`; v2 schema entries then carry `doc`. Do not register rules that belong in `[SkillParam]`, the description or an error response.
- Wrong names agents commonly invent that edit distance cannot map to the right skill are registered in `SkillMisnomers`; `SKILL_NOT_FOUND` lists the right skill first. Keys must not be registered skills; values must be.

### Shared helpers — do not reimplement
| Need | Use | Not |
|------|-----|-----|
| Find GameObject | `GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId)`; every `instanceId` / `xInstanceId` parameter or batch-item field has its `entityId` / `xEntityId` twin (`EntityIdCoverageGuardTests`) | `GameObject.Find` |
| Validate params | `Validate.Required` / `Validate.RequiredJsonArray` | hand-written if-chains |
| Batch | `BatchExecutor.Execute<T>` | manual loops |
| JSON | `SkillsCommon.JsonSettings` (Newtonsoft) | `JsonUtility`, ad-hoc settings |
| Optional packages | `XxxReflectionHelper.cs` + `DOTweenPresenceDetector` pattern | direct type references |
| Async | `AsyncJobService` / `BatchJobService` | own Task/Thread |
| Scene-wide find | `FindHelper.FindAll<T>()` | `FindObjectsOfType` |
| Periodic UI | `EditorUiScheduler.RepeatSafe` | bare scheduler / `EditorApplication.update` |
| Rewrite a `Library/UnitySkills` state file | `LibraryStateFile.Write` / `WriteAllText` (temp file + rename) / `AppendLines` | `File.WriteAllText` / `WriteAllLines` over the live file |

### Constants, logging, prefs, compatibility
- Version comes only from `SkillsLogger.Version`; never hardcode a version literal. Bump versions only through `/updateversion`.
- Log only via `SkillsLogger.{Log,LogWarning,LogError,LogVerbose,LogAgent}` with `PREFIX_*` colors; never `Debug.Log*`.
- Startup policy (owner decision): a normal editor launch / domain reload prints exactly one Info line. New startup diagnostics are Verbose; a startup Warning must correspond to a real failed action (e.g. port fallback), never a pre-emptive scan.
- EditorPrefs keys are prefixed `UnitySkills_`.
- Every editor entry point (`[InitializeOnLoad]` static constructor, `[InitializeOnLoadMethod]`, `AssetPostprocessor` callback) starts with `if (ImportWorkerGate.IsWorkerProcess) return;` (RegistryService computes its pure identity fields first). Unity's AssetImportWorker processes load the editor assemblies and share `Library/`: ungated, they read state files mid-rewrite, append to our JSONL logs under their own seq counters, save stale job tables, resume jobs, and write prefs, manifests and defines. `ImportWorkerGateTests` scans for entry points; one that must run in a worker goes on its allowlist with the reason. Gated workers stay silent (startup-log policy).
- Wrap Unity 6 APIs in `#if UNITY_6000_0_OR_NEWER` / `#else` (see `FindHelper`); prefer 2022.2+ non-obsolete events. Namespaces: `UnitySkills` for features, `UnitySkills.Internal` for helpers.

### Localization and font atlas
- All UI text lives in `Editor/Locales/{en,zh-CN,ru}.json`, read via `SkillsLocalization.Get(key[, args])`. No string dictionaries or UI literals in `.cs`. The three JSON files must have identical key sets.
- Every non-ASCII character in `Editor/UI/**`, `Editor/Skills/Core/Localization.cs` and `Editor/Locales/*.json` must already exist in the `UnitySkillsCN-UI.asset` atlas (`UISkillsFontTests` enforces it; the scanner reads raw text, so comments count). Check the atlas before adding CJK; in tooling use `\uXXXX` escapes.
- Never run `UISkillsFontAssetBaker.Bake` (bundled TTF has no Cyrillic, atlas does; bake always fails). Add glyphs only with `UISkillsFontIncrementalUpdater.AddMissingGlyphs(string)` from a throwaway MenuItem via `editor_execute_menu`, then delete the scaffold. Verify afterwards: added set == intended, nothing removed, character count == glyph count, no glyph index shared by two characters, `UISkillsFont.IsPersistentAndComplete()` true.
- Russian copy must avoid uppercase U+0426 U+0427 U+0428 U+0429 U+042A U+042C and U+0401; reword instead.

### Comments, encoding, file tail
- Source comments are English. Chinese only when quoting UI copy, an upstream message, or a localization key, inside quotes. Chinese inside string literals is product output — leave it.
- `.cs` / `.py` are UTF-8 with BOM, code starting right after it (except the shipped `unity-skills~/scripts/unity_skills.py`, which starts with its shebang). `.md` / `.uxml` / `.uss` / `.meta` have no BOM.
- A new `.meta` is a byte copy of a sibling's (Unity's full importer form, trailing spaces and final newline included) with a fresh uuid4 GUID: Unity 2022 rewrites a hand-written two-line `.meta` on first import, which dirties git-clone installs and makes the local self-update refuse.
- Every script ends with a blank line then `// Producer:Betsy` (`# Producer:Betsy` in Python) and a newline.

## Workflow and commands
Maintainer workflows are project skills under `.claude/skills/<name>/SKILL.md`, with complete Antigravity/Codex mirrors under `.agents/skills/<name>/SKILL.md`. Edit the `.claude` source, then run `python3 .github/scripts/sync_project_skills.py . --write`; the default check mode and CI reject missing or stale mirrors. Agents without skill invocation read the `.claude` file and follow it.
- `/skillcheck` (`.claude/skills/skillcheck/SKILL.md`) — C# ↔ `skills/*/MODULE.md` consistency audit driven by `.github/scripts/skill_inventory.py`, plus skill-count sync (`--sync-counts`) across `AGENTS.md` and README×2 (the root `SKILL.md` carries no counts). Run after adding, renaming or removing any skill.
- `/metacheck` (`.claude/skills/metacheck/SKILL.md`) — `.meta` GUID audit; run after adding assets or `.meta` files.
- `/updateversion <MAJOR.MINOR.PATCH>` (`.claude/skills/updateversion/SKILL.md`) — bumps the declared version anchors (plus `.github/SECURITY.md` supported-versions table on minor/major bumps) and writes the CHANGELOG entry; verifies with `.github/scripts/check_project_version.py`. Never search-and-replace version numbers globally.
- `/release [version]` (`.claude/skills/release/SKILL.md`) — candidate matrix → beta/main sync → tag → stable GitHub Release. Develop on `beta`; `main` is linear, no merge commits. `beta` and `main` run parallel: Star History chart commits land on `main` only, never sync them into `beta`; `/release` drops them when it moves `main`. Never move or re-publish a released tag: users install by `#vX.Y.Z`, so fix forward with a new number.
- Domain reload makes the REST server briefly unreachable (503/504 with diagnostics); clients retrying is expected. Do not modify the server to hide it.
