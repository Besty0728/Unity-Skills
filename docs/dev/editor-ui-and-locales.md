# Editor UI, Locales, Font Atlas & Versioning Guide

Load this guide before editing `SkillsForUnity/Editor/UI/**`, `SkillsForUnity/Editor/Locales/**`, or `SkillsForUnity/Editor/Versioning/**`.

## Editor UI — UI Toolkit only

- **No IMGUI**: never add `OnGUI`, `EditorGUILayout`, `GUILayout`, or `OnInspectorGUI`.
- **File layout**: new UI = `.cs + .uxml + .uss` in `Editor/UI/`, loaded via `Packages/com.besty.unity-skills/Editor/UI/...` constants. In `CreateGUI()`, attach USS first, then `CloneTree`, then query with `rootVisualElement.Q<T>("name")`.
- **Scheduling & animation**:
  - Periodic UI refreshes must use `EditorUiScheduler.RepeatSafe(element, ms, body)` — never bare `schedule.Execute().Every()` mutating the tree (issue #44 throws during repaint and loops) and never `EditorApplication.update` polling.
  - High-frame-rate visual widgets (e.g. `TokenLevelSliderWidget` zero-GC `MeshWriteData` renderer) use `EditorUiScheduler.AnimateVisual` and isolate pure math into `*Math.cs` (`TokenSliderCodexMath.cs`, verified by `PureMathIsolation`).
  - Refresh expensive data on tab activation, button click, or value change — not on periodic ticks.
- **Controller assembly**: one controller per UXML subtree: `XxxController(VisualElement root, EditorWindow owner)`; `UnitySkillsWindow` only assembles. New tab = `Tabs/X.uxml` (+ full `.meta` with fresh uuid4) + `Controllers/XTabController.cs` + one `MainTabDefinition` in `UnitySkillsWindow.MainTabs` (copy `HistoryTabController` as the smallest template).
- **Menus & shortcuts**:
  - `[MenuItem("Window/UnitySkills")]` is a leaf and must stay the only item under that prefix (Unity swallows a leaf that coexists with a submenu). Secondary panels open via in-panel buttons and shortcuts only.
  - Register shortcuts as `[Shortcut]` static methods in `Editor/UI/ShortcutActions.cs` with a `Commands` entry; leave unbound by default (bindings live in Unity's `ShortcutManager`, not `EditorPrefs`).
- **Styling & visibility**:
  - Style via USS classes and `var(--color-*)` tokens in `UnitySkillsWindow.uss` `:root`; add a matching `.unity-theme-light` value for every new color.
  - Toggle visibility via `UiVisibility.SetVisible(element, bool)` — never `style.display` or inline `display:none` in UXML. Reserve inline styles for runtime-computed values (font asset, viewport width, data-driven `flexGrow`, loaded textures).
  - Never add `-unity-font-style: bold` to text styles covered by `UISkillsFontTests.Stylesheets_DoNotRequestSyntheticBold`.
  - No emoji icons (Unity 2022 editor font cannot render them); use USS geometry or `UISkillsEditorIcons`.
  - Settled topbar decisions (2026-09-06, not regressions): status dot visible at every width; settings gear pinned top-right; narrow-mode bulb is vector geometry.
- **Layering rule**: `Editor/UI/` must not call `*Skills` facades directly (`UiToSkillLayering` in `check_code_architecture.py`); call Services such as `RenderPipelineSkillsCommon` or `SkillInstaller`.

## Localization & `UnitySkillsCN-UI.asset` font atlas

- All UI copy lives in `Editor/Locales/{en,zh-CN,ru}.json`, read through `SkillsLocalization.Get(key[, args])`. No UI string dictionaries or literals in `.cs`. All three JSON files must have identical key sets (`python3 .github/scripts/check_locales.py .`).
- **Atlas coverage**: every non-ASCII character in `Editor/UI/**`, `Editor/Skills/Core/Localization.cs`, and `Editor/Locales/*.json` must already exist in `UnitySkillsCN-UI.asset`. `UISkillsFontTests` scans raw text (so comments count too). Check the atlas before adding CJK; use `\uXXXX` escapes in tooling code.
- **Adding glyphs safely**:
  - **Never run `UISkillsFontAssetBaker.Bake`** (bundled TTF lacks Cyrillic while the atlas has it; full bake always fails).
  - Add missing glyphs only with `UISkillsFontIncrementalUpdater.AddMissingGlyphs(string)` via a temporary `[MenuItem]` invoked by `editor_execute_menu`, then delete the scaffold.
  - Verify afterwards: added set == intended, nothing removed, character count == glyph count, no glyph index shared by two characters, and `UISkillsFont.IsPersistentAndComplete()` is `true`.
- **Russian copy constraint**: avoid uppercase `U+0426` (`Ц`), `U+0427` (`Ч`), `U+0428` (`Ш`), `U+0429` (`Щ`), `U+042A` (`Ъ`), `U+042C` (`Ь`), and `U+0401` (`Ё`); reword instead.

## Self-update (`Editor/Versioning/`)

- `LocalGitSync*.cs`, `LocalSelfUpdateService*.cs`, and `GitCliRunner.cs` live under `Editor/Versioning/`.
- Only files inside `Editor/Versioning/` may reference `LocalGitSync` or `GitCliRunner`.
- UI controllers talk exclusively to `LocalSelfUpdateService` (`Check` / `Start`, `ShortSha`, `MaxListedEntries`, and `LocalUpdate*` result types), enforced by both `SelfUpdateBoundaryTests` and `check_code_architecture.py`.
