using System;

namespace UnitySkills
{
    /// <summary>
    /// Skill module categories; each value corresponds to one *Skills.cs file.
    /// </summary>
    public enum SkillCategory
    {
        Uncategorized = 0,
        GameObject,
        Component,
        Scene,
        Material,
        UI,
        UIToolkit,
        Asset,
        Editor,
        Script,
        Audio,
        Texture,
        Model,
        Timeline,
        Physics,
        Camera,
        Light,
        Shader,
        Terrain,
        NavMesh,
        Prefab,
        Animator,
        Package,
        Workflow,
        Perception,
        Smart,
        Validation,
        Optimization,
        Cleaner,
        Profiler,
        Debug,
        Console,
        Event,
        Test,
        ScriptableObject,
        ProBuilder,
        XR,
        Cinemachine,
        Project,
        AssetImport,
        Sample,
        Netcode,
        YooAsset,
        DOTween,
        PrimeTween,
        Graphics,
        Volume,
        URP,
        Decal,
        PostProcess,
        ShaderGraph,
        Behavior,
        HybridCLR,
        Addressables,
        QFramework,
        Particle,
        Unity2D,
        InputActions,
        Localization
    }

    /// <summary>
    /// CRUD + Execute + Analyze operation types; combinable via Flags.
    /// </summary>
    [Flags]
    public enum SkillOperation
    {
        Query   = 1,
        Create  = 2,
        Modify  = 4,
        Delete  = 8,
        Execute = 16,
        Analyze = 32
    }

    /// <summary>
    /// Marks a static method as a Unity Skill; once marked, it is auto-discovered and exposed via the REST API.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public class UnitySkillAttribute : Attribute
    {
        // === Basic fields ===
        public string Name { get; set; }
        public string Description { get; set; }
        public bool TracksWorkflow { get; set; }

        /// <summary>
        /// True when this skill manages its own workflow snapshots and the router's generic
        /// pre-execution snapshot (<c>TrySnapshotTargetsFromArgs</c>) should be skipped. Used by
        /// skills like asset_move/asset_delete/asset_duplicate/create_folder that take their own
        /// dedicated snapshot, to avoid a redundant backup from the generic pre-snapshot. Defaults
        /// to false — ordinary skills still get an automatic pre-snapshot.
        /// </summary>
        public bool SkipAutoPresnapshot { get; set; }

        // === Intent-layer metadata ===

        /// <summary>Module category, corresponding to the *Skills.cs file this skill belongs to.</summary>
        public SkillCategory Category { get; set; }

        /// <summary>The CRUD operation type this skill performs.</summary>
        public SkillOperation Operation { get; set; }

        /// <summary>Semantic tags for AI retrieval and filtering.</summary>
        public string[] Tags { get; set; }

        /// <summary>The key fields produced in the result object (e.g. "gameObject", "instanceId").</summary>
        public string[] Outputs { get; set; }

        /// <summary>The existing objects/resources this skill requires (e.g. "gameObject", "materialPath").</summary>
        public string[] RequiresInput { get; set; }

        /// <summary>
        /// Literal parameter names that are required even though the C# signature gives them a default
        /// (e.g. <c>string componentType = null</c> that the body rejects via <c>Validate.Required</c>).
        /// Matched case-insensitively; schema, dryRun and MISSING_PARAM report them as required.
        /// </summary>
        public string[] RequiredParams { get; set; }

        /// <summary>True when the skill has no side effects (pure query/read-only).</summary>
        public bool ReadOnly { get; set; }

        // === Risk and impact metadata ===

        /// <summary>True when it modifies the scene hierarchy (GameObject, Component, Transform).</summary>
        public bool MutatesScene { get; set; }

        /// <summary>True when it creates, modifies, or deletes on-disk assets.</summary>
        public bool MutatesAssets { get; set; }

        /// <summary>True when it may trigger script compilation or a domain reload.</summary>
        public bool MayTriggerReload { get; set; }

        /// <summary>True when it may enter or exit Play Mode.</summary>
        public bool MayEnterPlayMode { get; set; }

        /// <summary>False when a meaningful dry-run preview can't be provided (e.g. an async job, an external process).</summary>
        public bool SupportsDryRun { get; set; } = true;

        /// <summary>
        /// True when this skill executes synchronously and may block the editor's main thread
        /// for several seconds or more (a full NavMesh bake, player script compilation, HybridCLR
        /// pre-build). While it runs, nothing on the main thread advances — including the HTTP
        /// request queue — so an agent should treat this call as a deliberate pause: prefer the
        /// async job path when one exists, expect no response before it returns, and don't retry
        /// just because it looks like a timeout. Defaults to false.
        /// </summary>
        public bool LongRunning { get; set; } = false;

        /// <summary>Risk level: "low" (default), "medium", or "high".</summary>
        public string RiskLevel { get; set; } = "low";

        /// <summary>The optional packages this skill depends on (e.g. "com.unity.probuilder").</summary>
        public string[] RequiresPackages { get; set; }

        /// <summary>
        /// Parameter names shared across all <see cref="SkillActionAttribute"/> actions on this skill
        /// (e.g. target locators such as <c>name</c>, <c>entityId</c>, <c>instanceId</c>, <c>path</c>).
        /// Ignored for single-action skills that do not declare any <see cref="SkillActionAttribute"/>.
        /// </summary>
        public string[] SharedParams { get; set; }

        /// <summary>
        /// The permission risk tier.
        /// SemiAuto = executes directly under all three operating modes; FullAuto = requires user
        /// authorization under Approval mode.
        /// Defaults to FullAuto, so an unannotated skill goes through the authorization flow
        /// under Approval mode (this is the default of the Mode field, unrelated to the
        /// factory-default operating mode).
        /// </summary>
        public SkillMode Mode { get; set; } = SkillMode.FullAuto;

        public UnitySkillAttribute() { }

        public UnitySkillAttribute(string name, string description = null)
        {
            Name = name;
            Description = description;
        }
    }

    /// <summary>
    /// Declares one action on a multi-action <see cref="UnitySkillAttribute"/> method.
    /// Each action carries its own operation, permission tier, risk flags, allowed/required parameters,
    /// outputs, and optional package requirements so every router gate evaluates <c>skill:action</c>
    /// at action granularity rather than coarse skill granularity.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class SkillActionAttribute : Attribute
    {
        /// <summary>snake_case action name (e.g. "create", "delete", "set_transform").</summary>
        public string Action { get; }

        /// <summary>Concise AI-facing description for this action.</summary>
        public string Description { get; set; }

        /// <summary>The CRUD / Execute / Analyze operation type this action performs.</summary>
        public SkillOperation Operation { get; set; }

        /// <summary>Permission tier for this action. Defaults to <see cref="SkillMode.FullAuto"/>.</summary>
        public SkillMode Mode { get; set; } = SkillMode.FullAuto;

        /// <summary>True when this action has no side effects (pure query/read-only).</summary>
        public bool ReadOnly { get; set; }

        /// <summary>True when this action should open an automatic workflow task for undo/rollback.</summary>
        public bool TracksWorkflow { get; set; }

        /// <summary>True when this action manages its own workflow snapshots and skips generic pre-snapshots.</summary>
        public bool SkipAutoPresnapshot { get; set; }

        /// <summary>True when this action modifies the scene hierarchy.</summary>
        public bool MutatesScene { get; set; }

        /// <summary>True when this action creates, modifies, or deletes on-disk assets.</summary>
        public bool MutatesAssets { get; set; }

        /// <summary>True when this action may trigger script compilation or a domain reload.</summary>
        public bool MayTriggerReload { get; set; }

        /// <summary>True when this action may enter or exit Play Mode.</summary>
        public bool MayEnterPlayMode { get; set; }

        /// <summary>False when a meaningful dry-run preview cannot be provided. Defaults to true.</summary>
        public bool SupportsDryRun { get; set; } = true;

        /// <summary>True when this action executes synchronously and may block the main thread for seconds.</summary>
        public bool LongRunning { get; set; }

        /// <summary>True when this action accepts an <c>items: [...]</c> batch array.</summary>
        public bool SupportsBatchItems { get; set; }

        /// <summary>Top-level fields returned for items when the action uses a custom batch result.</summary>
        public string[] BatchOutputs { get; set; }

        /// <summary>Risk level: "low" (default), "medium", or "high".</summary>
        public string RiskLevel { get; set; } = "low";

        /// <summary>Action-specific allowed parameter names (excluding <c>SharedParams</c> and reserved body keys).</summary>
        public string[] Params { get; set; }

        /// <summary>Action-specific required parameter names (validated per-item when <c>items</c> is provided).</summary>
        public string[] RequiredParams { get; set; }

        /// <summary>Action-specific result fields.</summary>
        public string[] Outputs { get; set; }

        /// <summary>Optional semantic input requirements for this action (e.g. "gameObject").</summary>
        public string[] RequiresInput { get; set; }

        /// <summary>Optional per-action package dependencies (merged with skill-level <c>RequiresPackages</c>).</summary>
        public string[] RequiresPackages { get; set; }

        public SkillActionAttribute(string action, string description = null)
        {
            Action = action;
            Description = description;
        }
    }

    /// <summary>
    /// Resolved runtime metadata for one <see cref="SkillActionAttribute"/> declared on a multi-action skill.
    /// Exposed to the router, permission manager, surface profile, and Editor UI (allowlist picker / skills tab).
    /// </summary>
    public sealed class SkillActionInfo
    {
        public string SkillName { get; internal set; }
        public string Action { get; internal set; }
        public string PermissionKey => string.IsNullOrEmpty(Action) ? SkillName : $"{SkillName}:{Action}";
        public string Description { get; internal set; }
        public SkillOperation Operation { get; internal set; }
        public SkillMode Mode { get; internal set; } = SkillMode.FullAuto;
        public bool ReadOnly { get; internal set; }
        public bool TracksWorkflow { get; internal set; }
        public bool SkipAutoPresnapshot { get; internal set; }
        public bool MutatesScene { get; internal set; }
        public bool MutatesAssets { get; internal set; }
        public bool MayTriggerReload { get; internal set; }
        public bool MayEnterPlayMode { get; internal set; }
        public bool SupportsDryRun { get; internal set; } = true;
        public bool LongRunning { get; internal set; }
        public bool SupportsBatchItems { get; internal set; }
        public string[] BatchOutputs { get; internal set; }
        public string RiskLevel { get; internal set; } = "low";
        public string[] Params { get; internal set; }
        public string[] RequiredParams { get; internal set; }
        public string[] Outputs { get; internal set; }
        public string[] RequiresInput { get; internal set; }
        public string[] RequiresPackages { get; internal set; }

        // Precomputed lookup state owned by SkillRouter
        internal string ActionLower { get; set; }
        internal string DescriptionLower { get; set; }
        internal System.Collections.Generic.HashSet<string> AllowedParameterSet { get; set; }
        internal System.Collections.Generic.HashSet<string> ItemAllowedParameterSet { get; set; }
        internal string[] EffectiveParameterNames { get; set; }
        internal string[] ItemParameterNames { get; set; }
    }

    /// <summary>
    /// Resolved governance policy for a single skill invocation — either a single-action skill
    /// (<see cref="Action"/> is null, <see cref="PermissionKey"/> is <see cref="SkillName"/>) or one
    /// resolved <see cref="SkillActionInfo"/> (<see cref="PermissionKey"/> is <c>"skill:action"</c>).
    /// Every execution gate evaluates this object rather than coarse skill-level flags.
    /// </summary>
    public sealed class EffectiveSkillPolicy
    {
        public string SkillName { get; internal set; }
        public string Action { get; internal set; }
        public string PermissionKey { get; internal set; }
        public SkillCategory Category { get; internal set; }
        public SkillOperation Operation { get; internal set; }
        public SkillMode Mode { get; internal set; }
        public bool ReadOnly { get; internal set; }
        public bool TracksWorkflow { get; internal set; }
        public bool SkipAutoPresnapshot { get; internal set; }
        public bool MutatesScene { get; internal set; }
        public bool MutatesAssets { get; internal set; }
        public bool MayTriggerReload { get; internal set; }
        public bool MayEnterPlayMode { get; internal set; }
        public bool SupportsDryRun { get; internal set; }
        public bool LongRunning { get; internal set; }
        public bool SupportsBatchItems { get; internal set; }
        public string RiskLevel { get; internal set; }
        public string[] Outputs { get; internal set; }
        public string[] RequiresInput { get; internal set; }
        public string[] RequiresPackages { get; internal set; }
        public SkillActionInfo ActionInfo { get; internal set; }
    }
}

// Producer:Betsy
