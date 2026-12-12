using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    public static partial class AdvisoryRouter
    {
        // ==================================================================================
        // Static Registry: 18 *-design docs (9 existing + 9 Phase 2) + 21 general advisory docs
        // ==================================================================================

        private static Dictionary<string, AdvisoryDocEntry> BuildEntriesById(AdvisoryDocEntry[] entries)
        {
            var map = new Dictionary<string, AdvisoryDocEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
                map[e.Id] = e;
            return map;
        }

        private static AdvisoryDocEntry[] BuildRegistry()
        {
            return new[]
            {
                // ---- Package design docs ----
                new AdvisoryDocEntry(
                    id: "yooasset-design",
                    docPath: "skills/yooasset-design/MODULE.md",
                    summary: "Source-anchored design rules for YooAsset 3.x and 2.3.x: package init, handle lifecycle, downloader, collector.",
                    isDesignDoc: true,
                    altDocPaths: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "[2.3.15,2.4.0-0)", "skills/yooasset-design/MODULE.md" },
                        { "[3.0.0,4.0.0-0)", "skills/yooasset-design/V3.md" }
                    },
                    altAnchoredVersions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "[2.3.15,2.4.0-0)", "2.3.19" },
                        { "[3.0.0,4.0.0-0)", "3.0.7" }
                    },
                    packageIds: new[] { "com.tuyoogame.yooasset" },
                    assemblyNames: new[] { "YooAsset", "YooAsset.Editor" },
                    anchorTypes: new[] { "YooAsset.YooAssets", "YooAsset.ResourcePackage" },
                    namespacePrefixes: new[] { "YooAsset" },
                    errorTypeHints: new[] { "YooAssets", "ResourcePackage", "AssetHandle", "InitializationOperation", "InitializePackageOperation", "InitializePackageOptions", "EOperationStatus" },
                    anchoredVersion: "3.0.7",
                    supportedRange: "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)",
                    intentKeywords: new[] { "yooasset", "yooassets", "assetbundle", "hotupdate", "hot-update", "collector", "buildreport", "resourcepackage", "热更", "资源包" }),

                new AdvisoryDocEntry(
                    id: "addressables-design",
                    docPath: "skills/addressables-design/MODULE.md",
                    summary: "Design rules for Unity Addressables 1.22+ and 2.x–5.x: async handles, ToAwaitable, catalogs, Content Directories.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.addressables" },
                    assemblyNames: new[] { "Unity.Addressables", "Unity.Addressables.Editor" },
                    anchorTypes: new[] { "UnityEngine.AddressableAssets.Addressables" },
                    namespacePrefixes: new[] { "UnityEngine.AddressableAssets", "UnityEngine.ResourceManagement" },
                    errorTypeHints: new[] { "Addressables", "AssetReference", "AssetReferenceT", "AsyncOperationHandle", "SceneReleaseMode" },
                    anchoredVersion: "5.0.0",
                    supportedRange: "[1.22.0,2.0.0-0) || [2.0.0,6.0.0-0)",
                    intentKeywords: new[] { "addressables", "addressable", "assetreference", "catalog", "loadassetasync", "asyncoperationhandle", "可寻址" }),

                new AdvisoryDocEntry(
                    id: "netcode-design",
                    docPath: "skills/netcode-design/MODULE.md",
                    summary: "Source-anchored design rules for Netcode for GameObjects 2.x: NetworkBehaviour, RPCs, NetworkVariable, ownership, transport.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.netcode.gameobjects" },
                    assemblyNames: new[] { "Unity.Netcode.Runtime", "Unity.Netcode.Editor" },
                    anchorTypes: new[] { "Unity.Netcode.NetworkManager", "Unity.Netcode.NetworkBehaviour" },
                    namespacePrefixes: new[] { "Unity.Netcode" },
                    errorTypeHints: new[] { "NetworkBehaviour", "NetworkObject", "NetworkVariable", "NetworkManager", "RpcAttribute", "ServerRpc", "ClientRpc", "UnityTransport" },
                    anchoredVersion: "2.14.0",
                    supportedRange: "[2.0.0,3.0.0-0)",
                    intentKeywords: new[] { "netcode", "ngo", "networkbehaviour", "networkobject", "networkvariable", "networkmanager", "rpc", "multiplayer", "unitytransport", "联机", "网络同步" }),

                new AdvisoryDocEntry(
                    id: "dotween-design",
                    docPath: "skills/dotween-design/MODULE.md",
                    summary: "Source-anchored design rules for DOTween 1.3.045: tween lifetime, Safe Mode, Sequences, shortcuts, Ease, UniTask bridge.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.demigiant.dotween" },
                    assemblyNames: new[] { "DOTween", "DOTween.Modules", "DOTweenPro" },
                    anchorTypes: new[] { "DG.Tweening.DOTween", "DG.Tweening.DOTweenAnimation" },
                    namespacePrefixes: new[] { "DG.Tweening" },
                    errorTypeHints: new[] { "DOTween", "DOTweenAnimation", "DOVirtual", "DOMove", "DORotate", "DOScale", "DOFade", "DOColor", "Tweener", "SetAutoKill" },
                    anchoredVersion: "1.3.045",
                    supportedRange: "[1.2.0,2.0.0-0)",
                    intentKeywords: new[] { "dotween", "domove", "dorotate", "doscale", "dofade", "docolor", "tween", "tweener", "sequence", "ease", "补间", "缓动" }),

                new AdvisoryDocEntry(
                    id: "primetween-design",
                    docPath: "skills/primetween-design/MODULE.md",
                    summary: "Source-anchored design rules for PrimeTween 1.5.3: zero-allocation factories, handles, sequences, callbacks, lifetime.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.kyrylokuzyk.primetween" },
                    assemblyNames: new[] { "PrimeTween.Runtime", "PrimeTween" },
                    anchorTypes: new[] { "PrimeTween.Tween", "PrimeTween.Sequence" },
                    namespacePrefixes: new[] { "PrimeTween" },
                    errorTypeHints: new[] { "PrimeTween", "PrimeTweenConfig", "TweenSettings" },
                    anchoredVersion: "1.5.3",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "primetween", "tween", "tweensettings", "sequence", "shake", "补间", "缓动" }),

                new AdvisoryDocEntry(
                    id: "pico-design",
                    docPath: "skills/pico-design/MODULE.md",
                    summary: "Doc-anchored design rules for PICO Unity Integration SDK v3.4.0: XR/MR, platform services, 2.x-3.4 deprecations.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.xr.picoxr", "com.bytedance.pico.xr", "com.pico.xr" },
                    assemblyNames: new[] { "Unity.XR.PICO", "Unity.XR.PXR", "Pico.Platform" },
                    anchorTypes: new[] { "Unity.XR.PXR.PXR_Manager", "Unity.XR.PXR.PXR_Plugin", "Pico.Platform.CoreService" },
                    namespacePrefixes: new[] { "Unity.XR.PXR", "Pico.Platform", "Unity.XR.PICO", "pxr" },
                    errorTypeHints: new[] { "PXR_", "PICOScreenFade", "CoreService" },
                    anchoredVersion: "3.4.0",
                    supportedRange: "[2.5.0,4.0.0-0)",
                    intentKeywords: new[] { "pico", "picoxr", "pxr", "securemr", "seethrough", "spatialanchor", "motiontracking" }),

                new AdvisoryDocEntry(
                    id: "unitask-design",
                    docPath: "skills/unitask-design/MODULE.md",
                    summary: "Source-anchored design rules for UniTask 2.5.10: PlayerLoop timing, cancellation, composition, async enumerables, pitfalls.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.cysharp.unitask" },
                    assemblyNames: new[] { "UniTask", "UniTask.Linq", "UniTask.Addressables", "UniTask.DOTween" },
                    anchorTypes: new[] { "Cysharp.Threading.Tasks.UniTask" },
                    namespacePrefixes: new[] { "Cysharp.Threading.Tasks" },
                    errorTypeHints: new[] { "UniTask", "UniTaskVoid", "UniTaskCompletionSource", "PlayerLoopTiming", "SuppressCancellationThrow", "AttachExternalCancellation" },
                    anchoredVersion: "2.5.11",
                    supportedRange: "[2.0.0,3.0.0-0)",
                    intentKeywords: new[] { "unitask", "unitaskvoid", "async", "await", "playerloop", "cancellationtoken", "forget", "异步" }),

                new AdvisoryDocEntry(
                    id: "qframework-design",
                    docPath: "skills/qframework-design/MODULE.md",
                    summary: "Source-anchored design rules for QFramework v1.0.261: four-layer architecture, CQRS, BindableProperty, UIKit/ResKit/ActionKit.",
                    isDesignDoc: true,
                    packageIds: Array.Empty<string>(),
                    assemblyNames: new[] { "QFramework", "QFramework.CoreKit" },
                    anchorTypes: new[] { "QFramework.IArchitecture", "QFramework.BindableProperty`1" },
                    namespacePrefixes: new[] { "QFramework" },
                    errorTypeHints: new[] { "IArchitecture", "AbstractModel", "AbstractSystem", "AbstractCommand", "BindableProperty", "TypeEventSystem", "ResLoader", "UIKit", "ActionKit" },
                    anchoredVersion: "1.0.261",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "qframework", "iarchitecture", "bindableproperty", "uikit", "reskit", "actionkit", "typeeventsystem", "cqrs" }),

                new AdvisoryDocEntry(
                    id: "shadergraph-design",
                    docPath: "skills/shadergraph-design/MODULE.md",
                    summary: "Source-anchored Shader Graph design rules for Unity 2022.3 (14.x) and Unity 6 Graphics.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.shadergraph" },
                    assemblyNames: new[] { "Unity.ShaderGraph.Editor" },
                    anchorTypes: new[] { "UnityEditor.ShaderGraph.GraphData" },
                    namespacePrefixes: new[] { "UnityEditor.ShaderGraph" },
                    errorTypeHints: new[] { "GraphData", "AbstractMaterialNode", "ShaderGraph" },
                    anchoredVersion: "17.3.0",
                    supportedRange: "[14.0.0,18.0.0-0)",
                    intentKeywords: new[] { "shadergraph", "shader graph", "blackboard", "hlsl", "subshader", "着色器图" }),

                new AdvisoryDocEntry(
                    id: "hybridclr-design",
                    docPath: "skills/hybridclr-design/MODULE.md",
                    summary: "HybridCLR 8.12–9.2 design rules for AOT metadata, link.xml, hot-update DLL loading and interpreter profiling.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.code-philosophy.hybridclr" },
                    assemblyNames: new[] { "HybridCLR.Runtime", "HybridCLR.Editor" },
                    anchorTypes: new[] { "HybridCLR.RuntimeApi", "HybridCLR.SettingsUtil", "HybridCLR.Editor.SettingsUtil" },
                    namespacePrefixes: new[] { "HybridCLR" },
                    errorTypeHints: new[] { "RuntimeApi", "LoadMetadataForAOTAssembly", "HomologousImageMode", "HybridCLRSettings", "SettingsUtil" },
                    anchoredVersion: "9.2.0",
                    supportedRange: "[8.12.0,10.0.0-0)",
                    intentKeywords: new[] { "hybridclr", "hotupdate", "hot-update", "il2cpp", "loadmetadataforaotassembly", "aot", "热更新", "热更" }),

                new AdvisoryDocEntry(
                    id: "cinemachine-design",
                    docPath: "skills/cinemachine-design/MODULE.md",
                    summary: "Design rules for Cinemachine 2.x/3.x: 2.x-to-3.x class & namespace renames, OrbitalFollow, Impulse, Confiner, Blend.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.cinemachine" },
                    assemblyNames: new[] { "Unity.Cinemachine", "Cinemachine" },
                    anchorTypes: new[] { "Unity.Cinemachine.CinemachineCamera", "Unity.Cinemachine.CinemachineBrain", "Cinemachine.CinemachineVirtualCamera", "Cinemachine.CinemachineBrain" },
                    namespacePrefixes: new[] { "Unity.Cinemachine", "Cinemachine" },
                    errorTypeHints: new[] { "CinemachineCamera", "CinemachineVirtualCamera", "CinemachineFreeLook", "CinemachineBrain", "CinemachineOrbitalFollow", "CinemachineImpulseSource" },
                    anchoredVersion: "3.1.8",
                    supportedRange: "[2.6.0,4.0.0-0)",
                    intentKeywords: new[] { "cinemachine", "vcam", "virtualcamera", "cinemachinecamera", "cinemachinebrain", "orbitalfollow", "freelook", "虚拟相机" }),

                new AdvisoryDocEntry(
                    id: "inputsystem-design",
                    docPath: "skills/inputsystem-design/MODULE.md",
                    summary: "Design rules for Unity Input System 1.7+/1.20.x: InputAction lifecycle, PlayerInput modes, UI input module, callbacks.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.inputsystem" },
                    assemblyNames: new[] { "Unity.InputSystem" },
                    anchorTypes: new[] { "UnityEngine.InputSystem.InputAction", "UnityEngine.InputSystem.PlayerInput" },
                    namespacePrefixes: new[] { "UnityEngine.InputSystem" },
                    errorTypeHints: new[] { "InputAction", "InputActionAsset", "InputActionMap", "PlayerInput", "InputSystemUIInputModule", "InputValue" },
                    anchoredVersion: "1.20.2",
                    supportedRange: "[1.7.0,2.0.0-0)",
                    intentKeywords: new[] { "inputsystem", "input system", "inputaction", "inputactions", "playerinput", "actionmap", "gamepad", "输入系统" }),

                new AdvisoryDocEntry(
                    id: "uitoolkit-design",
                    docPath: "skills/uitoolkit-design/MODULE.md",
                    summary: "Design rules for UI Toolkit (Unity 2022.3 LTS & Unity 6): [UxmlElement] vs UxmlFactory, Runtime Data Binding, PanelSettings, USS.",
                    isDesignDoc: true,
                    // Note: com.unity.modules.uielements is built into every Unity project, so avoid registering it as an active-project trigger.
                    packageIds: new[] { "com.unity.ui" },
                    assemblyNames: Array.Empty<string>(),
                    anchorTypes: Array.Empty<string>(),
                    namespacePrefixes: new[] { "UnityEngine.UIElements", "UnityEditor.UIElements" },
                    errorTypeHints: new[] { "UIDocument", "VisualElement", "UxmlElement", "UxmlFactory", "PanelSettings", "VisualTreeAsset" },
                    anchoredVersion: "6000.5",
                    supportedRange: null,
                    intentKeywords: new[] { "uitoolkit", "ui toolkit", "uielements", "uxml", "uss", "uidocument", "visualelement", "panelsettings", "uxmlelement" }),

                new AdvisoryDocEntry(
                    id: "luban-design",
                    docPath: "skills/luban-design/MODULE.md",
                    summary: "Design rules for Luban config tables: never hand-edit generated code, schema workflow, Binary/JSON loaders, polymorphic beans.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.code-philosophy.luban", "com.focus-creative-games.luban" },
                    assemblyNames: new[] { "Luban.Runtime", "Luban" },
                    anchorTypes: new[] { "Luban.BeanBase", "Luban.ByteBuf", "Bright.Serialization.ByteBuf" },
                    namespacePrefixes: new[] { "Luban", "Bright.Serialization", "cfg" },
                    errorTypeHints: new[] { "BeanBase", "ByteBuf", "Luban" },
                    anchoredVersion: "5.1.0",
                    supportedRange: "[3.0.0,6.0.0-0)",
                    intentKeywords: new[] { "luban", "datatable", "configtable", "bytebuf", "beanbase", "导表", "配置表" }),

                new AdvisoryDocEntry(
                    id: "spine-design",
                    docPath: "skills/spine-design/MODULE.md",
                    summary: "Design rules for spine-unity 4.2/4.3: SkeletonAnimation vs SkeletonGraphic, AnimationState tracks/events, skins, URP RenderGraph.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.esotericsoftware.spine.spine-unity", "com.esotericsoftware.spine.spine-csharp" },
                    assemblyNames: new[] { "spine-unity", "spine-csharp" },
                    anchorTypes: new[] { "Spine.Unity.SkeletonAnimation", "Spine.Unity.SkeletonGraphic", "Spine.Skeleton" },
                    namespacePrefixes: new[] { "Spine.Unity", "Spine" },
                    errorTypeHints: new[] { "SkeletonAnimation", "SkeletonGraphic", "SkeletonDataAsset", "TrackEntry", "SpineAttribute" },
                    anchoredVersion: "4.3.124",
                    supportedRange: "[4.2.0,4.4.0-0)",
                    intentKeywords: new[] { "spine", "skeletonanimation", "skeletongraphic", "trackentry", "骨骼动画" }),

                new AdvisoryDocEntry(
                    id: "r3-design",
                    docPath: "skills/r3-design/MODULE.md",
                    summary: "Design rules for Cysharp R3 1.3.1: Observable, Subject, ReactiveProperty, UnityTimeProvider, RegisterTo lifetime, UniRx migration.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.cysharp.r3" },
                    assemblyNames: new[] { "R3.Unity", "R3" },
                    anchorTypes: new[] { "R3.Observable", "R3.UnityTimeProvider", "R3.ReactiveProperty`1" },
                    namespacePrefixes: new[] { "R3" },
                    errorTypeHints: new[] { "ReactiveProperty", "ReadOnlyReactiveProperty", "UnityTimeProvider", "DisposableBag", "RegisterTo" },
                    anchoredVersion: "1.3.1",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "r3", "reactiveproperty", "observable", "unirx", "timeprovider", "响应式" }),

                new AdvisoryDocEntry(
                    id: "vcontainer-design",
                    docPath: "skills/vcontainer-design/MODULE.md",
                    summary: "Design rules for VContainer 1.19.0: LifetimeScope hierarchy, EntryPoints, RegisterComponentInHierarchy, prefab injection.",
                    isDesignDoc: true,
                    packageIds: new[] { "jp.hadashikick.vcontainer" },
                    assemblyNames: new[] { "VContainer" },
                    anchorTypes: new[] { "VContainer.Unity.LifetimeScope", "VContainer.IContainerBuilder" },
                    namespacePrefixes: new[] { "VContainer" },
                    errorTypeHints: new[] { "LifetimeScope", "IContainerBuilder", "IObjectResolver", "IStartable", "ITickable", "RegisterEntryPoint" },
                    anchoredVersion: "1.19.0",
                    supportedRange: "[1.14.0,2.0.0-0)",
                    intentKeywords: new[] { "vcontainer", "lifetimescope", "dependency injection", "containerbuilder", "istartable", "itickable", "依赖注入" }),

                new AdvisoryDocEntry(
                    id: "fmod-design",
                    docPath: "skills/fmod-design/MODULE.md",
                    summary: "Design rules for FMOD for Unity 2.02/2.03: EventReference, Studio.EventInstance stop/release lifecycle, async banks, 3D attributes.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.fmod.unity" },
                    assemblyNames: new[] { "FMODUnity", "FMODUnityResonance" },
                    anchorTypes: new[] { "FMODUnity.RuntimeManager", "FMODUnity.EventReference", "FMOD.Studio.EventInstance" },
                    namespacePrefixes: new[] { "FMODUnity", "FMOD.Studio", "FMOD" },
                    errorTypeHints: new[] { "EventReference", "EventInstance", "RuntimeManager", "StudioEventEmitter" },
                    anchoredVersion: "2.03.0",
                    supportedRange: "[2.02.0,2.04.0-0)",
                    intentKeywords: new[] { "fmod", "fmodunity", "eventreference", "eventinstance", "runtimemanager", "soundbank", "音效引擎" }),

                // ---- Existing 21 general / workflow / manual advisory docs ----
                new AdvisoryDocEntry(
                    id: "project-scout",
                    docPath: "skills/project-scout/MODULE.md",
                    summary: "Reconnoiter an existing Unity project (version, packages, asmdef, folders, conventions) before proposing changes.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "project-scout", "scout", "reconnoiter", "project structure", "conventions", "onboarding" }),

                new AdvisoryDocEntry(
                    id: "architecture",
                    docPath: "skills/architecture/MODULE.md",
                    summary: "Gameplay and system architecture advice: module boundaries, scene/bootstrap layering, data ownership, execution order.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "architecture", "bootstrap", "layering", "module boundary", "data ownership", "execution order", "架构" }),

                new AdvisoryDocEntry(
                    id: "adr",
                    docPath: "skills/adr/MODULE.md",
                    summary: "Record a Unity architecture decision (ADR) with options, rationale and revisit triggers.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "adr", "architecture decision", "decision record", "tradeoff", "架构决策" }),

                new AdvisoryDocEntry(
                    id: "performance",
                    docPath: "skills/performance/MODULE.md",
                    summary: "High-signal review of Unity performance red flags: Update cadence, hot-path lookups, allocations, pooling, hidden runtime costs.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "performance", "gc alloc", "allocation", "pooling", "update cadence", "bottleneck", "profiler", "性能", "优化" }),

                new AdvisoryDocEntry(
                    id: "asmdef",
                    docPath: "skills/asmdef/MODULE.md",
                    summary: "Advise on Unity assembly definitions (asmdef): module boundaries, compile speed, editor/runtime/test split.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "asmdef", "assembly definition", "compile time", "circular dependency", "程序集" }),

                new AdvisoryDocEntry(
                    id: "blueprints",
                    docPath: "skills/blueprints/MODULE.md",
                    summary: "Starter architecture blueprints for small games (platformer, shooter, runner, puzzle, tower defense, clicker, card).",
                    isDesignDoc: false,
                    intentKeywords: new[] { "blueprint", "starter architecture", "platformer", "tower defense", "roguelike", "clicker", "card game", "蓝图" }),

                new AdvisoryDocEntry(
                    id: "script-roles",
                    docPath: "skills/script-roles/MODULE.md",
                    summary: "Decide a class's role (MonoBehaviour, ScriptableObject, plain C# service, presenter, installer) before generating scripts.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "script-roles", "script role", "class role", "presenter", "installer", "service class" }),

                new AdvisoryDocEntry(
                    id: "scene-contracts",
                    docPath: "skills/scene-contracts/MODULE.md",
                    summary: "Define explicit Unity scene composition contracts: required objects, component dependencies, bootstrap and reference wiring.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "scene-contracts", "scene contract", "scene composition", "scene wiring", "bootstrap scene", "场景契约" }),

                new AdvisoryDocEntry(
                    id: "testability",
                    docPath: "skills/testability/MODULE.md",
                    summary: "Decide what logic leaves MonoBehaviour for pure C# seams, and plan EditMode vs PlayMode tests.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "testability", "unit test", "editmode", "playmode", "nunit", "test seam", "可测试性" }),

                new AdvisoryDocEntry(
                    id: "patterns",
                    docPath: "skills/patterns/MODULE.md",
                    summary: "Choose among ScriptableObject, events, interfaces, state machine, object pool and service-layer designs.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "patterns", "design pattern", "state machine", "object pool", "event channel", "service layer", "设计模式", "状态机", "对象池" }),

                new AdvisoryDocEntry(
                    id: "async",
                    docPath: "skills/async/MODULE.md",
                    summary: "Choose among Update, coroutines, UniTask and timers for runtime work; define cleanup and cancellation ownership.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "async", "coroutine", "ienumerator", "cancellation", "timer", "yield", "协程", "异步" }),

                new AdvisoryDocEntry(
                    id: "inspector",
                    docPath: "skills/inspector/MODULE.md",
                    summary: "Design Inspector authoring UX: SerializeField exposure, Header/Tooltip organization, validation and attributes.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "inspector", "serializefield", "custom inspector", "propertydrawer", "onvalidate", "检视面板" }),

                new AdvisoryDocEntry(
                    id: "scriptdesign",
                    docPath: "skills/scriptdesign/MODULE.md",
                    summary: "Design review of gameplay scripts: responsibility, role choice, coupling, lifecycle, field ownership, testability.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "scriptdesign", "script design", "gameplay script", "coupling", "code review", "refactor script", "脚本设计" }),

                new AdvisoryDocEntry(
                    id: "yaml-editing",
                    docPath: "skills/yaml-editing/MODULE.md",
                    summary: "Last-resort guidance for safely hand-editing Unity YAML.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "yaml-editing", "unity yaml", "fileid", "hand-edit yaml", "scene yaml" }),

                new AdvisoryDocEntry(
                    id: "unity-cli",
                    docPath: "skills/unity-cli/MODULE.md",
                    summary: "Unity CLI 1.0 on the bound project: opt-in cold start, headless test and build, plus the Unity Pipeline workflow.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "unity-cli", "unity cli", "headless", "closed editor", "cli_config" }),

                new AdvisoryDocEntry(
                    id: "manual-gameobject",
                    docPath: "skills/manual-gameobject/MODULE.md",
                    summary: "Manually create GameObjects, organize the Hierarchy, and adjust Transforms using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-gameobject", "manual gameobject", "guide gameobject" }),

                new AdvisoryDocEntry(
                    id: "manual-component",
                    docPath: "skills/manual-component/MODULE.md",
                    summary: "Manually add, configure, reorder, and copy components on GameObjects using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-component", "manual component", "guide component" }),

                new AdvisoryDocEntry(
                    id: "manual-material",
                    docPath: "skills/manual-material/MODULE.md",
                    summary: "Manually create and edit Materials and assign them to objects using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-material", "manual material", "guide material" }),

                new AdvisoryDocEntry(
                    id: "manual-scene",
                    docPath: "skills/manual-scene/MODULE.md",
                    summary: "Manually navigate, save, and manage scenes using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-scene", "manual scene", "guide scene" }),

                new AdvisoryDocEntry(
                    id: "skill-creator",
                    docPath: "skills/skill-creator/MODULE.md",
                    summary: "Guide for authoring user-defined custom UnitySkills skills inside your own Unity project.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "skill-creator", "custom skill", "unityskill attribute", "author skill", "自定义技能" }),

                new AdvisoryDocEntry(
                    id: "evaluation",
                    docPath: "skills/evaluation/MODULE.md",
                    summary: "Run the UnitySkills evaluation set (scored benchmark tasks) on the user's own Unity project.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "unity-skills-eval", "evaluation benchmark", "unity_eval" })
            };
        }
    }
}

// Producer:Betsy
