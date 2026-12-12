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
    public static partial class DOTweenSkills
    {
        private static object ValidateAnimationSpec(
            string animationType, string ease, string loopType, float duration, int loops, float delay)
        {
            if (InvalidPositiveError(duration, "duration") is object durationErr) return durationErr;
            if (InvalidLoopsError(loops) is object loopsErr) return loopsErr;
            if (InvalidNonNegativeError(delay, "delay") is object delayErr) return delayErr;

            var type = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            if (type == null) return NoDOTweenPro();

            if (InvalidEnumFieldError(type, DOTweenReflectionHelper.AnimationTypeFieldCandidates, "animationType", animationType) is object typeErr)
                return typeErr;
            if (InvalidEnumFieldError(type, DOTweenReflectionHelper.EaseFieldCandidates, "ease", ease) is object easeErr)
                return easeErr;
            if (InvalidEnumFieldError(type, DOTweenReflectionHelper.LoopTypeFieldCandidates, "loopType", loopType) is object loopTypeErr)
                return loopTypeErr;

            return null;
        }

        /// <summary>
        /// Resolves the generators' ease to a declared Ease name (case-insensitively, since the script needs the exact
        /// identifier); blank means the OutQuad default. SanitizeEnumName alone wrote any identifier-shaped value into
        /// the script (Ease.Foobar fails to compile) and silently swapped anything else for OutQuad.
        /// </summary>
        internal static bool TryResolveGeneratorEase(string ease, out string canonical, out object error)
        {
            error = null;
            var requested = string.IsNullOrWhiteSpace(ease) ? "OutQuad" : ease.Trim();
            canonical = requested;
            var names = DOTweenReflectionHelper.EnumNames(DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.EaseEnumTypeName));
            if (names.Length == 0) return true;
            var match = names.FirstOrDefault(n => string.Equals(n, requested, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                canonical = match;
                return true;
            }
            error = SkillParamUtil.InvalidValueError(ease, "ease", names);
            return false;
        }

        private static object InvalidEnumFieldError(Type owner, string[] candidates, string paramName, string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            if (DOTweenReflectionHelper.EnumFieldAccepts(owner, candidates, value)) return null;
            return SkillParamUtil.InvalidValueError(value, paramName,
                DOTweenReflectionHelper.EnumNamesForField(owner, candidates));
        }

        private static IEnumerable<Type> FindDOTweenTypes(Func<Type, bool> predicate)
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic)
                .SelectMany(a =>
                {
                    try { return a.GetTypes(); }
                    catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }
                    catch { return Array.Empty<Type>(); }
                })
                .Where(t => t != null && !string.IsNullOrEmpty(t.FullName) && t.FullName.StartsWith("DG.Tweening", StringComparison.Ordinal))
                .Where(predicate);
        }

        private static bool IsDOTweenModuleType(Type t)
        {
            return t.IsClass && t.IsAbstract && t.IsSealed && t.Name.StartsWith("DOTweenModule", StringComparison.Ordinal);
        }

        private static bool IsDOTweenExtensionContainer(Type t)
        {
            return t.IsClass && t.IsAbstract && t.IsSealed &&
                   (t.Name.IndexOf("ShortcutExtensions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Name.IndexOf("TweenExtensions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Name.IndexOf("TweenSettingsExtensions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Name.StartsWith("DOTweenModule", StringComparison.Ordinal));
        }

        private static bool IsExtensionMethod(MethodInfo method)
        {
            return method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false) &&
                   method.GetParameters().Length > 0;
        }

        private static ShortcutInfo ToShortcutInfo(MethodInfo method)
        {
            var parameters = method.GetParameters();
            return new ShortcutInfo
            {
                name = method.Name,
                declaringType = method.DeclaringType?.FullName,
                targetType = parameters.Length > 0 ? FriendlyTypeName(parameters[0].ParameterType) : null,
                returnType = FriendlyTypeName(method.ReturnType),
                signature = $"{FriendlyTypeName(method.ReturnType)} {method.Name}({string.Join(", ", parameters.Select(p => FriendlyTypeName(p.ParameterType) + " " + p.Name))})"
            };
        }

        private static string FriendlyTypeName(Type type)
        {
            if (type == null) return null;
            if (!type.IsGenericType) return type.FullName ?? type.Name;
            var name = type.Name;
            var tick = name.IndexOf('`');
            if (tick >= 0) name = name.Substring(0, tick);
            return $"{type.Namespace}.{name}<{string.Join(",", type.GetGenericArguments().Select(FriendlyTypeName))}>";
        }

        private static List<string> FindDOTweenSettingsPaths()
        {
            return AssetDatabase.FindAssets("DOTweenSettings t:ScriptableObject")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && string.Equals(Path.GetFileNameWithoutExtension(p), "DOTweenSettings", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p)
                .ToList();
        }

        private static object DOTweenSettingsMissing() => new
        {
            error = "DOTweenSettings.asset not found in any Resources folder. Open Tools > Demigiant > DOTween Utility Panel and click 'Setup DOTween...' once to generate it."
        };

        private static Dictionary<string, object> ReadDOTweenSettingsFields(object settings)
        {
            var names = new[]
            {
                "useSafeMode", "safeModeOptions", "timeScale", "useSmoothDeltaTime", "maxSmoothUnscaledTime",
                "rewindCallbackMode", "showUnityEditorReport", "logBehaviour", "drawGizmos",
                "defaultRecyclable", "defaultAutoPlay", "defaultUpdateType", "defaultTimeScaleIndependent",
                "defaultEaseType", "defaultEaseOvershootOrAmplitude", "defaultEasePeriod", "defaultAutoKill",
                "defaultLoopType", "defaultTweensCapacity", "defaultSequencesCapacity"
            };
            var fields = new Dictionary<string, object>();
            foreach (var name in names)
            {
                var field = DOTweenReflectionHelper.ResolveField(settings.GetType(), name);
                if (field != null) fields[name] = StringifySettingsValue(field.GetValue(settings));
            }
            return fields;
        }

        private static object StringifySettingsValue(object value)
        {
            if (value == null) return null;
            if (value is Enum e) return e.ToString();
            if (value is UnityEngine.Object o) return o != null ? AssetDatabase.GetAssetPath(o) : null;
            var type = value.GetType();
            if (type.IsPrimitive || value is string || value is decimal) return value;
            return value.ToString();
        }

        private static void ValidateCapacity(Dictionary<string, object> fields, string fieldName, List<string> issues)
        {
            if (!fields.TryGetValue(fieldName, out var value)) return;
            if (value is int i && i <= 0) issues.Add($"{fieldName} should be greater than 0.");
        }

        internal static RuntimeTweenSpec ResolveRuntimeTweenSpec(string targetKind, string tweenKind)
        {
            targetKind = string.IsNullOrWhiteSpace(targetKind) ? "Transform" : targetKind.Trim();
            tweenKind = string.IsNullOrWhiteSpace(tweenKind) ? "DOMove" : tweenKind.Trim();
            var key = $"{targetKind}:{tweenKind}".ToLowerInvariant();

            RuntimeTweenSpec TransformSpec(string method, string valueType, string defaultValue, string fieldName, string call) => new RuntimeTweenSpec
            {
                targetKind = "Transform", tweenKind = method, fieldType = "Transform", fieldName = "targetTransform",
                fieldInitializer = "targetTransform = transform;", valueType = valueType, valueField = fieldName,
                defaultValue = defaultValue, methodCall = call
            };

            switch (key)
            {
                case "transform:domove": return TransformSpec("DOMove", "Vector3", "new Vector3(0f, 1f, 0f)", "endPosition", "targetTransform.DOMove(endPosition, duration)");
                case "transform:dolocalmove": return TransformSpec("DOLocalMove", "Vector3", "new Vector3(0f, 1f, 0f)", "endLocalPosition", "targetTransform.DOLocalMove(endLocalPosition, duration)");
                case "transform:dorotate": return TransformSpec("DORotate", "Vector3", "new Vector3(0f, 180f, 0f)", "endRotation", "targetTransform.DORotate(endRotation, duration)");
                case "transform:dolocalrotate": return TransformSpec("DOLocalRotate", "Vector3", "new Vector3(0f, 180f, 0f)", "endLocalRotation", "targetTransform.DOLocalRotate(endLocalRotation, duration)");
                case "transform:doscale": return TransformSpec("DOScale", "Vector3", "Vector3.one * 1.2f", "endScale", "targetTransform.DOScale(endScale, duration)");
                case "transform:dopunchposition": return TransformSpec("DOPunchPosition", "Vector3", "new Vector3(0f, 0.25f, 0f)", "punch", "targetTransform.DOPunchPosition(punch, duration)");
                case "transform:doshakeposition": return TransformSpec("DOShakePosition", "Vector3", "new Vector3(0.25f, 0.25f, 0f)", "strength", "targetTransform.DOShakePosition(duration, strength)");
                case "recttransform:doanchorpos": return RectSpec("DOAnchorPos", "Vector2", "new Vector2(0f, 100f)", "endAnchorPosition", "targetRectTransform.DOAnchorPos(endAnchorPosition, duration)");
                case "recttransform:dosizedelta": return RectSpec("DOSizeDelta", "Vector2", "new Vector2(200f, 80f)", "endSizeDelta", "targetRectTransform.DOSizeDelta(endSizeDelta, duration)");
                case "canvasgroup:dofade": return UiSpec("CanvasGroup", "targetCanvasGroup", "targetCanvasGroup = GetComponent<CanvasGroup>();", "DOFade", "float", "0f", "endAlpha", "targetCanvasGroup.DOFade(endAlpha, duration)");
                case "graphic:docolor": return UiSpec("Graphic", "targetGraphic", "targetGraphic = GetComponent<Graphic>();", "DOColor", "Color", "Color.white", "endColor", "targetGraphic.DOColor(endColor, duration)");
                case "graphic:dofade": return UiSpec("Graphic", "targetGraphic", "targetGraphic = GetComponent<Graphic>();", "DOFade", "float", "0f", "endAlpha", "targetGraphic.DOFade(endAlpha, duration)");
                case "image:docolor": return UiSpec("Image", "targetImage", "targetImage = GetComponent<Image>();", "DOColor", "Color", "Color.white", "endColor", "targetImage.DOColor(endColor, duration)");
                case "image:dofade": return UiSpec("Image", "targetImage", "targetImage = GetComponent<Image>();", "DOFade", "float", "0f", "endAlpha", "targetImage.DOFade(endAlpha, duration)");
                case "generic:dotween.to": return new RuntimeTweenSpec
                {
                    targetKind = "Generic", tweenKind = "DOTween.To", fieldType = null, fieldName = null,
                    valueType = "float", valueField = "endValue", defaultValue = "1f", genericDOTweenTo = true,
                    methodCall = "DOTween.To(() => currentValue, value => currentValue = value, endValue, duration)"
                };
                default: return null;
            }
        }

        private static RuntimeTweenSpec RectSpec(string method, string valueType, string defaultValue, string fieldName, string call) => new RuntimeTweenSpec
        {
            targetKind = "RectTransform", tweenKind = method, fieldType = "RectTransform", fieldName = "targetRectTransform",
            fieldInitializer = "targetRectTransform = transform as RectTransform;", valueType = valueType, valueField = fieldName,
            defaultValue = defaultValue, methodCall = call
        };

        private static RuntimeTweenSpec UiSpec(string type, string field, string initializer, string method, string valueType, string defaultValue, string valueField, string call) => new RuntimeTweenSpec
        {
            targetKind = type, tweenKind = method, fieldType = type, fieldName = field, fieldInitializer = initializer,
            valueType = valueType, valueField = valueField, defaultValue = defaultValue, methodCall = call,
            extraUsing = ExtraUsingForTargetKind(type)
        };

        /// <summary>
        /// The extra <c>using</c> a generated script needs for its target type — only emitted when that type actually lives in that namespace.
        ///
        /// <para>A few "looks like UI" targets can't share one hardcoded <c>using UnityEngine.UI;</c>:
        /// <c>CanvasGroup</c> belongs to <c>UnityEngine</c> (UIModule, always present), while
        /// <c>Graphic</c> / <c>Image</c> belong to <c>UnityEngine.UI</c>, shipped with com.unity.ugui.
        /// In a project without that package installed, a generated CanvasGroup file would fail to compile with
        /// CS0246 over a namespace it never actually references. Generation is pure string concatenation, so the
        /// only thing that can decide this is the namespace the target type itself lives in.</para>
        /// </summary>
        private static string ExtraUsingForTargetKind(string targetKind)
        {
            switch (targetKind)
            {
                case "Graphic":
                case "Image":
                case "Text":
                    return "using UnityEngine.UI;";
                default:
                    // Transform / RectTransform / CanvasGroup / Generic are all in the UnityEngine namespace.
                    return null;
            }
        }

        private static object UnsupportedTween(string targetKind, string tweenKind) => new
        {
            error = $"Unsupported DOTween Free runtime tween targetKind='{targetKind}', tweenKind='{tweenKind}'. Supported targetKind/tweenKind pairs: Transform DOMove/DOLocalMove/DORotate/DOLocalRotate/DOScale/DOPunchPosition/DOShakePosition; RectTransform DOAnchorPos/DOSizeDelta; CanvasGroup DOFade; Graphic/Image DOColor/DOFade; Generic DOTween.To."
        };

        private static List<SequenceStepSpec> ParseSequenceSteps(string stepsJson, string tweenKind, float duration)
        {
            if (string.IsNullOrWhiteSpace(stepsJson))
            {
                return new List<SequenceStepSpec>
                {
                    new SequenceStepSpec { op = "Append", tweenKind = tweenKind, duration = duration },
                    new SequenceStepSpec { op = "AppendInterval", duration = 0.1f },
                    new SequenceStepSpec { op = "Append", tweenKind = tweenKind, duration = duration }
                };
            }
            try { return JsonConvert.DeserializeObject<List<SequenceStepSpec>>(stepsJson); }
            catch { return null; }
        }

        private static object WriteGeneratedScript(string className, string folder, string content)
        {
            if (string.IsNullOrWhiteSpace(className)) return new { error = "className is required" };
            if (!IsValidClassName(className)) return new { error = "className must be a valid C# identifier and must not contain path separators" };
            if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);

            var path = Path.Combine(folder, className + ".cs").Replace("\\", "/");
            if (File.Exists(path)) return new { error = $"Script already exists: {path}" };

            File.WriteAllText(path, content, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(path);
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
            return new { success = true, path, className, nextAction = "Unity may start compiling. After compilation finishes, call script:analyze with the generated scriptPath if needed." };
        }

        private static bool IsValidClassName(string className)
        {
            if (string.IsNullOrWhiteSpace(className)) return false;
            if (className.Contains("/") || className.Contains("\\") || className.Contains("..")) return false;
            if (!(char.IsLetter(className[0]) || className[0] == '_')) return false;
            return className.All(c => char.IsLetterOrDigit(c) || c == '_');
        }

        private static string BuildTweenScript(string className, string namespaceName, RuntimeTweenSpec spec, float duration, string ease, int loops, bool autoPlay, bool useSetLink)
        {
            var body = BuildScriptBody(className, spec, duration, ease, loops, autoPlay, useSetLink, "Tween");
            return WrapGeneratedNamespace(namespaceName, body);
        }

        private static string BuildLifetimeScript(string className, string namespaceName, RuntimeTweenSpec spec, float duration, string ease, int loops, bool autoPlay, bool useSetLink)
        {
            var body = BuildScriptBody(className, spec, duration, ease, loops, autoPlay, useSetLink, "Tween", includeRestart: true);
            return WrapGeneratedNamespace(namespaceName, body);
        }

        private static string BuildSequenceScript(string className, string namespaceName, string targetKind, List<(string op, RuntimeTweenSpec spec, float duration)> specs, float duration, string ease, int loops, bool autoPlay, bool useSetLink)
        {
            var usings = new SortedSet<string> { "using DG.Tweening;", "using UnityEngine;" };
            foreach (var item in specs.Where(i => i.spec != null && !string.IsNullOrEmpty(i.spec.extraUsing))) usings.Add(item.spec.extraUsing);
            var fieldSpecs = specs.Where(i => i.spec != null && !i.spec.genericDOTweenTo).Select(i => i.spec).GroupBy(s => s.fieldName).Select(g => g.First()).ToList();
            var valueSpecs = specs.Where(i => i.spec != null).Select(i => i.spec).GroupBy(s => s.valueField).Select(g => g.First()).ToList();

            // Must build the Play() method body first, since it determines whether the duration field gets
            // declared at all. If every step baked its own duration into a literal (methodCall.Replace("duration", …)),
            // [SerializeField] float duration would go unreferenced and every generated sequence script would
            // report CS0414. Steps whose duration equals the top-level value now read that field instead: the
            // Inspector knob remains usable in the common case, and the field only disappears when nothing uses it.
            var playLines = BuildSequenceSteps(specs, duration, out bool usesDurationField);

            var sb = new StringBuilder();
            sb.AppendLine(string.Join("\n", usings));
            sb.AppendLine();
            sb.AppendLine($"public class {className} : MonoBehaviour");
            sb.AppendLine("{");
            foreach (var spec in fieldSpecs) sb.AppendLine($"    [SerializeField] private {spec.fieldType} {spec.fieldName};");
            foreach (var spec in valueSpecs) sb.AppendLine($"    [SerializeField] private {spec.valueType} {spec.valueField} = {spec.defaultValue};");
            if (usesDurationField) sb.AppendLine($"    [SerializeField] private float duration = {FloatLiteral(duration)};");
            sb.AppendLine($"    [SerializeField] private Ease ease = Ease.{SanitizeEnumName(ease, "OutQuad")};");
            sb.AppendLine($"    [SerializeField] private int loops = {loops};");
            sb.AppendLine($"    [SerializeField] private bool autoPlay = {BoolLiteral(autoPlay)};");
            sb.AppendLine("    private Sequence sequence;");
            if (specs.Any(i => i.spec != null && i.spec.genericDOTweenTo)) sb.AppendLine("    private float currentValue;");
            sb.AppendLine();
            sb.AppendLine("    private void Awake()");
            sb.AppendLine("    {");
            foreach (var spec in fieldSpecs) sb.AppendLine($"        if ({spec.fieldName} == null) {spec.fieldInitializer}");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    private void OnEnable()");
            sb.AppendLine("    {");
            sb.AppendLine("        if (autoPlay) Play();");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public void Play()");
            sb.AppendLine("    {");
            sb.AppendLine("        KillTween();");
            sb.AppendLine("        sequence = DOTween.Sequence();");
            foreach (var line in playLines) sb.AppendLine(line);
            sb.AppendLine("        sequence.SetEase(ease).SetLoops(loops);");
            if (useSetLink) sb.AppendLine("        sequence.SetLink(gameObject);");
            sb.AppendLine("    }");
            AppendKillMethods(sb, "sequence");
            sb.AppendLine("}");
            return WrapGeneratedNamespace(namespaceName, sb.ToString());
        }

        /// <summary>
        /// Generates the Play() method body for a Sequence, and reports back whether any line reads the
        /// <c>duration</c> field. Steps whose duration matches the top-level value are generated referencing the
        /// field; only steps that actually differ get baked into a literal.
        /// </summary>
        internal static List<string> BuildSequenceSteps(
            List<(string op, RuntimeTweenSpec spec, float duration)> specs, float duration, out bool usesDurationField)
        {
            var lines = new List<string>();
            usesDurationField = false;
            if (specs == null) return lines;

            foreach (var item in specs)
            {
                bool matchesTopLevel = Mathf.Approximately(item.duration, duration);
                if (item.op == "AppendInterval")
                {
                    lines.Add($"        sequence.AppendInterval({(matchesTopLevel ? "duration" : FloatLiteral(item.duration))});");
                    usesDurationField |= matchesTopLevel;
                    continue;
                }

                var call = item.spec.methodCall;
                if (matchesTopLevel && call.Contains("duration"))
                    usesDurationField = true;
                else
                    call = call.Replace("duration", FloatLiteral(item.duration));
                lines.Add($"        sequence.{item.op}({call});");
            }
            return lines;
        }

        private static string BuildScriptBody(string className, RuntimeTweenSpec spec, float duration, string ease, int loops, bool autoPlay, bool useSetLink, string tweenType, bool includeRestart = false)
        {
            var usings = new SortedSet<string> { "using DG.Tweening;", "using UnityEngine;" };
            if (!string.IsNullOrEmpty(spec.extraUsing)) usings.Add(spec.extraUsing);
            var sb = new StringBuilder();
            sb.AppendLine(string.Join("\n", usings));
            sb.AppendLine();
            sb.AppendLine($"public class {className} : MonoBehaviour");
            sb.AppendLine("{");
            if (!spec.genericDOTweenTo) sb.AppendLine($"    [SerializeField] private {spec.fieldType} {spec.fieldName};");
            sb.AppendLine($"    [SerializeField] private {spec.valueType} {spec.valueField} = {spec.defaultValue};");
            sb.AppendLine($"    [SerializeField] private float duration = {FloatLiteral(duration)};");
            sb.AppendLine($"    [SerializeField] private Ease ease = Ease.{SanitizeEnumName(ease, "OutQuad")};");
            sb.AppendLine($"    [SerializeField] private int loops = {loops};");
            sb.AppendLine($"    [SerializeField] private bool autoPlay = {BoolLiteral(autoPlay)};");
            sb.AppendLine($"    private {tweenType} tween;");
            if (spec.genericDOTweenTo) sb.AppendLine("    private float currentValue;");
            sb.AppendLine();
            if (!spec.genericDOTweenTo)
            {
                sb.AppendLine("    private void Awake()");
                sb.AppendLine("    {");
                sb.AppendLine($"        if ({spec.fieldName} == null) {spec.fieldInitializer}");
                sb.AppendLine("    }");
                sb.AppendLine();
            }
            sb.AppendLine("    private void OnEnable()");
            sb.AppendLine("    {");
            sb.AppendLine("        if (autoPlay) Play();");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public void Play()");
            sb.AppendLine("    {");
            sb.AppendLine("        KillTween();");
            sb.AppendLine($"        tween = {spec.methodCall}.SetEase(ease).SetLoops(loops);");
            if (useSetLink) sb.AppendLine("        tween.SetLink(gameObject);");
            sb.AppendLine("    }");
            if (includeRestart)
            {
                sb.AppendLine();
                sb.AppendLine("    public void RestartTween()");
                sb.AppendLine("    {");
                sb.AppendLine("        if (tween != null && tween.IsActive()) tween.Restart();");
                sb.AppendLine("        else Play();");
                sb.AppendLine("    }");
            }
            AppendKillMethods(sb, "tween");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void AppendKillMethods(StringBuilder sb, string fieldName)
        {
            sb.AppendLine();
            sb.AppendLine("    public void KillTween()");
            sb.AppendLine("    {");
            sb.AppendLine($"        if ({fieldName} != null && {fieldName}.IsActive()) {fieldName}.Kill();");
            sb.AppendLine($"        {fieldName} = null;");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    private void OnDisable()");
            sb.AppendLine("    {");
            sb.AppendLine("        KillTween();");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    private void OnDestroy()");
            sb.AppendLine("    {");
            sb.AppendLine("        KillTween();");
            sb.AppendLine("    }");
        }

        private static string WrapGeneratedNamespace(string namespaceName, string content)
        {
            if (string.IsNullOrWhiteSpace(namespaceName)) return content;
            var indented = string.Join("\n", content.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(line => string.IsNullOrEmpty(line) ? string.Empty : "    " + line));
            return $"namespace {namespaceName}\n{{\n{indented}\n}}\n";
        }

        private static string FloatLiteral(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "f";
        private static string BoolLiteral(bool value) => value ? "true" : "false";
        private static string SanitizeEnumName(string value, string fallback) => string.IsNullOrWhiteSpace(value) || !value.All(c => char.IsLetterOrDigit(c) || c == '_') ? fallback : value.Trim();

        private static object AddAnimationCore(
            GameObject go,
            string animationType,
            string endValueV3, float? endValueFloat, string endValueColor,
            string endValueV2, string endValueString, string endValueRect,
            float duration, string ease, int loops, string loopType,
            float delay, bool isRelative, bool isFrom, bool autoPlay, bool autoKill,
            string id)
        {
            var type = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            if (type == null) return NoDOTweenPro();

            WorkflowManager.SnapshotObject(go);
            var comp = Undo.AddComponent(go, type);
            if (comp == null) return new { error = "Failed to add DOTweenAnimation" };

            if (!DOTweenReflectionHelper.TrySetAnimationType(comp, animationType))
            {
                Undo.DestroyObjectImmediate(comp);
                return new { error = $"Unknown animationType '{animationType}' — check spelling (Move/LocalMove/Rotate/Scale/Fade/Color/...)" };
            }

            var (ok, evErr) = DOTweenReflectionHelper.ApplyEndValue(
                comp, animationType, endValueV3, endValueFloat, endValueColor, endValueV2, endValueString, endValueRect);
            if (!ok)
            {
                Undo.DestroyObjectImmediate(comp);
                return new { error = evErr };
            }

            // Plain field writes follow the same rule as ease / loopType below: a failed one (field missing or
            // retyped on this version) used to leave the component on its default while reporting success.
            string failedField = null;
            void SetOrFail(string[] candidates, object value, string label)
            {
                if (failedField == null && !DOTweenReflectionHelper.SetFieldByCandidates(comp, candidates, value))
                    failedField = label;
            }
            SetOrFail(DOTweenReflectionHelper.DurationFieldCandidates, duration, "duration");
            SetOrFail(DOTweenReflectionHelper.DelayFieldCandidates, delay, "delay");
            SetOrFail(DOTweenReflectionHelper.LoopsFieldCandidates, loops, "loops");
            if (failedField != null)
            {
                Undo.DestroyObjectImmediate(comp);
                return FieldWriteFailed(failedField);
            }
            // The result of writing ease / loopType must be checked: a failed write leaves the component on its
            // default value while the skill still reports success:true without echoing any requested value.
            // Typos are already caught by ValidateAnimationSpec before the component was added, so reaching here
            // means the field is missing or a different type on this version.
            if (!string.IsNullOrEmpty(loopType) && !DOTweenReflectionHelper.TrySetLoopType(comp, loopType))
            {
                Undo.DestroyObjectImmediate(comp);
                return SkillParamUtil.InvalidValueError(loopType, "loopType",
                    DOTweenReflectionHelper.EnumNamesForField(type, DOTweenReflectionHelper.LoopTypeFieldCandidates));
            }
            if (!string.IsNullOrEmpty(ease) && !DOTweenReflectionHelper.TrySetEase(comp, ease))
            {
                Undo.DestroyObjectImmediate(comp);
                return SkillParamUtil.InvalidValueError(ease, "ease",
                    DOTweenReflectionHelper.EnumNamesForField(type, DOTweenReflectionHelper.EaseFieldCandidates));
            }
            SetOrFail(DOTweenReflectionHelper.IsRelativeFieldCandidates, isRelative, "isRelative");
            SetOrFail(DOTweenReflectionHelper.IsFromFieldCandidates, isFrom, "isFrom");
            SetOrFail(DOTweenReflectionHelper.AutoPlayFieldCandidates, autoPlay, "autoPlay");
            SetOrFail(DOTweenReflectionHelper.AutoKillFieldCandidates, autoKill, "autoKill");
            if (!string.IsNullOrEmpty(id))
                SetOrFail(DOTweenReflectionHelper.IdFieldCandidates, id, "id");
            if (failedField != null)
            {
                Undo.DestroyObjectImmediate(comp);
                return FieldWriteFailed(failedField);
            }

            WorkflowManager.SnapshotCreatedComponent(comp);
            EditorUtility.SetDirty(comp);

            var indexOnGo = go.GetComponents(type).ToList().IndexOf(comp);
            return new
            {
                success = true,
                component = type.Name,
                gameObject = go.name,
                animationIndex = indexOnGo
            };
        }

        private static object FieldWriteFailed(string field) => new
        {
            error = $"Could not write '{field}' on DOTweenAnimation: this DOTween Pro version has no compatible field. Nothing was added.",
            errorCode = SkillParamUtil.SemanticInvalidCode,
            parameter = field,
        };

        private static (Component comp, object error) ResolveAnimationComponent(
            string target, int targetInstanceId, string targetPath, int animationIndex, string targetEntityId = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return (null, NoDOTweenPro());

            var (go, err) = GameObjectFinder.FindOrError(name: target, instanceId: targetInstanceId, path: targetPath, entityId: targetEntityId);
            if (err != null) return (null, err);

            var type = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            if (type == null) return (null, NoDOTweenPro());

            var comps = go.GetComponents(type);
            if (comps == null || comps.Length == 0)
                return (null, new { error = $"'{go.name}' has no DOTweenAnimation component. Add one with dotween:add first." });
            if (animationIndex < 0 || animationIndex >= comps.Length)
                return (null, new { error = $"animationIndex {animationIndex} out of range (found {comps.Length} DOTweenAnimation components)" });

            return (comps[animationIndex], null);
        }

        private static List<string> ParseTargetList(string targetsJson)
        {
            if (string.IsNullOrEmpty(targetsJson)) return null;
            try { return JsonConvert.DeserializeObject<List<string>>(targetsJson); }
            catch { return null; }
        }

        private static bool IsSuccess(object result)
        {
            if (result == null) return false;
            var p = result.GetType().GetProperty("success");
            return p != null && p.GetValue(result) is bool b && b;
        }
    }
}

// Producer:Betsy
