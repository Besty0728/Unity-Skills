# Unity Project Skills

Project information and configuration. Parameters come from the schema (`GET /skills/schema?category=Project&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Checking the Unity version or the render pipeline
- Listing installed packages, shaders, layers or tags
- Reading build or Player Settings
- Adding a custom tag or layer, or starting a player build

## Rules
- Read-only query actions are `SemiAuto` and run in every operating mode.
- `project:add_tag` and `project:add_layer` are `FullAuto`: under Approval they need a grant.
- `project:build_player` and `project:build_profile` run in Bypass or when allowlisted. Player builds return a `waitUrl` for the BuildReport summary. Output must stay inside the project directory.
- Player Settings and Build Settings are read-only here. To edit them, open the window with `editor:execute_menu` (`Edit/Project Settings...` or `File/Build Settings...`). That skill is refused under Approval and Auto, so under those modes tell the user to open the window.

## Routing
- Graphics, quality or SRP configuration → `graphics` module.
- Layers can be read (`project:layers`) and defined (`project:add_layer`); tags can be added (`project:add_tag`).
- Build settings → `project:build_settings`; producing a player → `project:build_player`.
- Installed packages with their versions → `package:list`; the manifest entries → `project:packages`.

## Skills

### project

#### project:info
Project information, including render pipeline, Unity version and settings.
**Parameters:** None.

#### project:render_pipeline
Current render pipeline type and recommended shaders.
**Parameters:** None.

#### project:list_shaders
List the shaders available in the project.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| filter | string | No | null | Filter by name |
| limit | int | No | 50 | Maximum results |

#### project:build_settings
Build settings: platform and scenes.
**Parameters:** None.

**Returns:** `{ success, activeBuildTarget, buildTargetGroup, sceneCount, scenes }`

#### project:build_profile
Unity 6 only. Use `mode:"activate"` to switch to a profile or `mode:"build"` to queue a build with that profile's enabled scenes and settings. Pass `profilePath` for activation or building. The build job activates the requested profile when needed and waits for Unity to apply it. Poll the returned `waitUrl` through any reload. Existing `list` and `get` calls to this action retain its build permissions.

#### project:build_profile_list
Unity 6 only. List Build Profile assets and the path of the active profile. On Unity 2022.3, use `build_settings` for platform and scenes.

#### project:build_profile_get
Unity 6 only. Pass `profilePath` to inspect a specific asset, or omit it to read the active profile. The result includes its target, build scenes and scripting defines. On Unity 2022.3, use `build_settings` for platform and scenes.

#### project:build_player
Build a player through `BuildPipeline.BuildPlayer`; returns at once with an async job.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| outputPath | string | No | null | Output location, inside the project and outside Unity-managed folders |
| target | string | No | null | BuildTarget enum name or `macOS`, `windows64`, `linux64`, `android`, `webgl`, `iOS` |
| scenes | string[] | No | null | Scene paths; defaults to the Build Settings scenes |
| development | bool | No | false | Development build |
| overwrite | bool | No | false | Overwrite existing output |

**Returns:** `{ success, status: "accepted", jobId, kind, platform, outputPath, scenes, waitUrl }`

#### project:packages
Installed UPM packages from the project manifest.
**Parameters:** None.

**Returns:** `{ success, manifest }`

#### project:layers
All Layer definitions.
**Parameters:** None.

**Returns:** `{ success, count, layers }`

#### project:tags
All Tag definitions.
**Parameters:** None.

**Returns:** `{ success, count, tags }`

#### project:add_tag
Add a custom Tag.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| tagName | string | Yes | - | Tag name to add |

**Returns:** `{ success, tag }`

#### project:add_layer
Define a named Layer in Tags & Layers. Slots 0-7 are built in, so only slots 8-31 can be used.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| layerName | string | Yes | - | Layer name to define |
| index | int | No | -1 | Slot 8-31; -1 uses the first empty user slot |

**Returns:** `{ success, layer, index }`

#### project:player_settings
Player Settings.
**Parameters:** None.

**Returns:** `{ success, productName, companyName, bundleVersion, defaultScreenWidth, defaultScreenHeight, fullscreen, apiCompatibility, scriptingBackend }`

**DO NOT** (common hallucinations):
- `project_save` does not exist: use `scene_save`, or `editor:execute_menu` with `File/Save`. Both are refused under Approval and Auto.
- `project_settings`, `project_set_resolution` and `project_set_player_settings` do not exist: Player Settings are read-only here (`project:player_settings`).
- `project_create` does not exist: projects are created in Unity Hub.
