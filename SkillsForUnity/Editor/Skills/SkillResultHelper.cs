using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnitySkills.Internal;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Everything the router can pull off a skill's error object. For the legacy <c>new { error = "..." }</c> shape,
    /// only <see cref="Message"/> gets filled in; everything else is a contract a skill can optionally declare, to override
    /// <see cref="SkillErrorClassifier"/>'s guessed result.
    /// </summary>
    internal sealed class SkillErrorContext
    {
        public string Message;
        public SkillErrorCode? Code;
        public string RetryStrategy;
        public List<SuggestedFix> SuggestedFixes;
        public List<string> RelatedSkills;

        /// <summary>
        /// Every other field a skill puts on its error object (a list of valid values, doc URL, package id, hints, etc.).
        /// Without this, the classifier would only ever answer from the message, silently dropping the diagnostic information a skill deliberately computed.
        /// </summary>
        public Dictionary<string, object> Extra;
    }

    internal static class SkillResultHelper
    {
        public static bool TryGetError(object result, out string errorText)
        {
            errorText = null;
            if (result == null)
                return false;

            if (!TryGetMemberValue(result, "error", out object errorValue) || errorValue == null)
                return false;

            if (TryGetMemberValue(result, "success", out object successValue) && successValue is bool successBool && successBool)
                return false;

            errorText = errorValue.ToString();
            return !string.IsNullOrWhiteSpace(errorText);
        }

        /// <summary>
        /// The first layer of the router's error contract: extracts the message, plus any structured fields a skill chooses to declare
        /// (<c>errorCode</c>, <c>suggestedFixes</c>, <c>retryStrategy</c>, <c>relatedSkills</c>).
        /// The condition for "is this an error" is exactly the same as <see cref="TryGetError(object, out string)"/>,
        /// so a skill with no extra declarations behaves exactly as before. Field extraction isolates its own exceptions --
        /// a malformed declaration degrades to taking just the message, rather than failing the whole response.
        /// </summary>
        public static bool TryGetErrorContext(object result, out SkillErrorContext context)
        {
            context = null;
            if (!TryGetError(result, out string errorText))
                return false;

            context = new SkillErrorContext { Message = errorText };

            try
            {
                if (TryGetMemberValue(result, "errorCode", out var codeValue) && codeValue != null &&
                    SkillErrorCodeExtensions.TryParseWire(codeValue.ToString(), out var parsedCode))
                    context.Code = parsedCode;

                if (TryGetMemberValue(result, "retryStrategy", out var retryValue) && retryValue != null)
                {
                    var retry = retryValue.ToString().Trim();
                    if (retry.Length > 0)
                        context.RetryStrategy = retry;
                }

                if (TryGetMemberValue(result, "relatedSkills", out var relatedValue))
                    context.RelatedSkills = ToStringList(relatedValue);

                if (TryGetMemberValue(result, "suggestedFixes", out var fixesValue))
                    context.SuggestedFixes = ToSuggestedFixes(fixesValue);

                context.Extra = CollectExtraErrorFields(result);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Skill error context extraction failed, falling back to message only: {ex.Message}");
            }

            return true;
        }

        /// <summary>
        /// Fields on a skill's error object that the response envelope already models. Everything else is forwarded as-is,
        /// so the diagnostic information a skill wrote itself survives the classification process.
        /// </summary>
        private static readonly HashSet<string> ReservedErrorFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "error", "errorCode", "retryStrategy", "relatedSkills", "suggestedFixes",
            "status", "skill", "details", "retryAfterSeconds", "success"
        };

        /// <summary>
        /// Collects the non-reserved members on a skill's error object. Anonymous types, dictionaries, and JObject are all supported,
        /// because skills return all three shapes. Isolates its own exceptions: a member that can't be read is skipped, rather than failing the whole response.
        /// </summary>
        private static Dictionary<string, object> CollectExtraErrorFields(object result)
        {
            if (result == null) return null;
            var extra = new Dictionary<string, object>();

            try
            {
                if (result is JObject jsonObject)
                {
                    foreach (var pair in jsonObject)
                    {
                        if (ReservedErrorFields.Contains(pair.Key)) continue;
                        extra[pair.Key] = pair.Value == null || pair.Value.Type == JTokenType.Null
                            ? null
                            : pair.Value.ToObject<object>();
                    }
                }
                else if (result is IDictionary<string, object> dictionary)
                {
                    foreach (var pair in dictionary)
                    {
                        if (ReservedErrorFields.Contains(pair.Key)) continue;
                        extra[pair.Key] = pair.Value;
                    }
                }
                else
                {
                    var resultType = result.GetType();
                    foreach (var property in resultType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (ReservedErrorFields.Contains(property.Name) ||
                            property.GetIndexParameters().Length > 0)
                            continue;
                        try { extra[property.Name] = property.GetValue(result); }
                        catch { }
                    }
                    foreach (var field in resultType.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (ReservedErrorFields.Contains(field.Name) || extra.ContainsKey(field.Name))
                            continue;
                        try { extra[field.Name] = field.GetValue(result); }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Skill error extra-field extraction failed: {ex.Message}");
                return null;
            }

            return extra.Count > 0 ? extra : null;
        }

        /// <summary>Accepts a string, string[], JArray, or any sequence; returns null when empty.</summary>
        private static List<string> ToStringList(object value)
        {
            if (value == null || value is JObject)
                return null;

            var items = new List<string>();

            if (value is string single)
            {
                if (!string.IsNullOrWhiteSpace(single))
                    items.Add(single);
            }
            else if (value is System.Collections.IEnumerable sequence)
            {
                foreach (var entry in sequence)
                {
                    var text = entry?.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                        items.Add(text);
                }
            }

            return items.Count > 0 ? items : null;
        }

        /// <summary>
        /// Accepts a single suggested fix or a sequence of them, in either the full shape
        /// (<c>{ action, skill, args, reason }</c>) or as a bare hint string.
        /// </summary>
        private static List<SuggestedFix> ToSuggestedFixes(object value)
        {
            if (value == null)
                return null;

            var fixes = new List<SuggestedFix>();

            if (value is string || value is JObject || value is SuggestedFix)
            {
                var single = ToSuggestedFix(value);
                if (single != null)
                    fixes.Add(single);
            }
            else if (value is System.Collections.IEnumerable sequence)
            {
                foreach (var entry in sequence)
                {
                    var one = ToSuggestedFix(entry);
                    if (one != null)
                        fixes.Add(one);
                }
            }

            return fixes.Count > 0 ? fixes : null;
        }

        private static SuggestedFix ToSuggestedFix(object entry)
        {
            if (entry == null)
                return null;

            if (entry is SuggestedFix typed)
                return typed;

            if (entry is string hint)
                return string.IsNullOrWhiteSpace(hint) ? null : new SuggestedFix { action = "retry", reason = hint };

            var token = entry as JToken ?? JToken.FromObject(entry);

            if (token.Type == JTokenType.String)
            {
                var text = token.Value<string>();
                return string.IsNullOrWhiteSpace(text) ? null : new SuggestedFix { action = "retry", reason = text };
            }

            if (!(token is JObject obj))
                return null;

            var fix = new SuggestedFix
            {
                action = ReadString(obj, "action"),
                skill = ReadString(obj, "skill"),
                reason = ReadString(obj, "reason"),
            };

            var argsToken = obj.GetValue("args", StringComparison.OrdinalIgnoreCase);
            if (argsToken != null && argsToken.Type != JTokenType.Null)
                fix.args = argsToken;

            bool empty = string.IsNullOrEmpty(fix.action) && string.IsNullOrEmpty(fix.skill) &&
                         string.IsNullOrEmpty(fix.reason) && fix.args == null;
            return empty ? null : fix;
        }

        private static string ReadString(JObject obj, string name)
        {
            var token = obj.GetValue(name, StringComparison.OrdinalIgnoreCase);
            return token == null || token.Type == JTokenType.Null ? null : token.ToString();
        }

        public static bool TryGetMemberValue(object result, string memberName, out object value)
        {
            value = null;
            if (result == null || string.IsNullOrEmpty(memberName))
                return false;

            if (result is JObject jsonObject &&
                jsonObject.TryGetValue(memberName, StringComparison.OrdinalIgnoreCase, out JToken token))
            {
                value = token.Type == JTokenType.Null ? null : token.ToObject<object>();
                return true;
            }

            if (result is IDictionary<string, object> dictionary)
            {
                foreach (var pair in dictionary)
                {
                    if (string.Equals(pair.Key, memberName, StringComparison.OrdinalIgnoreCase))
                    {
                        value = pair.Value;
                        return true;
                    }
                }
            }

            var resultType = result.GetType();
            var property = resultType.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property != null)
            {
                value = property.GetValue(result);
                return true;
            }

            var field = resultType.GetField(memberName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field != null)
            {
                value = field.GetValue(result);
                return true;
            }

            return false;
        }
    }
}

// Producer:Betsy
