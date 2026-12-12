#if COM_UNITY_MODULES_PARTICLESYSTEM
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    public static partial class ParticleSkills
    {
        internal const int MaxCurveKeys = 64;
        internal const int MaxGradientKeys = 8;
        internal const int MaxBursts = 8;
        internal const float DefaultKeyWeight = 1f / 3f;
        internal const float DefaultBurstRepeatInterval = 0.01f;

        /// <summary>
        /// Reads and writes every value shape of the particle contract. Reading is strict and path-aware: unknown keys,
        /// duplicate keys, wrong JSON types, non-finite numbers, out-of-range values and illegal enum names are all
        /// reported with the exact JSON path, and nothing is defaulted silently except the documented optional keys.
        /// Writing produces the one canonical form readback returns, which is also accepted back as input.
        /// </summary>
        internal static partial class Codec
        {
            // ===================== JSON text =====================

            /// <summary>Parses JSON text, rejecting duplicate keys (which a plain parse would silently collapse).</summary>
            public static JToken ParseText(string text, string path, Problems problems)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    problems.Add(path, $"{path} is empty; send a JSON value.", CodeMissingParam);
                    return null;
                }

                try
                {
                    using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double })
                    {
                        var token = JToken.ReadFrom(reader, new JsonLoadSettings
                        {
                            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                            CommentHandling = CommentHandling.Ignore,
                            LineInfoHandling = LineInfoHandling.Ignore
                        });
                        if (reader.Read() && reader.TokenType != JsonToken.Comment)
                        {
                            problems.Add(path, $"{path} has content after the JSON value; send exactly one JSON value.", CodeInvalidJson);
                            return null;
                        }
                        return token;
                    }
                }
                catch (JsonReaderException ex)
                {
                    // The reader's path is relative to the value: "modules.main.duration" or, below an array, "[0].type".
                    var inner = string.IsNullOrEmpty(ex.Path) ? path : path + (ex.Path.StartsWith("[", StringComparison.Ordinal) ? "" : ".") + ex.Path;
                    var message = ex.Message.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0
                        ? $"Duplicate key in {path}: {ex.Message} Every key may appear once; merge the duplicates."
                        : $"{path} is not valid JSON: {ex.Message}";
                    problems.Add(inner, message, CodeInvalidJson);
                    return null;
                }
            }

            /// <summary>A JSON payload may arrive as an object/array or as a string holding it; both mean the same.</summary>
            public static JToken Normalize(JToken token, string path, Problems problems)
            {
                if (token == null)
                    return null;
                if (token.Type == JTokenType.String)
                    return ParseText(token.Value<string>(), path, problems);
                return token;
            }

            public static string Describe(JToken token)
            {
                if (token == null)
                    return "nothing";
                switch (token.Type)
                {
                    case JTokenType.Object: return "an object";
                    case JTokenType.Array: return "an array";
                    case JTokenType.String: return $"the string {token.ToString(Formatting.None)}";
                    case JTokenType.Null: return "null";
                    case JTokenType.Boolean: return token.Value<bool>() ? "true" : "false";
                    default: return token.ToString(Formatting.None);
                }
            }

            public static JObject ExpectObject(JToken token, string path, Problems problems, string what)
            {
                if (token is JObject obj)
                    return obj;
                problems.Add(path, $"{path} must be {what}, got {Describe(token)}.", CodeTypeMismatch);
                return null;
            }

            /// <summary>Rejects unknown keys (with the closest valid one) and reports missing required keys. True when no key problem.</summary>
            public static bool CheckKeys(JObject obj, string path, Problems problems, IReadOnlyCollection<string> allowed, IReadOnlyCollection<string> required)
            {
                bool ok = true;
                foreach (var property in obj.Properties())
                {
                    if (allowed.Contains(property.Name))
                        continue;
                    ok = false;
                    problems.Add(Join(path, property.Name), UnknownKeyMessage(property.Name, path, allowed));
                }

                if (required != null)
                {
                    foreach (var key in required)
                    {
                        if (obj.Property(key) != null)
                            continue;
                        ok = false;
                        problems.Add(Join(path, key), $"{Join(path, key)} is required.", CodeMissingParam);
                    }
                }
                return ok;
            }

            public static string UnknownKeyMessage(string key, string path, IEnumerable<string> allowed)
            {
                var list = allowed.ToArray();
                var closest = SkillsCommon.ClosestMatch(key, list);
                var where = string.IsNullOrEmpty(path) ? "" : $" in {path}";
                return $"Unknown key '{key}'{where}" +
                       (closest != null ? $" (did you mean '{closest}'?)" : "") +
                       $". Valid keys: {string.Join(", ", list)}.";
            }

            public static string Join(string path, string key) => string.IsNullOrEmpty(path) ? key : path + "." + key;

            public static string Index(string path, int index) => path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";

            // ===================== Scalars =====================

            public static bool ReadBool(JToken token, string path, Problems problems, out bool value)
            {
                value = false;
                if (token != null && token.Type == JTokenType.Boolean)
                {
                    value = token.Value<bool>();
                    return true;
                }
                problems.Add(path, $"{path} must be true or false, got {Describe(token)}.", CodeTypeMismatch);
                return false;
            }

            public static bool ReadDouble(JToken token, string path, Problems problems, out double value)
            {
                value = 0;
                if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float))
                {
                    problems.Add(path, $"{path} must be a number, got {Describe(token)}.", CodeTypeMismatch);
                    return false;
                }

                try { value = token.Value<double>(); }
                catch (Exception)
                {
                    problems.Add(path, $"{path} is not a representable number: {token.ToString(Formatting.None)}.", CodeTypeMismatch);
                    return false;
                }

                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    problems.Add(path, $"{path} must be a finite number, got {token.ToString(Formatting.None)}.");
                    return false;
                }
                return true;
            }

            /// <summary>A finite float within [min, max]; the bounds are optional and <paramref name="minExclusive"/> makes the lower one strict.</summary>
            public static bool ReadFloat(JToken token, string path, Problems problems, out float value,
                double? min = null, double? max = null, bool minExclusive = false)
            {
                value = 0f;
                if (!ReadDouble(token, path, problems, out var number))
                    return false;
                if (Math.Abs(number) > float.MaxValue)
                {
                    problems.Add(path, $"{path} is outside the float range: {FormatNumber(number)}.");
                    return false;
                }
                if (!CheckBounds(number, path, problems, min, max, minExclusive))
                    return false;
                value = (float)number;
                return true;
            }

            public static bool CheckBounds(double number, string path, Problems problems, double? min, double? max, bool minExclusive)
            {
                if (min.HasValue && (minExclusive ? number <= min.Value : number < min.Value))
                {
                    problems.Add(path, $"{path} must be {(minExclusive ? ">" : ">=")} {FormatNumber(min.Value)}{(max.HasValue ? $" and <= {FormatNumber(max.Value)}" : "")}, got {FormatNumber(number)}.");
                    return false;
                }
                if (max.HasValue && number > max.Value)
                {
                    problems.Add(path, $"{path} must be <= {FormatNumber(max.Value)}{(min.HasValue ? $" and {(minExclusive ? ">" : ">=")} {FormatNumber(min.Value)}" : "")}, got {FormatNumber(number)}.");
                    return false;
                }
                return true;
            }

            public static bool ReadInt(JToken token, string path, Problems problems, out int value, double? min = null, double? max = null)
            {
                value = 0;
                if (token == null || token.Type != JTokenType.Integer)
                {
                    var hint = token != null && token.Type == JTokenType.Float ? " (whole numbers only)" : "";
                    problems.Add(path, $"{path} must be an integer{hint}, got {Describe(token)}.", CodeTypeMismatch);
                    return false;
                }

                long raw;
                try { raw = token.Value<long>(); }
                catch (Exception)
                {
                    problems.Add(path, $"{path} is outside the integer range: {token.ToString(Formatting.None)}.");
                    return false;
                }

                if (raw < int.MinValue || raw > int.MaxValue)
                {
                    problems.Add(path, $"{path} is outside the 32-bit integer range: {raw}.");
                    return false;
                }
                if (!CheckBounds(raw, path, problems, min, max, false))
                    return false;
                value = (int)raw;
                return true;
            }

            public static bool ReadUInt(JToken token, string path, Problems problems, out uint value)
            {
                value = 0;
                if (token == null || token.Type != JTokenType.Integer)
                {
                    problems.Add(path, $"{path} must be an integer in 0..4294967295, got {Describe(token)}.", CodeTypeMismatch);
                    return false;
                }

                long raw;
                try { raw = token.Value<long>(); }
                catch (Exception)
                {
                    problems.Add(path, $"{path} must be in 0..4294967295, got {token.ToString(Formatting.None)}.");
                    return false;
                }

                if (raw < 0 || raw > uint.MaxValue)
                {
                    problems.Add(path, $"{path} must be in 0..4294967295, got {raw}.");
                    return false;
                }
                value = (uint)raw;
                return true;
            }

            /// <summary>An enum member by name, case-insensitive; numbers are rejected so a typo never lands on a member by value.</summary>
            public static bool ReadEnum(JToken token, string path, Problems problems, Type enumType, string[] allowed, out object value)
            {
                value = null;
                var names = allowed ?? LiveEnumNames(enumType);
                if (token == null || token.Type != JTokenType.String)
                {
                    problems.Add(path, $"{path} must be one of {string.Join(", ", names)} (a string), got {Describe(token)}.", CodeTypeMismatch);
                    return false;
                }

                var text = token.Value<string>().Trim();
                var match = names.FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    var known = LiveEnumNames(enumType).FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
                    var why = known != null ? $" '{known}' is a Unity value this field does not accept on write." : "";
                    problems.Add(path, $"Invalid value '{text}' for {path}.{why} Valid values: {string.Join(", ", names)}.");
                    return false;
                }

                value = Enum.Parse(enumType, match);
                return true;
            }

            /// <summary>Non-obsolete member names in declaration order, one name per value (the first declared wins).</summary>
            public static string[] LiveEnumNames(Type enumType)
            {
                var seen = new HashSet<long>();
                var names = new List<string>();
                foreach (var field in enumType.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (field.GetCustomAttributes(typeof(ObsoleteAttribute), false).Length > 0)
                        continue;
                    var raw = Convert.ToInt64(field.GetRawConstantValue(), CultureInfo.InvariantCulture);
                    if (seen.Add(raw))
                        names.Add(field.Name);
                }
                return names.ToArray();
            }

            public static string FormatNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);

            // ===================== Vectors and colours =====================

            public static bool ReadVector3(JToken token, string path, Problems problems, out Vector3 value, double? min = null, double? max = null)
            {
                value = default;
                var obj = ExpectObject(token, path, problems, "an object {x, y, z}");
                if (obj == null || !CheckKeys(obj, path, problems, Xyz, Xyz))
                    return false;
                bool ok = ReadFloat(obj["x"], Join(path, "x"), problems, out var x, min, max);
                ok &= ReadFloat(obj["y"], Join(path, "y"), problems, out var y, min, max);
                ok &= ReadFloat(obj["z"], Join(path, "z"), problems, out var z, min, max);
                value = new Vector3(x, y, z);
                return ok;
            }

            public static bool ReadVector2(JToken token, string path, Problems problems, out Vector2 value, double? min = null, double? max = null)
            {
                value = default;
                var obj = ExpectObject(token, path, problems, "an object {x, y}");
                if (obj == null || !CheckKeys(obj, path, problems, Xy, Xy))
                    return false;
                bool ok = ReadFloat(obj["x"], Join(path, "x"), problems, out var x, min, max);
                ok &= ReadFloat(obj["y"], Join(path, "y"), problems, out var y, min, max);
                value = new Vector2(x, y);
                return ok;
            }

            /// <summary>
            /// An HDR colour {r, g, b, a}: channels are linear floats as Unity stores them (no gamma conversion), r/g/b may
            /// exceed 1, alpha is 0-1 and defaults to 1. <paramref name="allowAlpha"/> false is for gradient colour keys,
            /// whose alpha Unity discards (alpha belongs in alphaKeys).
            /// </summary>
            public static bool ReadColor(JToken token, string path, Problems problems, out Color value, bool allowAlpha = true)
            {
                value = default;
                var obj = ExpectObject(token, path, problems, allowAlpha ? "an object {r, g, b, a}" : "an object {r, g, b}");
                if (obj == null)
                    return false;
                if (!allowAlpha && obj.Property("a") != null)
                {
                    problems.Add(Join(path, "a"), $"{Join(path, "a")} is not accepted: Unity discards the alpha of gradient colour keys. Put opacity in the gradient's alphaKeys.");
                    return false;
                }
                if (!CheckKeys(obj, path, problems, allowAlpha ? Rgba : Rgb, Rgb))
                    return false;
                bool ok = ReadFloat(obj["r"], Join(path, "r"), problems, out var r, 0, null);
                ok &= ReadFloat(obj["g"], Join(path, "g"), problems, out var g, 0, null);
                ok &= ReadFloat(obj["b"], Join(path, "b"), problems, out var b, 0, null);
                float a = 1f;
                if (allowAlpha && obj.Property("a") != null)
                    ok &= ReadFloat(obj["a"], Join(path, "a"), problems, out a, 0, 1);
                value = new Color(r, g, b, a);
                return ok;
            }

            private static readonly string[] Xyz = { "x", "y", "z" };
            private static readonly string[] Xy = { "x", "y" };
            private static readonly string[] Rgb = { "r", "g", "b" };
            private static readonly string[] Rgba = { "r", "g", "b", "a" };

            // ===================== MinMaxCurve =====================

            private static readonly string[] CurveModeNames = { "Constant", "TwoConstants", "Curve", "TwoCurves" };

            /// <summary>
            /// A MinMaxCurve in the canonical shape ({mode, constant} / {mode, min, max} / {mode, multiplier, curve} /
            /// {mode, multiplier, minCurve, maxCurve}), or a bare number as shorthand for Constant. The value always
            /// replaces the whole property; the bounds of <paramref name="field"/> apply to the constants.
            /// </summary>
            public static bool ReadCurve(FieldSpec field, JToken token, string path, Problems problems, out ParticleSystem.MinMaxCurve value)
            {
                value = default;
                var allowedModes = field.CurveModes ?? AllCurveModes;
                if (token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float))
                {
                    if (!allowedModes.Contains(ParticleSystemCurveMode.Constant))
                    {
                        problems.Add(path, $"{path} does not accept a constant (a bare number means mode Constant). Accepted modes: {string.Join(", ", allowedModes)}.");
                        return false;
                    }
                    if (!ReadFloat(token, path, problems, out var constant, field.Min, field.Max, field.MinExclusive))
                        return false;
                    value = new ParticleSystem.MinMaxCurve(constant);
                    return true;
                }

                var obj = ExpectObject(token, path, problems, "a MinMaxCurve object ({\"mode\": \"Constant\", \"constant\": 1}) or a number");
                if (obj == null)
                    return false;

                var modePath = Join(path, "mode");
                if (obj.Property("mode") == null)
                {
                    problems.Add(modePath, $"{modePath} is required: one of {string.Join(", ", allowedModes)}.", CodeMissingParam);
                    return false;
                }
                if (!ReadEnum(obj["mode"], modePath, problems, typeof(ParticleSystemCurveMode), allowedModes.Select(m => m.ToString()).ToArray(), out var modeObj))
                    return false;
                var mode = (ParticleSystemCurveMode)modeObj;

                switch (mode)
                {
                    case ParticleSystemCurveMode.Constant:
                    {
                        if (!CheckKeys(obj, path, problems, new[] { "mode", "constant" }, new[] { "constant" }))
                            return false;
                        if (!ReadFloat(obj["constant"], Join(path, "constant"), problems, out var constant, field.Min, field.Max, field.MinExclusive))
                            return false;
                        value = new ParticleSystem.MinMaxCurve(constant);
                        return true;
                    }
                    case ParticleSystemCurveMode.TwoConstants:
                    {
                        if (!CheckKeys(obj, path, problems, new[] { "mode", "min", "max" }, new[] { "min", "max" }))
                            return false;
                        bool ok = ReadFloat(obj["min"], Join(path, "min"), problems, out var min, field.Min, field.Max, field.MinExclusive);
                        ok &= ReadFloat(obj["max"], Join(path, "max"), problems, out var max, field.Min, field.Max, field.MinExclusive);
                        if (!ok)
                            return false;
                        if (min > max)
                        {
                            problems.Add(Join(path, "min"), $"{Join(path, "min")} ({FormatNumber(min)}) must be <= {Join(path, "max")} ({FormatNumber(max)}).");
                            return false;
                        }
                        value = new ParticleSystem.MinMaxCurve(min, max);
                        return true;
                    }
                    case ParticleSystemCurveMode.Curve:
                    {
                        if (!CheckKeys(obj, path, problems, new[] { "mode", "multiplier", "curve" }, new[] { "multiplier", "curve" }))
                            return false;
                        bool ok = ReadFloat(obj["multiplier"], Join(path, "multiplier"), problems, out var multiplier);
                        var curve = ReadAnimationCurve(obj["curve"], Join(path, "curve"), problems, field);
                        if (!ok || curve == null)
                            return false;
                        value = new ParticleSystem.MinMaxCurve(multiplier, curve);
                        return true;
                    }
                    default:
                    {
                        if (!CheckKeys(obj, path, problems, new[] { "mode", "multiplier", "minCurve", "maxCurve" }, new[] { "multiplier", "minCurve", "maxCurve" }))
                            return false;
                        bool ok = ReadFloat(obj["multiplier"], Join(path, "multiplier"), problems, out var multiplier);
                        var minCurve = ReadAnimationCurve(obj["minCurve"], Join(path, "minCurve"), problems, field);
                        var maxCurve = ReadAnimationCurve(obj["maxCurve"], Join(path, "maxCurve"), problems, field);
                        if (!ok || minCurve == null || maxCurve == null)
                            return false;
                        value = new ParticleSystem.MinMaxCurve(multiplier, minCurve, maxCurve);
                        return true;
                    }
                }
            }

            internal static readonly ParticleSystemCurveMode[] AllCurveModes =
            {
                ParticleSystemCurveMode.Constant, ParticleSystemCurveMode.TwoConstants,
                ParticleSystemCurveMode.Curve, ParticleSystemCurveMode.TwoCurves
            };

            private static readonly string[] CurveKeys = { "preWrapMode", "postWrapMode", "keys" };
            private static readonly string[] KeyframeKeys =
            {
                "time", "value", "inTangent", "outTangent", "inWeight", "outWeight", "weightedMode",
                "leftTangentMode", "rightTangentMode", "broken"
            };

            /// <summary>
            /// {preWrapMode?, postWrapMode?, keys:[...]}. Keys are sorted by time; two keys at one time are rejected. A side
            /// whose tangent mode is not Free gets its tangent computed by Unity (Constant = stepped, with no tangent value
            /// in JSON); Unity also marks a key broken when either side is Linear or Constant.
            /// </summary>
            public static AnimationCurve ReadAnimationCurve(JToken token, string path, Problems problems, FieldSpec field)
            {
                var obj = ExpectObject(token, path, problems, "an AnimationCurve object {keys:[...]}");
                if (obj == null || !CheckKeys(obj, path, problems, CurveKeys, new[] { "keys" }))
                    return null;

                bool ok = true;
                var pre = WrapMode.ClampForever;
                var post = WrapMode.ClampForever;
                if (obj.Property("preWrapMode") != null)
                    ok &= ReadWrapMode(obj["preWrapMode"], Join(path, "preWrapMode"), problems, out pre);
                if (obj.Property("postWrapMode") != null)
                    ok &= ReadWrapMode(obj["postWrapMode"], Join(path, "postWrapMode"), problems, out post);

                var keysPath = Join(path, "keys");
                if (!(obj["keys"] is JArray keys))
                {
                    problems.Add(keysPath, $"{keysPath} must be an array of keyframes, got {Describe(obj["keys"])}.", CodeTypeMismatch);
                    return null;
                }
                if (keys.Count < 1 || keys.Count > MaxCurveKeys)
                {
                    problems.Add(keysPath, $"{keysPath} must hold 1 to {MaxCurveKeys} keyframes, got {keys.Count}.");
                    return null;
                }

                var parsed = new List<(int index, Keyframe key, AnimationUtility.TangentMode left, AnimationUtility.TangentMode right, bool broken)>();
                for (int i = 0; i < keys.Count; i++)
                {
                    var keyPath = Index(keysPath, i);
                    if (ReadKeyframe(keys[i], keyPath, problems, field, out var key, out var left, out var right, out var broken))
                        parsed.Add((i, key, left, right, broken));
                    else
                        ok = false;
                }
                if (!ok)
                    return null;

                var sorted = parsed.OrderBy(entry => entry.key.time).ToList();
                for (int i = 1; i < sorted.Count; i++)
                {
                    if (sorted[i].key.time == sorted[i - 1].key.time)
                    {
                        problems.Add(Index(keysPath, sorted[i].index),
                            $"{Index(keysPath, sorted[i].index)}.time {FormatNumber(sorted[i].key.time)} repeats the time of {Index(keysPath, sorted[i - 1].index)}; two keys at one time are not accepted.");
                        ok = false;
                    }
                }
                if (!ok)
                    return null;

                var curve = new AnimationCurve(sorted.Select(entry => entry.key).ToArray())
                {
                    preWrapMode = pre,
                    postWrapMode = post
                };
                for (int i = 0; i < sorted.Count; i++)
                {
                    AnimationUtility.SetKeyBroken(curve, i, sorted[i].broken);
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, sorted[i].left);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, sorted[i].right);
                }
                return curve;
            }

            private static bool ReadKeyframe(JToken token, string path, Problems problems, FieldSpec field, out Keyframe key,
                out AnimationUtility.TangentMode left, out AnimationUtility.TangentMode right, out bool broken)
            {
                key = default;
                left = AnimationUtility.TangentMode.Free;
                right = AnimationUtility.TangentMode.Free;
                broken = false;
                var obj = ExpectObject(token, path, problems, "a keyframe object {time, value, ...}");
                if (obj == null || !CheckKeys(obj, path, problems, KeyframeKeys, new[] { "time", "value" }))
                    return false;

                bool ok = ReadFloat(obj["time"], Join(path, "time"), problems, out var time, field?.KeyTimeMin ?? 0f, field?.KeyTimeMax ?? 1f);
                ok &= ReadFloat(obj["value"], Join(path, "value"), problems, out var value);

                if (obj.Property("leftTangentMode") != null)
                    ok &= ReadTangentMode(obj["leftTangentMode"], Join(path, "leftTangentMode"), problems, out left);
                if (obj.Property("rightTangentMode") != null)
                    ok &= ReadTangentMode(obj["rightTangentMode"], Join(path, "rightTangentMode"), problems, out right);
                if (obj.Property("broken") != null)
                    ok &= ReadBool(obj["broken"], Join(path, "broken"), problems, out broken);

                float inTangent = 0f, outTangent = 0f;
                ok &= ReadTangent(obj, "inTangent", path, problems, left, "leftTangentMode", out inTangent);
                ok &= ReadTangent(obj, "outTangent", path, problems, right, "rightTangentMode", out outTangent);

                float inWeight = DefaultKeyWeight, outWeight = DefaultKeyWeight;
                if (obj.Property("inWeight") != null)
                    ok &= ReadFloat(obj["inWeight"], Join(path, "inWeight"), problems, out inWeight, 0, 1);
                if (obj.Property("outWeight") != null)
                    ok &= ReadFloat(obj["outWeight"], Join(path, "outWeight"), problems, out outWeight, 0, 1);

                var weightedMode = WeightedMode.None;
                if (obj.Property("weightedMode") != null)
                {
                    ok &= ReadEnum(obj["weightedMode"], Join(path, "weightedMode"), problems, typeof(WeightedMode), null, out var weighted);
                    if (weighted != null)
                        weightedMode = (WeightedMode)weighted;
                }

                key = new Keyframe(time, value, inTangent, outTangent, inWeight, outWeight) { weightedMode = weightedMode };
                return ok;
            }

            /// <summary>A Constant (stepped) side has an infinite tangent, which JSON cannot carry: the value must be omitted there.</summary>
            private static bool ReadTangent(JObject obj, string name, string path, Problems problems, AnimationUtility.TangentMode mode, string modeKey, out float tangent)
            {
                tangent = 0f;
                var property = obj.Property(name);
                if (property == null)
                    return true;
                if (mode == AnimationUtility.TangentMode.Constant)
                {
                    if (property.Value.Type == JTokenType.Null)
                        return true;
                    problems.Add(Join(path, name), $"{Join(path, name)} must be omitted when {modeKey} is Constant: a stepped side has an infinite tangent, which Unity sets itself.");
                    return false;
                }
                return ReadFloat(property.Value, Join(path, name), problems, out tangent);
            }

            private static bool ReadTangentMode(JToken token, string path, Problems problems, out AnimationUtility.TangentMode mode)
            {
                mode = AnimationUtility.TangentMode.Free;
                if (!ReadEnum(token, path, problems, typeof(AnimationUtility.TangentMode), null, out var parsed))
                    return false;
                mode = (AnimationUtility.TangentMode)parsed;
                return true;
            }

            private static readonly string[] WrapModeNames = { "Default", "Clamp", "Loop", "PingPong", "ClampForever" };

            private static bool ReadWrapMode(JToken token, string path, Problems problems, out WrapMode mode)
            {
                mode = WrapMode.ClampForever;
                if (token != null && token.Type == JTokenType.String &&
                    string.Equals(token.Value<string>().Trim(), "Once", StringComparison.OrdinalIgnoreCase))
                {
                    mode = WrapMode.Once;
                    return true;
                }
                if (!ReadEnum(token, path, problems, typeof(WrapMode), WrapModeNames, out var parsed))
                    return false;
                mode = (WrapMode)parsed;
                return true;
            }

        }
    }
}
#endif

// Producer:Betsy
