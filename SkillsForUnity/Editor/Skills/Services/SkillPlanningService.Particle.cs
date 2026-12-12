using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        /// <summary>
        /// Registers the semantic planners for the consolidated <c>particle</c> write actions and
        /// <c>particle_control</c> playback actions (v3.5.0). Wired from <c>SkillPlanningService.Planners.cs</c>.
        /// </summary>
        static partial void RegisterParticlePlanners()
        {
            RegisterPlanner("particle", "create", (validation, plan) => AnalyzeParticleAction("particle:create", validation, plan));
            RegisterPlanner("particle", "add_system", (validation, plan) => AnalyzeParticleAction("particle:add_system", validation, plan));
            RegisterPlanner("particle", "configure", (validation, plan) => AnalyzeParticleAction("particle:configure", validation, plan));
            RegisterPlanner("particle", "set_renderer", (validation, plan) => AnalyzeParticleAction("particle:set_renderer", validation, plan));
            RegisterPlanner("particle", "set_bursts", (validation, plan) => AnalyzeParticleAction("particle:set_bursts", validation, plan));
            RegisterPlanner("particle", "set_sub_emitters", (validation, plan) => AnalyzeParticleAction("particle:set_sub_emitters", validation, plan));

            RegisterPlanner("particle_control", "play", (validation, plan) => AnalyzeParticleAction("particle_control:play", validation, plan));
            RegisterPlanner("particle_control", "pause", (validation, plan) => AnalyzeParticleAction("particle_control:pause", validation, plan));
            RegisterPlanner("particle_control", "stop", (validation, plan) => AnalyzeParticleAction("particle_control:stop", validation, plan));
            RegisterPlanner("particle_control", "emit", (validation, plan) => AnalyzeParticleAction("particle_control:emit", validation, plan));
            RegisterPlanner("particle_control", "simulate", (validation, plan) => AnalyzeParticleAction("particle_control:simulate", validation, plan));
        }

        /// <summary>
        /// Legacy hook called from <c>SkillPlanningService.Planners.cs</c> until Integration Tail wires
        /// <see cref="RegisterParticlePlanners"/>. Resolves the active permission key (<c>skill:action</c>).
        /// </summary>
        private static void AnalyzeParticleSkill(SkillRouter.SkillInfo skill, SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var key = validation?.EffectivePolicy?.PermissionKey ?? skill?.Name;
            AnalyzeParticleAction(key, validation, plan);
        }

        /// <summary>
        /// The semantic planner of the particle write and playback actions. Validation is ParticleSkills' own Prepare
        /// path (the one execution runs), so dryRun and execution reach the same verdict; this side only resolves
        /// locators, which is where objects an earlier step of a /skills/batch dry run will create become nameable.
        /// </summary>
        private static void AnalyzeParticleAction(string permissionKey, SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (validation?.Args == null)
                return;

            // A nested configJson object arrives already parsed, and parsing kept only the last of two equal keys; the raw
            // body still shows them. A JSON-string configJson is checked by the codec itself.
            foreach (var duplicate in ParticleSkills.DuplicateKeyPaths(validation.RawJson))
                AddSemanticError(validation, duplicate, $"Duplicate key at {duplicate}: every key may appear once (a JSON parser keeps only the last one). Merge them.");

            var outcome = ParticleSkills.Plan(permissionKey, validation.Args, ResolveParticleTarget);
            foreach (var package in outcome.MissingPackages)
            {
                if (!validation.MissingPackages.Contains(package))
                    validation.MissingPackages.Add(package);
            }
            foreach (var error in outcome.Errors)
                AddSemanticError(validation, error.Key, error.Value);
            foreach (var warning in outcome.Warnings)
                AddWarning(validation, warning);

            if (plan == null || !outcome.Semantic)
                return;
            MarkSemantic(plan);
            SetPlanDetails(plan, outcome.Steps, outcome.Create, outcome.Modify, outcome.Delete,
                outcome.Extra.Count > 0 ? outcome.Extra : null);
        }

        /// <summary>
        /// Resolves the locator keys with <paramref name="prefix"/> ("" = name/instanceId/path/entityId,
        /// "parent" = parentName/parentInstanceId/parentPath/parentEntityId) the way every planner does.
        /// </summary>
        private static ParticleSkills.PlanTarget ResolveParticleTarget(JObject args, string prefix)
        {
            string Key(string suffix) => string.IsNullOrEmpty(prefix) ? suffix : prefix + char.ToUpperInvariant(suffix[0]) + suffix.Substring(1);

            var (hasLocator, name, instanceId, path, entityId) = ReadObjectLocator(args, Key("name"), Key("instanceId"), Key("path"), Key("entityId"));
            if (!hasLocator)
                return ParticleSkills.PlanTarget.None;

            var resolution = ResolveLocator(name, instanceId, path, entityId);
            if (resolution.Error != null)
                return new ParticleSkills.PlanTarget { Kind = ParticleSkills.PlanTargetKind.Failed, Error = resolution.Error };
            if (resolution.IsPending)
                return new ParticleSkills.PlanTarget { Kind = ParticleSkills.PlanTargetKind.Pending, PendingPath = resolution.PendingPath };
            return new ParticleSkills.PlanTarget { Kind = ParticleSkills.PlanTargetKind.Live, Live = resolution.LiveObject };
        }
    }
}

// Producer:Betsy
