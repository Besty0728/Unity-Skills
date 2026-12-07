# Unity Skills: Module Index

Module docs. Start with [../SKILL.md](../SKILL.md) for mode switching and schema-first rules. Protocol chapters (discovery layers, operating mode, error codes, observability): [references](../references/README.md).

> **Multi-instance**: For version-specific projects, call `unity_skills.set_unity_version(...)` first.
> **Schema-first**: Exact signatures come from `GET /skills/recommend?intent=<words>&includeSchema=true&topN=3&wire=v2` (`unity_skills.find_skills(intent, top_n=3, include_schema=True, wire="v2")`) or from `GET /skills/schema?names=a,b&wire=v2` when the name is known. Module docs add workflow guidance and guardrails.
> **Split modules**: a module whose folder has one `reference/<skill_name>.md` per skill keeps shared rules and the skill list in its entry doc, and each skill's parameter table, item fields and return shape in that per-skill file. Read the reference file only when the schema's parameter notes are not enough.

## REST modules

Mode labels are guidance only: `SA` means the module's skills mostly run directly in all three modes; `FA` means they mostly need a user grant under Approval; `Mixed` means check the per-skill `mode`; a trailing `*` means the module has auto-forbidden skills (Delete, Play Mode, Domain Reload, high risk). The authoritative per-skill mode is in `GET /skills?full=1`, or `GET /skills/schema?category=<Category>`. Bare `GET /skills` is the brief directory and carries no `mode`.

| Module | Mode | Description | Batch Support |
|--------|:----:|-------------|---------------|
| [gameobject](./gameobject/MODULE.md) | FA* | Object create/move/parent | Yes |
| [component](./component/MODULE.md) | Mixed* | Component add/remove/configure | Yes |
| [material](./material/MODULE.md) | FA | Material property edits | Yes |
| [light](./light/MODULE.md) | FA | Light create/configure | Yes |
| [particle](./particle/MODULE.md) | Mixed | Built-in ParticleSystem (Shuriken) create/configure: typed module patches, renderer, bursts, sub emitters, static diagnosis (not VFX Graph) | Yes |
| [prefab](./prefab/MODULE.md) | Mixed* | Prefab create/apply/spawn, asset queries, component/node edits and atomic batches | Yes |
| [asset](./asset/MODULE.md) | Mixed* | Asset operations, folders, labels and dependencies | Yes |
| [batch](./batch/MODULE.md) | SA | Batch and async jobs | Built-in |
| [ui](./ui/MODULE.md) | FA | UGUI Canvas/UI creation | Yes |
| [uitoolkit](./uitoolkit/MODULE.md) | Mixed* | UXML/USS/UIDocument | Yes |
| [script](./script/MODULE.md) | Mixed* | Script creation, editing and analysis | Yes |
| [scene](./scene/MODULE.md) | SA* | Scene load/save/query | No |
| [editor](./editor/MODULE.md) | SA* | Play/select/undo/redo/change journal | No |
| [animator](./animator/MODULE.md) | FA | Animator controllers | No |
| [shader](./shader/MODULE.md) | Mixed* | Shader create/list | No |
| [shadergraph](./shadergraph/MODULE.md) | Mixed* | Shader Graph create/inspect/blackboard edit/constrained node editing | No |
| [graphics](./graphics/MODULE.md) | Mixed | GraphicsSettings, QualitySettings, SRP and URP | No |
| [volume](./volume/MODULE.md) | Mixed* | SRP Volumes, profiles and post-processing | No |
| [decal](./decal/MODULE.md) | Mixed* | URP Decal Projector workflow | Yes |
| [console](./console/MODULE.md) | SA | Log capture/filter | No |
| [validation](./validation/MODULE.md) | SA* | Broken reference checks | No |
| [importer](./importer/MODULE.md) | Mixed | Texture/audio/model import | Yes |
| [cinemachine](./cinemachine/MODULE.md) | FA* | VCam operations | No |
| [probuilder](./probuilder/MODULE.md) | FA* | ProBuilder mesh edits | No |
| [xr](./xr/MODULE.md) | FA | XRI setup | No |
| [terrain](./terrain/MODULE.md) | FA | Terrain create/paint | No |
| [unity_2d](./unity_2d/MODULE.md) | Mixed* | Tilemaps, Sprite Atlases, Physics2D, sorting and URP Light2D | Yes |
| [input_actions](./input_actions/MODULE.md) | Mixed* | Input action assets, bindings and PlayerInput | No |
| [localization](./localization/MODULE.md) | Mixed | Locales, string tables, translation audits and localized text | Yes |
| [physics](./physics/MODULE.md) | Mixed | Raycast/overlap/gravity | No |
| [navmesh](./navmesh/MODULE.md) | Mixed* | NavMesh bake/query | No |
| [timeline](./timeline/MODULE.md) | FA* | Timeline tracks/clips | No |
| [workflow](./workflow/MODULE.md) | SA* | Task snapshots/undo, batch orchestration | No |
| [cleaner](./cleaner/MODULE.md) | SA* | Unused/duplicate assets | No |
| [smart](./smart/MODULE.md) | FA* | Query/layout/auto-bind | No |
| [perception](./perception/MODULE.md) | SA | Scene/project analysis | No |
| [camera](./camera/MODULE.md) | FA | Scene View camera | No |
| [event](./event/MODULE.md) | Mixed* | UnityEvent wiring | No |
| [package](./package/MODULE.md) | Mixed* | UPM install/query | No |
| [project](./project/MODULE.md) | SA* | Project info/settings | No |
| [profiler](./profiler/MODULE.md) | SA | Perf statistics | No |
| [optimization](./optimization/MODULE.md) | Mixed | Asset optimization | No |
| [sample](./sample/MODULE.md) | Mixed* | Demo/test skills | No |
| [debug](./debug/MODULE.md) | SA* | Compile/system diagnostics | No |
| [test](./test/MODULE.md) | Mixed* | Unity Test Runner | No |
| [bookmark](./bookmark/MODULE.md) | SA | Scene View bookmarks | No |
| [history](./history/MODULE.md) | SA | Undo/redo history | No |
| [scriptableobject](./scriptableobject/MODULE.md) | Mixed* | ScriptableObject assets | No |
| [netcode](./netcode/MODULE.md) | Mixed* | Netcode for GameObjects setup, prefabs, lifecycle, host/server/client | Yes |
| [addressables](./addressables/MODULE.md) | Mixed* | Addressables authoring: group CRUD, asset entry assignment, profile switching, content build (com.unity.addressables, reflection-based) | No |
| [yooasset](./yooasset/MODULE.md) | Mixed* | YooAsset 2.3.15+ / 3.0.4+ hot-update: build bundles, Collector CRUD, BuildReport asset/dependency analysis, PlayMode runtime validation, Reporter/Debugger tools, AssetArtScanner (2.x only) | Yes |
| [dotween](./dotween/MODULE.md) | Mixed* | DOTween Pro DOTweenAnimation editor-time configuration (add/batch/stagger/tune) | Yes |
| [primetween](./primetween/MODULE.md) | Mixed* | PrimeTween Free inspection, factory discovery, and runtime tween/sequence script generation | No |
| [behavior](./behavior/MODULE.md) | Mixed | Unity Behavior graph assets, agents, blackboard variables (com.unity.behavior, reflection-based) | Yes |
| [hybridclr](./hybridclr/MODULE.md) | Mixed* | HybridCLR hot-update settings, codegen, DLL compile/copy pipeline (com.code-philosophy.hybridclr, reflection-based) | Yes |
| [qframework](./qframework/MODULE.md) | Mixed* | QFramework editor automation: architecture-layer codegen, ViewController/UIKit panel codegen, ResKit AssetBundle mark/build, architecture scan, API doc query (no UPM package, reflection-based) | Yes |

## Advisory modules

Documentation only. These modules define no REST skills. Each description matches the first lines of its doc.

| Module | Description |
|--------|-------------|
| [project-scout](./project-scout/MODULE.md) | Reconnoiter an existing Unity project (version, packages, asmdef, folders, conventions) before proposing changes. |
| [architecture](./architecture/MODULE.md) | Gameplay and system architecture advice: module boundaries, scene/bootstrap layering, data ownership, execution order and update guards. |
| [adr](./adr/MODULE.md) | Record a Unity architecture decision (ADR) with options, rationale and revisit triggers. |
| [performance](./performance/MODULE.md) | High-signal review of Unity performance red flags: Update cadence, hot-path lookups, allocations, pooling, hidden runtime costs. |
| [asmdef](./asmdef/MODULE.md) | Advise on Unity assembly definitions (asmdef): module boundaries, compile speed, editor/runtime/test split. |
| [blueprints](./blueprints/MODULE.md) | Starter architecture blueprints for small games (platformer, shooter, runner, puzzle, tower defense, clicker, card). |
| [script-roles](./script-roles/MODULE.md) | Decide a class's role (MonoBehaviour, ScriptableObject, plain C# service, presenter, installer) before generating scripts. |
| [scene-contracts](./scene-contracts/MODULE.md) | Define explicit Unity scene composition contracts: required objects, component dependencies, bootstrap and reference wiring. |
| [testability](./testability/MODULE.md) | Decide what logic leaves MonoBehaviour for pure C# seams, and plan EditMode vs PlayMode tests. |
| [patterns](./patterns/MODULE.md) | Choose among ScriptableObject, events, interfaces, state machine, object pool and service-layer designs; justify each pattern against simpler options. |
| [async](./async/MODULE.md) | Choose among Update, coroutines, UniTask and timers for runtime work; define cleanup and cancellation ownership. |
| [inspector](./inspector/MODULE.md) | Design Inspector authoring UX: SerializeField exposure, Header/Tooltip organization, validation and attributes. |
| [scriptdesign](./scriptdesign/MODULE.md) | Design review of gameplay scripts: responsibility, role choice, coupling, lifecycle, field ownership (authoring, composition, runtime-mutable), testability. |
| [netcode-design](./netcode-design/MODULE.md) | Source-anchored design rules for Netcode for GameObjects 2.x. |
| [yooasset-design](./yooasset-design/MODULE.md) | Design rules for YooAsset 3.x and 2.3.x LTS. |
| [addressables-design](./addressables-design/MODULE.md) | Design rules and version differences for Unity Addressables. |
| [unitask-design](./unitask-design/MODULE.md) | Design rules for UniTask timing, cancellation, composition and integration. |
| [dotween-design](./dotween-design/MODULE.md) | Design rules for DOTween lifetime, Safe Mode, sequences and integration. |
| [primetween-design](./primetween-design/MODULE.md) | Design rules for PrimeTween factories, handles, sequences and lifetime. |
| [shadergraph-design](./shadergraph-design/MODULE.md) | Source-anchored Shader Graph design rules for Unity 2022.3 and Unity 6 (ShaderGraph 14.0.12 / Unity 6 Graphics package). |
| [pico-design](./pico-design/MODULE.md) | Doc-anchored design rules for PICO Unity Integration SDK v3.4.0 — XR/MR/platform services, version diffs 2.x-3.4, hallucination shields. |
| [qframework-design](./qframework-design/MODULE.md) | Design rules for QFramework layers, UIKit, ResKit and ActionKit. |
| [hybridclr-design](./hybridclr-design/MODULE.md) | HybridCLR hot-update design and version compatibility. |
| [cinemachine-design](./cinemachine-design/MODULE.md) | Cinemachine 2.x and 3.x camera design. |
| [inputsystem-design](./inputsystem-design/MODULE.md) | Unity Input System actions, devices and lifecycle. |
| [uitoolkit-design](./uitoolkit-design/MODULE.md) | UI Toolkit design across Unity 2022.3 and Unity 6. |
| [luban-design](./luban-design/MODULE.md) | Luban configuration generation and runtime integration. |
| [spine-design](./spine-design/MODULE.md) | Spine runtime integration and version compatibility. |
| [r3-design](./r3-design/MODULE.md) | R3 reactive streams, subscriptions and lifetime. |
| [vcontainer-design](./vcontainer-design/MODULE.md) | VContainer registration, scopes and lifetime. |
| [fmod-design](./fmod-design/MODULE.md) | FMOD event and bank integration. |
| [yaml-editing](./yaml-editing/MODULE.md) | Last-resort guidance for safely hand-editing Unity YAML. |
| [unity-cli](./unity-cli/MODULE.md) | Unity CLI on the bound project: opt-in cold start, headless operations and the boundary with UnitySkills. |
| [manual-gameobject](./manual-gameobject/MODULE.md) | Manually create GameObjects, organize the Hierarchy, and adjust Transforms using Unity Editor UI. For clicks-and-drag workflows that do not need REST automation. |
| [manual-component](./manual-component/MODULE.md) | Manually add, configure, reorder, and copy components on GameObjects using Unity Editor UI. For one-off Inspector workflows that do not need REST automation. |
| [manual-material](./manual-material/MODULE.md) | Manually create and edit Materials and assign them to objects using Unity Editor UI. For one-off material tweaks that do not need REST automation. |
| [manual-scene](./manual-scene/MODULE.md) | Manually navigate, save, and manage scenes using Unity Editor UI. For simple Scene view workflows that do not need REST automation. |
| [skill-creator](./skill-creator/MODULE.md) | Guide for authoring user-defined custom UnitySkills skills inside your own Unity project - a [UnitySkill] C# method plus the conventions that let agents and the server discover and gate it. |
| [evaluation](./evaluation/MODULE.md) | Run the UnitySkills evaluation set (scored benchmark tasks) on the user's own Unity project. Use only when the user explicitly asks to run, resume or continue a UnitySkills evaluation, or pastes an evaluation session prompt; never for ordinary Unity work. |

## Batch-First Rule

When a task touches `2+` objects in Auto / Bypass mode (or after a successful grant under Approval), send `items` to actions that accept it. Use `POST /skills/batch` to compose several actions.

## Calling skills

Send a skill to `POST /skill/<name>` with its `action` in the JSON body. For example, use `scene_query:describe_hierarchy` to pull a hierarchy and `job:status` for a job's detailed status.
