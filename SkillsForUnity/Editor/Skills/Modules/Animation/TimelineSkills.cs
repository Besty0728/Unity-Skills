using UnityEngine;
using UnityEditor;
using UnityEngine.Timeline;
using UnityEngine.Playables;
using System.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Unified Timeline skill (<c>timeline</c>): create Timeline assets/directors, inspect tracks,
    /// add or remove typed tracks, add clips, set track bindings, set duration/wrap mode, control
    /// editor preview playback, and delete Timeline directors/assets.
    /// </summary>
    public static class TimelineSkills
    {
        private const string BindingEntityIdNote = "entityId of the GameObject to bind; outranks bindingObjectName.";

        private static readonly string[] ValidActions =
        {
            "create", "get_info", "track", "remove_track", "clip", "binding", "playback", "duration", "delete"
        };

        private static readonly string[] TrackModes = { "add" };
        private static readonly string[] TrackTypes = { "audio", "animation", "activation", "control", "signal" };
        private static readonly string[] PlaybackModes = { "play", "pause", "stop" };

        [UnitySkill("timeline",
            "Manage Unity Timeline assets and PlayableDirector instances via action (create, get_info, track, remove_track, clip, binding, playback, duration, delete). Scene actions locate the PlayableDirector GameObject by name/entityId/instanceId/path.",
            Category = SkillCategory.Timeline,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "timeline", "director", "playable", "track", "clip", "binding", "cutscene" },
            Outputs = new[] { "success", "assetPath", "gameObjectName", "trackName", "tracks", "count" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a new Timeline asset (.playable) and a scene PlayableDirector GameObject.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "folder" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "success", "assetPath", "gameObjectName", "directorEntityId", "directorInstanceId" })]
        [SkillAction("get_info",
            "Get PlayableDirector info and list all output tracks in a Timeline (supports name/entityId/instanceId/path).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "assetPath", "duration", "wrapMode", "time", "state", "count", "tracks" })]
        [SkillAction("track",
            "Add a track on a Timeline (trackType=audio|animation|activation|control|signal).",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "mode", "trackType", "trackName", "bindingObjectName", "bindingEntityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "trackName", "trackType", "boundObject" })]
        [SkillAction("remove_track",
            "Remove a track by name from a Timeline (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "trackName" },
            RequiredParams = new[] { "trackName" },
            RequiresInput = new[] { "gameObject", "trackName" },
            Outputs = new[] { "success", "removed" })]
        [SkillAction("clip",
            "Add a default clip to a track by trackName (SignalTrack holds SignalEmitter markers rather than clips).",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "trackName", "start", "duration" },
            RequiredParams = new[] { "trackName" },
            RequiresInput = new[] { "gameObject", "trackName" },
            Outputs = new[] { "success", "trackName", "clipStart", "clipDuration" })]
        [SkillAction("binding",
            "Bind a scene GameObject to a Timeline track (target given by bindingEntityId or bindingObjectName).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "trackName", "bindingObjectName", "bindingEntityId" },
            RequiredParams = new[] { "trackName" },
            RequiresInput = new[] { "gameObject", "trackName", "bindingObjectName|bindingEntityId" },
            Outputs = new[] { "success", "trackName", "boundTo" })]
        [SkillAction("playback",
            "Play, pause, or stop a Timeline in the Editor preview (mode='play'|'pause'|'stop', default 'play'). Does not enter Play Mode.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "mode" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "mode", "action", "time" })]
        [SkillAction("duration",
            "Set a Timeline's fixed duration and optional PlayableDirector wrapMode (Hold, Loop, None).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "duration", "wrapMode" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "duration", "wrapMode" })]
        [SkillAction("delete",
            "Delete a PlayableDirector GameObject and/or its Timeline asset (.playable) (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "high",
            Params = new[] { "assetPath", "deleteAsset" },
            Outputs = new[] { "success", "deletedGameObject", "deletedAssetPath" })]
        public static object ManageTimeline(
            [SkillParam("Action: create, get_info, track, remove_track, clip, binding, playback, duration, or delete.")]
            string action,
            // Shared target locators
            [SkillParam("Timeline name (for create, no path separators) or target PlayableDirector GameObject name.")]
            string name = null,
            int instanceId = 0,
            [SkillParam("Scene hierarchy path of the PlayableDirector GameObject (not an Assets/... path).")]
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // create
            string folder = "Assets/Timelines",
            // track / playback sub-mode
            [SkillParam("Sub-mode: 'add' for track (default); 'play'|'pause'|'stop' for playback (default 'play'). Use remove_track to delete a track.")]
            string mode = null,
            // track
            [SkillParam("Track type for track:add: audio, animation, activation, control, or signal.")]
            string trackType = null,
            string trackName = null,
            string bindingObjectName = null,
            [SkillParam(BindingEntityIdNote)]
            string bindingEntityId = null,
            // clip / duration
            double start = 0,
            double? duration = null,
            [SkillParam("DirectorWrapMode for duration: Hold, Loop, or None.")]
            string wrapMode = null,
            // delete
            [SkillParam("Optional Timeline .playable asset path to delete directly (delete action).")]
            string assetPath = null,
            [SkillParam("When true on delete with a GameObject locator, also delete the assigned .playable asset under Assets/.")]
            bool deleteAsset = false)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return TimelineCreate(name, folder);

                case "get_info":
                    return TimelineGetInfo(name, instanceId, path, entityId);

                case "track":
                    return DispatchTrack(mode, trackType, name, instanceId, path, entityId, trackName, bindingObjectName, bindingEntityId);

                case "remove_track":
                    return TimelineRemoveTrack(name, instanceId, path, trackName, entityId);

                case "clip":
                    return TimelineAddClip(name, instanceId, path, trackName, start, duration ?? 1.0, entityId);

                case "binding":
                    return TimelineSetBinding(name, instanceId, path, trackName, bindingObjectName, entityId, bindingEntityId);

                case "playback":
                    return TimelinePlay(name, instanceId, path, string.IsNullOrWhiteSpace(mode) ? "play" : mode, entityId);

                case "duration":
                    return TimelineSetDuration(name, instanceId, path, duration ?? 0.0, wrapMode, entityId);

                case "delete":
                    return TimelineDelete(name, instanceId, path, entityId, assetPath, deleteAsset);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        private static object DispatchTrack(
            string mode, string trackType, string name, int instanceId, string path, string entityId,
            string trackName, string bindingObjectName, string bindingEntityId)
        {
            string resolvedMode = string.IsNullOrWhiteSpace(mode) ? "add" : mode.Trim().ToLowerInvariant();
            switch (resolvedMode)
            {
                case "remove":
                    return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                        SkillErrorCode.SemanticInvalid, "Use timeline action 'remove_track' to remove a track.",
                        skill: "timeline", suggestedFixes: new[]
                        {
                            new SuggestedFix { action = "retry", skill = "timeline", args = new { action = "remove_track" }, reason = "Track removal requires the delete action's permission gate." }
                        }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));

                case "add":
                    if (Validate.Required(trackType, "trackType") is object typeErr)
                        return typeErr;
                    switch (trackType.Trim().ToLowerInvariant())
                    {
                        case "audio":
                            return TimelineAddAudioTrack(name, instanceId, path,
                                string.IsNullOrEmpty(trackName) ? "Audio Track" : trackName, entityId);
                        case "animation":
                            return TimelineAddAnimationTrack(name, instanceId, path,
                                string.IsNullOrEmpty(trackName) ? "Animation Track" : trackName,
                                bindingObjectName, entityId, bindingEntityId);
                        case "activation":
                            return TimelineAddActivationTrack(name, instanceId, path,
                                string.IsNullOrEmpty(trackName) ? "Activation Track" : trackName, entityId);
                        case "control":
                            return TimelineAddControlTrack(name, instanceId, path,
                                string.IsNullOrEmpty(trackName) ? "Control Track" : trackName, entityId);
                        case "signal":
                            return TimelineAddSignalTrack(name, instanceId, path,
                                string.IsNullOrEmpty(trackName) ? "Signal Track" : trackName, entityId);
                        default:
                            return SkillParamUtil.InvalidValueError(trackType, "trackType", TrackTypes);
                    }

                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", TrackModes);
            }
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object TimelineCreate(string name, string folder = "Assets/Timelines")
        {
            if (Validate.Required(name, "name") is object nameErr) return nameErr;
            if (name.Contains("/") || name.Contains("\\") || name.Contains(".."))
                return new { error = "name must not contain path separators" };
            if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;

            if (!System.IO.Directory.Exists(folder))
                System.IO.Directory.CreateDirectory(folder);

            string assetPath = System.IO.Path.Combine(folder, name + ".playable");
            assetPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);

            var timelineAsset = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timelineAsset, assetPath);

            var go = new GameObject(name);
            var director = go.AddComponent<PlayableDirector>();
            director.playableAsset = timelineAsset;

            Undo.RegisterCreatedObjectUndo(go, "Create Timeline");
            WorkflowManager.SnapshotCreatedAsset(timelineAsset);
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            AssetDatabase.SaveAssets();

            return new
            {
                success = true,
                assetPath,
                gameObjectName = go.name,
                directorEntityId = UnityObjectIdUtility.GetEntityId(director),
                directorInstanceId = UnityObjectIdUtility.GetObjectId(director)
            };
        }

        public static object TimelineGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;

            var tracks = timeline.GetOutputTracks().Select(t => new
            {
                name = t.name,
                type = t.GetType().Name,
                muted = t.muted,
                clipCount = t.GetClips().Count()
            }).ToArray();

            return new
            {
                success = true,
                gameObject = director.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(director.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(director.gameObject),
                assetPath = AssetDatabase.GetAssetPath(timeline),
                duration = timeline.duration,
                wrapMode = director.extrapolationMode.ToString(),
                time = director.time,
                state = director.state.ToString(),
                count = tracks.Length,
                tracks
            };
        }

        public static object TimelineAddAudioTrack(string name = null, int instanceId = 0, string path = null, string trackName = "Audio Track", string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;

            WorkflowManager.SnapshotObject(timeline);
            var track = timeline.CreateTrack<AudioTrack>(null, trackName);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            return new { success = true, trackName = track.name, trackType = "AudioTrack" };
        }

        public static object TimelineAddAnimationTrack(string name = null, int instanceId = 0, string path = null, string trackName = "Animation Track", string bindingObjectName = null, string entityId = null,
            string bindingEntityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;

            // Resolved before the track exists, so a binding that names nothing leaves the timeline unchanged.
            GameObject bindingGo = null;
            if (!string.IsNullOrEmpty(bindingObjectName) || UnityObjectIdUtility.IsGivenEntityId(bindingEntityId))
            {
                var (found, bindErr) = GameObjectFinder.FindOrError(name: bindingObjectName, entityId: bindingEntityId);
                if (bindErr != null) return bindErr;
                bindingGo = found;
            }

            WorkflowManager.SnapshotObject(timeline);
            var track = timeline.CreateTrack<AnimationTrack>(null, trackName);

            if (bindingGo != null)
            {
                var animator = bindingGo.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = Undo.AddComponent<Animator>(bindingGo);
                    WorkflowManager.SnapshotCreatedComponent(animator);
                }

                WorkflowManager.SnapshotObject(director);
                Undo.RecordObject(director, "Bind Timeline Animation Track");
                director.SetGenericBinding(track, animator);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            return new { success = true, trackName = track.name, trackType = "AnimationTrack", boundObject = bindingGo != null ? bindingGo.name : "None" };
        }

        public static object TimelineAddActivationTrack(string name = null, int instanceId = 0, string path = null, string trackName = "Activation Track", string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            WorkflowManager.SnapshotObject(timeline);
            var track = timeline.CreateTrack<ActivationTrack>(null, trackName);
            AssetDatabase.SaveAssets();
            return new { success = true, trackName = track.name, trackType = "ActivationTrack" };
        }

        public static object TimelineAddControlTrack(string name = null, int instanceId = 0, string path = null, string trackName = "Control Track", string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            WorkflowManager.SnapshotObject(timeline);
            var track = timeline.CreateTrack<ControlTrack>(null, trackName);
            AssetDatabase.SaveAssets();
            return new { success = true, trackName = track.name, trackType = "ControlTrack" };
        }

        public static object TimelineAddSignalTrack(string name = null, int instanceId = 0, string path = null, string trackName = "Signal Track", string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            WorkflowManager.SnapshotObject(timeline);
            var track = timeline.CreateTrack<SignalTrack>(null, trackName);
            AssetDatabase.SaveAssets();
            return new { success = true, trackName = track.name, trackType = "SignalTrack" };
        }

        public static object TimelineRemoveTrack(string name = null, int instanceId = 0, string path = null, string trackName = null, string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            var track = timeline.GetOutputTracks().FirstOrDefault(t => t.name == trackName);
            if (track == null) return new { error = $"Track not found: {trackName}" };
            WorkflowManager.SnapshotObject(timeline);
            timeline.DeleteTrack(track);
            AssetDatabase.SaveAssets();
            return new { success = true, removed = trackName };
        }

        public static object TimelineListTracks(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            var tracks = timeline.GetOutputTracks().Select(t => new
            {
                name = t.name,
                type = t.GetType().Name,
                muted = t.muted,
                clipCount = t.GetClips().Count()
            }).ToArray();
            return new { count = tracks.Length, tracks };
        }

        public static object TimelineAddClip(string name = null, int instanceId = 0, string path = null, string trackName = null, double start = 0, double duration = 1, string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            var track = timeline.GetOutputTracks().FirstOrDefault(t => t.name == trackName);
            if (track == null) return new { error = $"Track not found: {trackName}" };

            // TrackAsset.CreateDefaultClip() only creates a clip when the track's own [TrackClipType] attribute
            // specifies a PlayableAsset type; a track without that attribute (SignalTrack marks itself with SignalEmitter
            // rather than clips, and has no such attribute at all) makes it log a warning and return null. We check this explicitly
            // so the caller knows which track type rejected the call and why, instead of an unexplained NullReferenceException.
            WorkflowManager.SnapshotObject(timeline);
            var clip = track.CreateDefaultClip();
            if (clip == null)
            {
                return new
                {
                    error = track is SignalTrack
                        ? $"Track '{trackName}' is a Signal Track. Signal tracks hold SignalEmitter markers, not generic TimelineClips - timeline (action='clip') does not support this track type."
                        : $"Track '{trackName}' ({track.GetType().Name}) has no default clip type registered and cannot accept a generic clip via timeline (action='clip').",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    parameter = "trackName",
                    trackType = track.GetType().Name
                };
            }

            clip.start = start;
            clip.duration = duration;
            AssetDatabase.SaveAssets();
            return new { success = true, trackName, clipStart = clip.start, clipDuration = clip.duration };
        }

        public static object TimelineSetDuration(string name = null, int instanceId = 0, string path = null, double duration = 0, string wrapMode = null, string entityId = null)
        {
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;

            // Must be parsed before writing duration: otherwise an invalid wrapMode gets discarded while
            // the timeline still gets clipped to FixedLength at the requested duration.
            if (!SkillParamUtil.TryParseOptionalEnum<DirectorWrapMode>(wrapMode, "wrapMode", out var wm, out var wrapModeError))
                return wrapModeError;

            WorkflowManager.SnapshotObject(timeline);
            WorkflowManager.SnapshotObject(director);
            Undo.RecordObject(director, "Set Timeline Duration");
            timeline.fixedDuration = duration;
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            if (wm.HasValue) director.extrapolationMode = wm.Value;
            AssetDatabase.SaveAssets();
            return new { success = true, duration, wrapMode = director.extrapolationMode.ToString() };
        }

        public static object TimelinePlay(string name = null, int instanceId = 0, string path = null, string mode = "play", string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;
            var director = go.GetComponent<PlayableDirector>();
            if (director == null) return new { error = "PlayableDirector not found" };
            var cmd = (mode ?? "play").Trim().ToLowerInvariant();
            switch (cmd)
            {
                case "play": director.Play(); break;
                case "pause": director.Pause(); break;
                case "stop": director.Stop(); break;
                default: return SkillParamUtil.InvalidValueError(mode, "mode", PlaybackModes);
            }
            return new { success = true, mode = cmd, action = cmd, time = director.time };
        }

        public static object TimelineSetBinding(string name = null, int instanceId = 0, string path = null, string trackName = null, string bindingObjectName = null, string entityId = null,
            string bindingEntityId = null)
        {
            if (string.IsNullOrEmpty(bindingObjectName) && !UnityObjectIdUtility.IsGivenEntityId(bindingEntityId))
                return Validate.Required(bindingObjectName, "bindingObjectName");
            var (timeline, director, err) = GetTimeline(name, instanceId, path, entityId);
            if (err != null) return err;
            var track = timeline.GetOutputTracks().FirstOrDefault(t => t.name == trackName);
            if (track == null) return new { error = $"Track not found: {trackName}" };
            var (bindGo, bindErr) = GameObjectFinder.FindOrError(name: bindingObjectName, entityId: bindingEntityId);
            if (bindErr != null) return bindErr;
            WorkflowManager.SnapshotObject(director);
            Undo.RecordObject(director, "Set Timeline Binding");
            director.SetGenericBinding(track, bindGo);
            return new { success = true, trackName, boundTo = bindGo.name };
        }

        public static object TimelineDelete(
            string name = null, int instanceId = 0, string path = null, string entityId = null,
            string assetPath = null, bool deleteAsset = false)
        {
            bool hasObjectLocator = !string.IsNullOrEmpty(name) || instanceId != 0 ||
                                    !string.IsNullOrEmpty(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);

            if (!hasObjectLocator && string.IsNullOrEmpty(assetPath))
            {
                return new
                {
                    error = "Provide a PlayableDirector GameObject locator (name/entityId/instanceId/path) or assetPath to delete.",
                    errorCode = SkillErrorCode.MissingParam.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry
                };
            }

            string deletedGameObject = null;
            string targetAssetPath = assetPath;

            if (!string.IsNullOrEmpty(targetAssetPath))
            {
                if (Validate.SafePath(targetAssetPath, "assetPath", isDelete: true) is object pathErr)
                    return pathErr;
            }

            GameObject go = null;
            if (hasObjectLocator)
            {
                var (foundGo, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
                if (findErr != null) return findErr;
                go = foundGo;

                if (deleteAsset && string.IsNullOrEmpty(targetAssetPath))
                {
                    var director = go.GetComponent<PlayableDirector>();
                    if (director != null && director.playableAsset != null)
                        targetAssetPath = AssetDatabase.GetAssetPath(director.playableAsset);
                }
            }

            if (!string.IsNullOrEmpty(targetAssetPath))
            {
                if (Validate.SafePath(targetAssetPath, "assetPath", isDelete: true) is object assetPathErr)
                    return assetPathErr;
                var loadedAsset = AssetDatabase.LoadAssetAtPath<Object>(targetAssetPath);
                if (loadedAsset == null)
                    return new { error = $"Timeline asset not found: {targetAssetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            if (go != null)
            {
                deletedGameObject = go.name;
                WorkflowManager.SnapshotObject(go, SnapshotType.Deleted);
                Undo.DestroyObjectImmediate(go);
            }

            string deletedAssetPath = null;
            if (!string.IsNullOrEmpty(targetAssetPath))
            {
                var loadedAsset = AssetDatabase.LoadAssetAtPath<Object>(targetAssetPath);
                if (loadedAsset != null)
                {
                    WorkflowManager.SnapshotObject(loadedAsset, SnapshotType.Deleted);
                    AssetDatabase.DeleteAsset(targetAssetPath);
                    deletedAssetPath = targetAssetPath;
                }
            }

            return new { success = true, deletedGameObject, deletedAssetPath };
        }

        private static (TimelineAsset, PlayableDirector, object) GetTimeline(string name, int instanceId, string path, string entityId)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return (null, null, findErr);
            var director = go.GetComponent<PlayableDirector>();
            if (director == null) return (null, null, new { error = "PlayableDirector not found" });
            var timeline = director.playableAsset as TimelineAsset;
            if (timeline == null) return (null, null, new { error = "No TimelineAsset assigned" });
            return (timeline, director, null);
        }
    }
}

// Producer:Betsy
