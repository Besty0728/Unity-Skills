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
        // B. Architecture-layer code generation (4 skills, CodeGenKit/Editor/Architecture)
        // ==================================================================================

        public static object ListArchitectureCodeTypes()
        {
            var generatorType = QType("QFramework.ArchitectureCodeGenerator");
            var enumType = QType("QFramework.ArchitectureCodeType");
            if (generatorType == null || enumType == null) return NoQFramework("QFramework.ArchitectureCodeGenerator");

            var supportsMethod = generatorType.GetMethod("SupportsInterfaceGeneration", BindingFlags.Public | BindingFlags.Static, null, new[] { enumType }, null);
            var registerMethod = generatorType.GetMethod("GetRegisterMethodName", BindingFlags.Public | BindingFlags.Static, null, new[] { enumType }, null);

            var types = new List<object>();
            foreach (var name in Enum.GetNames(enumType))
            {
                var value = Enum.Parse(enumType, name);
                bool supportsInterface = supportsMethod != null && (bool)supportsMethod.Invoke(null, new[] { value });
                string registerName = registerMethod?.Invoke(null, new[] { value }) as string;
                types.Add(new
                {
                    codeType = name,
                    supportsInterfaceGeneration = supportsInterface,
                    registerMethodName = string.IsNullOrEmpty(registerName) ? null : registerName
                });
            }

            return new { count = types.Count, types };
        }

        public static object PreviewArchitectureCode(string codeType, string inputName, string namespaceName, string outputRoot, bool generateInterface = false)
        {
            if (Validate.Required(codeType, "codeType") is object codeTypeErr) return codeTypeErr;
            if (Validate.Required(inputName, "inputName") is object inputNameErr) return inputNameErr;
            if (Validate.Required(namespaceName, "namespaceName") is object namespaceErr) return namespaceErr;
            if (Validate.Required(outputRoot, "outputRoot") is object outputRootErr) return outputRootErr;

            var generatorType = QType("QFramework.ArchitectureCodeGenerator");
            var enumType = QType("QFramework.ArchitectureCodeType");
            if (generatorType == null || enumType == null) return NoQFramework("QFramework.ArchitectureCodeGenerator");

            if (!TryParseCodeType(enumType, codeType, out var enumValue, out var typeError)) return typeError;

            var createPreview = generatorType.GetMethod("CreatePreview", BindingFlags.Public | BindingFlags.Static);
            if (createPreview == null) return NoQFramework("QFramework.ArchitectureCodeGenerator.CreatePreview");

            var preview = createPreview.Invoke(null, new object[] { enumValue, inputName, namespaceName, outputRoot, generateInterface });
            bool isValid = InstanceGet(preview, "IsValid") is bool v && v;

            return new
            {
                isValid,
                error = isValid ? null : InstanceGet(preview, "ErrorMessage") as string,
                hint = isValid ? null : UpstreamPreviewValidationHint,
                codeType = InstanceGet(preview, "CodeType")?.ToString(),
                className = InstanceGet(preview, "ClassName") as string,
                namespaceName = InstanceGet(preview, "Namespace") as string,
                assetPath = InstanceGet(preview, "AssetPath") as string,
                code = InstanceGet(preview, "Code") as string
            };
        }

        public static object GenerateArchitectureCode(string codeType, string inputName, string namespaceName, string outputRoot, bool generateInterface = false)
        {
            if (Validate.Required(codeType, "codeType") is object codeTypeErr) return codeTypeErr;
            if (Validate.Required(inputName, "inputName") is object inputNameErr) return inputNameErr;
            if (Validate.Required(namespaceName, "namespaceName") is object namespaceErr) return namespaceErr;
            if (Validate.Required(outputRoot, "outputRoot") is object outputRootErr) return outputRootErr;
            if (Validate.SafePath(outputRoot, "outputRoot") is object safeErr) return safeErr;

            var generatorType = QType("QFramework.ArchitectureCodeGenerator");
            var enumType = QType("QFramework.ArchitectureCodeType");
            if (generatorType == null || enumType == null) return NoQFramework("QFramework.ArchitectureCodeGenerator");

            if (!TryParseCodeType(enumType, codeType, out var enumValue, out var typeError)) return typeError;

            var createPreview = generatorType.GetMethod("CreatePreview", BindingFlags.Public | BindingFlags.Static);
            var generate = generatorType.GetMethod("Generate", BindingFlags.Public | BindingFlags.Static);
            if (createPreview == null || generate == null) return NoQFramework("QFramework.ArchitectureCodeGenerator.Generate");

            var preview = createPreview.Invoke(null, new object[] { enumValue, inputName, namespaceName, outputRoot, generateInterface });
            bool previewValid = InstanceGet(preview, "IsValid") is bool pv && pv;
            var className = InstanceGet(preview, "ClassName") as string;

            if (!previewValid)
            {
                return new
                {
                    success = false,
                    error = InstanceGet(preview, "ErrorMessage") as string,
                    hint = UpstreamPreviewValidationHint,
                    assetPath = InstanceGet(preview, "AssetPath") as string,
                    codeType,
                    className
                };
            }

            var result = generate.Invoke(null, new object[] { preview });
            bool success = InstanceGet(result, "Success") is bool s && s;
            var assetPath = InstanceGet(result, "AssetPath") as string;

            if (!success)
            {
                return new
                {
                    success = false,
                    error = InstanceGet(result, "ErrorMessage") as string,
                    hint = UpstreamGenerateOverwriteHint,
                    assetPath,
                    codeType,
                    className
                };
            }

            AssetDatabase.ImportAsset(assetPath);
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
            SkillsLogger.Log($"[QFramework] generated architecture code: {assetPath}");

            return new
            {
                success = true,
                assetPath,
                codeType,
                className
            };
        }

        private sealed class ArchitectureCodeBatchItem
        {
            public string codeType { get; set; }
            public string name { get; set; }
            public string namespaceName { get; set; }
            public string outputRoot { get; set; }
            public bool generateInterface { get; set; }
        }

        public static object GenerateArchitectureCodeBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            return BatchExecutor.Execute<ArchitectureCodeBatchItem>(items, item =>
            {
                var result = GenerateArchitectureCode(item.codeType, item.name, item.namespaceName, item.outputRoot, item.generateInterface);
                if (SkillResultHelper.TryGetError(result, out var errorText))
                    throw new ArgumentException(errorText);
                return result;
            }, item => item.name);
        }

        // ==================================================================================
        // C. View/panel code generation (2 skills, two phases: write files -> wait for compile -> backfill on domain reload)
        // ==================================================================================

        public static object GenerateViewControllerCode(string name = null, int instanceId = 0, string path = null, string tag = null, string componentType = null, string entityId = null)
        {
            var viewControllerType = QType("QFramework.ViewController");
            var codeGenKitType = QType("QFramework.CodeGenKit");
            var ibindGroupType = QType("QFramework.IBindGroup");
            if (viewControllerType == null || codeGenKitType == null || ibindGroupType == null)
                return NoQFramework("QFramework.ViewController");

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, tag, componentType, entityId);
            if (findErr != null) return findErr;

            var viewController = go.GetComponent(viewControllerType);
            if (viewController == null)
            {
                return new
                {
                    error = $"GameObject '{go.name}' has no QFramework.ViewController component.",
                    hint = "Add a ViewController component (or a subclass of it) to the target GameObject first."
                };
            }

            var scriptsFolder = InstanceGet(viewController, "ScriptsFolder") as string;
            if (string.IsNullOrWhiteSpace(scriptsFolder))
            {
                return new
                {
                    error = "ViewController.ScriptsFolder is empty. QFramework builds the output path as " +
                            "'<ScriptsFolder>/<ScriptName>.cs' with no fallback — generating now would write under the project root.",
                    hint = "Set ScriptsFolder on the ViewController component before generating."
                };
            }

            var className = InstanceGet(viewController, "ScriptName") as string;
            if (string.IsNullOrWhiteSpace(className))
            {
                return new
                {
                    error = "ViewController.ScriptName is empty — QFramework needs a class name to generate code.",
                    hint = "Set ScriptName on the ViewController component before generating."
                };
            }

            var namespaceName = InstanceGet(viewController, "Namespace") as string;

            var generateMethod = codeGenKitType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "Generate" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == ibindGroupType);
            if (generateMethod == null) return NoQFramework("QFramework.CodeGenKit.Generate(IBindGroup)");

            var expectedScriptPath = $"{scriptsFolder}/{className}.cs";
            var expectedDesignerScriptPath = $"{scriptsFolder}/{className}.Designer.cs";
            bool scriptExistedBefore = File.Exists(expectedScriptPath);
            bool designerExistedBefore = File.Exists(expectedDesignerScriptPath);

            try
            {
                generateMethod.Invoke(null, new object[] { viewController });
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new { error = $"CodeGenKit.Generate failed: {inner.Message}", exceptionType = inner.GetType().Name };
            }

            if (!scriptExistedBefore && File.Exists(expectedScriptPath))
            {
                AssetDatabase.ImportAsset(expectedScriptPath);
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(expectedScriptPath);
                if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
            }
            if (!designerExistedBefore && File.Exists(expectedDesignerScriptPath))
            {
                AssetDatabase.ImportAsset(expectedDesignerScriptPath);
                var designerAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(expectedDesignerScriptPath);
                if (designerAsset != null) WorkflowManager.SnapshotCreatedAsset(designerAsset);
            }

            SkillsLogger.Log($"[QFramework] ViewController codegen started for '{className}' — pending compile.");

            return new
            {
                pendingCompile = true,
                expectedScriptPath,
                expectedDesignerScriptPath,
                className,
                namespaceName,
                scriptsFolder,
                note = "CodeGenKit writes the .cs/.Designer.cs files synchronously, then a [DidReloadScripts] callback (fires after the next domain reload) adds the compiled component to the GameObject and copies the ViewController's settings onto it. Re-inspect the GameObject or poll script:analyze after compilation finishes."
            };
        }

        public static object GenerateUIPanelCode(string prefabPath)
        {
            if (Validate.Required(prefabPath, "prefabPath") is object requiredErr) return requiredErr;
            if (Validate.SafePathExists(prefabPath, "prefabPath") is object existsErr) return existsErr;

            var generatorType = QType("QFramework.UICodeGenerator");
            var settingsType = QType("QFramework.UIKitSettingData");
            if (generatorType == null || settingsType == null) return NoQFramework("QFramework.UICodeGenerator");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                return new { error = $"'{prefabPath}' did not load as a GameObject prefab asset." };

            var prefabAssetType = PrefabUtility.GetPrefabAssetType(prefab);
            if (prefabAssetType != PrefabAssetType.Regular && prefabAssetType != PrefabAssetType.Variant)
            {
                return new
                {
                    error = $"'{prefabPath}' is not a regular Prefab asset (type: {prefabAssetType}). " +
                            "UICodeGenerator.DoCreateCode silently does nothing for anything else.",
                    hint = "Point prefabPath at a plain GameObject Prefab built from a UI hierarchy."
                };
            }

            var settings = LoadUIKitSettings();
            var uiScriptDir = InstanceGet(settings, "UIScriptDir") as string ?? "/Scripts/UI";
            var uiPrefabDir = InstanceGet(settings, "UIPrefabDir") as string ?? "/Art/UIPrefab";
            var namespaceName = InstanceGet(settings, "Namespace") as string;

            var expectedScriptPath = ComputeUiScriptPath(prefabPath, uiPrefabDir, uiScriptDir);
            bool existedBefore = !string.IsNullOrEmpty(expectedScriptPath) && File.Exists(expectedScriptPath);

            // UICodeGenerator rewrites <Panel>.Designer.cs every time (the main .cs is only written when it doesn't already exist) --
            // when it already exists, take a "before" snapshot first; when it doesn't, snapshot it afterward as a newly created asset. Both paths must be undoable.
            var expectedDesignerPath = !string.IsNullOrEmpty(expectedScriptPath) && expectedScriptPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                ? expectedScriptPath.Substring(0, expectedScriptPath.Length - 3) + ".Designer.cs"
                : null;
            bool designerExistedBefore = !string.IsNullOrEmpty(expectedDesignerPath) && File.Exists(expectedDesignerPath);
            if (designerExistedBefore && WorkflowManager.IsRecording)
            {
                var existingDesignerAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(expectedDesignerPath);
                if (existingDesignerAsset != null) WorkflowManager.SnapshotObject(existingDesignerAsset);
            }

            var doCreateCode = generatorType.GetMethod("DoCreateCode", BindingFlags.Public | BindingFlags.Static);
            if (doCreateCode == null) return NoQFramework("QFramework.UICodeGenerator.DoCreateCode");

            try
            {
                doCreateCode.Invoke(null, new object[] { new UnityEngine.Object[] { prefab } });
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new { error = $"UICodeGenerator.DoCreateCode failed: {inner.Message}", exceptionType = inner.GetType().Name };
            }

            if (!existedBefore && !string.IsNullOrEmpty(expectedScriptPath) && File.Exists(expectedScriptPath))
            {
                AssetDatabase.ImportAsset(expectedScriptPath);
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(expectedScriptPath);
                if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);
            }

            if (!string.IsNullOrEmpty(expectedDesignerPath) && File.Exists(expectedDesignerPath))
            {
                AssetDatabase.ImportAsset(expectedDesignerPath);
                if (!designerExistedBefore)
                {
                    var newDesignerAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(expectedDesignerPath);
                    if (newDesignerAsset != null) WorkflowManager.SnapshotCreatedAsset(newDesignerAsset);
                }
            }

            SkillsLogger.Log($"[QFramework] UI panel codegen invoked for '{prefabPath}'.");

            return new
            {
                pendingCompile = true,
                expectedScriptPath,
                expectedDesignerPath,
                prefabPath,
                uiScriptDir,
                uiPrefabDir,
                namespaceName,
                note = "UICodeGenerator writes <Panel>.cs only if it does not already exist, and always rewrites <Panel>.Designer.cs. A compile is needed before the generated panel type is usable."
            };
        }

        private static string ComputeUiScriptPath(string prefabPath, string uiPrefabDir, string uiScriptDir)
        {
            if (string.IsNullOrEmpty(prefabPath)) return null;

            string result;
            if (!string.IsNullOrEmpty(uiPrefabDir) && prefabPath.Contains(uiPrefabDir))
                result = prefabPath.Replace(uiPrefabDir, uiScriptDir);
            else if (prefabPath.Contains("/Resources"))
                result = prefabPath.Replace("/Resources", uiScriptDir);
            else
            {
                var parts = prefabPath.Replace('\\', '/').Split('/');
                var lastDir = parts.Length >= 2 ? parts[parts.Length - 2] : null;
                result = string.IsNullOrEmpty(lastDir) ? prefabPath : prefabPath.Replace("/" + lastDir, uiScriptDir);
            }

            return result.Replace(".prefab", ".cs");
        }

        // ==================================================================================
        // D. UIKit project settings (2 skills, Assets/QFrameworkData/ProjectConfig/ProjectConfig.json)
        // ==================================================================================

        public static object GetUIKitSettings()
        {
            var settingsType = QType("QFramework.UIKitSettingData");
            if (settingsType == null) return NoQFramework("QFramework.UIKitSettingData");

            var settings = LoadUIKitSettings();
            if (settings == null) return NoQFramework("QFramework.UIKitSettingData.Load");

            return new
            {
                namespaceName = InstanceGet(settings, "Namespace") as string,
                uiScriptDir = InstanceGet(settings, "UIScriptDir") as string,
                uiPrefabDir = InstanceGet(settings, "UIPrefabDir") as string,
                assemblyNamesToSearch = (InstanceGet(settings, "AssemblyNamesToSearch") as System.Collections.IEnumerable)?.Cast<string>().ToArray() ?? Array.Empty<string>(),
                isDefaultNamespace = InstanceGet(settings, "IsDefaultNamespace") is bool b && b,
                settingsAssetPath = "Assets/QFrameworkData/ProjectConfig/ProjectConfig.json"
            };
        }

        public static object SetUIKitSettings(string namespaceName = null, string uiScriptDir = null, string uiPrefabDir = null, string assemblyNamesToSearch = null)
        {
            var settingsType = QType("QFramework.UIKitSettingData");
            if (settingsType == null) return NoQFramework("QFramework.UIKitSettingData");

            var settings = LoadUIKitSettings();
            if (settings == null) return NoQFramework("QFramework.UIKitSettingData.Load");

            List<string> parsedAssemblyNames = null;
            if (assemblyNamesToSearch != null)
            {
                try { parsedAssemblyNames = JsonConvert.DeserializeObject<List<string>>(assemblyNamesToSearch); }
                catch (Exception ex) { return new { error = $"assemblyNamesToSearch must be a JSON array of strings: {ex.Message}" }; }
            }

            var changed = new List<string>();
            var beforeJson = CaptureUIKitSettingsJson();

            var requested = new List<(string parameter, string member, object value)>();
            if (namespaceName != null) requested.Add(("namespaceName", "Namespace", namespaceName));
            if (uiScriptDir != null) requested.Add(("uiScriptDir", "UIScriptDir", uiScriptDir));
            if (uiPrefabDir != null) requested.Add(("uiPrefabDir", "UIPrefabDir", uiPrefabDir));
            if (parsedAssemblyNames != null) requested.Add(("assemblyNamesToSearch", "AssemblyNamesToSearch", parsedAssemblyNames));

            // Checked before anything is written: a member this QFramework version lacks used to be skipped while the
            // response still listed it as changed.
            var unwritable = requested.Where(r => !InstanceCanSet(settings, r.member)).Select(r => r.member).ToArray();
            if (unwritable.Length > 0)
                return NoQFramework("QFramework.UIKitSettingData." + string.Join("/", unwritable));
            foreach (var (parameter, member, value) in requested)
            {
                if (!InstanceSet(settings, member, value))
                    return new { error = $"Writing UIKitSettingData.{member} failed; nothing was saved.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter };
                changed.Add(parameter);
            }

            if (changed.Count == 0)
            {
                return new
                {
                    changed = Array.Empty<string>(),
                    namespaceName = InstanceGet(settings, "Namespace") as string,
                    uiScriptDir = InstanceGet(settings, "UIScriptDir") as string,
                    uiPrefabDir = InstanceGet(settings, "UIPrefabDir") as string,
                    assemblyNamesToSearch = (InstanceGet(settings, "AssemblyNamesToSearch") as System.Collections.IEnumerable)?.Cast<string>().ToArray() ?? Array.Empty<string>(),
                    isDefaultNamespace = InstanceGet(settings, "IsDefaultNamespace") is bool bNone && bNone,
                    note = "No parameters supplied — nothing was written."
                };
            }

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting(UIKitSettingsKey, beforeJson, "QFramework: UIKit Settings");

            SaveUIKitSettings(settings);
            SkillsLogger.Log($"[QFramework] UIKit settings updated: {string.Join(", ", changed)}");

            return new
            {
                changed = changed.ToArray(),
                namespaceName = InstanceGet(settings, "Namespace") as string,
                uiScriptDir = InstanceGet(settings, "UIScriptDir") as string,
                uiPrefabDir = InstanceGet(settings, "UIPrefabDir") as string,
                assemblyNamesToSearch = (InstanceGet(settings, "AssemblyNamesToSearch") as System.Collections.IEnumerable)?.Cast<string>().ToArray() ?? Array.Empty<string>(),
                isDefaultNamespace = InstanceGet(settings, "IsDefaultNamespace") is bool bSet && bSet
            };
        }

        // ==================================================================================
        // E. ResKit AssetBundle marking (3 skills)
        // ==================================================================================

        public static object MarkAssetBundle(string folderPath, bool marked = true)
        {
            if (Validate.SafePathExists(folderPath, "folderPath") is object err) return err;
            if (!AssetDatabase.IsValidFolder(folderPath))
                return new { error = $"'{folderPath}' is not a folder. QFramework marks AssetBundles at folder granularity." };

            var menuType = QType("QFramework.ResKitAssetsMenu");
            if (menuType == null) return NoQFramework("QFramework.ResKitAssetsMenu");

            bool currentlyMarked = IsAssetBundleMarked(folderPath);
            bool changed = currentlyMarked != marked;

            if (changed)
            {
                EnsureAssetBundleMarkRestorer(folderPath);
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting(AssetBundleMarkKey(folderPath), JsonConvert.SerializeObject(currentlyMarked), $"QFramework: Mark AssetBundle ({folderPath})");
                ApplyAssetBundleMark(folderPath, marked);
            }

            var assetBundleName = new DirectoryInfo(folderPath).Name.Replace(".", "_").ToLowerInvariant();

            return new
            {
                success = true,
                path = folderPath,
                marked,
                assetBundleName,
                changed
            };
        }

        private sealed class AssetBundleMarkBatchItem
        {
            public string folderPath { get; set; }
            public bool marked { get; set; } = true;
        }

        public static object MarkAssetBundleBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            return BatchExecutor.Execute<AssetBundleMarkBatchItem>(items, item =>
            {
                var result = MarkAssetBundle(item.folderPath, item.marked);
                if (SkillResultHelper.TryGetError(result, out var errorText))
                    throw new ArgumentException(errorText);
                return result;
            }, item => item.folderPath);
        }

        public static object ListAssetBundleMarks()
        {
            var menuType = QType("QFramework.ResKitAssetsMenu");
            if (menuType == null) return NoQFramework("QFramework.ResKitAssetsMenu");

            var names = AssetDatabase.GetAllAssetBundleNames();
            var result = names.Select(n => new
            {
                name = n,
                assetPaths = AssetDatabase.GetAssetPathsFromAssetBundle(n)
            }).ToArray();

            return new
            {
                count = result.Length,
                assetBundles = result,
                note = "This reflects every AssetBundle name registered in AssetDatabase, including ones assigned outside ResKitAssetsMenu.MarkAB."
            };
        }
    }
}

// Producer:Betsy
