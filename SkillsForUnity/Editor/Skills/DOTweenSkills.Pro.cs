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
        // ==================================================================================
        // B. Tuning — 3 dedicated setters + 2 generic ones
        // ==================================================================================

        public static object DOTweenProSetDuration(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, float? duration = null, string targetEntityId = null)
        {
            // Validate the parameter domain before resolving the target: an invalid value is unrelated to
            // whether Pro is installed, so checking here lets this rejection be observed even without the
            // Asset Store package. duration is both nullable and listed in RequiresInput: if it were declared as
            // float duration = 1f, omitting it would silently reset the animation to 1s and still report
            // success — the CLR default value is indistinguishable from an explicit 1.
            if (Validate.Required(duration, "duration") is object missing) return missing;
            if (InvalidPositiveError(duration.Value, "duration") is object invalid) return invalid;

            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            Undo.RecordObject(comp, "DOTween set duration");
            if (!DOTweenReflectionHelper.SetFieldByCandidates(comp, DOTweenReflectionHelper.DurationFieldCandidates, duration.Value))
                return new { error = "Failed to set duration on DOTweenAnimation" };
            WorkflowManager.SnapshotObject(comp);
            EditorUtility.SetDirty(comp);
            return new
            {
                success = true,
                gameObject = comp.gameObject.name,
                animationIndex,
                applied = new[] { "duration" },
                duration = DOTweenReflectionHelper.GetFieldByCandidates(comp, DOTweenReflectionHelper.DurationFieldCandidates)
            };
        }

        public static object DOTweenProSetEase(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, string ease = "OutQuad", string easeCurveJson = null, string targetEntityId = null)
        {
            // An easeCurveJson that is sent but fails to parse must be rejected before touching the component:
            // otherwise it would fall into the branch that sets ease by name, install OutQuad, and still report
            // success:true — that's a silently wrong ease, not a rejection.
            AnimationCurve curve = null;
            if (!string.IsNullOrEmpty(easeCurveJson) &&
                !DOTweenReflectionHelper.TryParseEaseCurve(easeCurveJson, out curve))
            {
                return SkillParamUtil.InvalidValueError(easeCurveJson, "easeCurveJson", new[]
                {
                    "[{\"time\":0,\"value\":0},{\"time\":1,\"value\":1}]",
                    "JsonUtility-serialized AnimationCurve JSON",
                });
            }

            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            // The ease name must be validated against the enum this DOTween version actually declares, and this
            // must complete before the first write — so a rejected name leaves no changes on the component.
            if (curve == null &&
                !DOTweenReflectionHelper.EnumFieldAccepts(comp.GetType(), DOTweenReflectionHelper.EaseFieldCandidates, ease))
            {
                return SkillParamUtil.InvalidValueError(ease, "ease",
                    DOTweenReflectionHelper.EnumNamesForField(comp.GetType(), DOTweenReflectionHelper.EaseFieldCandidates));
            }

            Undo.RecordObject(comp, "DOTween set ease");
            if (curve != null)
            {
                if (!DOTweenReflectionHelper.TrySetEaseCurve(comp, curve))
                    return new { error = "Failed to install the custom ease curve: this DOTweenAnimation has no easeCurve field or no INTERNAL_Custom Ease member, so the curve would be ignored at runtime." };
            }
            else if (!DOTweenReflectionHelper.TrySetEase(comp, ease))
            {
                return new { error = $"Failed to set ease '{ease}' on DOTweenAnimation" };
            }
            WorkflowManager.SnapshotObject(comp);
            EditorUtility.SetDirty(comp);
            return new
            {
                success = true,
                gameObject = comp.gameObject.name,
                animationIndex,
                applied = new[] { curve != null ? "easeCurveJson" : "ease" },
                ease = DOTweenReflectionHelper.GetFieldByCandidates(comp, DOTweenReflectionHelper.EaseFieldCandidates)?.ToString()
            };
        }

        public static object DOTweenProSetLoops(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, int? loops = null, string loopType = null, string targetEntityId = null)
        {
            // Both parameters must be nullable/optional: this setter covers two unrelated halves — if it were
            // declared as int loops = 1, a call sending only loopType would silently turn infinite looping into
            // playing once. Sending neither is a caller error, not a no-op.
            if (!loops.HasValue && string.IsNullOrEmpty(loopType))
                return MissingEitherError("loops", "loopType");
            if (loops.HasValue && InvalidLoopsError(loops.Value) is object invalidLoops) return invalidLoops;

            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            // Must validate before the first write: writing loops first and then rejecting loopType would leave
            // half the change applied under a single error response.
            if (!string.IsNullOrEmpty(loopType) &&
                !DOTweenReflectionHelper.EnumFieldAccepts(comp.GetType(), DOTweenReflectionHelper.LoopTypeFieldCandidates, loopType))
            {
                return SkillParamUtil.InvalidValueError(loopType, "loopType",
                    DOTweenReflectionHelper.EnumNamesForField(comp.GetType(), DOTweenReflectionHelper.LoopTypeFieldCandidates));
            }

            Undo.RecordObject(comp, "DOTween set loops");
            var applied = new List<string>();
            if (loops.HasValue)
            {
                if (!DOTweenReflectionHelper.SetFieldByCandidates(comp, DOTweenReflectionHelper.LoopsFieldCandidates, loops.Value))
                    return new { error = "Failed to set loops field" };
                applied.Add("loops");
            }
            if (!string.IsNullOrEmpty(loopType))
            {
                if (!DOTweenReflectionHelper.TrySetLoopType(comp, loopType))
                    return new { error = $"Failed to set loopType '{loopType}' on DOTweenAnimation" };
                applied.Add("loopType");
            }
            WorkflowManager.SnapshotObject(comp);
            EditorUtility.SetDirty(comp);
            return new
            {
                success = true,
                gameObject = comp.gameObject.name,
                animationIndex,
                applied = applied.ToArray(),
                loops = DOTweenReflectionHelper.GetFieldByCandidates(comp, DOTweenReflectionHelper.LoopsFieldCandidates),
                loopType = DOTweenReflectionHelper.GetFieldByCandidates(comp, DOTweenReflectionHelper.LoopTypeFieldCandidates)?.ToString()
            };
        }

        public static object DOTweenProSetAnimationField(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, string fieldName = null, string fieldValue = null, string targetEntityId = null)
        {
            if (Validate.Required(fieldName, "fieldName") is object missingName) return missingName;
            if (DOTweenReflectionHelper.ReservedByDedicatedSkills.Contains(fieldName))
                return new
                {
                    error = $"Field '{fieldName}' must be modified via the dedicated skill " +
                            "(dotween:set_duration / dotween:set_ease / dotween:set_loops). " +
                            "This keeps intent explicit and avoids accidental ease/loop type mismatches.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "fieldName",
                };
            // Omitting fieldValue must not be allowed through: it would flow through as null down to the
            // reflection layer, clearing the field while the response still reports success.
            // Only an explicit empty string "" means "clear it" — the router keeps the two clearly separate
            // (an explicit empty string binds as-is, a missing key binds the CLR default), so intent isn't guessed here.
            if (fieldValue == null)
                return MissingFieldValueError(fieldName);

            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            // "field doesn't exist" and "value doesn't convert" must be reported separately: merging them into
            // one bool would make the latter case also blame fieldName, when the real problem is fieldValue.
            var field = DOTweenReflectionHelper.ResolveField(comp.GetType(), fieldName);
            if (field == null)
                return SkillParamUtil.InvalidValueError(fieldName, "fieldName",
                    DOTweenReflectionHelper.SettableFieldNames(comp.GetType()));

            Undo.RecordObject(comp, $"DOTween set {fieldName}");
            if (!DOTweenReflectionHelper.SetFieldByName(comp, fieldName, fieldValue))
                return SkillParamUtil.InvalidValueError(fieldValue, "fieldValue", AcceptedFieldValues(field.FieldType));
            WorkflowManager.SnapshotObject(comp);
            EditorUtility.SetDirty(comp);
            return new
            {
                success = true,
                gameObject = comp.gameObject.name,
                animationIndex,
                applied = new[] { fieldName },
                fieldName,
                fieldValue = DOTweenReflectionHelper.DumpFieldValue(comp, fieldName)
            };
        }

        public static object DOTweenProGetAnimation(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, string targetEntityId = null)
        {
            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            var fields = DOTweenReflectionHelper.DumpAllFields(comp);
            return new { success = true, fields, componentName = comp.GetType().Name, gameObject = comp.gameObject.name };
        }

        // ==================================================================================
        // C. Helpers — list / copy / remove
        // ==================================================================================

        public static object DOTweenProListAnimations(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            bool recursive = false, string targetEntityId = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return NoDOTweenPro();

            var type = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            if (type == null) return NoDOTweenPro();

            Component[] comps;
            if (!string.IsNullOrEmpty(target) || targetInstanceId != 0 || !string.IsNullOrEmpty(targetPath) || UnityObjectIdUtility.IsGivenEntityId(targetEntityId))
            {
                var (go, err) = GameObjectFinder.FindOrError(name: target, instanceId: targetInstanceId, path: targetPath, entityId: targetEntityId);
                if (err != null) return err;
                comps = recursive
                    ? go.GetComponentsInChildren(type, includeInactive: true)
                    : go.GetComponents(type);
            }
            else
            {
                comps = FindHelper.FindAll(type, includeInactive: true).OfType<Component>().ToArray();
            }

            var list = new List<object>();
            foreach (var pair in ResolveAuthoritativeIndices(comps, type))
            {
                var c = pair.Key;
                var go = c.gameObject;
                list.Add(new
                {
                    gameObject = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    animationIndex = pair.Value,
                    animationType = DOTweenReflectionHelper.GetFieldByCandidates(c, DOTweenReflectionHelper.AnimationTypeFieldCandidates)?.ToString(),
                    duration = DOTweenReflectionHelper.GetFieldByCandidates(c, DOTweenReflectionHelper.DurationFieldCandidates),
                    ease = DOTweenReflectionHelper.GetFieldByCandidates(c, DOTweenReflectionHelper.EaseFieldCandidates)?.ToString(),
                    loops = DOTweenReflectionHelper.GetFieldByCandidates(c, DOTweenReflectionHelper.LoopsFieldCandidates),
                    id = DOTweenReflectionHelper.GetFieldByCandidates(c, DOTweenReflectionHelper.IdFieldCandidates)?.ToString()
                });
            }
            return new { success = true, count = list.Count, animations = list };
        }

        public static object DOTweenProCopyAnimation(
            string sourceTarget, string destTarget, int sourceIndex = 0)
        {
            if (!DOTweenReflectionHelper.IsDOTweenProInstalled) return NoDOTweenPro();

            var (srcComp, srcErr) = ResolveAnimationComponent(sourceTarget, 0, null, sourceIndex);
            if (srcErr != null) return srcErr;

            var (destGo, destErr) = GameObjectFinder.FindOrError(name: destTarget);
            if (destErr != null) return destErr;

            var type = DOTweenReflectionHelper.FindTypeInAssemblies(DOTweenReflectionHelper.DOTweenAnimationTypeName);
            var dst = Undo.AddComponent(destGo, type);
            if (dst == null) return new { error = "Failed to add DOTweenAnimation to destination" };

            // Fields that fail to copy used to vanish from the response of a call described as copying all fields.
            var skipped = new List<string>();
            foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (f.IsInitOnly) continue;
                try { f.SetValue(dst, f.GetValue(srcComp)); }
                catch (Exception ex) { skipped.Add($"{f.Name} ({ex.GetType().Name})"); }
            }
            WorkflowManager.SnapshotCreatedComponent(dst);
            EditorUtility.SetDirty(dst);
            return new { success = true, sourceGameObject = srcComp.gameObject.name, destGameObject = destGo.name, skippedFields = skipped.ToArray() };
        }

        public static object DOTweenProRemoveAnimation(
            string target = null, int targetInstanceId = 0, string targetPath = null,
            int animationIndex = 0, string targetEntityId = null)
        {
            var (comp, err) = ResolveAnimationComponent(target, targetInstanceId, targetPath, animationIndex, targetEntityId);
            if (err != null) return err;

            if (!WorkflowManager.DeleteSceneObject(comp))
                return new { error = "Failed to capture and remove DOTweenAnimation" };
            return new { success = true };
        }

        // ==================================================================================
        // D. Settings
        // ==================================================================================

        public static object DOTweenSettingsConfigure(
            string defaultEaseType = null,
            bool? defaultAutoKill = null,
            string defaultLoopType = null,
            bool? safeMode = null,
            string logBehaviour = null,
            int? tweenersCapacity = null,
            int? sequencesCapacity = null)
        {
            if (!DOTweenReflectionHelper.IsDOTweenInstalled) return NoDOTween();

            var settings = Resources.Load("DOTweenSettings");
            if (settings == null)
            {
                return new
                {
                    error = "DOTweenSettings.asset not found in any Resources folder. " +
                            "Open Tools > Demigiant > DOTween Utility Panel and click 'Setup DOTween...' once to generate it."
                };
            }

            var write = ApplySettingsFields(settings, defaultEaseType, defaultAutoKill, defaultLoopType,
                safeMode, logBehaviour, tweenersCapacity, sequencesCapacity);
            if (write.Error != null) return write.Error;

            if (write.Modified.Count == 0)
            {
                return new
                {
                    success = true,
                    modified = new string[0],
                    unsupported = write.Unsupported.ToArray(),
                    note = write.Unsupported.Count > 0
                        ? "No fields changed: every supplied parameter maps to a DOTweenSettings field this DOTween version does not declare (see unsupported)."
                        : "No fields changed"
                };
            }

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return new
            {
                success = true,
                modified = write.Modified.ToArray(),
                unsupported = write.Unsupported.ToArray()
            };
        }

        // ==================================================================================
        // Internal core
        // ==================================================================================

        /// <summary>
        /// A recipe for a generated script. Declared internal rather than private so assertions can be made
        /// directly against the generation contract (which <c>using</c> a given target kind needs, whether a
        /// given step bakes duration into a literal) — the generator itself refuses to run when DOTween isn't
        /// installed, so the produced text can't be tested end-to-end on a clean project.
        /// </summary>
        internal class RuntimeTweenSpec
        {
            public string targetKind;
            public string tweenKind;
            public string fieldType;
            public string fieldName;
            public string fieldInitializer;
            public string valueField;
            public string valueType;
            public string defaultValue;
            public string methodCall;
            public string extraUsing;
            public bool genericDOTweenTo;
        }

        private class SequenceStepSpec
        {
            public string op { get; set; }
            public string tweenKind { get; set; }
            public float duration { get; set; }
        }

        private class ShortcutInfo
        {
            public string name { get; set; }
            public string declaringType { get; set; }
            public string targetType { get; set; }
            public string returnType { get; set; }
            public string signature { get; set; }
        }

        // ==================================================================================
        // Numeric domain and required-ness guards
        //
        // If the dotween_pro_* numbers were passed through as-is, duration=-1 or loops=-7 would land on the
        // component and report success:true with the caller none the wiser. DOTween's own value domains are
        // narrow enough to declare precisely.
        // ==================================================================================

        /// <summary>duration <= 0 isn't a tween: DOTween treats it as an instant jump and only logs it at play
        /// time, long after the skill has already claimed "the animation is configured".</summary>
        private static object InvalidPositiveError(float value, string paramName) =>
            value > 0f ? null : SkillParamUtil.InvalidValueError(SkillParamUtil.FormatFloatR(value), paramName, new[] { "> 0" });

        /// <summary>A negative delay / stagger step is equivalent to running the cascade backward in time;
        /// DOTween silently clamps it, so the animation reported back to the caller doesn't actually exist.</summary>
        private static object InvalidNonNegativeError(float value, string paramName) =>
            value >= 0f ? null : SkillParamUtil.InvalidValueError(SkillParamUtil.FormatFloatR(value), paramName, new[] { ">= 0" });

        /// <summary>-1 is DOTween's only marker for infinite looping. 0 and anything below -1 are meaningless,
        /// and DOTween neither clamps them nor errors on its own.</summary>
        private static object InvalidLoopsError(int value) =>
            value == -1 || value >= 1
                ? null
                : SkillParamUtil.InvalidValueError(value.ToString(CultureInfo.InvariantCulture), "loops",
                    new[] { "-1 (infinite)", ">= 1" });

        /// <summary>
        /// Expresses "at least one of these two must be given". The payload shape matches <see cref="Validate"/>'s
        /// missing-param response (errorCode is passed through as-is by routing layer 1), because neither half is
        /// individually required — a per-parameter check can't express this constraint.
        /// </summary>
        private static object MissingEitherError(string first, string second) => new
        {
            error = $"Provide {first} and/or {second} — neither was sent, so there is nothing to change. " +
                    $"Sending only {second} keeps the current {first}, and vice versa.",
            errorCode = SkillErrorCode.MissingParam.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter = $"{first}|{second}",
        };

        private static object MissingFieldValueError(string fieldName) => new
        {
            error = $"fieldValue is required. It was omitted for fieldName '{fieldName}', which used to " +
                    "clear the field and still report success. Send the value you want, or an explicit " +
                    "empty string (\"\") to clear a string field on purpose.",
            errorCode = SkillErrorCode.MissingParam.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter = "fieldValue",
        };

        /// <summary>
        /// What <c>fieldValue</c> can look like for a given field type, for the <c>validValues</c> in a rejection
        /// response. Content is kept consistent with the string forms <c>DOTweenReflectionHelper.ConvertValue</c>
        /// accepts — listing forms the converter can't parse would be worse than not listing anything.
        /// </summary>
        private static string[] AcceptedFieldValues(Type fieldType)
        {
            if (fieldType == null) return Array.Empty<string>();
            if (fieldType.IsEnum) return DOTweenReflectionHelper.EnumNames(fieldType);
            if (fieldType == typeof(bool)) return new[] { "true", "false" };
            if (fieldType == typeof(Vector3)) return new[] { "x,y,z", "[x,y,z]" };
            if (fieldType == typeof(Vector2)) return new[] { "x,y", "[x,y]" };
            if (fieldType == typeof(Color)) return new[] { "#RRGGBB", "#RRGGBBAA", "r,g,b", "r,g,b,a" };
            if (fieldType == typeof(Rect)) return new[] { "x,y,width,height" };
            if (fieldType == typeof(float) || fieldType == typeof(double)) return new[] { "a decimal number (invariant '.' separator)" };
            if (fieldType == typeof(int) || fieldType == typeof(long)) return new[] { "a whole number" };
            if (fieldType == typeof(string)) return new[] { "any string (\"\" clears it)" };
            return new[] { $"a value convertible to {fieldType.Name} — this field is not settable from text" };
        }

        // ==================================================================================
        // Authoritative source for component indices
        // ==================================================================================

        /// <summary>
        /// Assigns each component the index that callers will actually use to address it — namely its position
        /// in <c>gameObject.GetComponents(type)</c>. Every <c>ResolveAnimationComponent</c> call indexes into this array.
        ///
        /// <para>This exists because the whole-scene listing path doesn't originally follow that order: it groups
        /// <c>FindHelper.FindAll</c>'s results (explicitly documented as unordered) by GameObject and hands out a
        /// running counter, so when the same GameObject carries multiple DOTweenAnimation components, the
        /// animationIndex reported by listing doesn't line up with the index the setter uses. This has happened in
        /// a real project: listing reported [Fade 0.3, Scale 0.6, Fade 0.4], while that object's GetComponents order
        /// was [Scale 0.6, Fade 0.3, Fade 0.4] — an agent listed then set, and ended up modifying a different
        /// component than intended, with both calls succeeding and no indication anything was wrong.</para>
        ///
        /// <para>Output follows each GameObject's authoritative order. A type-matched query in theory should never
        /// produce a component absent from the authoritative array, but if it ever does, it's kept with index -1
        /// rather than dropped: a list silently missing a row is a worse failure, and a negative index is rejected
        /// by ResolveAnimationComponent rather than mistakenly pointing at a different component.</para>
        /// </summary>
        internal static List<KeyValuePair<Component, int>> ResolveAuthoritativeIndices(
            IEnumerable<Component> comps, Type componentType)
        {
            var result = new List<KeyValuePair<Component, int>>();
            if (comps == null || componentType == null) return result;

            foreach (var group in comps.Where(c => c != null).GroupBy(c => c.gameObject))
            {
                var authoritative = group.Key.GetComponents(componentType);
                var indexed = group
                    .Select(c => new KeyValuePair<Component, int>(c, Array.IndexOf(authoritative, c)))
                    .OrderBy(pair => pair.Value < 0 ? int.MaxValue : pair.Value);
                result.AddRange(indexed);
            }
            return result;
        }

        // ==================================================================================
        // DOTweenSettings write
        // ==================================================================================

        /// <summary>A single parameter that couldn't be applied because the corresponding field doesn't exist.</summary>
        internal sealed class UnsupportedSettingsField
        {
            public string parameter;
            public string field;
            public string reason;
        }

        internal sealed class SettingsWriteResult
        {
            public readonly List<string> Modified = new List<string>();
            public readonly List<UnsupportedSettingsField> Unsupported = new List<UnsupportedSettingsField>();
            public object Error;
        }

        /// <summary>
        /// Applies configuration parameters to the given object and reports the outcome per parameter. Pulled out
        /// of the skill so a stand-in settings object can be used for testing — the bug it fixes only shows up on
        /// a DOTweenSettings missing fields.
        ///
        /// <para>DOTween Pro 1.0.381's settings asset has no <c>defaultTweensCapacity</c> /
        /// <c>defaultSequencesCapacity</c> at all. If both writes only used a bare <c>if (SetFieldByName(...))</c>
        /// guard that does nothing on the false branch, the response would be <c>success:true, modified:[]</c>,
        /// which reads as "accepted, nothing to change" rather than "this DOTween version has nowhere to put your
        /// value." The <c>f != null &amp;&amp; f.FieldType.IsEnum</c> guard on those four enum/bool parameters would
        /// go silent the same way. So every parameter must land in exactly one of modified / unsupported / Error.</para>
        /// </summary>
        internal static SettingsWriteResult ApplySettingsFields(
            object settings,
            string defaultEaseType,
            bool? defaultAutoKill,
            string defaultLoopType,
            bool? safeMode,
            string logBehaviour,
            int? tweenersCapacity,
            int? sequencesCapacity)
        {
            var result = new SettingsWriteResult();
            if (settings == null)
            {
                result.Error = new { error = "DOTweenSettings instance is null" };
                return result;
            }

            if (!ApplyEnumSetting(settings, "defaultEaseType", defaultEaseType, result)) return result;
            if (!ApplyEnumSetting(settings, "defaultLoopType", defaultLoopType, result)) return result;
            if (!ApplyEnumSetting(settings, "logBehaviour", logBehaviour, result)) return result;

            ApplyBoolSetting(settings, "defaultAutoKill", "defaultAutoKill", defaultAutoKill, result);
            ApplyBoolSetting(settings, "useSafeMode", "safeMode", safeMode, result);

            if (!ApplyCapacitySetting(settings, "defaultTweensCapacity", "tweenersCapacity", tweenersCapacity, result)) return result;
            if (!ApplyCapacitySetting(settings, "defaultSequencesCapacity", "sequencesCapacity", sequencesCapacity, result)) return result;

            return result;
        }

        /// <summary>Returns false to mean the whole call should be rejected (the field can't express the given value at all).</summary>
        private static bool ApplyEnumSetting(object settings, string fieldName, string value, SettingsWriteResult result)
        {
            if (string.IsNullOrEmpty(value)) return true;

            var field = DOTweenReflectionHelper.ResolveField(settings.GetType(), fieldName);
            if (field == null || !field.FieldType.IsEnum)
            {
                result.Unsupported.Add(Unsupported(fieldName, fieldName,
                    field == null
                        ? "no such field on this DOTween version's DOTweenSettings"
                        : $"field exists but is {field.FieldType.Name}, not an enum"));
                return true;
            }

            var names = DOTweenReflectionHelper.EnumNames(field.FieldType);
            if (!DOTweenReflectionHelper.EnumFieldAccepts(settings.GetType(), new[] { fieldName }, value))
            {
                result.Error = SkillParamUtil.InvalidValueError(value, fieldName, names);
                return false;
            }

            field.SetValue(settings, Enum.Parse(field.FieldType, value.Trim(), ignoreCase: true));
            result.Modified.Add(fieldName);
            return true;
        }

        private static void ApplyBoolSetting(object settings, string fieldName, string parameterName,
            bool? value, SettingsWriteResult result)
        {
            if (!value.HasValue) return;

            var field = DOTweenReflectionHelper.ResolveField(settings.GetType(), fieldName);
            if (field == null || field.FieldType != typeof(bool))
            {
                result.Unsupported.Add(Unsupported(parameterName, fieldName,
                    field == null
                        ? "no such field on this DOTween version's DOTweenSettings"
                        : $"field exists but is {field.FieldType.Name}, not bool"));
                return;
            }

            field.SetValue(settings, value.Value);
            result.Modified.Add(fieldName);
        }

        /// <summary>Returns false to mean the whole call should be rejected.</summary>
        private static bool ApplyCapacitySetting(object settings, string fieldName, string parameterName,
            int? value, SettingsWriteResult result)
        {
            if (!value.HasValue) return true;

            // dotween_settings_validate already reports capacity <= 0 as an issue; actually writing it in would
            // make this plugin's next read flag its own just-made change as invalid.
            if (value.Value <= 0)
            {
                result.Error = SkillParamUtil.InvalidValueError(
                    value.Value.ToString(CultureInfo.InvariantCulture), parameterName, new[] { ">= 1" });
                return false;
            }

            var field = DOTweenReflectionHelper.ResolveField(settings.GetType(), fieldName);
            if (field == null || (field.FieldType != typeof(int) && !field.FieldType.IsEnum))
            {
                result.Unsupported.Add(Unsupported(parameterName, fieldName,
                    field == null
                        ? "no such field on this DOTween version's DOTweenSettings — DOTween Pro 1.0.381 has none, its capacities are set at runtime via DOTween.SetTweensCapacity(tweenersCapacity, sequencesCapacity)"
                        : $"field exists but is {field.FieldType.Name}, not int"));
                return true;
            }

            field.SetValue(settings, value.Value);
            result.Modified.Add(fieldName);
            return true;
        }

        private static UnsupportedSettingsField Unsupported(string parameter, string field, string reason) =>
            new UnsupportedSettingsField { parameter = parameter, field = field, reason = reason };

        /// <summary>
        /// The numeric and enum contract shared by the add / batch / stagger skills, checked before anything is
        /// added to the scene. Enum names are compared against what the current DOTween version actually
        /// declares, so the validValues in a rejection response are the real word list rather than a hardcoded
        /// one that can drift with the asset package version.
        /// </summary>
    }
}

// Producer:Betsy
