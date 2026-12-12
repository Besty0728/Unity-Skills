using UnityEngine;
using UnityEngine.Audio;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Audio skill (<c>audio</c>, v3.5.0): source, clip_info, mixer_create,
    /// mixer_configure, play_preview, and import_settings (with <c>items</c> batching).
    /// </summary>
    public static class AudioSkills
    {
        private static readonly string[] ValidActions =
        {
            "source", "find_sources", "get_source_info", "clip_info", "mixer_create", "mixer_configure", "play_preview", "import_settings"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("audio",
            "Manage Unity audio via action (source, find_sources, get_source_info, clip_info, mixer_create, mixer_configure, play_preview, import_settings). Locates scene AudioSource targets by entityId > instanceId > path > name and supports items batching on source and import_settings.",
            Category = SkillCategory.Audio,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute,
            Tags = new[] { "audio", "source", "clip", "mixer", "preview", "import", "sound" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "sources", "clips", "name", "path", "length", "channels", "frequency", "groups", "changesApplied", "changes" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "low")]
        [SkillAction("source",
            "Manage scene AudioSource components: find all in scene (operation='find' or omit target), inspect one (operation='get'), add component (operation='add'), or update properties (operation='set'). Supports items batch for add/set.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "operation", "name", "entityId", "instanceId", "path", "clipPath", "volume", "pitch", "loop", "playOnAwake", "mute", "spatialBlend", "minDistance", "maxDistance", "priority", "limit", "items" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "totalFound", "showing", "sources" })]
        [SkillAction("find_sources", "List individual AudioSource components in the scene with their clip, volume, loop and enabled state.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "limit" }, Outputs = new[] { "totalFound", "showing", "sources" })]
        [SkillAction("get_source_info", "Read the AudioSource settings on one GameObject (locate by name, path or object ID).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "entityId", "instanceId", "path" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "clip", "clipPath", "volume", "pitch", "loop", "playOnAwake", "mute", "spatialBlend", "minDistance", "maxDistance", "priority" })]
        [SkillAction("clip_info",
            "Inspect one AudioClip asset (assetPath) or search AudioClip assets in the project (filter, limit).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath", "filter", "limit" },
            Outputs = new[] { "name", "path", "length", "channels", "frequency", "samples", "loadType", "totalFound", "showing", "clips" })]
        [SkillAction("mixer_create",
            "Create a new AudioMixer (.mixer) asset in the specified folder.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mixerName", "folder" },
            Outputs = new[] { "path", "name" })]
        [SkillAction("mixer_configure",
            "Inspect an AudioMixer asset's groups and exposed parameters, or set an exposed float parameter value.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "assetPath", "parameterName", "value", "groupFilter" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "name", "groups" })]
        [SkillAction("play_preview",
            "Play or stop an AudioClip preview in the Unity Editor (pass stop=true to stop all preview clips).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, SupportsDryRun = false, RiskLevel = "low",
            Params = new[] { "assetPath", "startSample", "loop", "stop" },
            Outputs = new[] { "playing" })]
        [SkillAction("import_settings",
            "Read (omit write params) or modify AudioImporter settings (forceToMono, loadInBackground, ambisonic, loadType, compressionFormat, quality, sampleRateSetting). Supports items batch.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "forceToMono", "loadInBackground", "ambisonic", "loadType", "compressionFormat", "quality", "sampleRateSetting", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path" })]
        public static object ManageAudio(
            [SkillParam("Action to perform: source, clip_info, mixer_create, mixer_configure, play_preview, or import_settings.")]
            string action,
            [SkillParam("Sub-operation for action='source': find, get, add, or set (inferred automatically when omitted).")]
            string operation = null,
            [SkillParam("Target GameObject name for action='source'.")]
            string name = null,
            [SkillParam("Exact entityId of target GameObject for action='source' (preferred when known).")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam("Scene hierarchy path of target GameObject for action='source'.")]
            string path = null,
            [SkillParam("Project asset path of an AudioClip or AudioMixer.")]
            string assetPath = null,
            [SkillParam("AudioClip asset path to assign to an AudioSource.")]
            string clipPath = null,
            [SkillParam("AudioSource volume (0.0-1.0).")]
            float? volume = null,
            [SkillParam("AudioSource pitch (-3.0 to 3.0).")]
            float? pitch = null,
            [SkillParam("AudioSource or play_preview loop flag.")]
            bool? loop = null,
            [SkillParam("AudioSource playOnAwake flag.")]
            bool? playOnAwake = null,
            [SkillParam("AudioSource mute flag.")]
            bool? mute = null,
            [SkillParam("AudioSource spatialBlend (0=2D, 1=3D).")]
            float? spatialBlend = null,
            [SkillParam("AudioSource minDistance.")]
            float? minDistance = null,
            [SkillParam("AudioSource maxDistance.")]
            float? maxDistance = null,
            [SkillParam("AudioSource priority (0-256).")]
            int? priority = null,
            [SkillParam("Search filter for clip_info when assetPath is omitted.")]
            string filter = "",
            [SkillParam("Max entries returned by source find or clip_info search (default 50).")]
            int limit = 50,
            [SkillParam("AudioMixer asset name for mixer_create (default 'NewAudioMixer').")]
            string mixerName = "NewAudioMixer",
            [SkillParam("Target folder under Assets/ for mixer_create (default 'Assets').")]
            string folder = "Assets",
            [SkillParam("Exposed AudioMixer parameter name to read or set on mixer_configure.")]
            string parameterName = null,
            [SkillParam("Float value to assign to parameterName on mixer_configure.")]
            float? value = null,
            [SkillParam("Optional group name filter for AudioMixer.FindMatchingGroups (default '').")]
            string groupFilter = "",
            [SkillParam("Starting sample index for play_preview (default 0).")]
            int startSample = 0,
            [SkillParam("Set true on play_preview to stop all currently playing preview clips.")]
            bool stop = false,
            [SkillParam("AudioImporter forceToMono flag.")]
            bool? forceToMono = null,
            [SkillParam("AudioImporter loadInBackground flag.")]
            bool? loadInBackground = null,
            [SkillParam("AudioImporter ambisonic flag.")]
            bool? ambisonic = null,
            [SkillParam("AudioClipLoadType: DecompressOnLoad, CompressedInMemory, Streaming.")]
            string loadType = null,
            [SkillParam("AudioCompressionFormat: PCM, Vorbis, ADPCM.")]
            string compressionFormat = null,
            [SkillParam("Audio compression quality (0.0-1.0, or 0-100 percentage automatically normalized).")]
            float? quality = null,
            [SkillParam("AudioSampleRateSetting: PreserveSampleRate, OptimizeSampleRate, OverrideSampleRate.")]
            string sampleRateSetting = null,
            [SkillParam("JSON array of per-item objects for batch execution on source or import_settings.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "find_sources":
                    return FindSources(limit);
                case "get_source_info":
                    return GetSourceInfo(name, instanceId, path, entityId);
                case "source":
                    return !string.IsNullOrEmpty(items)
                        ? SourceBatch(items, operation)
                        : SourceSingle(operation, name, instanceId, path, entityId, clipPath, volume, pitch, loop, playOnAwake, mute, spatialBlend, minDistance, maxDistance, priority, limit);
                case "clip_info":
                    return ClipInfo(assetPath, filter, limit);
                case "mixer_create":
                    return CreateMixer(mixerName, folder);
                case "mixer_configure":
                    return ConfigureMixer(assetPath, parameterName, value, groupFilter);
                case "play_preview":
                    return PlayPreview(assetPath, startSample, loop ?? false, stop);
                case "import_settings":
                    return !string.IsNullOrEmpty(items)
                        ? ImportSettingsBatch(items)
                        : ImportSettingsSingle(assetPath, forceToMono, loadInBackground, ambisonic, loadType, compressionFormat, quality, sampleRateSetting);
                default:
                    return new
                    {
                        error = $"Unknown audio action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action: source

        private static object FindSources(int limit)
        {
            var sources = FindHelper.FindAll<AudioSource>();
            var results = sources.Take(limit).Select(s => new
            {
                gameObject = s.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(s.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(s.gameObject),
                path = GameObjectFinder.GetPath(s.gameObject),
                clip = s.clip != null ? s.clip.name : "null",
                volume = s.volume,
                loop = s.loop,
                enabled = s.enabled
            }).ToArray();
            return new { success = true, totalFound = sources.Length, showing = results.Length, sources = results };
        }

        private static object GetSourceInfo(string name, int instanceId, string path, string entityId)
        {
            var (source, error) = GameObjectFinder.FindComponentOrError<AudioSource>(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            return new
            {
                success = true,
                gameObject = source.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(source.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(source.gameObject),
                clip = source.clip != null ? source.clip.name : "null",
                clipPath = source.clip != null ? AssetDatabase.GetAssetPath(source.clip) : null,
                volume = source.volume,
                pitch = source.pitch,
                loop = source.loop,
                playOnAwake = source.playOnAwake,
                mute = source.mute,
                spatialBlend = source.spatialBlend,
                minDistance = source.minDistance,
                maxDistance = source.maxDistance,
                priority = source.priority
            };
        }

        private static object SourceSingle(
            string operation, string name, int instanceId, string path, string entityId,
            string clipPath, float? volume, float? pitch, bool? loop, bool? playOnAwake, bool? mute,
            float? spatialBlend, float? minDistance, float? maxDistance, int? priority, int limit)
        {
            bool hasTarget = !string.IsNullOrEmpty(name) || instanceId != 0 || !string.IsNullOrEmpty(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
            bool hasWriteProps = !string.IsNullOrEmpty(clipPath) || volume.HasValue || pitch.HasValue || loop.HasValue ||
                                 playOnAwake.HasValue || mute.HasValue || spatialBlend.HasValue ||
                                 minDistance.HasValue || maxDistance.HasValue || priority.HasValue;

            var op = string.IsNullOrWhiteSpace(operation)
                ? (!hasTarget ? "find" : (hasWriteProps ? "set" : "get"))
                : operation.Trim().ToLowerInvariant();

            switch (op)
            {
                case "find":
                    return FindSources(Math.Max(1, limit));

                case "get":
                    return GetSourceInfo(name, instanceId, path, entityId);

                case "add":
                {
                    var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                    if (error != null) return error;

                    // Validate clipPath before AddComponent so invalid clip paths leave zero side effects.
                    AudioClip clip = null;
                    if (!string.IsNullOrEmpty(clipPath))
                    {
                        clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
                        if (clip == null)
                            return new
                            {
                                error = $"AudioClip not found: {clipPath}",
                                errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                            };
                    }

                    var source = Undo.AddComponent<AudioSource>(go);
                    source.playOnAwake = playOnAwake ?? false;
                    source.loop = loop ?? false;
                    source.volume = volume ?? 1f;
                    if (pitch.HasValue) source.pitch = pitch.Value;
                    if (mute.HasValue) source.mute = mute.Value;
                    if (spatialBlend.HasValue) source.spatialBlend = spatialBlend.Value;
                    if (minDistance.HasValue) source.minDistance = minDistance.Value;
                    if (maxDistance.HasValue) source.maxDistance = maxDistance.Value;
                    if (priority.HasValue) source.priority = priority.Value;
                    if (clip != null) source.clip = clip;

                    return new
                    {
                        success = true,
                        gameObject = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go)
                    };
                }

                case "set":
                {
                    var (source, error) = GameObjectFinder.FindComponentOrError<AudioSource>(name, instanceId, path, entityId: entityId);
                    if (error != null) return error;

                    AudioClip clip = null;
                    if (!string.IsNullOrEmpty(clipPath))
                    {
                        clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
                        if (clip == null)
                            return new
                            {
                                error = $"AudioClip not found: {clipPath}",
                                errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                            };
                    }

                    Undo.RecordObject(source, "Set AudioSource Properties");
                    if (clip != null) source.clip = clip;
                    if (volume.HasValue) source.volume = volume.Value;
                    if (pitch.HasValue) source.pitch = pitch.Value;
                    if (loop.HasValue) source.loop = loop.Value;
                    if (playOnAwake.HasValue) source.playOnAwake = playOnAwake.Value;
                    if (mute.HasValue) source.mute = mute.Value;
                    if (spatialBlend.HasValue) source.spatialBlend = spatialBlend.Value;
                    if (minDistance.HasValue) source.minDistance = minDistance.Value;
                    if (maxDistance.HasValue) source.maxDistance = maxDistance.Value;
                    if (priority.HasValue) source.priority = priority.Value;

                    return new
                    {
                        success = true,
                        gameObject = source.gameObject.name,
                        entityId = UnityObjectIdUtility.GetEntityId(source.gameObject),
                        instanceId = UnityObjectIdUtility.GetObjectId(source.gameObject)
                    };
                }

                default:
                    return new
                    {
                        error = $"Unknown audio source operation '{operation}'. Valid values: find, get, add, set.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "operation",
                        validValues = new[] { "find", "get", "add", "set" }
                    };
            }
        }

        private static object SourceBatch(string items, string defaultOperation)
        {
            return BatchExecutor.Execute<BatchAudioSourceItem>(items, item =>
                SourceSingle(
                    item.operation ?? defaultOperation ?? "set",
                    item.name, item.instanceId, item.path, item.entityId,
                    item.clipPath, item.volume, item.pitch, item.loop, item.playOnAwake, item.mute,
                    item.spatialBlend, item.minDistance, item.maxDistance, item.priority, 50),
                item => item.name ?? item.path ?? item.entityId);
        }

        private class BatchAudioSourceItem
        {
            public string operation { get; set; }
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string clipPath { get; set; }
            public float? volume { get; set; }
            public float? pitch { get; set; }
            public bool? loop { get; set; }
            public bool? playOnAwake { get; set; }
            public bool? mute { get; set; }
            public float? spatialBlend { get; set; }
            public float? minDistance { get; set; }
            public float? maxDistance { get; set; }
            public int? priority { get; set; }
        }

        #endregion

        #region Action: clip_info, mixer_create, mixer_configure, play_preview

        private static object ClipInfo(string assetPath, string filter, int limit)
        {
            if (!string.IsNullOrEmpty(assetPath))
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                if (clip == null)
                    return new { error = $"AudioClip not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                return new
                {
                    success = true,
                    name = clip.name,
                    path = assetPath,
                    length = clip.length,
                    channels = clip.channels,
                    frequency = clip.frequency,
                    samples = clip.samples,
                    loadType = clip.loadType.ToString(),
                    loadState = clip.loadState.ToString(),
                    ambisonic = clip.ambisonic
                };
            }

            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            var guids = AssetDatabase.FindAssets("t:AudioClip " + (filter ?? string.Empty));
            var clips = guids.Take(limit).Select(guid =>
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                return new
                {
                    path = p,
                    name = clip != null ? clip.name : Path.GetFileNameWithoutExtension(p),
                    length = clip != null ? clip.length : 0f
                };
            }).ToArray();

            return new
            {
                success = true,
                name = filter ?? string.Empty,
                path = string.Empty,
                totalFound = guids.Length,
                showing = clips.Length,
                clips
            };
        }

        private static object CreateMixer(string mixerName, string folder)
        {
            if (Validate.Required(mixerName, "mixerName") is object nameErr) return nameErr;
            if (mixerName.Contains("/") || mixerName.Contains("\\") || mixerName.Contains(".."))
                return new { error = "mixerName must not contain path separators", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "mixerName" };
            if (Validate.SafePath(folder, "folder") is object pathErr) return pathErr;
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);

            var savePath = Path.Combine(folder, mixerName + ".mixer").Replace("\\", "/");
            if (File.Exists(savePath)) return new { error = $"Mixer already exists: {savePath}" };

            Type mixerType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                mixerType = asm.GetType("UnityEditor.Audio.AudioMixerController");
                if (mixerType != null) break;
            }
            if (mixerType == null) return new { error = "AudioMixerController type not found" };

            var createMethod = mixerType.GetMethod("CreateMixerControllerAtPath",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (createMethod != null)
            {
                var created = createMethod.Invoke(null, new object[] { savePath });
                if (created != null)
                {
                    if (created is UnityEngine.Object createdObj)
                        WorkflowManager.SnapshotCreatedAsset(createdObj);
                    AssetDatabase.SaveAssets();
                    return new { success = true, path = savePath, name = mixerName };
                }
            }

            var mixer = ScriptableObject.CreateInstance(mixerType);
            if (mixer != null)
            {
                mixer.name = mixerName;
                AssetDatabase.CreateAsset(mixer, savePath);
                WorkflowManager.SnapshotCreatedAsset(mixer);
                AssetDatabase.SaveAssets();
                return new { success = true, path = savePath, name = mixerName };
            }

            return new { error = "Failed to create AudioMixer. Use Assets > Create > Audio > Audio Mixer." };
        }

        private static object ConfigureMixer(string assetPath, string parameterName, float? value, string groupFilter)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(assetPath);
            if (mixer == null)
                return new { error = $"AudioMixer not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var groups = mixer.FindMatchingGroups(groupFilter ?? string.Empty)
                .Select(g => new { name = g.name })
                .ToArray();

            object paramResult = null;
            if (!string.IsNullOrWhiteSpace(parameterName))
            {
                if (value.HasValue)
                {
                    Undo.RecordObject(mixer, "Configure AudioMixer Parameter");
                    WorkflowManager.SnapshotObject(mixer);
                    if (!mixer.SetFloat(parameterName, value.Value))
                    {
                        return new
                        {
                            error = $"Exposed AudioMixer parameter not found: '{parameterName}'",
                            errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                            assetPath,
                            groups
                        };
                    }
                    EditorUtility.SetDirty(mixer);
                    AssetDatabase.SaveAssets();
                    mixer.GetFloat(parameterName, out var readBack);
                    paramResult = new { name = parameterName, value = readBack, updated = true };
                }
                else
                {
                    if (!mixer.GetFloat(parameterName, out var current))
                    {
                        return new
                        {
                            error = $"Exposed AudioMixer parameter not found: '{parameterName}'",
                            errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                            assetPath,
                            groups
                        };
                    }
                    paramResult = new { name = parameterName, value = current, updated = false };
                }
            }

            return new
            {
                success = true,
                assetPath,
                name = mixer.name,
                groupCount = groups.Length,
                groups,
                parameter = paramResult
            };
        }

        private static object PlayPreview(string assetPath, int startSample, bool loop, bool stop)
        {
            var audioUtilType = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            if (audioUtilType == null)
                return new { error = "UnityEditor.AudioUtil type not found in this Unity version" };

            if (stop)
            {
                var stopMethod = audioUtilType.GetMethod("StopAllPreviewClips", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                                 ?? audioUtilType.GetMethod("StopAllClips", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (stopMethod == null)
                    return new { error = "AudioUtil stop preview method not found" };
                stopMethod.Invoke(null, null);
                return new { success = true, playing = false, stopped = true };
            }

            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null)
                return new { error = $"AudioClip not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var playMethod = audioUtilType.GetMethod(
                "PlayPreviewClip",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(AudioClip), typeof(int), typeof(bool) },
                null)
                ?? audioUtilType.GetMethod(
                    "PlayClip",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(AudioClip), typeof(int), typeof(bool) },
                    null);

            if (playMethod == null)
                return new { error = "AudioUtil.PlayPreviewClip method not found in this Unity version" };

            playMethod.Invoke(null, new object[] { clip, Math.Max(0, startSample), loop });
            return new
            {
                success = true,
                playing = true,
                assetPath,
                clip = clip.name,
                length = clip.length,
                startSample = Math.Max(0, startSample),
                loop
            };
        }

        #endregion

        #region Action: import_settings (and shared helpers for AssetImportSkills)

        private static object ImportSettingsSingle(
            string assetPath,
            bool? forceToMono, bool? loadInBackground, bool? ambisonic,
            string loadType, string compressionFormat, float? quality, string sampleRateSetting)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;

            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer == null)
                return new { error = $"Not an audio file or asset not found: {assetPath}" };

            bool isWrite = forceToMono.HasValue || loadInBackground.HasValue || ambisonic.HasValue ||
                           !string.IsNullOrEmpty(loadType) || !string.IsNullOrEmpty(compressionFormat) ||
                           quality.HasValue || !string.IsNullOrEmpty(sampleRateSetting);

            if (!isWrite)
                return GetImportSettingsInternal(importer, assetPath);

            return SetImportSettingsInternal(importer, assetPath, forceToMono, loadInBackground, ambisonic, loadType, compressionFormat, quality, sampleRateSetting);
        }

        private static object ImportSettingsBatch(string items)
        {
            return BatchExecutor.Execute<BatchAudioImportItem>(items, item =>
            {
                if (Validate.Required(item.assetPath, "assetPath") is object reqErr) return reqErr;
                var importer = AssetImporter.GetAtPath(item.assetPath) as AudioImporter;
                if (importer == null)
                    return new { error = $"Not an audio file or asset not found: {item.assetPath}", target = item.assetPath };

                return SetImportSettingsInternal(importer, item.assetPath,
                    item.forceToMono, item.loadInBackground, item.ambisonic,
                    item.loadType, item.compressionFormat, item.quality, item.sampleRateSetting,
                    targetForError: item.assetPath);
            }, item => item.assetPath);
        }

        internal static object GetImportSettingsInternal(AudioImporter importer, string assetPath)
        {
            var defaultSettings = importer.defaultSampleSettings;
            return new
            {
                success = true,
                importerType = "Audio",
                assetPath,
                path = assetPath,
                forceToMono = importer.forceToMono,
                loadInBackground = importer.loadInBackground,
                ambisonic = importer.ambisonic,
                loadType = defaultSettings.loadType.ToString(),
                compressionFormat = defaultSettings.compressionFormat.ToString(),
                quality = defaultSettings.quality,
                sampleRateSetting = defaultSettings.sampleRateSetting.ToString()
            };
        }

        internal static object SetImportSettingsInternal(
            AudioImporter importer,
            string assetPath,
            bool? forceToMono = null,
            bool? loadInBackground = null,
            bool? ambisonic = null,
            string loadType = null,
            string compressionFormat = null,
            float? quality = null,
            string sampleRateSetting = null,
            string targetForError = null)
        {
            // All three enums must be parsed before any assignment.
            if (!SkillParamUtil.TryParseOptionalEnum<AudioClipLoadType>(loadType, "loadType", out var lt, out var ltError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<AudioClipLoadType>(loadType, "loadType", targetForError)
                    : ltError;
            if (!SkillParamUtil.TryParseOptionalEnum<AudioCompressionFormat>(compressionFormat, "compressionFormat", out var cf, out var cfError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<AudioCompressionFormat>(compressionFormat, "compressionFormat", targetForError)
                    : cfError;
            if (!SkillParamUtil.TryParseOptionalEnum<AudioSampleRateSetting>(sampleRateSetting, "sampleRateSetting", out var srs, out var srsError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<AudioSampleRateSetting>(sampleRateSetting, "sampleRateSetting", targetForError)
                    : srsError;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var changes = new List<string>();

            if (forceToMono.HasValue)
            {
                importer.forceToMono = forceToMono.Value;
                changes.Add($"forceToMono={forceToMono.Value}");
            }
            if (loadInBackground.HasValue)
            {
                importer.loadInBackground = loadInBackground.Value;
                changes.Add($"loadInBackground={loadInBackground.Value}");
            }
            if (ambisonic.HasValue)
            {
                importer.ambisonic = ambisonic.Value;
                changes.Add($"ambisonic={ambisonic.Value}");
            }

            var sampleSettings = importer.defaultSampleSettings;
            bool sampleSettingsChanged = false;

            if (lt.HasValue)
            {
                sampleSettings.loadType = lt.Value;
                changes.Add($"loadType={lt.Value}");
                sampleSettingsChanged = true;
            }
            if (cf.HasValue)
            {
                sampleSettings.compressionFormat = cf.Value;
                changes.Add($"compressionFormat={cf.Value}");
                sampleSettingsChanged = true;
            }
            if (quality.HasValue)
            {
                float normalizedQuality = quality.Value > 1f ? quality.Value / 100f : quality.Value;
                sampleSettings.quality = Mathf.Clamp01(normalizedQuality);
                changes.Add($"quality={SkillParamUtil.FormatFloatR(sampleSettings.quality)}");
                sampleSettingsChanged = true;
            }
            if (srs.HasValue)
            {
                sampleSettings.sampleRateSetting = srs.Value;
                changes.Add($"sampleRateSetting={srs.Value}");
                sampleSettingsChanged = true;
            }

            if (sampleSettingsChanged)
                importer.defaultSampleSettings = sampleSettings;

            if (changes.Count > 0)
                importer.SaveAndReimport();

            return new
            {
                success = true,
                importerType = "Audio",
                assetPath,
                path = assetPath,
                forceToMono = importer.forceToMono,
                loadType = importer.defaultSampleSettings.loadType.ToString(),
                compressionFormat = importer.defaultSampleSettings.compressionFormat.ToString(),
                quality = importer.defaultSampleSettings.quality,
                changesApplied = changes.Count,
                changes
            };
        }

        private class BatchAudioImportItem
        {
            public string assetPath { get; set; }
            public bool? forceToMono { get; set; }
            public bool? loadInBackground { get; set; }
            public bool? ambisonic { get; set; }
            public string loadType { get; set; }
            public string compressionFormat { get; set; }
            public float? quality { get; set; }
            public string sampleRateSetting { get; set; }
        }

        #endregion
    }
}

// Producer:Betsy
