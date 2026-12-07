using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Addressables (com.unity.addressables) editor skills: asset groups, build pipeline, and Profile management.
    ///
    /// This package is optional, and this module keeps zero direct references to it: every call goes
    /// through reflection against the Unity.Addressables.Editor assembly, so the UnitySkills editor
    /// assembly compiles the same whether or not Addressables is installed. <c>addressables:check_installed</c>
    /// works in both cases; every other skill returns <see cref="NoAddressables"/> when the package is missing.
    ///
    /// The reflected APIs follow the com.unity.addressables 2.x editor source
    /// (UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject,
    ///  UnityEditor.AddressableAssets.Settings.AddressableAssetSettings,
    ///  UnityEditor.AddressableAssets.Settings.AddressableAssetGroup,
    ///  UnityEditor.AddressableAssets.Build.AddressableAssetSettingsDefaultObject).
    /// </summary>
    public static class AddressablesSkills
    {
        private const string EditorAssemblyName  = "Unity.Addressables.Editor";
        private const string PackageId           = "com.unity.addressables";
        private const string DocsUrl             = "https://docs.unity3d.com/Packages/com.unity.addressables@latest";
        private const string MinimumVersion = "1.22.0";
        private const string MaximumVersion = "6.0.0-0";
        private const string SupportedRange = "[1.22.0,6.0.0-0)";

        // ==================================================================================
        // Reflection layer -- lazily resolves Unity.Addressables.Editor, never statically links to it.
        // ==================================================================================

        private static Assembly _editorAssembly;

        private static Assembly EditorAssembly()
        {
            if (_editorAssembly != null)
                return _editorAssembly;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string asmName;
                try { asmName = asm.GetName().Name; }
                catch { continue; }

                if (string.Equals(asmName, EditorAssemblyName, StringComparison.Ordinal))
                {
                    _editorAssembly = asm;
                    break;
                }
            }
            return _editorAssembly;
        }

        private static bool Installed => EditorAssembly() != null;

        internal static bool IsSupportedVersion(string version) =>
            PackageManagerHelper.IsVersionInRange(version, MinimumVersion, MaximumVersion);

        private static string GetPackageVersion()
        {
            var assembly = EditorAssembly();
            return assembly == null ? null :
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(assembly)?.version ??
                PackageManagerHelper.GetInstalledVersion(PackageId);
        }

        private static Type AddrType(string fullName)
        {
            var asm = EditorAssembly();
            if (asm == null) return null;
            try { return asm.GetType(fullName, false); }
            catch { return null; }
        }

        private static Type DefaultObjectType =>
            AddrType("UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject");

        /// <summary>Gets the AddressableAssetSettings singleton; returns null if not yet configured.</summary>
        private static object GetSettings()
        {
            var t = DefaultObjectType;
            if (t == null) return null;
            try
            {
                var prop = t.GetProperty("Settings", BindingFlags.Public | BindingFlags.Static);
                return prop?.GetValue(null);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[Addressables] Settings access failed: {ex.Message}");
                return null;
            }
        }

        private static object NoAddressables() => new
        {
            error = $"Addressables package ({PackageId}) is not installed — the 'Unity.Addressables.Editor' " +
                    "assembly could not be resolved. Install it via Window > Package Manager > Add package by name > " +
                    PackageId + ", then create an Addressables Settings asset via Window > Asset Management > Addressables > Groups.",
            errorCode = "MISSING_PACKAGE",
            requiredPackage = PackageId,
            docs = DocsUrl,
            hint = "Call addressables:check_installed first — it is the only skill in this module that works without the package."
        };

        private static object NoSettings() => new
        {
            error = "Addressables package is installed but no AddressableAssetSettings asset was found. " +
                    "Create one via Window > Asset Management > Addressables > Groups, then click 'Create Addressables Settings'.",
            errorCode = "TARGET_NOT_FOUND",
            hint = "After creating settings, retry your original command.",
            // Must be declared explicitly: left to the classifier's auto-inference, this message would
            // hit the TARGET_NOT_FOUND asset-marker branch and suggest asset_find -- but there is no
            // asset to find here; the settings singleton doesn't exist yet and only a human (or the Groups window) can create it.
            relatedSkills = new[] { "addressables:check_installed" },
            suggestedFixes = new[]
            {
                new
                {
                    action = "confirm",
                    skill = "addressables",
                    args = new { action = "check_installed" },
                    reason = "Reports installed/configured separately — 'configured:false' means the settings asset must be created from Window > Asset Management > Addressables > Groups before any other Addressables skill can work."
                }
            }
        };

        /// <summary>
        /// Group name not found, wrapped per the router layer's error contract
        /// (<c>SkillResultHelper.TryGetErrorContext</c>). "Group not found: X" is a lookup inside the
        /// AddressableAssetSettings asset, not a scene object; but the classifier's generic TARGET_NOT_FOUND
        /// branch would respond with gameobject_find / scene_get_hierarchy, sending the caller off to the
        /// Hierarchy to look for something that only exists in the settings asset. This only declares
        /// relatedSkills/suggestedFixes: the inferred error code (TARGET_NOT_FOUND) and strategy (find_target_and_retry) are already correct for this message.
        /// </summary>
        private static object GroupNotFound(string groupName) => new
        {
            error = $"Group not found: {groupName}",
            relatedSkills = new[] { "addressables:group" },
            suggestedFixes = new[]
            {
                new
                {
                    action = "find_target",
                    skill = "addressables",
                    args = new { action = "group" },
                    reason = "Lists the group names that exist in this project's Addressables settings — retry with one of those. Note that addressables:create_group renames on collision (TestGroup -> TestGroup1), so the name on disk may not be the name you asked for."
                }
            }
        };

        /// <summary>
        /// The Profile counterpart of <see cref="GroupNotFound"/>. This case is worse than the group name
        /// case: "Profile not found: ..." contains the substring "file", which hits the classifier's
        /// asset-marker branch and routes to asset_find, sending the caller to search the whole project for what is actually just a string field name inside AddressableAssetProfileSettings.
        /// </summary>
        private static object ProfileNotFound(string profileName) => new
        {
            error = $"Profile not found: {profileName}",
            relatedSkills = new[] { "addressables:profile" },
            suggestedFixes = new[]
            {
                new
                {
                    action = "find_target",
                    skill = "addressables",
                    args = new { action = "profile" },
                    reason = "Returns activeProfile plus the full profiles list from the Addressables settings — retry with a name from that list."
                }
            }
        };

        private static object Prop(object obj, string name)
        {
            if (obj == null) return null;
            try { return obj.GetType().GetProperty(name)?.GetValue(obj); }
            catch { return null; }
        }

        private static T PropT<T>(object obj, string name)
        {
            var v = Prop(obj, name);
            return v is T t ? t : default;
        }

        private static bool IsDefaultGroup(object settings, object group)
        {
            if (ReferenceEquals(Prop(settings, "DefaultGroup"), group))
                return true;

            var method = group?.GetType().GetMethod("IsDefaultGroup", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            return method?.Invoke(group, null) is bool value ? value : PropT<bool>(group, "IsDefaultGroup");
        }

        // ==================================================================================
        // Skills
        // ==================================================================================

        [UnitySkill("addressables", "Inspect Addressables compatibility and manage groups, entries, profiles, and builds.",
            Category = SkillCategory.Addressables, Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute | SkillOperation.Delete,
            Tags = new[] { "addressables", "groups", "entry", "profile", "build" })]
        [SkillAction("check_installed", "Check if Addressables package is installed and configured",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "configured", "version" })]
        [SkillAction("group", "List all Addressables asset groups",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "groups" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("create_group", "Create a new Addressables asset group",
            Operation = SkillOperation.Create, TracksWorkflow = false, MutatesAssets = true,
            Params = new[] { "groupName" }, RequiredParams = new[] { "groupName" },
            Outputs = new[] { "groupName", "requestedName", "renamed", "guid" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("entry", "Add an asset to an Addressables group by asset path. Moves the asset out of its current group if it has one; an asset belongs to one group.",
            Operation = SkillOperation.Modify, TracksWorkflow = false, MutatesAssets = true,
            Params = new[] { "assetPath", "groupName", "address" }, RequiredParams = new[] { "assetPath", "groupName" },
            Outputs = new[] { "assetPath", "groupName", "address" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("profile", "Get the active Addressables profile name and available profiles",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "activeProfile", "profiles" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("set_profile", "Set the active Addressables profile by name",
            Operation = SkillOperation.Modify, TracksWorkflow = false, MutatesAssets = true,
            Params = new[] { "profileName" }, RequiredParams = new[] { "profileName" },
            Outputs = new[] { "activeProfile", "changed" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("build", "Build Addressables content for the active build target only (no target parameter). Blocks the Editor main thread and returns no jobId; a client timeout does not cancel it.",
            Operation = SkillOperation.Execute, TracksWorkflow = false, MayTriggerReload = false, LongRunning = true,
            RiskLevel = "medium", Outputs = new[] { "success", "duration", "error" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("delete_group", "Delete an Addressables asset group by name",
            Operation = SkillOperation.Delete, TracksWorkflow = false, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "groupName" }, RequiredParams = new[] { "groupName" },
            Outputs = new[] { "groupName", "deleted" }, RequiresPackages = new[] { PackageId })]
        public static object ManageAddressables(string action,
            string groupName = null, string assetPath = null, string address = null, string profileName = null)
        {
            var selected = action?.Trim().ToLowerInvariant();
            if (selected != "check_installed" && Installed)
            {
                var version = GetPackageVersion();
                if (!IsSupportedVersion(version))
                    return SkillErrorResponse.UnsupportedPackageVersion(PackageId, version ?? "unknown", SupportedRange,
                        "Use the package compatibility probe and ask the user before changing the package version.");
            }

            switch (selected)
            {
                case "check_installed":
                    return AddressablesCheckInstalled();
                case "group":
                    return AddressablesGroupList();
                case "create_group":
                    return AddressablesGroupCreate(groupName);
                case "entry":
                    return AddressablesGroupAddEntry(assetPath, groupName, address);
                case "profile":
                    return AddressablesProfileGet();
                case "set_profile":
                    return AddressablesProfileSet(profileName);
                case "build":
                    return AddressablesBuild();
                case "delete_group":
                    return AddressablesGroupDelete(groupName);
                default:
                    return new { error = $"Unknown addressables action: {action}." };
            }
        }

        public static object AddressablesCheckInstalled()
        {
            var editorAsm = EditorAssembly();
            bool installed = editorAsm != null;

            if (!installed)
            {
                return new
                {
                    installed = false,
                    configured = false,
                    packageId = PackageId,
                    hint = "Install via Window > Package Manager > Add package by name > " + PackageId
                };
            }

            var version = GetPackageVersion();
            var compatible = IsSupportedVersion(version);
            var settings = compatible ? GetSettings() : null;
            bool configured = settings != null;

            return new
            {
                installed = true,
                configured,
                compatible,
                supportedRange = SupportedRange,
                version,
                packageId = PackageId,
                settingsPath = configured ? AssetDatabase.GetAssetPath(settings as UnityEngine.Object) : null,
                hint = !compatible
                    ? $"Addressables group, profile, and build actions require {SupportedRange}."
                    : configured
                    ? "Addressables is ready to use"
                    : "Create settings via Window > Asset Management > Addressables > Groups"
            };
        }

        public static object AddressablesGroupList()
        {
            if (!Installed) return NoAddressables();

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var groupsProp = settings.GetType().GetProperty("groups");
                var groupsList = groupsProp?.GetValue(settings) as System.Collections.IList;

                if (groupsList == null)
                    return new { error = "Failed to retrieve groups list from settings" };

                var results = new List<object>();
                foreach (var group in groupsList)
                {
                    if (group == null) continue;

                    var groupName = PropT<string>(group, "Name") ?? PropT<string>(group, "name");
                    var groupGuid = PropT<string>(group, "Guid");
                    var isDefault = IsDefaultGroup(settings, group);
                    var readOnly = PropT<bool>(group, "ReadOnly");

                    var entriesProp = group.GetType().GetProperty("entries");
                    var entries = entriesProp?.GetValue(group);
                    int entryCount = entries is System.Collections.ICollection collection ? collection.Count : 0;

                    results.Add(new
                    {
                        name = groupName,
                        guid = groupGuid,
                        isDefault,
                        readOnly,
                        entryCount
                    });
                }

                return new
                {
                    success = true,
                    count = results.Count,
                    groups = results
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to list groups: {ex.Message}" };
            }
        }

        public static object AddressablesGroupCreate(string groupName)
        {
            if (!Installed) return NoAddressables();
            if (string.IsNullOrWhiteSpace(groupName))
                return new { error = "groupName parameter is required" };

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var createMethod = settings.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(method => method.Name == "CreateGroup" && method.GetParameters().Length == 6 &&
                                              method.GetParameters()[4].ParameterType.IsGenericType &&
                                              method.GetParameters()[5].ParameterType == typeof(Type[]));

                if (createMethod == null)
                    return new { error = "CreateGroup method not found on AddressableAssetSettings" };

                var bundledSchemaType = AddrType("UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema");
                var contentUpdateSchemaType = AddrType("UnityEditor.AddressableAssets.Settings.GroupSchemas.ContentUpdateGroupSchema");
                if (bundledSchemaType == null || contentUpdateSchemaType == null)
                    return new { error = "Required Addressables group schema types were not found" };

                object newGroup = createMethod.Invoke(settings, new object[]
                {
                    groupName,
                    false,  // setAsDefaultGroup
                    false,  // readOnly
                    true,   // postEvent
                    null,   // schemasToCopy
                    new[] { bundledSchemaType, contentUpdateSchemaType }
                });

                if (newGroup == null)
                    return new { error = $"Failed to create group '{groupName}'" };

                // CreateGroup does not fail on a name collision -- it appends a counter to dedupe
                // ("TestGroup" -> "TestGroup1"), so the requested name may not be the name that lands
                // on disk. The real name must be read back from the returned group object, otherwise addressables:entry / _delete can't resolve the echoed name.
                var actualName = PropT<string>(newGroup, "Name") ?? PropT<string>(newGroup, "name") ?? groupName;
                bool renamed = !string.Equals(actualName, groupName, StringComparison.Ordinal);
                var groupGuid = PropT<string>(newGroup, "Guid");

                EditorUtility.SetDirty(settings as UnityEngine.Object);
                AssetDatabase.SaveAssets();

                return new
                {
                    success = true,
                    groupName = actualName,
                    requestedName = groupName,
                    renamed,
                    guid = groupGuid,
                    note = renamed
                        ? $"A group named '{groupName}' already existed, so Addressables created '{actualName}' instead. Use groupName ('{actualName}') for every follow-up call."
                        : null
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to create group: {ex.Message}" };
            }
        }

        public static object AddressablesGroupAddEntry(string assetPath, string groupName, string address = null)
        {
            if (!Installed) return NoAddressables();

            if (string.IsNullOrWhiteSpace(assetPath))
                return new { error = "assetPath parameter is required" };
            if (string.IsNullOrWhiteSpace(groupName))
                return new { error = "groupName parameter is required" };

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                string guid = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(guid))
                    return new { error = $"Asset not found: {assetPath}" };

                var groupsProp = settings.GetType().GetProperty("groups");
                var groupsList = groupsProp?.GetValue(settings) as System.Collections.IList;

                object targetGroup = null;
                foreach (var group in groupsList)
                {
                    if (group == null) continue;
                    var gName = PropT<string>(group, "Name") ?? PropT<string>(group, "name");
                    if (string.Equals(gName, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        targetGroup = group;
                        break;
                    }
                }

                if (targetGroup == null)
                    return GroupNotFound(groupName);

                var createOrMoveMethod = settings.GetType().GetMethod("CreateOrMoveEntry",
                    BindingFlags.Public | BindingFlags.Instance);

                if (createOrMoveMethod == null)
                    return new { error = "CreateOrMoveEntry method not found on AddressableAssetSettings" };

                object entry = createOrMoveMethod.Invoke(settings, new object[]
                {
                    guid,
                    targetGroup,
                    false,  // readOnly
                    true    // postEvent
                });

                if (entry == null)
                    return new { error = $"Failed to create entry for {assetPath}" };

                if (!string.IsNullOrWhiteSpace(address))
                {
                    var addressProp = entry.GetType().GetProperty("address",
                        BindingFlags.Public | BindingFlags.Instance);
                    addressProp?.SetValue(entry, address);
                }

                var finalAddress = PropT<string>(entry, "address");

                EditorUtility.SetDirty(settings as UnityEngine.Object);
                AssetDatabase.SaveAssets();

                return new
                {
                    success = true,
                    assetPath,
                    groupName,
                    address = finalAddress,
                    guid
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to add entry: {ex.Message}" };
            }
        }

        public static object AddressablesProfileGet()
        {
            if (!Installed) return NoAddressables();

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var profileSettings = Prop(settings, "profileSettings");
                if (profileSettings == null)
                    return new { error = "ProfileSettings not found on AddressableAssetSettings" };

                var activeProfileId = PropT<string>(settings, "activeProfileId");

                var getProfileNameMethod = profileSettings.GetType().GetMethod("GetProfileName",
                    BindingFlags.Public | BindingFlags.Instance);

                string activeProfileName = null;
                if (getProfileNameMethod != null && !string.IsNullOrEmpty(activeProfileId))
                {
                    activeProfileName = getProfileNameMethod.Invoke(profileSettings, new object[] { activeProfileId }) as string;
                }

                var profileIdsProp = profileSettings.GetType().GetMethod("GetAllProfileNames",
                    BindingFlags.Public | BindingFlags.Instance);

                var profileNames = new List<string>();
                if (profileIdsProp != null)
                {
                    var names = profileIdsProp.Invoke(profileSettings, null) as System.Collections.IList;
                    if (names != null)
                    {
                        foreach (var name in names)
                        {
                            if (name is string s) profileNames.Add(s);
                        }
                    }
                }

                return new
                {
                    success = true,
                    activeProfile = activeProfileName ?? activeProfileId,
                    activeProfileId,
                    profiles = profileNames
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to get profile info: {ex.Message}" };
            }
        }

        public static object AddressablesProfileSet(string profileName)
        {
            if (!Installed) return NoAddressables();

            if (string.IsNullOrWhiteSpace(profileName))
                return new { error = "profileName parameter is required" };

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var profileSettings = Prop(settings, "profileSettings");
                if (profileSettings == null)
                    return new { error = "ProfileSettings not found on AddressableAssetSettings" };

                var getProfileIdMethod = profileSettings.GetType().GetMethod("GetProfileId",
                    BindingFlags.Public | BindingFlags.Instance);

                if (getProfileIdMethod == null)
                    return new { error = "GetProfileId method not found" };

                string profileId = getProfileIdMethod.Invoke(profileSettings, new object[] { profileName }) as string;

                if (string.IsNullOrEmpty(profileId))
                    return ProfileNotFound(profileName);

                var previousProfileId = PropT<string>(settings, "activeProfileId");
                bool changed = !string.Equals(previousProfileId, profileId, StringComparison.Ordinal);

                var activeProfileIdProp = settings.GetType().GetProperty("activeProfileId",
                    BindingFlags.Public | BindingFlags.Instance);
                activeProfileIdProp?.SetValue(settings, profileId);

                EditorUtility.SetDirty(settings as UnityEngine.Object);
                AssetDatabase.SaveAssets();

                return new
                {
                    success = true,
                    activeProfile = profileName,
                    profileId,
                    changed
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to set profile: {ex.Message}" };
            }
        }

        public static object AddressablesBuild()
        {
            if (!Installed) return NoAddressables();

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var buildMethodType = AddrType("UnityEditor.AddressableAssets.Settings.AddressableAssetSettings");
                if (buildMethodType == null)
                    return new { error = "AddressableAssetSettings type not found" };

                var buildMethod = buildMethodType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method => method.Name == "BuildPlayerContent" && method.GetParameters().Length == 1 &&
                                              method.GetParameters()[0].ParameterType.IsByRef);

                if (buildMethod == null)
                    return new { error = "BuildPlayerContent method not found" };

                var startTime = DateTime.UtcNow;

                // Signature is static void BuildPlayerContent(out AddressablesPlayerBuildResult result);
                // via reflection the out parameter is placeholder-null first, then read back from parameters[0] once filled in.
                var parameters = new object[] { null };
                buildMethod.Invoke(null, parameters);

                var duration = (DateTime.UtcNow - startTime).TotalSeconds;

                var buildError = PropT<string>(parameters[0], "Error");
                if (!string.IsNullOrEmpty(buildError))
                    return new { success = false, duration, error = buildError };

                return new
                {
                    success = true,
                    duration,
                    message = "Addressables content build completed"
                };
            }
            catch (Exception ex)
            {
                return new
                {
                    success = false,
                    error = $"Build failed: {ex.Message}",
                    details = ex.ToString()
                };
            }
        }

        public static object AddressablesGroupDelete(string groupName)
        {
            if (!Installed) return NoAddressables();

            if (string.IsNullOrWhiteSpace(groupName))
                return new { error = "groupName parameter is required" };

            var settings = GetSettings();
            if (settings == null) return NoSettings();

            try
            {
                var groupsProp = settings.GetType().GetProperty("groups");
                var groupsList = groupsProp?.GetValue(settings) as System.Collections.IList;

                object targetGroup = null;
                foreach (var group in groupsList)
                {
                    if (group == null) continue;
                    var gName = PropT<string>(group, "Name") ?? PropT<string>(group, "name");
                    if (string.Equals(gName, groupName, StringComparison.OrdinalIgnoreCase))
                    {
                        targetGroup = group;
                        break;
                    }
                }

                if (targetGroup == null)
                    return GroupNotFound(groupName);

                var isDefault = IsDefaultGroup(settings, targetGroup);
                if (isDefault)
                    return new { error = $"Cannot delete default group: {groupName}" };

                var removeMethod = settings.GetType().GetMethod("RemoveGroup",
                    BindingFlags.Public | BindingFlags.Instance);

                if (removeMethod == null)
                    return new { error = "RemoveGroup method not found on AddressableAssetSettings" };

                removeMethod.Invoke(settings, new object[] { targetGroup });

                EditorUtility.SetDirty(settings as UnityEngine.Object);
                AssetDatabase.SaveAssets();

                return new
                {
                    success = true,
                    groupName,
                    deleted = true
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to delete group: {ex.Message}" };
            }
        }
    }
}

// Producer:Betsy
