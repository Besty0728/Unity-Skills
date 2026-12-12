using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Built-in Particle System (Shuriken) skills (v3.5.0): consolidated into two unified skills:
    /// <list type="bullet">
    /// <item><c>particle</c>: discovery, inspection, static analysis, creation, and atomic module/renderer/burst/sub-emitter authoring (14 actions; batch via <c>items</c>).</item>
    /// <item><c>particle_control</c>: transient runtime playback control (<c>play</c>, <c>pause</c>, <c>stop</c>, <c>emit</c>, <c>simulate</c>; non-atomic batch via <c>items</c>).</item>
    /// </list>
    /// This file holds only the skill entries, their metadata, and batch item models, and compiles without the
    /// Particle System module (each entry answers MISSING_PACKAGE, except <c>capabilities</c> which reports unavailable).
    /// Calls into other partial files are written <c>ParticleSkills.X(...)</c>: <c>OutputsReturnContractTests</c>
    /// resolves a bare call only within its own file, a qualified one by owner across files.
    /// Visual Effect Graph is out of scope.
    /// </summary>
    public static partial class ParticleSkills
    {
        internal const string DefaultSystemName = "Particle System";
        /// <summary>Unity's GameObject &gt; Effects &gt; Particle System turns the object -90 degrees on X so the default cone emits upwards.</summary>
        internal const float DefaultRotX = -90f;

        private const string LocatorNote = "Target ParticleSystem object: entityId (preferred), name, path or instanceId.";
        private const string ConfigNote = "configJson: {\"schemaVersion\": 1, \"system\"?: {useAutoRandomSeed, randomSeed}, \"modules\"?: {\"<moduleId>\": {field: value}}}; module ids, field list, value shapes and ranges: particle (action='capabilities').";
        private const string PlaybackNote = "Runtime state only: not saved, not undoable; never enters Play Mode.";
        private const string BatchItemsNote = "JSON array of per-action item objects (at most 100 items, unknown keys rejected). Write actions run all-or-nothing atomically; get_info runs per-item non-atomically.";
        private const string PlaybackBatchItemsNote = "JSON array of per-action item objects (at most 100 items, unknown keys rejected, no two items reaching the same system). Validates all items first; if any is invalid nothing runs, otherwise runs in order without rollback.";

        private static readonly string[] ValidParticleActions =
        {
            "capabilities", "find", "get_info", "get_module", "get_renderer", "get_bursts", "get_sub_emitters",
            "analyze", "create", "add_system", "configure", "set_renderer", "set_bursts", "set_sub_emitters"
        };

        private static readonly string[] ValidControlActions =
        {
            "play", "pause", "stop", "emit", "simulate"
        };

        // ===================== Unified authoring, query and analysis skill: particle =====================

        [UnitySkill("particle",
            "Manage built-in ParticleSystem (Shuriken, not VFX Graph) components via action (capabilities, find, get_info, get_module, get_renderer, get_bursts, get_sub_emitters, analyze, create, add_system, configure, set_renderer, set_bursts, set_sub_emitters). Locates targets by entityId > instanceId > path > name. Write actions and get_info accept an items JSON array for batching.",
            Category = SkillCategory.Particle,
            Operation = SkillOperation.Query | SkillOperation.Analyze | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[]
            {
                "particle", "particles", "shuriken", "effect", "fx", "smoke", "fire", "rain", "snow", "sparks",
                "capabilities", "schema", "find", "inspect", "modules", "main", "emission", "shape", "noise",
                "velocity", "force", "rotation", "curve", "gradient", "renderer", "material", "sorting",
                "burst", "bursts", "subemitter", "sub-emitter", "subemitters", "analyze", "diagnose", "lint",
                "create", "configure", "batch"
            },
            Outputs = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("capabilities",
            "Describe the built-in ParticleSystem (Shuriken, not VFX Graph) contract of this Editor: module availability, every module and field with type, unit, range, enum values and curve/gradient modes, payload shapes and limits. module: one id (main, emission, shape, renderer, system, ...) or omit for all. Call this before writing configJson.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "module" },
            Outputs = new[] { "available", "schemaVersion", "unityVersion", "modules", "valueTypes", "limits" })]
        [SkillAction("find",
            "List the ParticleSystems in the open scenes in Hierarchy order (no project assets or Prefab Mode objects), optionally under a root object (rootName/rootEntityId/rootInstanceId/rootPath). Paged by limit/offset with total and truncated.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "rootName", "rootInstanceId", "rootPath", "rootEntityId", "includeInactive", "limit", "offset" },
            Outputs = new[] { "total", "count", "offset", "limit", "truncated", "systems" })]
        [SkillAction("get_info",
            "Summarize one ParticleSystem (name/entityId/instanceId/path): playback state, system seed settings, a Main summary, every module's enabled flag, a renderer summary and burst count. includeModules=true returns every supported field of every module. Supports non-atomic items batch.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "includeModules", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "playback", "system", "main", "modules", "renderer", "burstCount" })]
        [SkillAction("get_module",
            "Read every supported field of one module of a ParticleSystem (name/entityId/instanceId/path) in the same shape configJson accepts: module = a module id from capabilities (e.g. main, shape, noise, system, renderer). Lists such as bursts point to their own actions.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "module" },
            RequiredParams = new[] { "module" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "module", "fields" })]
        [SkillAction("get_renderer",
            "Read the ParticleSystemRenderer of a ParticleSystem (name/entityId/instanceId/path): enabled, renderMode, material and mesh references, sorting, alignment and display fields, in the shape set_renderer accepts.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "renderer" })]
        [SkillAction("get_bursts",
            "Read the complete burst list of a ParticleSystem (name/entityId/instanceId/path): time, count (MinMaxCurve), cycleCount, repeatInterval and probability of each burst, with the system's duration and loop.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "count", "bursts", "duration" })]
        [SkillAction("get_sub_emitters",
            "Read the sub-emitter list of a ParticleSystem (name/entityId/instanceId/path): each entry's system (name/entityId/path, or missing:true for a broken reference), type (Birth/Collision/Death/Trigger/Manual), inherited properties, emitProbability, and whether the Sub Emitters module is enabled.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "enabled", "count", "subEmitters", "warnings" })]
        [SkillAction("analyze",
            "Read-only static diagnosis of built-in ParticleSystems: one system (name/entityId/instanceId/path), every system under a root (rootName/rootEntityId/rootInstanceId/rootPath), or every system in the open scenes. Reports missing or pipeline-mismatched materials/shaders, disabled renderer or emission, invisible colors, high caps, collision/light/trail cost and missing references. thresholdsJson overrides limits.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "rootName", "rootInstanceId", "rootPath", "rootEntityId", "includeInactive", "limit", "thresholdsJson" },
            Outputs = new[] { "scope", "systemsAnalyzed", "totalMaxParticles", "findingCount", "counts", "findings", "truncated", "thresholds" })]
        [SkillAction("create",
            "Create a GameObject with a built-in ParticleSystem and ParticleSystemRenderer (not VFX Graph), optionally configured by configJson in one Undo step. Stopped with playOnAwake=false (unless configJson sets it) and the render pipeline's default particle material; rotX defaults to -90 so the default cone emits upwards. Supports atomic items batch.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "x", "y", "z", "parentName", "parentInstanceId", "parentPath", "parentEntityId", "rotX", "rotY", "rotZ", "space", "configJson", "items" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "parentPath", "position", "localPosition", "rotation", "particleSystem", "renderer", "material", "defaultsApplied", "applied", "state", "playback", "warnings" })]
        [SkillAction("add_system",
            "Add a ParticleSystem (Unity adds its ParticleSystemRenderer) to an existing object (name/entityId/instanceId/path) that has none, optionally configured by configJson; refuses an object that already has one. Supports atomic items batch.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "configJson", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "particleSystem", "renderer", "applied", "state", "warnings" })]
        [SkillAction("configure",
            "Configure a built-in ParticleSystem (name/entityId/instanceId/path; Shuriken, not VFX Graph) with an atomic partial configJson patch over system and modules (see capabilities). Edit Mode and stopped system only; writing values never enables a module implicitly. Supports atomic items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "configJson", "items" },
            RequiredParams = new[] { "configJson" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "applied", "state", "warnings" })]
        [SkillAction("set_renderer",
            "Configure the ParticleSystemRenderer of a ParticleSystem (name/entityId/instanceId/path) with an atomic partial configJson {\"schemaVersion\": 1, \"renderer\": {...}}. References shared materials/meshes; Edit Mode and stopped system only. Supports atomic items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "configJson", "items" },
            RequiredParams = new[] { "configJson" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "applied", "state", "warnings" })]
        [SkillAction("set_bursts",
            "Replace the whole burst list of a ParticleSystem (name/entityId/instanceId/path). burstsJson: JSON array of at most 8 {time, count, cycleCount?, repeatInterval?, probability?}; [] clears the list. Atomic, Edit Mode and stopped system only. Supports atomic items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "burstsJson", "items" },
            RequiredParams = new[] { "burstsJson" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "count", "bursts", "warnings" })]
        [SkillAction("set_sub_emitters",
            "Replace the whole sub-emitter list of a ParticleSystem (name/entityId/instanceId/path). subEmittersJson: JSON array of at most 16 {system, type, properties?, emitProbability?}; [] clears it. Self references and cycles are refused (checked across the whole batch). Atomic, Edit Mode and stopped system only. Supports atomic items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "subEmittersJson", "items" },
            RequiredParams = new[] { "subEmittersJson" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "enabled", "count", "subEmitters", "warnings" })]
        public static object Particle(
            [SkillParam("Action: capabilities, find, get_info, get_module, get_renderer, get_bursts, get_sub_emitters, analyze, create, add_system, configure, set_renderer, set_bursts, or set_sub_emitters.")]
            string action,
            [SkillParam("Target ParticleSystem GameObject name, or name of the new GameObject on create (defaults to 'Particle System').")]
            string name = null,
            int instanceId = 0,
            [SkillParam(LocatorNote)]
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            [SkillParam("Module id as listed by capabilities (e.g. system, main, emission, shape, noise, renderer). Optional on capabilities; required on get_module.")]
            string module = null,
            [SkillParam("For get_info: false (default) returns summary; true returns the full readback of every module.")]
            bool includeModules = false,
            string rootName = null,
            int rootInstanceId = 0,
            [SkillParam("Only search/analyze under this hierarchy path (root itself included); omit all root* parameters for all open scenes.")]
            string rootPath = null,
            string rootEntityId = null,
            [SkillParam("For find/analyze: include systems on inactive objects.")]
            bool includeInactive = true,
            [SkillParam("For find/analyze: page size / max findings returned, 1-500.")]
            int limit = 100,
            [SkillParam("For find: systems to skip before the page, in Hierarchy order.")]
            int offset = 0,
            [SkillParam("For create: x/y/z position, local to the parent unless space='world'.")]
            float x = 0,
            float y = 0,
            float z = 0,
            string parentName = null,
            int parentInstanceId = 0,
            [SkillParam("For create: parentEntityId > parentInstanceId > parentPath > parentName; omit all for a scene-root object. The parent must already exist.")]
            string parentPath = null,
            string parentEntityId = null,
            [SkillParam("For create: rotX/rotY/rotZ Euler angles in degrees; default -90/0/0 points the default cone up.")]
            float rotX = DefaultRotX,
            float rotY = 0,
            float rotZ = 0,
            [SkillParam("For create: 'local' (default) or 'world' for x/y/z and rotX/rotY/rotZ.")]
            string space = "local",
            [SkillParam(ConfigNote)]
            string configJson = null,
            [SkillParam("For set_bursts: the complete burst list as a JSON array (not a patch); [] clears it.")]
            string burstsJson = null,
            [SkillParam("For set_sub_emitters: the complete sub-emitter list as a JSON array (not a patch); [] clears it.")]
            string subEmittersJson = null,
            [SkillParam("For analyze: optional JSON object overriding thresholds (maxParticlesPerSystem, totalMaxParticles, maxSystems, maxLights, minStartSize, maxStartSize, minStartLifetime, maxStartLifetime, maxEmissionRate).")]
            string thresholdsJson = null,
            [SkillParam(BatchItemsNote)]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            var act = action.Trim().ToLowerInvariant();
            if (act == "capabilities")
            {
#if COM_UNITY_MODULES_PARTICLESYSTEM
                return SimulateMissingModuleForTests ? (object)ParticleSkills.UnavailableCapabilities() : ParticleSkills.CapabilitiesCore(module);
#else
                return ParticleSkills.UnavailableCapabilities();
#endif
            }

            if (Array.IndexOf(ValidParticleActions, act) < 0)
                return SkillParamUtil.InvalidValueError(action, "action", ValidParticleActions);

            var opKey = "particle:" + act;
#if COM_UNITY_MODULES_PARTICLESYSTEM
            if (ParticleSkills.Gate(opKey) is object gateErr)
                return gateErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (act)
            {
                case "find":
                    return ParticleSkills.FindAllCore(new Locator(rootName, rootInstanceId, rootPath, rootEntityId), includeInactive, limit, offset);

                case "get_info":
                    return hasItems
                        ? ParticleSkills.GetInfoBatchCore(items)
                        : ParticleSkills.GetInfoCore(new Locator(name, instanceId, path, entityId), includeModules);

                case "get_module":
                    return ParticleSkills.GetModuleCore(new Locator(name, instanceId, path, entityId), module);

                case "get_renderer":
                    return ParticleSkills.GetRendererCore(new Locator(name, instanceId, path, entityId));

                case "get_bursts":
                    return ParticleSkills.GetBurstsCore(new Locator(name, instanceId, path, entityId));

                case "get_sub_emitters":
                    return ParticleSkills.GetSubEmittersCore(new Locator(name, instanceId, path, entityId));

                case "analyze":
                    return ParticleSkills.AnalyzeCore(
                        new Locator(name, instanceId, path, entityId),
                        new Locator(rootName, rootInstanceId, rootPath, rootEntityId),
                        includeInactive, limit, thresholdsJson);

                case "create":
                    return hasItems
                        ? ParticleSkills.CreateBatchCore(items)
                        : ParticleSkills.CreateCore(name ?? DefaultSystemName, x, y, z,
                            new Locator(parentName, parentInstanceId, parentPath, parentEntityId),
                            rotX, rotY, rotZ, space, configJson);

                case "add_system":
                    return hasItems
                        ? ParticleSkills.AddSystemBatchCore(items)
                        : ParticleSkills.AddSystemCore(new Locator(name, instanceId, path, entityId), configJson);

                case "configure":
                    return hasItems
                        ? ParticleSkills.ConfigureBatchCore(items)
                        : ParticleSkills.ConfigureCore(new Locator(name, instanceId, path, entityId), configJson);

                case "set_renderer":
                    return hasItems
                        ? ParticleSkills.SetRendererBatchCore(items)
                        : ParticleSkills.SetRendererCore(new Locator(name, instanceId, path, entityId), configJson);

                case "set_bursts":
                    return hasItems
                        ? ParticleSkills.SetBurstsBatchCore(items)
                        : ParticleSkills.SetBurstsCore(new Locator(name, instanceId, path, entityId), burstsJson);

                case "set_sub_emitters":
                    return hasItems
                        ? ParticleSkills.SetSubEmittersBatchCore(items)
                        : ParticleSkills.SetSubEmittersCore(new Locator(name, instanceId, path, entityId), subEmittersJson);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidParticleActions);
            }
#else
            return ParticleSkills.MissingModuleError(opKey);
#endif
        }

        // ===================== Unified runtime playback skill: particle_control =====================
        // Runtime control: playback state and live particles are not serialized, so nothing here reaches the Undo stack or
        // the workflow. TracksWorkflow=false is the deliberate boundary of a transient Execute (not a missing snapshot);
        // batches validate every item first and then run without a rollback; transactional /skills/batch refuses this
        // skill (ParticleSkills.IsPlaybackSkill). SkipAutoPresnapshot: a manual workflow task would otherwise store the
        // whole system (~90 KB) per call with nothing to restore. Nothing enters Play Mode.

        [UnitySkill("particle_control",
            "Control built-in ParticleSystem playback via action (play, pause, stop, emit, simulate) on one system (name/entityId/instanceId/path) or a non-atomic items batch. " + PlaybackNote + " Refused in transactional /skills/batch.",
            Category = SkillCategory.Particle,
            Operation = SkillOperation.Execute,
            Tags = new[]
            {
                "particle", "particles", "play", "pause", "stop", "clear", "emit", "spawn", "burst",
                "simulate", "preview", "fast-forward", "warmup", "playback", "runtime", "batch", "shuriken"
            },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "action", "systems", "undoable", "warnings" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            MutatesScene = true,
            SkipAutoPresnapshot = true,
            RiskLevel = "low")]
        [SkillAction("play",
            "Play a built-in ParticleSystem (name/entityId/instanceId/path), with its child systems when withChildren=true, and return the playback state read back from Unity. " + PlaybackNote + " In Edit Mode Unity advances a playing system only while the Scene view previews it, so use simulate to move it by an exact time. Supports non-atomic items batch.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, SkipAutoPresnapshot = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "withChildren", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "action", "withChildren", "playback", "systems", "undoable", "warnings" })]
        [SkillAction("pause",
            "Pause a ParticleSystem (name/entityId/instanceId/path), with its child systems when withChildren=true, at its current time keeping its particles, and return the state read back; play resumes it. " + PlaybackNote + " Supports non-atomic items batch.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, SkipAutoPresnapshot = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "withChildren", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "action", "withChildren", "playback", "systems", "undoable", "warnings" })]
        [SkillAction("stop",
            "Stop a ParticleSystem (name/entityId/instanceId/path), with its child systems when withChildren=true, and return the state read back. stopBehavior StopEmittingAndClear (default) removes every particle and leaves the system stopped (required before particle writes); StopEmitting lets live particles finish. " + PlaybackNote + " Supports non-atomic items batch.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, SkipAutoPresnapshot = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "withChildren", "stopBehavior", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "action", "withChildren", "stopBehavior", "playback", "systems", "undoable", "warnings" })]
        [SkillAction("emit",
            "Emit count particles (1-10000) from a ParticleSystem (name/entityId/instanceId/path) at once with its current settings, returning requested, emitted and particleCount. Not idempotent: check particleCount with particle (action='get_info') before retrying after a timeout. " + PlaybackNote + " Supports non-atomic items batch.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, SkipAutoPresnapshot = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "count", "items" },
            RequiredParams = new[] { "count" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "action", "requested", "emitted", "particleCount", "playback", "systems", "undoable", "warnings" })]
        [SkillAction("simulate",
            "Fast-forward a ParticleSystem (name/entityId/instanceId/path) by seconds in whole Time.fixedDeltaTime steps (fixedTimeStep=false: variable steps), from start (restart=true) or current state, with children when withChildren=true; leaves it paused. Set runAsync=true above the inline work limit (returns accepted + jobId to poll GET /jobs/{id}). Budgets: 300 steps, 10 systems, 100000 summed maxParticles. " + PlaybackNote + " Supports non-atomic items batch.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, SkipAutoPresnapshot = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "seconds", "restart", "withChildren", "fixedTimeStep", "runAsync", "items" },
            RequiredParams = new[] { "seconds" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "status", "name", "entityId", "instanceId", "path", "steps", "systems", "undoable", "warnings" })]
        public static object ParticleControl(
            [SkillParam("Action: play, pause, stop, emit, or simulate.")]
            string action,
            string name = null,
            int instanceId = 0,
            [SkillParam(LocatorNote)]
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            [SkillParam("Also affect every child ParticleSystem (Unity's withChildren); a dryRun lists the systems it reaches.")]
            bool withChildren = false,
            [SkillParam("For stop: StopEmittingAndClear (default) removes every particle and stops immediately; StopEmitting stops emission and lets live particles finish.")]
            string stopBehavior = DefaultStopBehaviorName,
            [SkillParam("For emit: particles to emit now, 1-10000 (per-particle EmitParams are not offered).")]
            int count = 0,
            [SkillParam("For simulate: simulated time in seconds (> 0), rounded to whole steps; at most 300 steps per simulation.")]
            float seconds = 0f,
            [SkillParam("For simulate: true (default) starts from time 0; false continues from current state.")]
            bool restart = true,
            [SkillParam("For simulate: true (default) steps of Time.fixedDeltaTime; false uses variable steps.")]
            bool fixedTimeStep = true,
            [SkillParam("For simulate: false (default) runs inline (refused above inline work limit); true runs as a sliced main-thread job returning jobId.")]
            bool runAsync = false,
            [SkillParam(PlaybackBatchItemsNote)]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            var act = action.Trim().ToLowerInvariant();
            if (Array.IndexOf(ValidControlActions, act) < 0)
                return SkillParamUtil.InvalidValueError(action, "action", ValidControlActions);

            var opKey = "particle_control:" + act;
#if COM_UNITY_MODULES_PARTICLESYSTEM
            if (ParticleSkills.Gate(opKey) is object gateErr)
                return gateErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (act)
            {
                case "play":
                    return hasItems
                        ? ParticleSkills.PlaybackBatchCore<BatchParticlePlaybackItem>(items, opKey, PlaybackOp.Play)
                        : ParticleSkills.PlaybackCore(opKey, new Locator(name, instanceId, path, entityId),
                            new PlaybackRequest { Op = PlaybackOp.Play, WithChildren = withChildren });

                case "pause":
                    return hasItems
                        ? ParticleSkills.PlaybackBatchCore<BatchParticlePlaybackItem>(items, opKey, PlaybackOp.Pause)
                        : ParticleSkills.PlaybackCore(opKey, new Locator(name, instanceId, path, entityId),
                            new PlaybackRequest { Op = PlaybackOp.Pause, WithChildren = withChildren });

                case "stop":
                    return hasItems
                        ? ParticleSkills.PlaybackBatchCore<BatchParticleStopItem>(items, opKey, PlaybackOp.Stop)
                        : ParticleSkills.PlaybackCore(opKey, new Locator(name, instanceId, path, entityId),
                            new PlaybackRequest { Op = PlaybackOp.Stop, WithChildren = withChildren, StopBehavior = stopBehavior });

                case "emit":
                    return hasItems
                        ? ParticleSkills.PlaybackBatchCore<BatchParticleEmitItem>(items, opKey, PlaybackOp.Emit)
                        : ParticleSkills.PlaybackCore(opKey, new Locator(name, instanceId, path, entityId),
                            new PlaybackRequest { Op = PlaybackOp.Emit, Count = count });

                case "simulate":
                    return hasItems
                        ? ParticleSkills.SimulateBatchCore(items, runAsync)
                        : ParticleSkills.SimulateCore(new Locator(name, instanceId, path, entityId),
                            new PlaybackRequest { Op = PlaybackOp.Simulate, Seconds = seconds, Restart = restart, WithChildren = withChildren, FixedTimeStep = fixedTimeStep, RunAsync = runAsync });

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidControlActions);
            }
#else
            return ParticleSkills.MissingModuleError(opKey);
#endif
        }

        // ===================== Batch items =====================

        private sealed class BatchParticleInfoItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool? includeModules { get; set; }

            [JsonIgnore] internal Locator Locator => new Locator(name, instanceId, path, entityId);
        }

        private sealed class BatchParticleCreateItem
        {
            public string name { get; set; }
            public float? x { get; set; }
            public float? y { get; set; }
            public float? z { get; set; }
            public float? rotX { get; set; }
            public float? rotY { get; set; }
            public float? rotZ { get; set; }
            public string space { get; set; }
            public string parentName { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
            public string parentEntityId { get; set; }
            public JToken configJson { get; set; }

            [JsonIgnore] internal Locator ParentLocator => new Locator(parentName, parentInstanceId, parentPath, parentEntityId);
        }

        private sealed class BatchParticleConfigItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public JToken configJson { get; set; }

            [JsonIgnore] internal Locator Locator => new Locator(name, instanceId, path, entityId);
        }

        private sealed class BatchParticleBurstsItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public JToken burstsJson { get; set; }

            [JsonIgnore] internal Locator Locator => new Locator(name, instanceId, path, entityId);
        }

        private sealed class BatchParticleSubEmittersItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public JToken subEmittersJson { get; set; }

            [JsonIgnore] internal Locator Locator => new Locator(name, instanceId, path, entityId);
        }

        private sealed class BatchParticlePlaybackItem : IPlaybackItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool? withChildren { get; set; }

            [JsonIgnore] public Locator Locator => new Locator(name, instanceId, path, entityId);
            public void Fill(PlaybackRequest request) => request.WithChildren = withChildren ?? false;
        }

        private sealed class BatchParticleStopItem : IPlaybackItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool? withChildren { get; set; }
            public string stopBehavior { get; set; }

            [JsonIgnore] public Locator Locator => new Locator(name, instanceId, path, entityId);
            public void Fill(PlaybackRequest request)
            {
                request.WithChildren = withChildren ?? false;
                request.StopBehavior = stopBehavior;
            }
        }

        private sealed class BatchParticleSimulateItem : IPlaybackItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public float? seconds { get; set; }
            public bool? restart { get; set; }
            public bool? withChildren { get; set; }
            public bool? fixedTimeStep { get; set; }

            [JsonIgnore] public Locator Locator => new Locator(name, instanceId, path, entityId);
            public void Fill(PlaybackRequest request)
            {
                request.Seconds = seconds;
                request.Restart = restart ?? true;
                request.WithChildren = withChildren ?? false;
                request.FixedTimeStep = fixedTimeStep ?? true;
            }
        }

        private sealed class BatchParticleEmitItem : IPlaybackItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public int? count { get; set; }

            [JsonIgnore] public Locator Locator => new Locator(name, instanceId, path, entityId);
            public void Fill(PlaybackRequest request) => request.Count = count;
        }
    }
}

// Producer:Betsy
