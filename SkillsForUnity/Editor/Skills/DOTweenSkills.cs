using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// DOTween Pro's DOTweenAnimation editor-time configuration skills.
    /// All access to DOTween / DOTweenAnimation goes through reflection, so the assembly still compiles when DOTween isn't installed.
    /// The two scripting defines DOTWEEN / DOTWEEN_PRO are maintained automatically by DOTweenPresenceDetector;
    /// they're just a fast-path detection signal (skipping detection), not a compile switch.
    /// </summary>
    public static partial class DOTweenSkills
    {
        private static object NoDOTween() => DOTweenReflectionHelper.NoDOTween();
        private static object NoDOTweenPro() => DOTweenReflectionHelper.NoDOTweenPro();

        // ==================================================================================
        // Free version runtime / project diagnostics
        // ==================================================================================

        [UnitySkill("dotween", "Inspect DOTween and its shortcuts, generate scripts, or edit DOTween Pro animations.",
            Category = SkillCategory.DOTween, Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "dotween", "tween", "animation", "sequence", "shortcuts" })]
        [SkillAction("check", "Get DOTween installation status, Pro availability, DOTweenSettings presence, and visible module count. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto,
            Outputs = new[] { "isDOTweenInstalled", "isDOTweenProInstalled", "settingsFound", "moduleCount" })]
        [SkillAction("settings", "Read common fields from Resources/DOTweenSettings.asset. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, Outputs = new[] { "success", "path", "fields" })]
        [SkillAction("find_settings", "Find DOTweenSettings assets in the project. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto,
            Outputs = new[] { "count", "paths", "resourcesLoadPath" })]
        [SkillAction("validate_settings", "Validate basic DOTweenSettings health: missing asset, invalid capacities, SafeMode/logBehaviour visibility. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto,
            Outputs = new[] { "success", "isValid", "issues", "warnings" })]
        [SkillAction("list_modules", "List visible DOTween module and extension types loaded in the current Unity domain. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto,
            Params = new[] { "includeMethods", "methodLimit" }, Outputs = new[] { "count", "types" })]
        [SkillAction("list_shortcuts", "List public DOTween shortcut/extension methods, optionally filtered by target type and method prefix. Works with DOTween Free or Pro.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto,
            Params = new[] { "targetType", "methodPrefix", "limit" }, Outputs = new[] { "count", "methods" })]
        [SkillAction("generate_tween", "Generate a minimal runtime DOTween MonoBehaviour script for DOTween Free/Pro. Does not attach it to scene objects.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "high",
            Params = new[] { "className", "folder", "namespaceName", "targetKind", "tweenKind", "duration", "ease", "loops", "autoPlay", "useSetLink" },
            RequiredParams = new[] { "className" }, Outputs = new[] { "success", "path", "className" })]
        [SkillAction("generate_sequence", "Generate a minimal runtime DOTween Sequence MonoBehaviour script. stepsJson optionally accepts [{op,tweenKind,duration}]. Does not attach it to scene objects.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "high",
            Params = new[] { "className", "folder", "namespaceName", "targetKind", "tweenKind", "duration", "ease", "loops", "autoPlay", "useSetLink", "stepsJson" },
            RequiredParams = new[] { "className" }, Outputs = new[] { "success", "path", "className" })]
        [SkillAction("generate_lifetime", "Generate a DOTween lifetime-safe MonoBehaviour wrapper that uses SetLink by default and kills owned tweens on disable/destroy.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "high",
            Params = new[] { "className", "folder", "namespaceName", "targetKind", "tweenKind", "duration", "ease", "loops", "autoPlay", "useSetLink" },
            RequiredParams = new[] { "className" }, Outputs = new[] { "success", "path", "className" })]
        [SkillAction("add", "Add a DOTweenAnimation component to a GameObject and configure it (DOTween Pro only). " +
            "animationType: Move/LocalMove/Rotate/LocalRotate/Scale/Punch*/Shake*/AnchorPos3D/AnchorPos/UIWidthHeight/Fade/FillAmount/CameraOrthoSize/CameraFieldOfView/Value/Color/CameraBackgroundColor/Text/UIRect. " +
            "Supply the matching endValue* param for the type (V3/V2/Float/Color/String/Rect). " +
            "ease: one of 38 Ease enum names (OutQuad default). loopType: Yoyo/Restart/Incremental. " +
            "An unknown animationType/ease/loopType, a duration <= 0, a loops value other than -1 or >= 1, and a negative delay are all rejected before anything is added to the scene.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationType", "endValueV3", "endValueFloat", "endValueColor", "endValueV2", "endValueString", "endValueRect", "duration", "ease", "loops", "loopType", "delay", "isRelative", "isFrom", "autoPlay", "autoKill", "id", "targetEntityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "component", "animationIndex" })]
        [SkillAction("add_batch", "Add the same DOTweenAnimation to multiple GameObjects. targetsJson is a JSON array of names or paths.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "targetsJson", "animationType", "endValueV3", "endValueFloat", "endValueColor", "endValueV2", "endValueString", "endValueRect", "duration", "ease", "loops", "loopType", "delay", "isRelative", "isFrom", "autoPlay", "autoKill", "id" },
            RequiredParams = new[] { "targetsJson" }, Outputs = new[] { "success", "added", "failed" })]
        [SkillAction("stagger", "Batch-add DOTweenAnimation with incrementing delay (UI cascade entrance). " +
            "Each target i gets delay = baseDelay + i * staggerDelay; both must be >= 0 (DOTween clamps a negative delay away silently, so it is rejected instead).",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "targetsJson", "animationType", "endValueV3", "endValueFloat", "endValueColor", "endValueV2", "duration", "ease", "loops", "loopType", "baseDelay", "staggerDelay", "isFrom", "autoPlay", "autoKill" },
            RequiredParams = new[] { "targetsJson" }, Outputs = new[] { "success", "added" })]
        [SkillAction("set_duration", "Set the duration (seconds) of an existing DOTweenAnimation. duration is required and must be > 0. " +
            "Use animationIndex when a GameObject has multiple DOTweenAnimation components (default 0) — take the index from dotween:list, which numbers per GameObject in component order. " +
            "The response echoes 'applied' plus the value read back off the component.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "duration", "targetEntityId" },
            RequiredParams = new[] { "duration" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "applied", "duration", "gameObject", "animationIndex" })]
        [SkillAction("set_ease", "Set the ease of an existing DOTweenAnimation (Ease enum name, or easeCurveJson for a custom AnimationCurve — easeCurveJson wins when both are sent). " +
            "An unknown ease name or an unparseable easeCurveJson is rejected with the accepted values; the response echoes 'applied' plus the ease read back off the component.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "ease", "easeCurveJson", "targetEntityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "applied", "ease", "gameObject", "animationIndex" })]
        [SkillAction("set_loops", "Set loops count and/or loopType for an existing DOTweenAnimation. loops=-1 means infinite; DOTween has no other negative loop count, so anything below -1 (and 0) is rejected. " +
            "Send loops, loopType, or both — omitting both is refused rather than silently resetting loops to 1. The response echoes 'applied' plus the values read back off the component.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "loops", "loopType", "targetEntityId" },
            RequiresInput = new[] { "gameObject", "loops|loopType" },
            Outputs = new[] { "success", "applied", "loops", "loopType", "gameObject", "animationIndex" })]
        [SkillAction("configure", "Generic field setter for a DOTweenAnimation component. " +
            "Use the dedicated skills (dotween:set_duration, dotween:set_ease or dotween:set_loops) for those common fields — this skill rejects duration/ease/easeType/easeCurve/loops/loopType. " +
            "Valid targets: delay / isRelative / isFrom / autoPlay / autoKill / id / endValueV3 / endValueFloat / endValueColor / optionalFloat0 / etc. " +
            "fieldValue is required (vec/color parsed automatically) — send \"\" to deliberately clear a string field. " +
            "An unknown fieldName is rejected with the settable field list; the response echoes 'applied' plus the value read back off the component.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "fieldName", "fieldValue", "targetEntityId" },
            RequiredParams = new[] { "fieldName", "fieldValue" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "applied", "fieldName", "fieldValue", "gameObject", "animationIndex" })]
        [SkillAction("get_info", "Read all serialized fields of a single DOTweenAnimation component (use animationIndex to pick one).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "targetEntityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "fields" })]
        [SkillAction("list", "List all DOTweenAnimation components under a target (set recursive=true for the whole hierarchy). " +
            "animationIndex is the component order on its own GameObject — the same index every dotween_pro_* setter/remover addresses.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "target", "targetInstanceId", "targetPath", "recursive", "targetEntityId" },
            Outputs = new[] { "success", "count", "animations" })]
        [SkillAction("copy", "Copy all fields of a DOTweenAnimation from sourceTarget[sourceIndex] to destTarget (adds a new component).",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "sourceTarget", "destTarget", "sourceIndex" },
            RequiredParams = new[] { "sourceTarget", "destTarget" }, Outputs = new[] { "success", "skippedFields" })]
        [SkillAction("remove", "Remove a single DOTweenAnimation component by animationIndex (default 0).",
            Operation = SkillOperation.Delete, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "target", "targetInstanceId", "targetPath", "animationIndex", "targetEntityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success" })]
        [SkillAction("configure_settings", "Configure Resources/DOTweenSettings.asset (defaultEaseType/defaultAutoKill/defaultLoopType/safeMode/logBehaviour/tweenersCapacity/sequencesCapacity). " +
            "Any parameter left null is not modified. Fields this DOTween version's DOTweenSettings does not declare are reported in 'unsupported' instead of being silently swallowed as success.",
            Operation = SkillOperation.Modify, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "defaultEaseType", "defaultAutoKill", "defaultLoopType", "safeMode", "logBehaviour", "tweenersCapacity", "sequencesCapacity" },
            Outputs = new[] { "success", "modified", "unsupported" })]
        public static object ManageDotween(string action,
            bool includeMethods = false, int methodLimit = 20, string targetType = null, string methodPrefix = null,
            int limit = 100, string className = null, string folder = "Assets/Scripts/DOTween",
            string namespaceName = null, string targetKind = "Transform", string tweenKind = null,
            float? duration = null, string ease = null, int? loops = null, bool autoPlay = true,
            bool useSetLink = true, string stepsJson = null, string target = null, int targetInstanceId = 0,
            string targetPath = null, string animationType = "Move", string endValueV3 = null,
            float? endValueFloat = null, string endValueColor = null, string endValueV2 = null,
            string endValueString = null, string endValueRect = null, string loopType = null, float delay = 0f,
            bool isRelative = false, bool? isFrom = null, bool autoKill = true, string id = null,
            string targetEntityId = null, string targetsJson = null, float baseDelay = 0f, float staggerDelay = 0.1f,
            int animationIndex = 0, string easeCurveJson = null, string fieldName = null, string fieldValue = null,
            bool recursive = false, string sourceTarget = null, string destTarget = null, int sourceIndex = 0,
            string defaultEaseType = null, bool? defaultAutoKill = null, string defaultLoopType = null,
            bool? safeMode = null, string logBehaviour = null, int? tweenersCapacity = null,
            int? sequencesCapacity = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "check":
                    return DOTweenGetStatus();
                case "settings":
                    return DOTweenSettingsGet();
                case "find_settings":
                    return DOTweenSettingsFind();
                case "validate_settings":
                    return DOTweenSettingsValidate();
                case "list_modules":
                    return DOTweenListModules(includeMethods, methodLimit);
                case "list_shortcuts":
                    return DOTweenListShortcuts(targetType, methodPrefix, limit);
                case "generate_tween":
                    return DOTweenGenerateTweenScript(
                        className, folder, namespaceName, targetKind, tweenKind ?? "DOMove", duration ?? 1f,
                        ease ?? "OutQuad", loops ?? 1, autoPlay, useSetLink);
                case "generate_sequence":
                    return DOTweenGenerateSequenceScript(
                        className, folder, namespaceName, targetKind, tweenKind ?? "DOMove", duration ?? 1f,
                        ease ?? "OutQuad", loops ?? 1, autoPlay, useSetLink, stepsJson);
                case "generate_lifetime":
                    return DOTweenGenerateLifetimeScript(
                        className, folder, namespaceName, targetKind, tweenKind ?? "DOScale", duration ?? 1f,
                        ease ?? "OutQuad", loops ?? 1, autoPlay, useSetLink);
                case "add":
                    return DOTweenProAddAnimation(
                        target, targetInstanceId, targetPath, animationType, endValueV3, endValueFloat,
                        endValueColor, endValueV2, endValueString, endValueRect, duration ?? 1f, ease ?? "OutQuad",
                        loops ?? 1, loopType ?? "Yoyo", delay, isRelative, isFrom ?? false, autoPlay, autoKill, id,
                        targetEntityId);
                case "add_batch":
                    return DOTweenProBatchAddAnimation(
                        targetsJson, animationType, endValueV3, endValueFloat, endValueColor, endValueV2,
                        endValueString, endValueRect, duration ?? 1f, ease ?? "OutQuad", loops ?? 1,
                        loopType ?? "Yoyo", delay, isRelative, isFrom ?? false, autoPlay, autoKill, id);
                case "stagger":
                    return DOTweenProStaggerAnimations(
                        targetsJson, animationType, endValueV3, endValueFloat, endValueColor, endValueV2,
                        duration ?? 0.5f, ease ?? "OutBack", loops ?? 1, loopType ?? "Yoyo", baseDelay, staggerDelay,
                        isFrom ?? true, autoPlay, autoKill);
                case "set_duration":
                    return DOTweenProSetDuration(
                        target, targetInstanceId, targetPath, animationIndex, duration, targetEntityId);
                case "set_ease":
                    return DOTweenProSetEase(
                        target, targetInstanceId, targetPath, animationIndex, ease ?? "OutQuad", easeCurveJson,
                        targetEntityId);
                case "set_loops":
                    return DOTweenProSetLoops(
                        target, targetInstanceId, targetPath, animationIndex, loops, loopType, targetEntityId);
                case "configure":
                    return DOTweenProSetAnimationField(
                        target, targetInstanceId, targetPath, animationIndex, fieldName, fieldValue, targetEntityId);
                case "get_info":
                    return DOTweenProGetAnimation(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
                case "list":
                    return DOTweenProListAnimations(target, targetInstanceId, targetPath, recursive, targetEntityId);
                case "copy":
                    return DOTweenProCopyAnimation(sourceTarget, destTarget, sourceIndex);
                case "remove":
                    return DOTweenProRemoveAnimation(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
                case "configure_settings":
                    return DOTweenSettingsConfigure(
                        defaultEaseType, defaultAutoKill, defaultLoopType, safeMode, logBehaviour, tweenersCapacity,
                        sequencesCapacity);
                default:
                    return new { error = $"Unknown dotween action: {action}." };
            }
        }

        public static object DOTweenGetStatus()
        {
            var dotweenType = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenTypeName);
            var proType = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            var settings = Resources.Load("DOTweenSettings");
            var moduleTypes = FindDOTweenTypes(t => IsDOTweenModuleType(t)).ToList();

            return new
            {
                isDOTweenInstalled = dotweenType != null,
                isDOTweenProInstalled = proType != null,
                dotweenType = dotweenType?.AssemblyQualifiedName,
                dotweenAnimationType = proType?.AssemblyQualifiedName,
                settingsFound = settings != null,
                settingsPath = settings != null ? AssetDatabase.GetAssetPath(settings) : null,
                moduleCount = moduleTypes.Count,
                modules = moduleTypes.Select(t => t.FullName).OrderBy(n => n).ToArray()
            };
        }

        public static object DOTweenSettingsGet()
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();

            var settings = Resources.Load("DOTweenSettings");
            if (settings == null) return DOTweenSettingsMissing();

            return new
            {
                success = true,
                path = AssetDatabase.GetAssetPath(settings),
                fields = ReadDOTweenSettingsFields(settings)
            };
        }

        public static object DOTweenSettingsFind()
        {
            var paths = FindDOTweenSettingsPaths();
            var settings = Resources.Load("DOTweenSettings");
            return new
            {
                count = paths.Count,
                paths,
                resourcesLoadFound = settings != null,
                resourcesLoadPath = settings != null ? AssetDatabase.GetAssetPath(settings) : null
            };
        }

        public static object DOTweenSettingsValidate()
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();

            var settings = Resources.Load("DOTweenSettings");
            var issues = new List<string>();
            var warnings = new List<string>();
            var paths = FindDOTweenSettingsPaths();

            if (settings == null)
            {
                issues.Add("DOTweenSettings.asset was not found via Resources.Load(\"DOTweenSettings\"). Run Tools > Demigiant > DOTween Utility Panel > Setup DOTween.");
            }
            if (paths.Count > 1)
            {
                warnings.Add($"Found {paths.Count} DOTweenSettings assets. DOTween loads by Resources path, so duplicate settings can be confusing.");
            }

            Dictionary<string, object> fields = null;
            if (settings != null)
            {
                fields = ReadDOTweenSettingsFields(settings);
                ValidateCapacity(fields, "defaultTweensCapacity", issues);
                ValidateCapacity(fields, "defaultSequencesCapacity", issues);
                if (fields.TryGetValue("useSafeMode", out var safeMode) && safeMode is bool b && !b)
                    warnings.Add("useSafeMode is disabled. This is valid, but destroyed/missing targets will be less forgiving.");
            }

            return new
            {
                success = true,
                isValid = issues.Count == 0,
                issues,
                warnings,
                paths,
                fields
            };
        }

        public static object DOTweenListModules(bool includeMethods = false, int methodLimit = 20)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();

            var types = FindDOTweenTypes(t => IsDOTweenModuleType(t) || IsDOTweenExtensionContainer(t))
                .OrderBy(t => t.FullName)
                .Select(t => new
                {
                    name = t.Name,
                    fullName = t.FullName,
                    assembly = t.Assembly.GetName().Name,
                    publicStaticMethodCount = t.GetMethods(BindingFlags.Public | BindingFlags.Static).Length,
                    methods = includeMethods
                        ? t.GetMethods(BindingFlags.Public | BindingFlags.Static)
                            .Select(m => m.Name)
                            .Distinct()
                            .OrderBy(n => n)
                            .Take(Mathf.Max(methodLimit, 1))
                            .ToArray()
                        : null
                })
                .ToArray();

            return new { count = types.Length, types };
        }

        public static object DOTweenListShortcuts(string targetType = null, string methodPrefix = null, int limit = 100)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();

            var methods = FindDOTweenTypes(IsDOTweenExtensionContainer)
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(IsExtensionMethod)
                .Select(ToShortcutInfo)
                .Where(m => string.IsNullOrEmpty(targetType) ||
                            (m.targetType != null && m.targetType.IndexOf(targetType, StringComparison.OrdinalIgnoreCase) >= 0))
                .Where(m => string.IsNullOrEmpty(methodPrefix) ||
                            m.name.StartsWith(methodPrefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(m => m.targetType)
                .ThenBy(m => m.name)
                .Take(Mathf.Max(limit, 1))
                .ToArray();

            return new { count = methods.Length, methods };
        }

        public static object DOTweenGenerateTweenScript(
            string className,
            string folder = "Assets/Scripts/DOTween",
            string namespaceName = null,
            string targetKind = "Transform",
            string tweenKind = "DOMove",
            float duration = 1f,
            string ease = "OutQuad",
            int loops = 1,
            bool autoPlay = true,
            bool useSetLink = true)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!TryResolveGeneratorEase(ease, out ease, out var easeErr)) return easeErr;
            var spec = ResolveRuntimeTweenSpec(targetKind, tweenKind);
            if (spec == null) return UnsupportedTween(targetKind, tweenKind);

            var content = BuildTweenScript(className, namespaceName, spec, duration, ease, loops, autoPlay, useSetLink);
            return WriteGeneratedScript(className, folder, content);
        }

        public static object DOTweenGenerateSequenceScript(
            string className,
            string folder = "Assets/Scripts/DOTween",
            string namespaceName = null,
            string targetKind = "Transform",
            string tweenKind = "DOMove",
            float duration = 1f,
            string ease = "OutQuad",
            int loops = 1,
            bool autoPlay = true,
            bool useSetLink = true,
            string stepsJson = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!TryResolveGeneratorEase(ease, out ease, out var easeErr)) return easeErr;
            var steps = ParseSequenceSteps(stepsJson, tweenKind, duration);
            if (steps == null) return new { error = "stepsJson must be a JSON array of { op: Append|Join|AppendInterval, tweenKind, duration }." };

            var specs = new List<(string op, RuntimeTweenSpec spec, float duration)>();
            foreach (var step in steps)
            {
                if (string.Equals(step.op, "AppendInterval", StringComparison.OrdinalIgnoreCase))
                {
                    specs.Add(("AppendInterval", null, Mathf.Max(step.duration, 0f)));
                    continue;
                }
                var op = string.Equals(step.op, "Join", StringComparison.OrdinalIgnoreCase) ? "Join" : "Append";
                var spec = ResolveRuntimeTweenSpec(targetKind, step.tweenKind ?? tweenKind);
                if (spec == null) return UnsupportedTween(targetKind, step.tweenKind ?? tweenKind);
                specs.Add((op, spec, step.duration > 0f ? step.duration : duration));
            }

            var content = BuildSequenceScript(className, namespaceName, targetKind, specs, duration, ease, loops, autoPlay, useSetLink);
            return WriteGeneratedScript(className, folder, content);
        }

        public static object DOTweenGenerateLifetimeScript(
            string className,
            string folder = "Assets/Scripts/DOTween",
            string namespaceName = null,
            string targetKind = "Transform",
            string tweenKind = "DOScale",
            float duration = 1f,
            string ease = "OutQuad",
            int loops = 1,
            bool autoPlay = true,
            bool useSetLink = true)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!TryResolveGeneratorEase(ease, out ease, out var easeErr)) return easeErr;
            var spec = ResolveRuntimeTweenSpec(targetKind, tweenKind);
            if (spec == null) return UnsupportedTween(targetKind, tweenKind);

            var content = BuildLifetimeScript(className, namespaceName, spec, duration, ease, loops, autoPlay, useSetLink);
            return WriteGeneratedScript(className, folder, content);
        }

        // ==================================================================================
        // A. Generation
        // ==================================================================================

        public static object DOTweenProAddAnimation(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            string animationType = "Move",
            string endValueV3 = null,
            float? endValueFloat = null,
            string endValueColor = null,
            string endValueV2 = null,
            string endValueString = null,
            string endValueRect = null,
            float duration = 1f,
            string ease = "OutQuad",
            int loops = 1,
            string loopType = "Yoyo",
            float delay = 0f,
            bool isRelative = false,
            bool isFrom = false,
            bool autoPlay = true,
            bool autoKill = true,
            string id = null, string targetEntityId = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return NoDOTweenPro();

            if (ValidateAnimationSpec(animationType, ease, loopType, duration, loops, delay) is object specErr)
                return specErr;

            var (go, err) = GameObjectFinder.FindOrError(name: target, instanceId: targetInstanceId, path: targetPath, entityId: targetEntityId);
            if (err != null) return err;

            var result = AddAnimationCore(go, animationType, endValueV3, endValueFloat, endValueColor,
                endValueV2, endValueString, endValueRect,
                duration, ease, loops, loopType, delay, isRelative, isFrom, autoPlay, autoKill, id);
            return result;
        }

        public static object DOTweenProBatchAddAnimation(
            string targetsJson,
            string animationType = "Move",
            string endValueV3 = null,
            float? endValueFloat = null,
            string endValueColor = null,
            string endValueV2 = null,
            string endValueString = null,
            string endValueRect = null,
            float duration = 1f,
            string ease = "OutQuad",
            int loops = 1,
            string loopType = "Yoyo",
            float delay = 0f,
            bool isRelative = false,
            bool isFrom = false,
            bool autoPlay = true,
            bool autoKill = true,
            string id = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return NoDOTweenPro();

            var targets = ParseTargetList(targetsJson);
            if (targets == null) return new { error = "targetsJson must be a JSON array of strings" };

            // Reject once up front rather than per-item: these parameters are shared by every target, so a
            // per-item failure would just echo the same caller error N times, and by the time the caller sees it
            // the earlier targets have already been added.
            if (ValidateAnimationSpec(animationType, ease, loopType, duration, loops, delay) is object specErr)
                return specErr;

            var added = new List<object>();
            var failed = new List<object>();
            foreach (var t in targets)
            {
                var (go, err) = GameObjectFinder.FindOrError(name: t);
                if (err != null) { failed.Add(new { target = t, error = err }); continue; }

                var r = AddAnimationCore(go, animationType, endValueV3, endValueFloat, endValueColor,
                    endValueV2, endValueString, endValueRect,
                    duration, ease, loops, loopType, delay, isRelative, isFrom, autoPlay, autoKill, id);
                if (IsSuccess(r)) added.Add(new { target = t, result = r });
                else failed.Add(new { target = t, error = r });
            }
            return new { success = failed.Count == 0, added, failed };
        }

        public static object DOTweenProStaggerAnimations(
            string targetsJson,
            string animationType = "Move",
            string endValueV3 = null,
            float? endValueFloat = null,
            string endValueColor = null,
            string endValueV2 = null,
            float duration = 0.5f,
            string ease = "OutBack",
            int loops = 1,
            string loopType = "Yoyo",
            float baseDelay = 0f,
            float staggerDelay = 0.1f,
            bool isFrom = true,
            bool autoPlay = true,
            bool autoKill = true)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return NoDOTweenPro();

            var targets = ParseTargetList(targetsJson);
            if (targets == null) return new { error = "targetsJson must be a JSON array of strings" };

            // A negative baseDelay / staggerDelay must be rejected: DOTween silently clamps a negative delay
            // away, so the staggered cascade effect reported back to the caller (and the per-item echoed delay) wouldn't actually exist.
            if (InvalidNonNegativeError(baseDelay, "baseDelay") is object baseErr) return baseErr;
            if (InvalidNonNegativeError(staggerDelay, "staggerDelay") is object staggerErr) return staggerErr;
            if (ValidateAnimationSpec(animationType, ease, loopType, duration, loops, baseDelay) is object specErr)
                return specErr;

            var added = new List<object>();
            var failed = new List<object>();
            for (int i = 0; i < targets.Count; i++)
            {
                var (go, err) = GameObjectFinder.FindOrError(name: targets[i]);
                if (err != null) { failed.Add(new { target = targets[i], error = err }); continue; }
                float delay = baseDelay + i * staggerDelay;
                var r = AddAnimationCore(go, animationType, endValueV3, endValueFloat, endValueColor,
                    endValueV2, null, null,
                    duration, ease, loops, loopType, delay, false, isFrom, autoPlay, autoKill, null);
                if (IsSuccess(r)) added.Add(new { target = targets[i], delay, result = r });
                else failed.Add(new { target = targets[i], error = r });
            }
            return new { success = failed.Count == 0, added, failed };
        }
    }
}

// Producer:Betsy
