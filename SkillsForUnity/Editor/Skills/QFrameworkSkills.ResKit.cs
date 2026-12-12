using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class QFrameworkSkills
    {
        // ==================================================================================
        // F. ResKit build options (2 skills, EditorPrefs + ResKitEditorAPI.SimulationMode)
        // ==================================================================================

        public static object GetResKitBuildOptions()
        {
            var apiType = QType("QFramework.ResKitEditorAPI");
            var viewType = QType("QFramework.ResKitView");
            if (apiType == null || viewType == null) return NoQFramework("QFramework.ResKitEditorAPI");

            return new
            {
                simulationMode = GetSimulationMode(),
                appendHash = GetResKitEditorPrefBool(AppendHashKey()),
                autoGenerateClass = GetResKitEditorPrefBool(AutoGenerateClassKey())
            };
        }

        public static object SetResKitBuildOptions(bool? simulationMode = null, bool? appendHash = null, bool? autoGenerateClass = null)
        {
            var apiType = QType("QFramework.ResKitEditorAPI");
            var viewType = QType("QFramework.ResKitView");
            if (apiType == null || viewType == null) return NoQFramework("QFramework.ResKitEditorAPI");

            var changed = new List<string>();
            // Both keys are QFramework constants; if this version lacks one, the write used to be skipped silently.
            if (appendHash.HasValue && string.IsNullOrEmpty(AppendHashKey()))
                return NoQFramework("QFramework.ResKitView.KEY_APPEND_HASH");
            if (autoGenerateClass.HasValue && string.IsNullOrEmpty(AutoGenerateClassKey()))
                return NoQFramework("QFramework.ResKitView.KEY_AUTOGENERATE_CLASS");

            if (simulationMode.HasValue)
            {
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting("qframework.simulationMode", JsonConvert.SerializeObject(GetSimulationMode()), "QFramework: ResKit SimulationMode");
                if (!SetSimulationModeRaw(simulationMode.Value))
                    return NoQFramework("QFramework.ResKitEditorAPI.SimulationMode (not writable)");
                changed.Add("simulationMode");
            }

            if (appendHash.HasValue)
            {
                var key = AppendHashKey();
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting("qframework.reskitAppendHash", JsonConvert.SerializeObject(GetResKitEditorPrefBool(key)), "QFramework: ResKit AppendHash");
                SetResKitEditorPrefBool(key, appendHash.Value);
                changed.Add("appendHash");
            }

            if (autoGenerateClass.HasValue)
            {
                var key = AutoGenerateClassKey();
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting("qframework.reskitAutoGenerateClass", JsonConvert.SerializeObject(GetResKitEditorPrefBool(key)), "QFramework: ResKit AutoGenerateClass");
                SetResKitEditorPrefBool(key, autoGenerateClass.Value);
                changed.Add("autoGenerateClass");
            }

            if (changed.Count > 0)
                SkillsLogger.Log($"[QFramework] ResKit build options updated: {string.Join(", ", changed)}");

            return new
            {
                changed = changed.ToArray(),
                simulationMode = GetSimulationMode(),
                appendHash = GetResKitEditorPrefBool(AppendHashKey()),
                autoGenerateClass = GetResKitEditorPrefBool(AutoGenerateClassKey())
            };
        }

        // ==================================================================================
        // G. AssetBundle build/clean (2 skills)
        // ==================================================================================

        public static object BuildAssetBundles(string buildTarget = null)
        {
            var buildScriptType = QType("QFramework.BuildScript");
            if (buildScriptType == null) return NoQFramework("QFramework.BuildScript");

            BuildTarget target;
            if (string.IsNullOrWhiteSpace(buildTarget))
            {
                target = EditorUserBuildSettings.activeBuildTarget;
            }
            else if (!Enum.TryParse(buildTarget, true, out target) || !Enum.IsDefined(typeof(BuildTarget), target))
            {
                return new
                {
                    error = $"Unknown buildTarget '{buildTarget}'.",
                    hint = "Omit buildTarget to use EditorUserBuildSettings.activeBuildTarget."
                };
            }

            var method = buildScriptType.GetMethod("BuildAssetBundles", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget) }, null);
            if (method == null) return NoQFramework("QFramework.BuildScript.BuildAssetBundles(BuildTarget)");

            if (EditorApplication.isCompiling)
                return new { error = "Unity is still compiling scripts. Wait for compilation to finish before building AssetBundles." };
            if (BuildPipeline.isBuildingPlayer)
                return new { error = "A player build is already in progress. Wait for it to finish before building AssetBundles." };

            var activeTarget = EditorUserBuildSettings.activeBuildTarget;

            // BuildScript.BuildAssetBundles(buildTarget) internally uses the private GetPlatformName() to compute the output directory,
            // and that method hardcodes a read of EditorUserBuildSettings.activeBuildTarget, completely ignoring the buildTarget parameter passed in --
            // the latter only affects the actual compile target of the BuildPipeline.BuildAssetBundles step below. So the path here must
            // be computed from activeTarget, and an extra warning is given when the passed-in target doesn't match activeTarget.
            var pathHelperType = QType("QFramework.AssetBundlePathHelper");
            string platformName = null;
            try
            {
                var platformMethod = pathHelperType?.GetMethod("GetPlatformForAssetBundles", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget) }, null);
                platformName = platformMethod?.Invoke(null, new object[] { activeTarget }) as string;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[QFramework] platform name resolution failed: {ex.Message}");
            }
            platformName ??= activeTarget.ToString();

            var outputDir = $"AssetBundles/{platformName}";
            var streamingAssetsDir = $"{Application.streamingAssetsPath}/AssetBundles/{platformName}";
            string pathTargetMismatchWarning = target != activeTarget
                ? $"QFramework's BuildScript.BuildAssetBundles computes its output directory from EditorUserBuildSettings.activeBuildTarget ({activeTarget}), not from the requested buildTarget ({target}). The requested buildTarget only affects the internal BuildPipeline compile step; files were actually written under {outputDir}."
                : null;

            var started = DateTime.UtcNow;
            try
            {
                method.Invoke(null, new object[] { target });
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new
                {
                    success = false,
                    error = $"BuildAssetBundles failed: {inner.Message}",
                    exceptionType = inner.GetType().Name,
                    buildTarget = target.ToString()
                };
            }

            var elapsed = (DateTime.UtcNow - started).TotalSeconds;
            SkillsLogger.Log($"[QFramework] built AssetBundles for {target} in {elapsed:F1}s");

            return new
            {
                success = true,
                buildTarget = target.ToString(),
                outputDir,
                streamingAssetsDir,
                elapsedSeconds = Math.Round(elapsed, 2),
                warning = pathTargetMismatchWarning
            };
        }

        public static object ClearAssetBundles()
        {
            var apiType = QType("QFramework.ResKitEditorAPI");
            if (apiType == null) return NoQFramework("QFramework.ResKitEditorAPI");

            var method = apiType.GetMethod("ForceClearAssetBundles", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (method == null) return NoQFramework("QFramework.ResKitEditorAPI.ForceClearAssetBundles");

            var projectAssetBundlesDir = "AssetBundles";
            var streamingAssetsDir = $"{Application.streamingAssetsPath}/AssetBundles";

            var cleared = new List<string>();
            if (Directory.Exists(projectAssetBundlesDir)) cleared.Add(projectAssetBundlesDir);
            if (Directory.Exists(streamingAssetsDir)) cleared.Add(streamingAssetsDir);

            try
            {
                method.Invoke(null, null);
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new { error = $"ForceClearAssetBundles failed: {inner.Message}", exceptionType = inner.GetType().Name };
            }

            SkillsLogger.Log($"[QFramework] cleared AssetBundle output: {(cleared.Count > 0 ? string.Join(", ", cleared) : "(nothing existed)")}");

            return new
            {
                success = true,
                clearedDirs = cleared.ToArray()
            };
        }

        // ==================================================================================
        // H. Architecture scanning and API docs (2 skills, purely read-only type metadata)
        // ==================================================================================

        private static bool ImplementsGeneric(Type type, Type openGenericInterface)
        {
            return openGenericInterface != null &&
                   type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == openGenericInterface);
        }

        public static object ScanArchitecture()
        {
            var iArchitecture = QType("QFramework.IArchitecture");
            var iSystem = QType("QFramework.ISystem");
            var iModel = QType("QFramework.IModel");
            var iCommand = QType("QFramework.ICommand");
            var iCommandGeneric = QType("QFramework.ICommand`1");
            var iQueryGeneric = QType("QFramework.IQuery`1");
            var iController = QType("QFramework.IController");
            if (iArchitecture == null) return NoQFramework("QFramework.IArchitecture");

            var architectures = new List<string>();
            var systems = new List<string>();
            var models = new List<string>();
            var commands = new List<string>();
            var queries = new List<string>();
            var controllers = new List<string>();

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string asmName;
                try { asmName = asm.GetName().Name; } catch { continue; }
                if (string.IsNullOrEmpty(asmName)) continue;
                if (asmName.IndexOf("QFramework", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (asmName.StartsWith("Unity", StringComparison.Ordinal)) continue;
                if (asmName.StartsWith("System", StringComparison.Ordinal)) continue;
                if (asmName == "mscorlib" || asmName == "netstandard" || asmName.StartsWith("Mono.", StringComparison.Ordinal)
                    || asmName == "Newtonsoft.Json" || asmName.StartsWith("nunit", StringComparison.OrdinalIgnoreCase))
                    continue;

                Type[] types;
                try { types = asm.GetTypes(); } catch { continue; }

                foreach (var type in types)
                {
                    if (type == null || !type.IsClass || type.IsAbstract) continue;

                    if (iArchitecture.IsAssignableFrom(type)) architectures.Add(type.FullName);
                    if (iSystem != null && iSystem.IsAssignableFrom(type)) systems.Add(type.FullName);
                    if (iModel != null && iModel.IsAssignableFrom(type)) models.Add(type.FullName);

                    bool isCommand = (iCommand != null && iCommand.IsAssignableFrom(type)) || ImplementsGeneric(type, iCommandGeneric);
                    if (isCommand) commands.Add(type.FullName);

                    if (ImplementsGeneric(type, iQueryGeneric)) queries.Add(type.FullName);
                    if (iController != null && iController.IsAssignableFrom(type)) controllers.Add(type.FullName);
                }
            }

            string[] Finalize(List<string> list) => list.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();

            var architecturesArr = Finalize(architectures);
            var systemsArr = Finalize(systems);
            var modelsArr = Finalize(models);
            var commandsArr = Finalize(commands);
            var queriesArr = Finalize(queries);
            var controllersArr = Finalize(controllers);

            return new
            {
                architectures = architecturesArr,
                systems = systemsArr,
                models = modelsArr,
                commands = commandsArr,
                queries = queriesArr,
                controllers = controllersArr,
                totalCount = architecturesArr.Length + systemsArr.Length + modelsArr.Length + commandsArr.Length + queriesArr.Length + controllersArr.Length
            };
        }

        private sealed class ApiMemberInfo
        {
            public string name;
            public string kind;
            public string descriptionCN;
            public string descriptionEN;
            public string exampleCode;
        }

        private static ApiMemberInfo DescribeApiMember(string name, string kind, MemberInfo member, Type descCNType, Type descENType, Type exampleType)
        {
            string descCN = null, descEN = null, example = null;

            if (descCNType != null && member.GetCustomAttribute(descCNType, false) is object cnAttr)
                descCN = InstanceGet(cnAttr, "Description") as string;
            if (descENType != null && member.GetCustomAttribute(descENType, false) is object enAttr)
                descEN = InstanceGet(enAttr, "Description") as string;
            if (exampleType != null && member.GetCustomAttribute(exampleType, false) is object exAttr)
                example = InstanceGet(exAttr, "Code") as string;

            return new ApiMemberInfo { name = name, kind = kind, descriptionCN = descCN, descriptionEN = descEN, exampleCode = example };
        }

        public static object QueryApiDocs(string search = null, string groupName = null, string className = null, int limit = 50)
        {
            var classAttrType = QType("QFramework.ClassAPIAttribute");
            var methodAttrType = QType("QFramework.MethodAPIAttribute");
            var propAttrType = QType("QFramework.PropertyAPIAttribute");
            var descCNType = QType("QFramework.APIDescriptionCNAttribute");
            var descENType = QType("QFramework.APIDescriptionENAttribute");
            var exampleType = QType("QFramework.APIExampleCodeAttribute");
            if (classAttrType == null) return NoQFramework("QFramework.ClassAPIAttribute");

            int effectiveLimit = Math.Min(Math.Max(limit <= 0 ? 50 : limit, 1), 500);

            var matches = new List<object>();
            bool truncated = false;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (matches.Count >= effectiveLimit) { truncated = true; break; }

                Type[] types;
                try { types = asm.GetTypes(); } catch { continue; }

                foreach (var type in types)
                {
                    if (matches.Count >= effectiveLimit) { truncated = true; break; }

                    if (!(type.GetCustomAttribute(classAttrType, false) is object classAttr)) continue;

                    var displayMenuName = InstanceGet(classAttr, "DisplayMenuName") as string;
                    var groupNameValue = InstanceGet(classAttr, "GroupName") as string;
                    var renderOrder = InstanceGet(classAttr, "RenderOrder");
                    var displayClassName = InstanceGet(classAttr, "DisplayClassName") as string;

                    if (!string.IsNullOrEmpty(groupName) && !string.Equals(groupNameValue, groupName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrEmpty(className) &&
                        type.Name.IndexOf(className, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (displayClassName == null || displayClassName.IndexOf(className, StringComparison.OrdinalIgnoreCase) < 0))
                        continue;

                    var members = new List<ApiMemberInfo>();
                    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (methodAttrType != null && method.GetCustomAttribute(methodAttrType, false) == null) continue;
                        members.Add(DescribeApiMember(method.Name, "method", method, descCNType, descENType, exampleType));
                    }
                    foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (propAttrType != null && prop.GetCustomAttribute(propAttrType, false) == null) continue;
                        members.Add(DescribeApiMember(prop.Name, "property", prop, descCNType, descENType, exampleType));
                    }

                    if (!string.IsNullOrEmpty(search))
                    {
                        bool classMatches = (type.FullName?.IndexOf(search, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                             (displayMenuName?.IndexOf(search, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;
                        bool anyMemberMatches = members.Any(m => m.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!classMatches && !anyMemberMatches) continue;
                    }

                    matches.Add(new
                    {
                        className = type.FullName,
                        displayClassName,
                        displayMenuName,
                        groupName = groupNameValue,
                        renderOrder,
                        members
                    });
                }
            }

            return new
            {
                count = matches.Count,
                truncated,
                classes = matches
            };
        }

        // ==================================================================================
        // I. LocaleKit (2 skills)
        // ==================================================================================

        public static object SetEditorLocale(bool isCN)
        {
            var localeType = QType("QFramework.LocaleKitEditor");
            if (localeType == null) return NoQFramework("QFramework.LocaleKitEditor");

            var propObj = StaticGet(localeType, "IsCN");
            if (propObj == null) return NoQFramework("QFramework.LocaleKitEditor.IsCN");

            bool before = InstanceGet(propObj, "Value") is bool b && b;
            bool changed = before != isCN;

            if (changed)
            {
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting("qframework.editorLocaleIsCN", JsonConvert.SerializeObject(before), "QFramework: Editor Locale");
                if (!InstanceSet(propObj, "Value", isCN))
                    return NoQFramework("QFramework.LocaleKitEditor.IsCN.Value (not writable)");
            }

            // Read back rather than echo the request.
            return new { isCN = InstanceGet(propObj, "Value") is bool now && now, changed };
        }

        public static object SetLanguageDefines(string languages)
        {
            if (Validate.RequiredJsonArray(languages, "languages") is object requiredErr) return requiredErr;

            var configType = QType("QFramework.LanguageDefineConfig");
            var defineType = QType("QFramework.LanguageDefine");
            var languageEnumType = QType("QFramework.Language");
            if (configType == null || defineType == null || languageEnumType == null) return NoQFramework("QFramework.LanguageDefineConfig");

            List<string> requestedNames;
            try { requestedNames = JsonConvert.DeserializeObject<List<string>>(languages); }
            catch (Exception ex) { return new { error = $"languages must be a JSON array of strings: {ex.Message}" }; }

            if (requestedNames == null || requestedNames.Count == 0)
                return new { error = "languages must contain at least one QFramework.Language name." };

            var validNames = Enum.GetNames(languageEnumType);
            var parsedValues = new List<object>();
            foreach (var n in requestedNames)
            {
                if (!validNames.Any(v => string.Equals(v, n, StringComparison.OrdinalIgnoreCase)))
                {
                    return new
                    {
                        error = $"Unknown language '{n}'.",
                        errorCode = "SEMANTIC_INVALID",
                        available = validNames,
                        hint = "Use a QFramework.Language enum name (mirrors UnityEngine.SystemLanguage, e.g. English, ChineseSimplified, Japanese)."
                    };
                }
                parsedValues.Add(Enum.Parse(languageEnumType, n, true));
            }

            var defaultProp = configType.GetProperty("Default", BindingFlags.Public | BindingFlags.Static);
            var configObj = defaultProp?.GetValue(null);
            if (configObj == null) return NoQFramework("QFramework.LanguageDefineConfig.Default");

            if (WorkflowManager.IsRecording && configObj is UnityEngine.Object unityObj)
                WorkflowManager.SnapshotObject(unityObj);

            var listType = typeof(List<>).MakeGenericType(defineType);
            var list = (System.Collections.IList)Activator.CreateInstance(listType);
            var languageField = defineType.GetField("Language", BindingFlags.Public | BindingFlags.Instance);
            foreach (var value in parsedValues)
            {
                var defineInstance = Activator.CreateInstance(defineType);
                languageField?.SetValue(defineInstance, value);
                list.Add(defineInstance);
            }

            InstanceSet(configObj, "LanguageDefines", list);

            var saveMethod = configType.GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            saveMethod?.Invoke(configObj, null);

            SkillsLogger.Log($"[QFramework] language defines set to: {string.Join(", ", requestedNames)}");

            return new
            {
                languages = requestedNames.ToArray(),
                assetPath = "Assets/QFrameworkData/LocaleKit/Resources/LanguageDefineConfig.asset"
            };
        }
    }
}

// Producer:Betsy
