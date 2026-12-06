using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Names agents commonly invent (or retired legacy skill names) that edit distance cannot map to the skill
    /// that does the job (e.g. gameobject_move -> gameobject with action=set_transform).
    /// Keys must never be registered skills and target Skill values always must be (SkillMisnomersTests).
    /// When an optional Action hint is present, it must be a registered [SkillAction] on the target skill.
    /// </summary>
    internal static class SkillMisnomers
    {
        private static readonly Dictionary<string, (string Skill, string Action)> _corrections =
            new Dictionary<string, (string Skill, string Action)>(StringComparer.OrdinalIgnoreCase)
        {
            { "animator_set_speed", ("component", "set") },
            { "batch_delete", ("asset_delete", null) },
            { "batch_move", ("asset_move", null) },
            { "batch_run", ("batch_execute", null) },
            { "bookmark_load", ("bookmark_goto", null) },
            { "bookmark_remove", ("bookmark_delete", null) },
            { "bookmark_restore", ("bookmark_goto", null) },
            { "bookmark_save", ("bookmark_set", null) },
            { "camera_delete", ("gameobject", "delete") },
            { "camera_move", ("camera_set_transform", null) },
            { "camera_set_fov", ("camera_set_properties", null) },
            { "cinemachine_create", ("cinemachine_create_vcam", null) },
            { "cinemachine_set_follow", ("cinemachine_set_targets", null) },
            { "cinemachine_set_lookat", ("cinemachine_set_targets", null) },
            { "cinemachine_set_target", ("cinemachine_set_targets", null) },

            // Component — retired v3.0 skills (18) + common misnomers
            { "component_add", ("component", "add") },
            { "component_add_batch", ("component", "add") },
            { "component_copy", ("component", "copy") },
            { "component_copy_exact", ("component", "copy") },
            { "component_create", ("component", "add") },
            { "component_find", ("component", "list") },
            { "component_get", ("component", "get") },
            { "component_get_methods", ("component", "get_methods") },
            { "component_get_methods_batch", ("component", "get_methods") },
            { "component_get_properties", ("component", "get") },
            { "component_get_serialized_properties", ("component", "get") },
            { "component_invoke_method", ("component", "invoke") },
            { "component_invoke_method_batch", ("component", "invoke") },
            { "component_list", ("component", "list") },
            { "component_remove", ("component", "remove") },
            { "component_remove_batch", ("component", "remove") },
            { "component_set_enabled", ("component", "set_enabled") },
            { "component_set_property", ("component", "set") },
            { "component_set_property_batch", ("component", "set") },
            { "component_set_serialized_property", ("component", "set") },
            { "component_set_serialized_property_batch", ("component", "set") },

            { "debug_clear", ("console_clear", null) },
            { "debug_compile", ("debug_force_recompile", null) },
            { "debug_recompile", ("debug_force_recompile", null) },
            { "debug_run", ("editor_play", null) },
            { "editor_compile", ("debug_force_recompile", null) },
            { "editor_recompile", ("debug_force_recompile", null) },
            { "editor_run", ("editor_play", null) },
            { "editor_save", ("editor_execute_menu", null) },

            // GameObject — retired v3.0 skills (19) + common misnomers
            { "gameobject_add_component", ("component", "add") },
            { "gameobject_create", ("gameobject", "create") },
            { "gameobject_create_batch", ("gameobject", "create") },
            { "gameobject_delete", ("gameobject", "delete") },
            { "gameobject_delete_batch", ("gameobject", "delete") },
            { "gameobject_duplicate", ("gameobject", "duplicate") },
            { "gameobject_duplicate_batch", ("gameobject", "duplicate") },
            { "gameobject_find", ("gameobject", "find") },
            { "gameobject_get_info", ("gameobject", "get_info") },
            { "gameobject_get_transform", ("gameobject", "get_info") },
            { "gameobject_move", ("gameobject", "set_transform") },
            { "gameobject_rename", ("gameobject", "rename") },
            { "gameobject_rename_batch", ("gameobject", "rename") },
            { "gameobject_rotate", ("gameobject", "set_transform") },
            { "gameobject_set_active", ("gameobject", "set_active") },
            { "gameobject_set_active_batch", ("gameobject", "set_active") },
            { "gameobject_set_layer", ("gameobject", "set_layer") },
            { "gameobject_set_layer_batch", ("gameobject", "set_layer") },
            { "gameobject_set_parent", ("gameobject", "set_parent") },
            { "gameobject_set_parent_batch", ("gameobject", "set_parent") },
            { "gameobject_set_position", ("gameobject", "set_transform") },
            { "gameobject_set_scale", ("gameobject", "set_transform") },
            { "gameobject_set_sibling_index", ("gameobject", "set_sibling_index") },
            { "gameobject_set_tag", ("gameobject", "set_tag") },
            { "gameobject_set_tag_batch", ("gameobject", "set_tag") },
            { "gameobject_set_transform", ("gameobject", "set_transform") },
            { "gameobject_set_transform_batch", ("gameobject", "set_transform") },

            { "history_get", ("history_get_current", null) },
            { "history_list", ("history_get_current", null) },
            { "hybridclr_build_player", ("build_player", null) },
            { "importer_import", ("asset_import", null) },
            { "job_poll", ("job_status", null) },
            { "job_result", ("job_status", null) },
            { "light_add", ("light_create", null) },
            { "light_delete", ("gameobject", "delete") },
            { "light_set_color", ("light_set_properties", null) },
            { "light_set_intensity", ("light_set_properties", null) },
            { "light_set_shadow", ("light_set_properties", null) },

            // Material — retired v3.0 skills (21) + common misnomers
            { "material_assign", ("material", "assign") },
            { "material_assign_batch", ("material", "assign") },
            { "material_create", ("material", "create") },
            { "material_create_batch", ("material", "create") },
            { "material_duplicate", ("material", "duplicate") },
            { "material_get_color", ("material", "get_info") },
            { "material_get_keywords", ("material", "get_info") },
            { "material_get_properties", ("material", "get_info") },
            { "material_set_color", ("material", "patch") },
            { "material_set_colors_batch", ("material", "patch") },
            { "material_set_emission", ("material", "patch") },
            { "material_set_emission_batch", ("material", "patch") },
            { "material_set_float", ("material", "patch") },
            { "material_set_gi_flags", ("material", "patch") },
            { "material_set_int", ("material", "patch") },
            { "material_set_keyword", ("material", "patch") },
            { "material_set_metallic", ("material", "patch") },
            { "material_set_property", ("material", "patch") },
            { "material_set_render_queue", ("material", "patch") },
            { "material_set_shader", ("material", "patch") },
            { "material_set_smoothness", ("material", "patch") },
            { "material_set_texture", ("material", "patch") },
            { "material_set_texture_offset", ("material", "patch") },
            { "material_set_texture_scale", ("material", "patch") },
            { "material_set_vector", ("material", "patch") },

            { "navmesh_add_agent_component", ("navmesh_add_agent", null) },
            { "navmesh_create", ("navmesh_bake", null) },
            { "navmesh_set_agent_speed", ("navmesh_set_agent", null) },
            { "netcode_set_protocol", ("netcode_configure_manager", null) },
            { "netcode_set_tick_rate", ("netcode_configure_manager", null) },
            { "optimization_run", ("optimize_analyze_scene", null) },
            { "optimize_compress", ("optimize_textures", null) },
            { "optimize_compress_audio", ("optimize_audio_compression", null) },
            { "optimize_compress_meshes", ("optimize_mesh_compression", null) },
            { "optimize_compress_textures", ("optimize_textures", null) },
            { "optimize_scene", ("optimize_analyze_scene", null) },
            { "optimize_set_lod", ("optimize_set_lod_group", null) },
            { "optimize_setup_lod", ("optimize_set_lod_group", null) },
            { "package_add", ("package_install", null) },
            { "package_get_info", ("package_list", null) },
            { "package_update", ("package_install", null) },
            { "particle_clear", ("particle_stop", null) },
            { "particle_restart", ("particle_simulate", null) },
            { "particle_set_color", ("particle_configure", null) },
            { "particle_set_emission_rate", ("particle_configure", null) },
            { "particle_set_size", ("particle_configure", null) },
            { "physics_add_collider", ("component", "add") },
            { "physics_add_rigidbody", ("component", "add") },

            // Prefab — retired v3.0 skills (40) + common misnomers
            { "prefab_add_component", ("prefab_edit", null) },
            { "prefab_add_component_batch", ("prefab_edit", null) },
            { "prefab_apply", ("prefab", "apply") },
            { "prefab_apply_overrides", ("prefab", "apply") },
            { "prefab_create", ("prefab", "create") },
            { "prefab_create_from_object", ("prefab", "create") },
            { "prefab_create_gameobject", ("prefab_edit", null) },
            { "prefab_create_gameobject_batch", ("prefab_edit", null) },
            { "prefab_create_variant", ("prefab", "create_variant") },
            { "prefab_delete_gameobject", ("prefab_edit", null) },
            { "prefab_delete_gameobject_batch", ("prefab_edit", null) },
            { "prefab_duplicate_gameobject", ("prefab_edit", null) },
            { "prefab_duplicate_gameobject_batch", ("prefab_edit", null) },
            { "prefab_edit_batch", ("prefab_edit", null) },
            { "prefab_find_instances", ("prefab", "find_instances") },
            { "prefab_get_hierarchy", ("prefab", "get_hierarchy") },
            { "prefab_get_info", ("prefab", "get_info") },
            { "prefab_get_overrides", ("prefab", "get_overrides") },
            { "prefab_get_serialized_properties", ("prefab", "get_serialized") },
            { "prefab_instantiate", ("prefab", "instantiate") },
            { "prefab_instantiate_batch", ("prefab", "instantiate") },
            { "prefab_list_components", ("prefab", "list_components") },
            { "prefab_modify", ("prefab_edit", null) },
            { "prefab_remove_component", ("prefab_edit", null) },
            { "prefab_remove_component_batch", ("prefab_edit", null) },
            { "prefab_rename_gameobject", ("prefab_edit", null) },
            { "prefab_rename_gameobject_batch", ("prefab_edit", null) },
            { "prefab_revert_overrides", ("prefab", "revert") },
            { "prefab_save", ("prefab", "apply") },
            { "prefab_set_active", ("prefab_edit", null) },
            { "prefab_set_active_batch", ("prefab_edit", null) },
            { "prefab_set_component_enabled", ("prefab_edit", null) },
            { "prefab_set_component_enabled_batch", ("prefab_edit", null) },
            { "prefab_set_parent", ("prefab_edit", null) },
            { "prefab_set_parent_batch", ("prefab_edit", null) },
            { "prefab_set_property", ("prefab_edit", null) },
            { "prefab_set_serialized_property", ("prefab_edit", null) },
            { "prefab_set_serialized_property_batch", ("prefab_edit", null) },
            { "prefab_set_sibling_index", ("prefab_edit", null) },
            { "prefab_set_sibling_index_batch", ("prefab_edit", null) },
            { "prefab_set_transform", ("prefab_edit", null) },
            { "prefab_set_transform_batch", ("prefab_edit", null) },
            { "prefab_spawn", ("prefab", "instantiate") },
            { "prefab_unpack", ("prefab", "unpack") },

            { "probuilder_create_mesh", ("probuilder_create_shape", null) },
            { "probuilder_edit_face", ("probuilder_extrude_faces", null) },
            { "profiler_analyze", ("profiler_get_stats", null) },
            { "profiler_get_fps", ("profiler_get_stats", null) },
            { "project_save", ("scene_save", null) },
            { "project_settings", ("project_get_player_settings", null) },
            { "scene_delete", ("asset_delete", null) },
            { "scene_list", ("scene_get_loaded", null) },
            { "scene_rename", ("asset_move", null) },
            { "script_edit", ("script_replace", null) },
            { "script_update", ("script_replace", null) },
            { "script_write", ("script_create", null) },
            { "scriptableobject_create_type", ("scriptableobject_create", null) },
            { "scriptableobject_get_properties", ("scriptableobject_get", null) },
            { "scriptableobject_read", ("scriptableobject_get", null) },
            { "scriptableobject_set_field", ("scriptableobject_set", null) },
            { "scriptableobject_set_property", ("scriptableobject_set_serialized_property", null) },
            { "shader_apply", ("material", "patch") },
            { "shader_assign", ("material", "patch") },
            { "shader_set_property", ("material", "patch") },
            { "smart_query", ("smart_scene_query", null) },
            { "smart_search", ("smart_scene_query", null) },
            { "terrain_import_heightmap", ("terrain_set_heights_batch", null) },
            { "terrain_set_heights", ("terrain_set_heights_batch", null) },
            { "terrain_set_texture", ("terrain_paint_texture", null) },
            { "test_create_template", ("test_create_editmode", null) },
            { "test_get_status", ("test_get_result", null) },
            { "test_run_all", ("test_run", null) },
            { "test_run_async", ("test_run", null) },
            { "timeline_add_track", ("timeline_add_animation_track", null) },
            { "timeline_create_animation", ("timeline_add_animation_track", null) },
            { "ui_add_canvas", ("ui_create_canvas", null) },
            { "ui_create_checkbox", ("ui_create_toggle", null) },
            { "ui_create_label", ("ui_create_text", null) },
            { "ui_set_color", ("component", "set") },
            { "uitoolkit_create_button", ("uitk_add_element", null) },
            { "uitoolkit_create_canvas", ("uitk_create_document", null) },
            { "uitoolkit_create_label", ("uitk_add_element", null) },
            { "uitoolkit_set_style", ("uitk_add_uss_rule", null) },
            { "workflow_create", ("workflow_task_start", null) },
            { "workflow_rollback", ("workflow_restore", null) },
            { "workflow_save", ("workflow_task_end", null) },
            { "yooasset_delete_collector", ("yooasset_remove_collector", null) },
            { "yooasset_modify_group", ("yooasset_modify_collector_group", null) },
            { "yooasset_open_scanner_window", ("yooasset_open_assetart_scanner_window", null) },
        };

        internal static bool TryGetCorrection(string name, out string skill)
        {
            return TryGetCorrection(name, out skill, out _);
        }

        internal static bool TryGetCorrection(string name, out string skill, out string action)
        {
            skill = null;
            action = null;
            if (string.IsNullOrEmpty(name) || !_corrections.TryGetValue(name, out var entry))
                return false;
            skill = entry.Skill;
            action = entry.Action;
            return true;
        }

        internal static IEnumerable<KeyValuePair<string, string>> All =>
            _corrections.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value.Skill));

        internal static IEnumerable<(string WrongName, string Skill, string Action)> AllWithActions =>
            _corrections.Select(kv => (kv.Key, kv.Value.Skill, kv.Value.Action));
    }
}

// Producer:Betsy
