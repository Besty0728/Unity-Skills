using System;
using System.Linq;
using UnityEditor;
#if UNITY_6000_0_OR_NEWER
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor.Build.Profile;
#endif

namespace UnitySkills
{
    internal static class BuildProfileService
    {
        internal static object Dispatch(string mode, string profilePath, string outputPath, bool overwrite)
        {
#if UNITY_6000_0_OR_NEWER
            mode = mode?.Trim().ToLowerInvariant() ?? "list";
            if (mode == "list")
            {
                var active = BuildProfile.GetActiveBuildProfile();
                return new
                {
                    activeProfilePath = active == null ? null : AssetDatabase.GetAssetPath(active),
                    profiles = AssetDatabase.FindAssets("t:BuildProfile").Select(AssetDatabase.GUIDToAssetPath)
                        .OrderBy(path => path, StringComparer.Ordinal)
                        .Select(AssetDatabase.LoadAssetAtPath<BuildProfile>).Where(profile => profile != null)
                        .Select(profile => Describe(profile, active)).ToArray()
                };
            }

            if (mode != "get" && mode != "activate" && mode != "build")
                return SkillParamUtil.InvalidValueError(mode, "mode", new[] { "list", "get", "activate", "build" });

            BuildProfile selected;
            if (string.IsNullOrWhiteSpace(profilePath) && mode == "get")
                selected = BuildProfile.GetActiveBuildProfile();
            else
            {
                if (Validate.Required(profilePath, "profilePath") is object required) return required;
                if (Validate.SafePath(profilePath, "profilePath") is object pathError) return pathError;
                selected = AssetDatabase.LoadAssetAtPath<BuildProfile>(profilePath);
                if (selected == null)
                    return new { error = $"Build Profile asset not found: '{profilePath}'.", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            if (mode == "get")
                return new { profile = selected == null ? null : Describe(selected, BuildProfile.GetActiveBuildProfile()) };

            if (EditorApplication.isPlayingOrWillChangePlaymode || ServerAvailabilityHelper.IsCompilationInProgress())
                return new { error = "Exit Play Mode and wait for compilation before changing or building a profile.", errorCode = SkillParamUtil.SemanticInvalidCode };

            var target = Target(selected);
            if (target == BuildTarget.NoTarget || !HasPlatformSettings(selected))
                return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid,
                    "The Build Profile has no usable platform settings. Open it in the Build Profiles window and check its platform module.",
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry));

            if (mode == "build")
            {
                var scenes = EnabledScenes(selected);
                if (scenes.Length == 0)
                    return new { error = "The Build Profile has no enabled scenes.", errorCode = SkillParamUtil.SemanticInvalidCode };
                return BuildPlayerService.Start(outputPath, target.ToString(), scenes, false, overwrite,
                    AssetDatabase.GetAssetPath(selected));
            }

            if (selected != BuildProfile.GetActiveBuildProfile())
                BuildProfile.SetActiveBuildProfile(selected);
            var activeProfile = BuildProfile.GetActiveBuildProfile();
            if (activeProfile != selected)
                return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid,
                    "Unity did not activate the Build Profile.", retryStrategy: SkillErrorResponse.RetryFixAndRetry));
            return new { profile = Describe(selected, activeProfile) };
#else
            return new
            {
                error = "Build Profiles require Unity 6 or later. Use project:build_settings on Unity 2022.3.",
                errorCode = SkillErrorCode.UnsupportedUnityVersion.ToWireString(),
                suggestedFixes = new[] { new SuggestedFix { action = "use_skill", skill = "project", args = new { action = "build_settings" } } },
                retryStrategy = SkillErrorResponse.Abort
            };
#endif
        }

#if UNITY_6000_0_OR_NEWER
        // The platform of an inactive profile is internal on the earliest Unity 6 release.
        private static readonly PropertyInfo TargetProperty = typeof(BuildProfile).GetProperty("buildTarget",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly PropertyInfo PlatformSettingsProperty = typeof(BuildProfile).GetProperty("platformBuildProfile",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        internal static BuildTarget Target(BuildProfile profile) =>
            TargetProperty?.GetValue(profile) is BuildTarget target ? target : BuildTarget.NoTarget;

        internal static bool HasPlatformSettings(BuildProfile profile) => PlatformSettingsProperty?.GetValue(profile) != null;

        internal static string[] EnabledScenes(BuildProfile profile) =>
            profile.GetScenesForBuild().Where(scene => scene.enabled).Select(scene => scene.path).Distinct().ToArray();

        private static object Describe(BuildProfile profile, BuildProfile active) => new
        {
            name = profile.name,
            profilePath = AssetDatabase.GetAssetPath(profile),
            active = active == profile,
            target = Target(profile).ToString(),
            profile.overrideGlobalScenes,
            scenes = profile.GetScenesForBuild().Select(scene => new { scene.path, scene.enabled }).ToArray(),
            profile.scriptingDefines
        };
#endif
    }
}

// Producer:Betsy
