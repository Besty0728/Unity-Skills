### qframework

Exact request schemas are available through `GET /skills/schema?names=qframework&wire=v2`. Each action is sent to `POST /skill/qframework` in the JSON body.

#### codegen_layer

Generate architecture-layer code to disk through `CreatePreview` and `Generate`. Refuses to overwrite an existing file at the target path.

Same parameters as `qframework:preview_code` (`codeType`, `inputName`, `namespaceName` and `outputRoot` required; `generateInterface` optional, default false).

**Returns:** `success`, `error`, `assetPath`, `codeType`, `className`. Failures also add `hint`: the same upstream-validation note as the preview when `CreatePreview` rejects the input, or a fixed note that QFramework's file-exists error means it refused to overwrite existing code.

Refused under Approval and Auto (`MayTriggerReload`): Bypass or allowlist only.

#### codegen_batch

Generate several architecture-layer code files in one request.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| items | string | Yes | - | JSON array of `{codeType, name, namespaceName, outputRoot, generateInterface}` |

**Returns:** `totalItems`, `successCount`, `failCount`, `results`

Refused under Approval and Auto (`MayTriggerReload`): Bypass or allowlist only.

#### codegen_ui

Generate UIKit panel and Designer code for a UI prefab through `UICodeGenerator.DoCreateCode`. The target must be a regular or variant Prefab asset; QFramework silently does nothing otherwise, so this skill validates first and returns a real error.

`UICodeGenerator` writes `<Panel>.cs` only when it does not exist, but always rewrites `<Panel>.Designer.cs`. This skill snapshots the Designer file either way, so `workflow_*` undo covers both files.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| prefabPath | string | Yes | - | Project-relative path to a regular or variant Prefab asset, e.g. `Assets/Art/UIPrefab/LoginPanel.prefab` |

**Returns:** `pendingCompile`, `error`, `expectedScriptPath`, `expectedDesignerPath`, `prefabPath`, `uiScriptDir`, `uiPrefabDir`, `namespaceName`

The Designer-file key here is `expectedDesignerPath`, while the view-controller skill uses `expectedDesignerScriptPath`. The difference is deliberate; do not assume one key works for both.

Refused under Approval and Auto (`MayTriggerReload`): Bypass or allowlist only.

#### codegen_controller

Generate the bound-view code for a GameObject's `ViewController` component through `CodeGenKit.Generate(IBindGroup)`. Writes `.cs` and `.Designer.cs` immediately and returns before compilation (two-phase protocol, see [MODULE.md](../MODULE.md)). The target must already carry a `ViewController` component, or a subclass, with `ScriptsFolder` and `ScriptName` set.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No* | null | GameObject name (exact match first, then substring) |
| instanceId | int | No* | 0 | Legacy Unity instance ID (Unity below 6000.4) |
| path | string | No* | null | Hierarchy path, e.g. `Canvas/Panel/Target` |
| tag | string | No* | null | GameObject tag |
| componentType | string | No* | null | First GameObject carrying this component type |
| entityId | string | No* | null | Unity EntityId (Unity 6000.4+, preferred) |

*At least one of the six is required. Lookup priority follows `GameObjectFinder.Find`: `entityId`, `instanceId`, `path`, `name` (exact, then substring), `tag`, `componentType`.

**Returns:** `pendingCompile`, `error`, `expectedScriptPath`, `expectedDesignerScriptPath`, `className`, `namespaceName`, `scriptsFolder`

Refused under Approval and Auto (`MayTriggerReload`): Bypass or allowlist only.

#### check

Report the install kind (Toolkits, core-only or none), detected assemblies, package version, editor locale and ResKit SimulationMode. Works with or without QFramework installed; call it first.

**Parameters:** None

**Returns:** `installed`, `installKind` (`"toolkits"`, `"coreOnly"` or `"none"`), `assemblies`, `version`, `editorLocaleIsCN`, `simulationMode`

`version` is read from `Assets/QFramework/Framework/PackageVersion.json`, which exists only in a standard Toolkits layout; relocated or single-file installs report `null`.

#### uikit_settings

Read the UIKit project settings in `Assets/QFrameworkData/ProjectConfig/ProjectConfig.json`: default namespace, UI script and prefab output directories, and the assembly names `UICodeGenerator` searches for bind types.

**Parameters:** None

**Returns:** `namespaceName`, `uiScriptDir`, `uiPrefabDir`, `assemblyNamesToSearch`, `isDefaultNamespace`

#### list_code_types

List the `ArchitectureCodeType` values (Architecture, System, Model, Command, Utility, Query), each with whether it supports interface generation and its `Architecture` registration method name.

**Parameters:** None

**Returns:** `count`, `types`

#### preview_code

Preview the code that `ArchitectureCodeGenerator.CreatePreview` would generate for a name. Writes no file.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| codeType | string | Yes | - | `ArchitectureCodeType` name: Architecture, System, Model, Command, Utility or Query |
| inputName | string | Yes | - | Base name of the generated type |
| namespaceName | string | Yes | - | Namespace of the generated code |
| outputRoot | string | Yes | - | Output root passed to `CreatePreview` |
| generateInterface | bool | No | false | Also generate the matching interface; meaningful only where `SupportsInterfaceGeneration` is true |

**Returns:** `isValid`, `error`, `codeType`, `className`, `namespaceName`, `assetPath`, `code`. When `isValid` is false, `hint` is also returned: `error` is QFramework's own upstream validation text and may be Chinese (for example "请输入名字"); `hint` is a fixed English note on which of `codeType`, `inputName`, `namespaceName` or `outputRoot` to check.

#### api_doc

Search QFramework's built-in API documentation attributes (`ClassAPIAttribute`, `MethodAPIAttribute`, `PropertyAPIAttribute` with `APIDescriptionCN` / `EN` and `APIExampleCode`) across loaded assemblies.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| search | string | No | null | Substring of the class full name, `DisplayMenuName` or member names (case-insensitive) |
| groupName | string | No | null | Exact `ClassAPIAttribute.GroupName` (case-insensitive) |
| className | string | No | null | Substring of the type name or `DisplayClassName` |
| limit | int | No | 50 | Maximum classes, clamped to 1-500 |

**Returns:** `count`, `truncated`, `classes`

#### scan_architecture

Scan loaded assemblies, excluding QFramework's own and system assemblies, for non-abstract types implementing `IArchitecture`, `ISystem`, `IModel`, `ICommand` (`<T>`), `IQuery<T>` or `IController`. Read-only type metadata; does not enter Play Mode.

**Parameters:** None

**Returns:** `architectures`, `systems`, `models`, `commands`, `queries`, `controllers`, `totalCount`

#### set_editor_locale

Set QFramework's editor UI locale through `LocaleKitEditor.IsCN` (EditorPrefs key `EDITOR_CN`). Affects QFramework's own editor windows (ResKit, UIKit and others), not runtime localisation.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| isCN | bool | Yes | - | `true` for Chinese, `false` for English |

**Returns:** `isCN`, `changed`

#### set_language_defines

Replace the LocaleKit `LanguageDefineConfig.LanguageDefines` list in `Assets/QFrameworkData/LocaleKit/Resources/LanguageDefineConfig.asset`, creating the asset if needed. **Replaces the whole list**: languages left out of `languages` are dropped.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| languages | string | Yes | - | JSON array of `QFramework.Language` enum names (mirrors `UnityEngine.SystemLanguage`), e.g. `["English","ChineseSimplified"]` |

**Returns:** `error`, `languages`, `assetPath`

#### set_uikit_settings

Write the UIKit project settings and persist them to `ProjectConfig.json`. Only the parameters you pass change.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| namespaceName | string | No | null | New default namespace |
| uiScriptDir | string | No | null | New UI script output directory |
| uiPrefabDir | string | No | null | New UI prefab output directory |
| assemblyNamesToSearch | string | No | null | JSON array of assembly names; **replaces** the list, does not merge |

**Returns:** `changed`, `namespaceName`, `uiScriptDir`, `uiPrefabDir`, `assemblyNamesToSearch`, `isDefaultNamespace`
