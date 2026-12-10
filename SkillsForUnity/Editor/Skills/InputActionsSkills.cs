using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    public static class InputActionsSkills
    {
        private const string Package = "com.unity.inputsystem";
        private const string Namespace = "UnityEngine.InputSystem.";
        private static readonly string[] EditModes = { "add", "set", "remove" };
        private static readonly string[] ActionTypes = { "Button", "Value", "PassThrough" };

        [UnitySkill("input_actions", "Author Input System action maps, actions, bindings and control schemes, assign PlayerInput, or generate an input wrapper.",
            Category = SkillCategory.InputActions, Operation = SkillOperation.Query | SkillOperation.Modify,
            Tags = new[] { "input system", "action map", "input binding", "keyboard", "gamepad", "PlayerInput" },
            RequiresPackages = new[] { Package })]
        [SkillAction("check", "Check whether the Input System is installed and report its version.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Outputs = new[] { "installed", "version" })]
        [SkillAction("get_asset", "Read maps, actions, binding ids, paths and control schemes from an .inputactions asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "assetPath" },
            RequiredParams = new[] { "assetPath" }, Outputs = new[] { "assetPath", "asset" })]
        [SkillAction("action_map", "Add, rename or remove an action map. Add can create an .inputactions asset at a new path.",
            Operation = SkillOperation.Modify | SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "assetPath", "mode", "mapName", "newName" }, RequiredParams = new[] { "assetPath", "mapName" },
            Outputs = new[] { "assetPath", "asset" })]
        [SkillAction("action", "Add, change or remove an input action in a map.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "assetPath", "mode", "mapName", "inputName", "newName", "actionType", "expectedControlType" },
            RequiredParams = new[] { "assetPath", "mapName", "inputName" }, Outputs = new[] { "assetPath", "asset" })]
        [SkillAction("binding", "Add, update or remove a binding. Use bindingId from get_asset for set or remove, or add a 2DVector or 1DAxis composite with named parts.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "assetPath", "mode", "mapName", "inputName", "bindingId", "controlPath", "composite", "parts", "groups", "interactions", "processors" },
            RequiredParams = new[] { "assetPath", "mapName", "inputName" }, Outputs = new[] { "assetPath", "asset" })]
        [SkillAction("control_scheme", "Add, update or remove a control scheme and its device requirements.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "assetPath", "mode", "schemeName", "newName", "bindingGroup", "devices" },
            RequiredParams = new[] { "assetPath", "schemeName" }, Outputs = new[] { "assetPath", "asset" })]
        [SkillAction("player_input", "Add or configure PlayerInput and bind an action asset with an optional default map and control scheme.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "assetPath", "name", "path", "entityId", "instanceId", "mapName", "schemeName" },
            RequiredParams = new[] { "assetPath" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "assetPath", "gameObject", "mapName", "schemeName" })]
        [SkillAction("generate_csharp", "Set the .inputactions importer to generate a C# wrapper. Poll waitUrl if compilation starts.",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "assetPath", "outputPath", "className", "namespaceName", "overwrite" },
            RequiredParams = new[] { "assetPath" }, Outputs = new[] { "assetPath", "outputPath", "jobId", "waitUrl" })]
        public static object Manage(string action, string assetPath = null,
            [SkillParam("Asset edit mode: add, set, or remove.")] string mode = "add",
            string mapName = null, string inputName = null, string newName = null,
            [SkillParam("Button, Value, or PassThrough.")] string actionType = null,
            [SkillParam("Expected Input System control layout, such as Button, Axis, or Vector2.")] string expectedControlType = null,
            string bindingId = null, string controlPath = null, string composite = null,
            [SkillParam("Composite parts with name and controlPath. Use up/down/left/right for 2DVector or negative/positive for 1DAxis.")]
            BindingPart[] parts = null,
            string groups = null, string interactions = null, string processors = null,
            string schemeName = null, string bindingGroup = null,
            [SkillParam("Scheme requirements with devicePath and optional isOptional and isOR.")] DeviceRequirement[] devices = null,
            string name = null, string path = null, string entityId = null, int instanceId = 0,
            string outputPath = null, string className = null, string namespaceName = null, bool overwrite = false)
        {
            var type = SkillsCommon.FindTypeByName(Namespace + "InputActionAsset");
            if (type == null)
                return new
                {
                    error = $"Install {Package} to author Input System action assets.",
                    errorCode = SkillErrorCode.MissingPackage.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryInstallAndRetry,
                    suggestedFixes = new[] { SkillErrorResponse.AskUserBeforeInstall() }
                };

            action = action?.ToLowerInvariant();
            if (action == "check")
                return new { installed = true, version = PackageManagerHelper.GetInstalledVersion(Package) };
            if (Validate.Required(assetPath, "assetPath") is object required) return required;
            if (Validate.SafePath(assetPath, "assetPath") is object pathError) return pathError;
            if (!assetPath.EndsWith(".inputactions", StringComparison.OrdinalIgnoreCase))
                return Bad("Use an .inputactions asset path.");
            var asset = AssetDatabase.LoadAssetAtPath(assetPath, type);

            if (action == "player_input")
                return asset == null ? Missing(assetPath) : PlayerInput(asset, name, path, entityId, instanceId, mapName, schemeName);

            if (action == "get_asset")
                return asset == null ? Missing(assetPath) : new { assetPath, asset = ReadAsset(asset) };

            if (!assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                return Bad("Use an editable .inputactions path under Assets/.");

            if (action == "generate_csharp")
                return asset == null ? Missing(assetPath) : Generate(asset, assetPath, outputPath, className, namespaceName, overwrite);

            mode = mode?.Trim().ToLowerInvariant() ?? "add";
            if (!EditModes.Contains(mode)) return SkillParamUtil.InvalidValueError(mode, "mode", EditModes);
            if (asset == null && (action != "action_map" || mode != "add" || File.Exists(assetPath)))
                return Missing(assetPath);
            if (asset == null && !AssetDatabase.IsValidFolder(Path.GetDirectoryName(assetPath)?.Replace('\\', '/')))
                return Bad("Create the input asset's parent folder first.");

            JObject document = asset != null ? ReadAsset(asset) : new JObject { ["name"] = Path.GetFileNameWithoutExtension(assetPath) };
            var maps = ArrayAt(document, "maps");
            object error;
            if (action == "action_map")
                error = EditMap(maps, mode, mapName, newName);
            else if (action == "control_scheme")
                error = EditScheme(document, mode, schemeName, newName, bindingGroup, devices);
            else
            {
                var map = Find(maps, mapName);
                if (map == null) return Bad($"Action map '{mapName}' was not found.");
                if (action == "action")
                    error = EditAction(map, mode, inputName, newName, actionType, expectedControlType);
                else if (action == "binding")
                    error = EditBinding(map, mode, inputName, bindingId, controlPath, composite, parts, groups, interactions, processors);
                else return Bad($"Unknown input_actions action '{action}'.");
            }
            if (error != null) return error;

            string json = JsonConvert.SerializeObject(document, Formatting.Indented, SkillsCommon.JsonSettings) + "\n";
            try
            {
                var parsed = type.GetMethod("FromJson", new[] { typeof(string) })?.Invoke(null, new object[] { json }) as Object;
                if (parsed == null) return Bad("Input System could not validate the edited asset.");
                Object.DestroyImmediate(parsed);
            }
            catch (TargetInvocationException ex)
            {
                return Bad(ex.InnerException?.Message ?? ex.Message);
            }

            if (asset != null) WorkflowManager.SnapshotObject(asset);
            string previous = asset == null ? null : File.ReadAllText(assetPath);
            LibraryStateFile.WriteAllText(assetPath, json);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            var updated = AssetDatabase.LoadAssetAtPath(assetPath, type);
            if (updated == null)
            {
                if (previous == null) AssetDatabase.DeleteAsset(assetPath);
                else
                {
                    LibraryStateFile.WriteAllText(assetPath, previous);
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                }
                return Bad("The Input System importer rejected the edit.");
            }

            if (asset == null) WorkflowManager.SnapshotCreatedAsset(updated);
            return new { assetPath, asset = ReadAsset(updated) };
        }

        public sealed class BindingPart
        {
            public string name { get; set; }
            public string controlPath { get; set; }
        }

        public sealed class DeviceRequirement
        {
            public string devicePath { get; set; }
            public bool isOptional { get; set; }
            public bool isOR { get; set; }
        }

        private static object EditMap(JArray maps, string mode, string name, string newName)
        {
            if (Validate.Required(name, "mapName") is object error) return error;
            var map = Find(maps, name);
            if (mode == "add")
            {
                if (map != null || !ValidName(name)) return Bad($"Provide a unique map name. '{name}' is unavailable.");
                maps.Add(new JObject { ["name"] = name, ["id"] = Guid.NewGuid().ToString(), ["actions"] = new JArray(), ["bindings"] = new JArray() });
            }
            else
            {
                if (map == null) return Bad($"Action map '{name}' was not found.");
                if (mode == "remove") map.Remove();
                else
                {
                    if (!ValidName(newName) || (Find(maps, newName) is JObject duplicate && duplicate != map))
                        return Bad("Choose a unique newName for the action map.");
                    map["name"] = newName;
                }
            }
            return null;
        }

        private static object EditAction(JObject map, string mode, string name, string newName, string type, string controlType)
        {
            if (Validate.Required(name, "inputName") is object error) return error;
            var actions = ArrayAt(map, "actions");
            var bindings = ArrayAt(map, "bindings");
            var input = Find(actions, name);
            if (mode == "add")
            {
                if (input != null || !ValidName(name)) return Bad($"Provide a unique input action name. '{name}' is unavailable.");
                input = new JObject { ["name"] = name, ["id"] = Guid.NewGuid().ToString(), ["type"] = "Button" };
                actions.Add(input);
            }
            else if (input == null) return Bad($"Input action '{name}' was not found.");

            string original = input.Value<string>("name");
            var tied = bindings.OfType<JObject>().Where(binding => MatchesAction(binding, input)).ToArray();
            if (mode == "remove")
            {
                foreach (var binding in tied) binding.Remove();
                input.Remove();
                return null;
            }
            if (newName != null)
            {
                if (!ValidName(newName) || (Find(actions, newName) is JObject duplicate && duplicate != input))
                    return Bad("Choose a unique newName for the action.");
                foreach (var binding in tied)
                    if (EqualsName(binding.Value<string>("action"), original))
                        binding["action"] = newName;
                input["name"] = newName;
            }
            if (type != null)
            {
                var valid = ActionTypes.FirstOrDefault(value => EqualsName(value, type));
                if (valid == null) return SkillParamUtil.InvalidValueError(type, "actionType", ActionTypes);
                input["type"] = valid;
            }
            if (controlType != null) input["expectedControlType"] = controlType;
            return null;
        }

        private static object EditBinding(JObject map, string mode, string inputName, string bindingId, string controlPath,
            string composite, BindingPart[] parts, string groups, string interactions, string processors)
        {
            var input = Find(ArrayAt(map, "actions"), inputName);
            if (input == null) return Bad($"Input action '{inputName}' was not found.");
            var bindings = ArrayAt(map, "bindings");
            if (mode != "add")
            {
                var binding = bindings.OfType<JObject>().FirstOrDefault(item =>
                    !string.IsNullOrEmpty(bindingId) && EqualsName(item.Value<string>("id"), bindingId) && MatchesAction(item, input));
                if (binding == null) return Bad("Select a bindingId from get_asset for this input action.");
                if (mode == "remove")
                {
                    if (binding.Value<bool>("isComposite"))
                    {
                        int index = bindings.IndexOf(binding) + 1;
                        while (index < bindings.Count && bindings[index].Value<bool>("isPartOfComposite")) bindings.RemoveAt(index);
                    }
                    binding.Remove();
                    return null;
                }
                if (composite != null || parts != null || (binding.Value<bool>("isComposite") && controlPath != null))
                    return Bad("To change a composite layout, remove its root binding and add the new composite.");
                if (controlPath != null) binding["path"] = controlPath;
                if (groups != null) binding["groups"] = groups;
                if (interactions != null) binding["interactions"] = interactions;
                if (processors != null) binding["processors"] = processors;
                return null;
            }

            string action = input.Value<string>("name");
            if (composite == null)
            {
                if (Validate.Required(controlPath, "controlPath") is object error) return error;
                bindings.Add(NewBinding(action, "", controlPath, groups, interactions, processors));
                return null;
            }

            string[] required;
            if (EqualsName(composite, "2DVector")) required = new[] { "up", "down", "left", "right" };
            else if (EqualsName(composite, "1DAxis")) required = new[] { "negative", "positive" };
            else return SkillParamUtil.InvalidValueError(composite, "composite", new[] { "2DVector", "1DAxis" });
            if (parts == null || parts.Length != required.Length ||
                required.Any(part => parts.Count(item => item != null && EqualsName(item.name, part) && !string.IsNullOrWhiteSpace(item.controlPath)) != 1))
                return Bad("Provide one controlPath for each composite part: " + string.Join(", ", required) + ".");
            var root = NewBinding(action, "", required.Length == 4 ? "2DVector" : "1DAxis", groups, interactions, processors);
            root["isComposite"] = true;
            bindings.Add(root);
            foreach (var part in parts)
            {
                var binding = NewBinding(action, part.name.ToLowerInvariant(), part.controlPath, groups, null, null);
                binding["isPartOfComposite"] = true;
                bindings.Add(binding);
            }
            return null;
        }

        private static JObject NewBinding(string action, string name, string path, string groups, string interactions, string processors) =>
            new JObject
            {
                ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["action"] = action, ["path"] = path,
                ["groups"] = groups ?? "", ["interactions"] = interactions ?? "", ["processors"] = processors ?? "",
                ["isComposite"] = false, ["isPartOfComposite"] = false
            };

        private static object EditScheme(JObject document, string mode, string name, string newName, string group, DeviceRequirement[] devices)
        {
            if (Validate.Required(name, "schemeName") is object error) return error;
            var schemes = ArrayAt(document, "controlSchemes");
            var scheme = Find(schemes, name);
            if (mode == "add")
            {
                if (scheme != null || !ValidName(name)) return Bad($"Provide a unique control scheme name. '{name}' is unavailable.");
                scheme = new JObject { ["name"] = name, ["bindingGroup"] = name, ["devices"] = new JArray() };
                schemes.Add(scheme);
            }
            else if (scheme == null) return Bad($"Control scheme '{name}' was not found.");

            if (mode == "remove")
            {
                scheme.Remove();
                return null;
            }
            if (newName != null)
            {
                if (!ValidName(newName) || (Find(schemes, newName) is JObject duplicate && duplicate != scheme))
                    return Bad("Choose a unique newName for the control scheme.");
                scheme["name"] = newName;
            }
            if (group != null)
            {
                if (!ValidName(group) || group.Contains(";")) return Bad("Use a nonempty bindingGroup without a semicolon.");
                if (schemes.OfType<JObject>().Any(item => item != scheme && EqualsName(item.Value<string>("bindingGroup"), group)))
                    return Bad("Choose a unique bindingGroup.");
                string oldGroup = scheme.Value<string>("bindingGroup");
                foreach (var map in ArrayAt(document, "maps").OfType<JObject>())
                    foreach (var binding in ArrayAt(map, "bindings").OfType<JObject>())
                    {
                        var groups = binding.Value<string>("groups");
                        if (!string.IsNullOrEmpty(groups))
                            binding["groups"] = string.Join(";", groups.Split(';').Select(value => EqualsName(value, oldGroup) ? group : value));
                    }
                scheme["bindingGroup"] = group;
            }
            if (devices != null)
            {
                if ((devices.Length > 0 && devices[0]?.isOR == true) ||
                    devices.Any(device => device == null || string.IsNullOrWhiteSpace(device.devicePath)))
                    return Bad("Each control scheme device needs devicePath. Only later alternatives use isOR.");
                scheme["devices"] = JArray.FromObject(devices, JsonSerializer.Create(SkillsCommon.JsonSettings));
            }
            return null;
        }

        private static object PlayerInput(Object asset, string name, string path, string entityId, int instanceId, string mapName, string schemeName)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Bad("Configure PlayerInput in Edit Mode.");
            var document = ReadAsset(asset);
            var maps = ArrayAt(document, "maps");
            var map = Find(maps, mapName);
            var scheme = Find(ArrayAt(document, "controlSchemes"), schemeName);
            if (!string.IsNullOrEmpty(mapName) && map == null) return Bad($"Action map '{mapName}' was not found.");
            if (!string.IsNullOrEmpty(schemeName) && scheme == null) return Bad($"Control scheme '{schemeName}' was not found.");
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            var type = SkillsCommon.FindTypeByName(Namespace + "PlayerInput");
            if (type == null || type.GetProperty("actions") == null ||
                type.GetProperty("defaultActionMap") == null || type.GetProperty("defaultControlScheme") == null)
                return Bad("The installed Input System does not expose PlayerInput's expected API.");
            var component = go.GetComponent(type);
            if (component == null)
            {
                component = Undo.AddComponent(go, type);
                WorkflowManager.SnapshotCreatedComponent(component);
            }
            else
            {
                WorkflowManager.SnapshotObject(component);
                Undo.RecordObject(component, "Configure Player Input");
            }
            var config = new SerializedObject(component);
            var actions = config.FindProperty("m_Actions");
            var defaultMap = config.FindProperty("m_DefaultActionMap");
            if (mapName == null && !string.IsNullOrEmpty(defaultMap.stringValue))
            {
                map = FindConfiguredMap(maps, defaultMap.stringValue);
                var previousAsset = actions.objectReferenceValue;
                if (map == null && previousAsset != null && previousAsset != asset)
                {
                    var previousMap = FindConfiguredMap(ArrayAt(ReadAsset(previousAsset), "maps"), defaultMap.stringValue);
                    if (previousMap != null) map = Find(maps, previousMap.Value<string>("name"));
                }
            }
            actions.objectReferenceValue = asset;
            // Use the same stable map identifier as the PlayerInput Inspector.
            if (mapName != null || map != null) defaultMap.stringValue = map?.Value<string>("id") ?? "";
            if (schemeName != null) config.FindProperty("m_DefaultControlScheme").stringValue = scheme?.Value<string>("name") ?? "";
            config.ApplyModifiedProperties();
            return new
            {
                assetPath = AssetDatabase.GetAssetPath(asset), gameObject = go.name,
                mapName = map?.Value<string>("name") ?? defaultMap.stringValue,
                schemeName = config.FindProperty("m_DefaultControlScheme").stringValue
            };
        }

        private static object Generate(Object asset, string assetPath, string outputPath, string className, string namespaceName, bool overwrite)
        {
            var importer = AssetImporter.GetAtPath(assetPath);
            var settings = new SerializedObject(importer);
            var enabled = settings.FindProperty("m_GenerateWrapperCode");
            var wrapperPath = settings.FindProperty("m_WrapperCodePath");
            var wrapperClass = settings.FindProperty("m_WrapperClassName");
            var wrapperNamespace = settings.FindProperty("m_WrapperCodeNamespace");
            if (enabled == null || wrapperPath == null || wrapperClass == null || wrapperNamespace == null)
                return Bad("The installed Input System does not expose its C# wrapper importer settings.");

            var targetPath = outputPath ?? ResolveWrapperPath(assetPath, wrapperPath.stringValue);
            if (Validate.SafePath(targetPath, "outputPath") is object pathError) return pathError;
            if (!targetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                !targetPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                !AssetDatabase.IsValidFolder(Path.GetDirectoryName(targetPath)?.Replace('\\', '/')))
                return Bad("Use an Assets/*.cs outputPath in an existing folder.");
            var original = File.Exists(targetPath) ? File.ReadAllText(targetPath) : null;
            if (original != null && (!overwrite || !original.Contains("This code was auto-generated by com.unity.inputsystem") ||
                !original.Contains($"in asset \"{assetPath}\".")))
                return Bad("Choose a new outputPath, or set overwrite=true for a wrapper generated from this input asset.");
            string effectiveClass = className ?? wrapperClass.stringValue;
            string effectiveNamespace = namespaceName ?? wrapperNamespace.stringValue;
            if (!IsCSharpIdentifier(effectiveClass) || (!string.IsNullOrEmpty(effectiveNamespace) && !effectiveNamespace.Split('.').All(IsCSharpIdentifier)))
                return Bad("Use C# identifiers for className and the namespaceName segments.");
            var codeHelpers = SkillsCommon.FindTypeByName(Namespace + "Utilities.CSharpCodeHelpers");
            var makeTypeName = codeHelpers?.GetMethod("MakeTypeName", new[] { typeof(string), typeof(string) });
            string WrapperType(string name) => (string)makeTypeName?.Invoke(null, new object[] { name, "" }) ?? name;
            var expectedClass = string.IsNullOrEmpty(effectiveClass) ? WrapperType(asset.name) : effectiveClass.TrimStart('@');
            var maps = ArrayAt(ReadAsset(asset), "maps").OfType<JObject>();
            if (maps.Any(map => EqualsName(WrapperType(map.Value<string>("name")), expectedClass)))
                return Bad("Use a wrapper className different from the action map names.");
            WorkflowManager.SnapshotObject(asset);
            var existingScript = AssetDatabase.LoadAssetAtPath<MonoScript>(targetPath);
            if (existingScript != null) WorkflowManager.SnapshotObject(existingScript);

            enabled.boolValue = true;
            wrapperPath.stringValue = targetPath.Replace('\\', '/');
            if (className != null) wrapperClass.stringValue = className;
            if (namespaceName != null) wrapperNamespace.stringValue = namespaceName;
            settings.ApplyModifiedProperties();
            DateTime started = DateTime.UtcNow;
            int compilationStarts = CompilationResultService.CompilationStartCount;
            importer.SaveAndReimport();
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(targetPath);
            if (script == null && !File.Exists(targetPath)) return Bad("Input System did not generate the wrapper at outputPath.");
            if (existingScript == null && script != null) WorkflowManager.SnapshotCreatedAsset(script);
            if (original != null && string.Equals(original, File.ReadAllText(targetPath), StringComparison.Ordinal))
                return new { assetPath, outputPath = targetPath };
            var job = AsyncJobService.StartRefreshCompileJob(new[] { targetPath }, started.Ticks, compilationStartsBefore: compilationStarts);
            return new { assetPath, outputPath = targetPath, jobId = job.jobId, waitUrl = AsyncJobService.BuildWaitUrl(job.jobId) };
        }

        private static string ResolveWrapperPath(string assetPath, string configured)
        {
            if (string.IsNullOrEmpty(configured)) return Path.ChangeExtension(assetPath, ".cs");
            configured = configured.Replace('\\', '/');
            if (configured.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) return configured;
            if (configured.StartsWith("./", StringComparison.Ordinal) || configured.StartsWith("../", StringComparison.Ordinal))
            {
                var fullPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(assetPath), configured));
                return FileUtil.GetProjectRelativePath(fullPath);
            }
            return "Assets/" + configured;
        }

        private static bool IsCSharpIdentifier(string value) => string.IsNullOrEmpty(value) || Regex.IsMatch(value, @"^@?[\p{L}_][\p{L}\p{Nd}_]*\z");
        private static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && !value.Contains("/");
        private static bool EqualsName(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        private static bool MatchesAction(JObject binding, JObject input) =>
            EqualsName(binding.Value<string>("action"), input.Value<string>("name")) ||
            EqualsName(binding.Value<string>("action")?.Trim('{', '}'), input.Value<string>("id"));

        private static JObject FindConfiguredMap(JArray maps, string storedValue) =>
            maps.OfType<JObject>().FirstOrDefault(map => EqualsName(map.Value<string>("id"), storedValue.Trim('{', '}'))) ??
            Find(maps, storedValue);

        private static JObject Find(JArray array, string name) => array.OfType<JObject>().FirstOrDefault(row => EqualsName(row.Value<string>("name"), name));
        private static JArray ArrayAt(JObject source, string name)
        {
            if (source[name] is JArray array) return array;
            var created = new JArray();
            source[name] = created;
            return created;
        }

        private static JObject ReadAsset(Object asset) => SkillsCommon.ParseObjectKeepingStrings(
            (string)asset.GetType().GetMethod("ToJson", Type.EmptyTypes).Invoke(asset, null));

        private static object Bad(string error) => new { error, errorCode = SkillParamUtil.SemanticInvalidCode };
        private static object Missing(string path) =>
            new { error = $"Input action asset not found: '{path}'.", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
    }
}

// Producer:Betsy
