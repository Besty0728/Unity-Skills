using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Names agents commonly invent (or retired legacy skill names) that edit distance cannot map to the skill
    /// that does the job (e.g. gameobject_move -> gameobject with action=set_transform).
    /// Keys must never be registered skills and target Skill values always must be (SkillMisnomersTests).
    /// When an optional Action hint is present, it must be a registered [SkillAction] on the target skill.
    /// </summary>
    internal static partial class SkillMisnomers
    {
        private static readonly Dictionary<string, (string Skill, string Action)> _corrections = BuildCorrections();

        private static Dictionary<string, (string Skill, string Action)> BuildCorrections()
        {
            var map = new Dictionary<string, (string Skill, string Action)>(StringComparer.OrdinalIgnoreCase);
            AddCorrectionsPart1(map);
            AddCorrectionsPart2(map);
            return map;
        }

        // These retired grants cover the same operation as the named action. Keep this review separate from
        // spelling corrections, which may suggest a broader action and cannot represent persisted consent.
        private static readonly Dictionary<string, string> _equivalentPermissionKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "addressables_build", "addressables:build" },
            { "addressables_group_add_entry", "addressables:entry" },
            { "addressables_group_create", "addressables:create_group" },
            { "addressables_group_delete", "addressables:delete_group" },
            { "addressables_profile_set", "addressables:set_profile" },
            { "asset_import", "asset:import" },
            { "asset_import_batch", "asset:import" },
            { "behavior_agent_add", "behavior:add_agent" },
            { "behavior_agent_set_graph", "behavior:assign_graph" },
            { "behavior_graph_create", "behavior:create_graph" },
            { "bookmark_delete", "camera:bookmark_delete" },
            { "bookmark_goto", "camera:bookmark_goto" },
            { "bookmark_set", "camera:bookmark_set" },
            { "build_player", "project:build_player" },
            { "cinemachine_add_component", "cinemachine:add_component" },
            { "cinemachine_add_extension", "cinemachine_rig:add_extension" },
            { "cinemachine_configure_aim", "cinemachine:aim" },
            { "cinemachine_configure_body", "cinemachine:body" },
            { "cinemachine_configure_camera_manager", "cinemachine_rig:configure_manager" },
            { "cinemachine_configure_impulse_source", "cinemachine_rig:configure_impulse" },
            { "cinemachine_create_clear_shot", "cinemachine_rig:clearshot" },
            { "cinemachine_create_freelook", "cinemachine_rig:freelook" },
            { "cinemachine_create_mixing_camera", "cinemachine_rig:mixing" },
            { "cinemachine_create_sequencer", "cinemachine_rig:sequencer" },
            { "cinemachine_create_state_driven_camera", "cinemachine_rig:state_driven" },
            { "cinemachine_create_target_group", "cinemachine_rig:target_group" },
            { "cinemachine_create_vcam", "cinemachine:create" },
            { "cinemachine_impulse_generate", "cinemachine_rig:impulse_generate" },
            { "cinemachine_mixing_camera_set_weight", "cinemachine_rig:mixing_weight" },
            { "cinemachine_remove_extension", "cinemachine_rig:remove_extension" },
            { "cinemachine_sequencer_add_instruction", "cinemachine_rig:sequencer_instruction" },
            { "cinemachine_set_active", "cinemachine:set_active" },
            { "cinemachine_set_blend", "cinemachine_rig:blend" },
            { "cinemachine_set_component", "cinemachine:set_component" },
            { "cinemachine_set_lens", "cinemachine:set_lens" },
            { "cinemachine_set_noise", "cinemachine:set_noise" },
            { "cinemachine_set_priority", "cinemachine:set_priority" },
            { "cinemachine_set_targets", "cinemachine:set_targets" },
            { "cinemachine_set_vcam_property", "cinemachine:configure" },
            { "cinemachine_target_group_add_member", "cinemachine_rig:target_group_add" },
            { "cinemachine_target_group_remove_member", "cinemachine_rig:target_group_remove" },
            { "cleaner_delete_assets", "project_validate:delete_assets" },
            { "cleaner_delete_empty_folders", "project_validate:delete_empty_folders" },
            { "cleaner_fix_missing_scripts", "project_validate:fix_scene_scripts" },
            { "console_clear", "console:clear" },
            { "console_export", "console:export" },
            { "console_log", "console:log" },
            { "console_set_clear_on_play", "console:clear_on_play" },
            { "console_set_collapse", "console:collapse" },
            { "console_set_pause_on_error", "console:pause_on_error" },
            { "console_start_capture", "console:start_capture" },
            { "console_stop_capture", "console:stop_capture" },
            { "create_cube", "sample:create_cube" },
            { "create_sphere", "sample:create_sphere" },
            { "debug_force_recompile", "debug:force_recompile" },
            { "debug_set_defines", "debug:set_defines" },
            { "delete_object", "sample:delete_object" },
            { "dotween_generate_lifetime_script", "dotween:generate_lifetime" },
            { "dotween_generate_sequence_script", "dotween:generate_sequence" },
            { "dotween_generate_tween_script", "dotween:generate_tween" },
            { "dotween_get_status", "dotween:check" },
            { "dotween_list_modules", "dotween:list_modules" },
            { "dotween_list_shortcuts", "dotween:list_shortcuts" },
            { "dotween_pro_add_animation", "dotween:add" },
            { "dotween_pro_batch_add_animation", "dotween:add_batch" },
            { "dotween_pro_copy_animation", "dotween:copy" },
            { "dotween_pro_remove_animation", "dotween:remove" },
            { "dotween_pro_set_ease", "dotween:set_ease" },
            { "dotween_pro_set_loops", "dotween:set_loops" },
            { "dotween_pro_stagger_animations", "dotween:stagger" },
            { "dotween_settings_configure", "dotween:configure_settings" },
            { "dotween_settings_find", "dotween:find_settings" },
            { "dotween_settings_get", "dotween:settings" },
            { "dotween_settings_validate", "dotween:validate_settings" },
            { "editor_execute_menu", "editor:execute_menu" },
            { "editor_pause", "editor:pause" },
            { "editor_play_capture", "play_scenario:play_capture" },
            { "editor_redo", "editor:redo" },
            { "editor_select", "editor:select" },
            { "editor_undo", "editor:undo" },
            { "history_redo", "workflow:history_redo" },
            { "history_undo", "workflow:history_undo" },
            { "hybridclr_settings_set", "hybridclr:settings_set" },
            { "job_cancel", "job:cancel" },
            { "light_add_reflection_probe", "lighting:reflection_probe" },
            { "netcode_add_network_animator", "netcode_object:add_animator" },
            { "netcode_add_network_object", "netcode_object:add_component" },
            { "netcode_add_network_rigidbody", "netcode_object:add_rigidbody" },
            { "netcode_add_network_transform", "netcode_object:add_transform" },
            { "netcode_configure_manager", "netcode:configure" },
            { "netcode_configure_network_transform", "netcode_object:configure_transform" },
            { "netcode_configure_scene_management", "netcode:configure_scene_manager" },
            { "netcode_create_manager", "netcode:setup" },
            { "netcode_create_prefabs_list", "netcode:create_prefabs" },
            { "netcode_remove_from_prefabs_list", "netcode:remove_prefab" },
            { "netcode_remove_network_object", "netcode_object:remove" },
            { "netcode_set_player_prefab", "netcode:set_player_prefab" },
            { "netcode_set_relay_server_data", "netcode:relay" },
            { "netcode_set_transport_address", "netcode:transport" },
            { "netcode_shutdown", "netcode:shutdown" },
            { "netcode_start_client", "netcode:start_client" },
            { "netcode_start_server", "netcode:start_server" },
            { "optimize_audio_compression", "project_optimize:audio" },
            { "optimize_mesh_compression", "project_optimize:meshes" },
            { "optimize_set_lod_group", "project_optimize:lod" },
            { "optimize_set_static_flags", "project_optimize:set_static_flags" },
            { "optimize_textures", "project_optimize:textures" },
            { "package_refresh", "package:refresh" },
            { "primetween_generate_sequence_script", "primetween:generate_sequence" },
            { "primetween_generate_tween_script", "primetween:generate_script" },
            { "primetween_get_config", "primetween:inspect" },
            { "primetween_get_status", "primetween:check" },
            { "primetween_list_factories", "primetween:discover_factories" },
            { "probuilder_bevel_edges", "probuilder_mesh:bevel_edges" },
            { "probuilder_bridge_edges", "probuilder_mesh:bridge_edges" },
            { "probuilder_center_pivot", "probuilder:pivot" },
            { "probuilder_conform_normals", "probuilder_mesh:conform_normals" },
            { "probuilder_create_batch", "probuilder:create_batch" },
            { "probuilder_create_shape", "probuilder:create_shape" },
            { "probuilder_delete_faces", "probuilder_mesh:delete_faces" },
            { "probuilder_detach_faces", "probuilder_mesh:detach_faces" },
            { "probuilder_extrude_edges", "probuilder_mesh:extrude_edges" },
            { "probuilder_extrude_faces", "probuilder_mesh:extrude_faces" },
            { "probuilder_flip_normals", "probuilder_mesh:flip_normals" },
            { "probuilder_merge_faces", "probuilder_mesh:merge_faces" },
            { "probuilder_move_vertices", "probuilder_mesh:move_vertices" },
            { "probuilder_project_uv", "probuilder_mesh:project_uv" },
            { "probuilder_set_face_material", "probuilder_mesh:set_face_material" },
            { "probuilder_set_vertices", "probuilder_mesh:set_vertices" },
            { "probuilder_subdivide", "probuilder_mesh:subdivide" },
            { "probuilder_weld_vertices", "probuilder_mesh:weld_vertices" },
            { "project_add_layer", "project:add_layer" },
            { "project_add_tag", "project:add_tag" },
            { "qframework_build_asset_bundles", "qframework_reskit:build" },
            { "qframework_clear_asset_bundles", "qframework_reskit:clear" },
            { "qframework_generate_architecture_code", "qframework:codegen_layer" },
            { "qframework_generate_architecture_code_batch", "qframework:codegen_batch" },
            { "qframework_generate_ui_panel_code", "qframework:codegen_ui" },
            { "qframework_mark_asset_bundle", "qframework_reskit:mark" },
            { "qframework_mark_asset_bundle_batch", "qframework_reskit:mark_batch" },
            { "qframework_set_editor_locale", "qframework:set_editor_locale" },
            { "qframework_set_language_defines", "qframework:set_language_defines" },
            { "qframework_set_reskit_build_options", "qframework_reskit:set_options" },
            { "qframework_set_uikit_settings", "qframework:set_uikit_settings" },
            { "scene_create", "scene:create" },
            { "scene_export_report", "scene:report" },
            { "set_object_position", "sample:set_position" },
            { "set_object_rotation", "sample:set_rotation" },
            { "set_object_scale", "sample:set_scale" },
            { "smart_align_to_ground", "scene_layout:snap_to_ground" },
            { "smart_distribute", "scene_layout:distribute" },
            { "smart_randomize_transform", "scene_layout:randomize" },
            { "smart_scene_layout", "scene_layout:auto_layout" },
            { "smart_select_by_component", "scene_layout:select_by_component" },
            { "smart_snap_to_grid", "scene_layout:grid_snap" },
            { "test_create_editmode", "test:create_template" },
            { "test_create_playmode", "test:create_playmode_template" },
            { "test_run_by_name", "test:run_by_name" },
            { "uitk_clone_element", "uitoolkit:clone_element" },
            { "uitk_create_from_template", "uitoolkit:template" },
            { "uitk_delete_file", "uitoolkit:file_delete" },
            { "uitk_modify_element", "uitoolkit:modify_element" },
            { "uitk_remove_element", "uitoolkit:remove_element" },
            { "uitk_remove_uss_rule", "uitoolkit:remove_uss_rule" },
            { "uitk_uxml_upgrade", "uitoolkit:upgrade_uxml" },
            { "validate_cleanup_empty_folders", "project_validate:check_empty_folders" },
            { "validate_fix_missing_scripts", "project_validate:fix_missing_scripts" },
            { "workflow_checkpoint", "workflow:checkpoint" },
            { "workflow_clear_history", "workflow:clear" },
            { "workflow_delete_task", "workflow:delete_task" },
            { "workflow_session_end", "workflow:session_end" },
            { "workflow_session_start", "workflow:session_start" },
            { "workflow_task_end", "workflow:task_end" },
            { "workflow_task_start", "workflow:task_start" },
            { "xr_add_direct_interactor", "xr_component:add_direct_interactor" },
            { "xr_add_grab_interactable", "xr_component:add_grab_interactable" },
            { "xr_add_ray_interactor", "xr_component:add_ray_interactor" },
            { "xr_add_socket_interactor", "xr_component:add_socket_interactor" },
            { "xr_add_teleport_anchor", "xr:add_teleport_anchor" },
            { "xr_add_teleport_area", "xr:add_teleport_area" },
            { "xr_configure_haptics", "xr_component:haptics" },
            { "xr_configure_interaction_layers", "xr:interaction_layers" },
            { "xr_setup_event_system", "xr:setup_event_system" },
            { "xr_setup_interaction_manager", "xr:setup_interaction_manager" },
            { "xr_setup_ui_canvas", "xr:setup_ui" },
            { "yooasset_add_collector", "yooasset_collector:add_collector" },
            { "yooasset_create_collector_package", "yooasset_collector:create_package" },
            { "yooasset_export_assetart_scanner_config", "yooasset_report:export_scanner_config" },
            { "yooasset_import_assetart_scanner_config", "yooasset_report:import_scanner_config" },
            { "yooasset_modify_collector", "yooasset_collector:configure_collector" },
            { "yooasset_modify_collector_group", "yooasset_collector:configure_group" },
            { "yooasset_modify_collector_package", "yooasset_collector:configure_package" },
            { "yooasset_modify_collector_settings", "yooasset_collector:settings" },
            { "yooasset_open_assetart_scanner_window", "yooasset_report:open_scanner" },
            { "yooasset_open_builder_window", "yooasset:open_builder" },
            { "yooasset_open_collector_window", "yooasset:open_collector" },
            { "yooasset_open_debugger_window", "yooasset:open_debugger" },
            { "yooasset_open_reporter_window", "yooasset:open_reporter" },
            { "yooasset_remove_collector", "yooasset_collector:remove_collector" },
            { "yooasset_remove_collector_group", "yooasset_collector:remove_group" },
            { "yooasset_remove_collector_package", "yooasset_collector:remove_package" },
            { "yooasset_run_all_assetart_scanners", "yooasset_report:run_all_scanners" },
            { "yooasset_run_assetart_scanner", "yooasset_report:run_scanner" },
            { "yooasset_runtime_cleanup", "yooasset:runtime_cleanup" },
            { "yooasset_save_collector_config", "yooasset_collector:save" },
            { "yooasset_set_build_settings", "yooasset:set_config" },
            { "yooasset_simulate_build", "yooasset:simulate_build" },
        };

        // Some legacy endpoints encoded a discriminator in their name. Include it in the retry payload.
        private static readonly Dictionary<string, (string Parameter, object Value)> _retrySelectors =
            new Dictionary<string, (string, object)>(StringComparer.OrdinalIgnoreCase)
        {
            ["animator_add_parameter"] = ("mode", "add"),
            ["animator_add_state"] = ("mode", "add"),
            ["animator_set_parameter"] = ("mode", "set"),
            ["graphics_get_shader_stripping"] = ("section", "shader_stripping"),
            ["graphics_list_always_included_shaders"] = ("section", "always_included_shaders"),
            ["model_find_assets"] = ("assetType", "Model"),
            ["postprocess_add_effect"] = ("postProcessOnly", true),
            ["postprocess_get_effect"] = ("postProcessOnly", true),
            ["postprocess_list_effects"] = ("postProcessOnly", true),
            ["postprocess_remove_effect"] = ("postProcessOnly", true),
            ["postprocess_set_parameter"] = ("postProcessOnly", true),
            ["postprocess_set_bloom"] = ("effectType", "Bloom"),
            ["postprocess_set_color_adjustments"] = ("effectType", "ColorAdjustments"),
            ["postprocess_set_depth_of_field"] = ("effectType", "DepthOfField"),
            ["postprocess_set_tonemapping"] = ("effectType", "Tonemapping"),
            ["postprocess_set_vignette"] = ("effectType", "Vignette"),
            ["shadergraph_add_keyword"] = ("operation", "add_keyword"),
            ["shadergraph_add_node"] = ("operation", "add"),
            ["shadergraph_add_property"] = ("operation", "add_property"),
            ["shadergraph_connect_nodes"] = ("operation", "connect"),
            ["shadergraph_create_graph"] = ("kind", "graph"),
            ["shadergraph_create_subgraph"] = ("kind", "subgraph"),
            ["shadergraph_disconnect_nodes"] = ("operation", "disconnect"),
            ["shadergraph_get_info"] = ("mode", "info"),
            ["shadergraph_get_structure"] = ("mode", "structure"),
            ["shadergraph_list_assets"] = ("mode", "assets"),
            ["shadergraph_list_keywords"] = ("mode", "keywords"),
            ["shadergraph_list_properties"] = ("mode", "properties"),
            ["shadergraph_list_supported_nodes"] = ("mode", "supported_nodes"),
            ["shadergraph_list_templates"] = ("mode", "templates"),
            ["shadergraph_move_node"] = ("operation", "move"),
            ["shadergraph_remove_keyword"] = ("operation", "remove_keyword"),
            ["shadergraph_remove_property"] = ("operation", "remove_property"),
            ["shadergraph_set_node_defaults"] = ("operation", "set_defaults"),
            ["shadergraph_set_node_settings"] = ("operation", "set_settings"),
            ["shadergraph_update_keyword"] = ("operation", "update_keyword"),
            ["shadergraph_update_property"] = ("operation", "update_property"),
            ["texture_get_info"] = ("assetType", "Texture2D"),
            ["texture_find_assets"] = ("assetType", "Texture2D"),
            ["texture_find_by_size"] = ("assetType", "Texture2D"),
            ["ui_add_canvas"] = ("type", "canvas"),
            ["ui_create_button"] = ("type", "button"),
            ["ui_create_canvas"] = ("type", "canvas"),
            ["ui_create_checkbox"] = ("type", "toggle"),
            ["ui_create_dropdown"] = ("type", "dropdown"),
            ["ui_create_image"] = ("type", "image"),
            ["ui_create_inputfield"] = ("type", "inputfield"),
            ["ui_create_label"] = ("type", "text"),
            ["ui_create_panel"] = ("type", "panel"),
            ["ui_create_rawimage"] = ("type", "rawimage"),
            ["ui_create_scrollbar"] = ("type", "scrollbar"),
            ["ui_create_scrollview"] = ("type", "scrollview"),
            ["ui_create_slider"] = ("type", "slider"),
            ["ui_create_text"] = ("type", "text"),
            ["ui_create_toggle"] = ("type", "toggle"),
            ["ui_set_rect_transform_batch"] = ("atomic", false),
        };

        internal static Dictionary<string, object> RetryArguments(string legacyName, string action, string json)
        {
            var args = new Dictionary<string, object> { ["action"] = action };
            if (_retrySelectors.TryGetValue(legacyName, out var selector))
                args[selector.Parameter] = selector.Value;
            bool percentQuality = legacyName.Equals("audio_set_import_settings", StringComparison.OrdinalIgnoreCase);
            bool renamedFilter = legacyName.Equals("model_find_assets", StringComparison.OrdinalIgnoreCase) ||
                                 legacyName.Equals("texture_find_assets", StringComparison.OrdinalIgnoreCase);
            if ((!percentQuality && !renamedFilter) || string.IsNullOrWhiteSpace(json))
                return args;

            try
            {
                var old = SkillsCommon.ParseObjectKeepingStrings(json);
                if (percentQuality && old.TryGetValue("quality", StringComparison.OrdinalIgnoreCase, out var quality) &&
                    int.TryParse(quality.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent))
                    args["quality"] = Math.Max(0, Math.Min(100, percent)) / 100.0;
                if (renamedFilter && old.TryGetValue("filter", StringComparison.OrdinalIgnoreCase, out var filter) &&
                    filter.Type == JTokenType.String)
                    args["searchFilter"] = filter.Value<string>();
            }
            catch (JsonException)
            {
                // A malformed legacy request can still receive the resource and action hint.
            }
            return args;
        }

        internal static IReadOnlyDictionary<string, string> EquivalentPermissionKeys => _equivalentPermissionKeys;

        internal static string[] SuggestedPermissionKeysForLegacyEntry(string name)
        {
            if (string.Equals(name, "scriptableobject_export_json", StringComparison.OrdinalIgnoreCase))
                return new[] { "scriptable_object:get_json", "scriptable_object:export_json" };
            if (string.Equals(name, "scene_dependency_analyze", StringComparison.OrdinalIgnoreCase))
                return new[] { "scene:dependencies", "scene:export_dependencies" };
            if (!TryGetCorrection(name, out var skill, out var action))
                return Array.Empty<string>();
            return new[] { action == null ? skill : $"{skill}:{action}" };
        }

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
