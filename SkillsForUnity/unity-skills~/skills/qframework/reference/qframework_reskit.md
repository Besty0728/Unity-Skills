### qframework_reskit

Exact request schemas are available through `GET /skills/schema?names=qframework_reskit&wire=v2`. Each action is sent to `POST /skill/qframework_reskit` in the JSON body.

#### build

Build AssetBundles for a build target through `BuildScript.BuildAssetBundles`. **Blocks the Editor main thread for the duration of the build.** Refused under Approval and Auto (`RiskLevel="high"`, `LongRunning`, no dryRun).

The output directory is fixed by QFramework: `AssetBundles/<platform>` at the project root, mirrored into `StreamingAssets/AssetBundles/<platform>`. It is not configurable. `outputDir` and `streamingAssetsDir` always come from `EditorUserBuildSettings.activeBuildTarget`, not from the requested `buildTarget`: QFramework's helper reads the active target and ignores the argument, which only steers the internal `BuildPipeline.BuildAssetBundles` step. A `buildTarget` that differs from the active platform still builds for that target, but the files land under the active platform's directory and the response adds `warning`. Switch the active build target first if the paths and the build must agree.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| buildTarget | string | No | active build target | `UnityEditor.BuildTarget` enum name |

**Returns:** `success`, `error`, `buildTarget`, `outputDir`, `streamingAssetsDir`, `elapsedSeconds`, and `warning` when `buildTarget` differs from the active platform.

#### clear

Delete all built ResKit AssetBundle output through `ResKitEditorAPI.ForceClearAssetBundles`: `AssetBundles/` at the project root and `StreamingAssets/AssetBundles`.

**Irreversible.** The delete happens on the filesystem, outside `AssetDatabase`, so no workflow snapshot exists and `TracksWorkflow` is false. Treat it as permanent. Refused under Approval and Auto (`Operation=Delete`, `RiskLevel="high"`).

**Parameters:** None

**Returns:** `success`, `error`, `clearedDirs`

#### options

Read the ResKit build-time options: `SimulationMode` (`ResKitEditorAPI.SimulationMode`), appending a hash to bundle names, and auto-generating the resource-name constant class.

**Parameters:** None

**Returns:** `simulationMode`, `appendHash`, `autoGenerateClass`

#### status

List every AssetBundle name registered in `AssetDatabase` with the asset paths assigned to each. Includes names assigned outside `ResKitAssetsMenu.MarkAB`, not only ResKit-marked ones.

**Parameters:** None

**Returns:** `count`, `assetBundles`

#### mark

Mark or unmark a project folder as a ResKit AssetBundle through `ResKitAssetsMenu.MarkAB`. `MarkAB` toggles, so this skill checks the current state first; repeating the same `marked` value is a no-op (`changed: false`).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| folderPath | string | Yes | - | Project folder to mark or unmark |
| marked | bool | No | true | Desired mark state |

**Returns:** `path`, `marked`, `assetBundleName`, `changed`

#### mark_batch

Mark or unmark several folders in one request.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| items | string | Yes | - | JSON array of `{folderPath, marked}` |

**Returns:** `totalItems`, `successCount`, `failCount`, `results`

#### set_options

Set the ResKit build-time options. `simulationMode` goes through `ResKitEditorAPI.SimulationMode`. QFramework has no public setter for `appendHash` or `autoGenerateClass`, so they are written to the EditorPrefs keys `ResKitView` reads itself (`KEY_APPEND_HASH`, `KEY_AUTOGENERATE_CLASS`); that is the only write path QFramework exposes.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| simulationMode | bool | No | null | `ResKitEditorAPI.SimulationMode` |
| appendHash | bool | No | null | Append a hash to AssetBundle names |
| autoGenerateClass | bool | No | null | Auto-generate the resource-name constant class |

**Returns:** `changed`, `simulationMode`, `appendHash`, `autoGenerateClass`
