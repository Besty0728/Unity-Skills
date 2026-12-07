# Unity QFramework Skills

Editor automation for [QFramework](https://github.com/liangxiegame/QFramework): codegen, UIKit, ResKit and LocaleKit tooling, and read-only architecture and API-doc scans. Parameters come from the schema (`GET /skills/schema?category=QFramework&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

QFramework has no UPM package. It installs either as the Toolkits `unitypackage` or as a single `QFramework.cs`. Every skill resolves its types by reflection at call time, so the module compiles in any state. `qframework:check` works always; the others return `MISSING_PACKAGE` when their anchor type cannot be resolved. Anchor types and version scope: [reflection-anchors](REFLECTION_ANCHORS.md). Architecture design rules are advisory: load [qframework-design](../qframework-design/MODULE.md) before writing or reviewing architecture code.

## When to use
- Generating architecture-layer code: Architecture, System, Model, Command, Utility, Query
- Generating bound view code for a `ViewController`, or UIKit panel code for a UI prefab
- Checking install status, scanning architecture types, or searching QFramework API docs
- Marking, building or clearing ResKit AssetBundles, or reading and writing ResKit build options
- Reading or writing UIKit settings, or LocaleKit locale and language defines

## Rules
- Call `qframework:check` first. `installKind` is `toolkits`, `coreOnly` or `none`. On `coreOnly`, the architecture, UIKit, ResKit and LocaleKit skills still return `MISSING_PACKAGE`, because those anchors ship only with Toolkits.
- Eight read-only skills run in every mode. The six writers (`qframework_reskit:mark`, `_batch`, `qframework:set_uikit_settings`, `qframework_reskit:set_options`, `qframework:set_editor_locale`, `qframework:set_language_defines`) need a grant under Approval.
- Refused under Approval and Auto; Bypass or allowlist only, and do not attempt a grant: the four codegen skills (`MayTriggerReload`), `qframework_reskit:build` (high risk, blocks the Editor for the build) and `qframework_reskit:clear` (deletes outright, irreversible).
- Two-phase codegen: the view-controller and UI-panel skills write files and return `pendingCompile: true` before compilation. The component attaches only after the next domain reload. Poll compile status (`script_get_compile_feedback` or `console:get_errors`) before inspecting the GameObject or prefab; a 503 or busy response in that window is expected.
- The Designer-file key differs by skill: `expectedDesignerScriptPath` for the view controller, `expectedDesignerPath` for the UI panel.
- `qframework:set_language_defines` and `qframework:set_uikit_settings.assemblyNamesToSearch` each replace the whole list; languages or assemblies left out are dropped.

## Skills Overview

| Group | Skills | Purpose |
|-------|--------|---------|
| Status and discovery | [`qframework:check`](reference/qframework.md#check), [`qframework:scan_architecture`](reference/qframework.md#scan_architecture), [`qframework:api_doc`](reference/qframework.md#api_doc) | Install state; architecture types; API documentation search |
| Architecture codegen | [`qframework:list_code_types`](reference/qframework.md#list_code_types), [`qframework:preview_code`](reference/qframework.md#preview_code), [`qframework:codegen_layer`](reference/qframework.md#codegen_layer), [`qframework:codegen_batch`](reference/qframework.md#codegen_batch) | Preview and generate architecture-layer code |
| UIKit codegen and settings | [`qframework:codegen_controller`](reference/qframework.md#codegen_controller), [`qframework:codegen_ui`](reference/qframework.md#codegen_ui), [`qframework:uikit_settings`](reference/qframework.md#uikit_settings), [`qframework:set_uikit_settings`](reference/qframework.md#set_uikit_settings) | Bound view and panel code; UIKit project settings |
| ResKit AssetBundles | [`qframework_reskit:mark`](reference/qframework_reskit.md#mark), [`qframework_reskit:mark_batch`](reference/qframework_reskit.md#mark_batch), [`qframework_reskit:status`](reference/qframework_reskit.md#status), [`qframework_reskit:options`](reference/qframework_reskit.md#options), [`qframework_reskit:set_options`](reference/qframework_reskit.md#set_options), [`qframework_reskit:build`](reference/qframework_reskit.md#build), [`qframework_reskit:clear`](reference/qframework_reskit.md#clear) | Mark, build, clear bundles; build options |
| LocaleKit | [`qframework:set_editor_locale`](reference/qframework.md#set_editor_locale), [`qframework:set_language_defines`](reference/qframework.md#set_language_defines) | Editor locale; language defines |

**DO NOT** (these do not exist; do not invent them):
- `qframework_audio_*`: no AudioKit skills. `AudioKit.Settings` throws outside Play Mode.
- `qframework_fsm_*`, `qframework_singleton_*`, `qframework_pool_*`, `qframework_table_*`: runtime toolkits with no editor entry point.
- `qframework_install`: install the `unitypackage` or `QFramework.cs` by hand.
- `qframework_group_*` and `qframework_entry_*`: those belong to [addressables](../addressables/MODULE.md).
- Batch variants for UIKit settings, ResKit build options or LocaleKit: only architecture codegen and AssetBundle marking have them.

**Routing**: architecture design (four-layer responsibilities, Command, Query, Event, BindableProperty, IOCContainer vs Toolkits IOCKit) → [qframework-design](../qframework-design/MODULE.md). General Addressables authoring → [addressables](../addressables/MODULE.md).
