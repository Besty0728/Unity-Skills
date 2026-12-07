"""Adapt evaluation fixtures and scripted solvers to the editor's grouped action schema.

The original cases use the 3.0.4 calls as a stable fixture vocabulary. Resolve each request
against the editor's schema so both sides of a paired run can use those same cases. Only the
runner and scripted solvers use this adapter. The subject sees the real editor interface.
Ambiguous or unrepresentable conversions fail before a write rather than silently changing
the fixture. The editor remains the source of truth for permission and parameter validation.
"""
import copy
import json


class CompatibilityError(ValueError):
    """The two editor contracts cannot be safely reconciled for this request."""


def _entries(domain, pairs):
    return {domain + "_" + old: (domain, new) for old, new in pairs.items()}


_MAP = {}
_MAP.update(_entries("gameobject", {
    "create": "create", "create_batch": "create", "find": "find", "get_info": "get_info",
    "set_transform": "set_transform", "set_transform_batch": "set_transform",
    "set_parent": "set_parent", "set_parent_batch": "set_parent", "set_active": "set_active",
    "set_active_batch": "set_active", "set_layer_batch": "set_layer", "set_tag_batch": "set_tag",
    "rename": "rename", "rename_batch": "rename", "duplicate": "duplicate",
    "duplicate_batch": "duplicate", "delete": "delete", "delete_batch": "delete",
    "set_sibling_index": "set_sibling_index"}))
_MAP.update(_entries("component", {
    "add": "add", "add_batch": "add", "remove": "remove", "remove_batch": "remove",
    "list": "list", "get_properties": "get", "get_serialized_properties": "get",
    "set_property": "set", "set_property_batch": "set", "set_serialized_property": "set",
    "set_serialized_property_batch": "set", "copy": "copy", "copy_exact": "copy",
    "set_enabled": "set_enabled", "get_methods": "get_methods", "get_methods_batch": "get_methods",
    "invoke_method": "invoke", "invoke_method_batch": "invoke"}))
_MAP.update(_entries("material", {
    "create": "create", "create_batch": "create", "get_properties": "get_info", "get_keywords": "get_info",
    "assign": "assign", "assign_batch": "assign", "duplicate": "duplicate",
    "set_color": "patch", "set_colors_batch": "patch", "set_emission": "patch",
    "set_gi_flags": "patch", "set_shader": "patch"}))
_MAP.update(_entries("prefab", {
    "create": "create", "instantiate": "instantiate", "instantiate_batch": "instantiate",
    "apply": "apply", "apply_overrides": "apply", "revert_overrides": "revert", "unpack": "unpack",
    "create_variant": "create_variant", "get_overrides": "get_overrides", "find_instances": "find_instances",
    "get_info": "get_info", "get_hierarchy": "get_hierarchy", "list_components": "list_components",
    "get_serialized_properties": "get_serialized"}))
_MAP.update(_entries("asset", {
    "create_folder": "create_folder", "create_folder_batch": "create_folder", "delete": "delete",
    "duplicate": "copy", "find": "find", "get_info": "get_info", "get_labels": "get_labels",
    "move": "move", "move_batch": "move", "refresh": "refresh", "set_labels": "labels"}))
_MAP.update(_entries("editor", {
    "get_changes": "change_journal", "get_layers": "layers", "get_state": "get_state",
    "get_tags": "tags", "stop": "stop"}))
_MAP.update(_entries("light", {
    "create": "create", "get_info": "get_info", "set_enabled": "toggle", "set_enabled_batch": "toggle",
    "set_properties": "configure", "set_properties_batch": "configure"}))
_MAP.update(_entries("physics", {
    "create_material": "material", "get_gravity": "get_gravity", "get_layer_collision": "get_layer_collision",
    "set_gravity": "gravity", "set_layer_collision": "layer_collision", "set_material": "material"}))
_MAP.update(_entries("project", {
    "add_layer": "add_layer", "add_tag": "add_tag", "get_layers": "layers", "get_render_pipeline": "render_pipeline"}))
_MAP.update(_entries("scene", {
    "create": "create", "get_info": "get_info", "get_loaded": "list", "load": "load", "save": "save",
    "set_active": "set_active"}))
_MAP.update(_entries("script", {
    "create": "create", "create_batch": "create", "delete": "delete", "get_compile_feedback": "analyze",
    "list": "list", "move": "move", "read": "read", "rename": "rename", "replace": "replace"}))
_MAP.update(_entries("ui", {
    "add_layout_element": "add_layout", "create_batch": "create", "create_button": "create",
    "create_canvas": "create", "create_image": "create", "create_panel": "create", "create_text": "create",
    "layout_children": "set_layout", "set_rect_transform": "configure", "set_rect_transform_batch": "configure",
    "set_text": "configure"}))
_MAP.update({
    "batch_query_assets": ("batch_job", "query_assets"),
    "batch_query_gameobjects": ("batch_job", "query_objects"),
    "cleaner_get_dependency_tree": ("project_validate", "dependency_tree"),
    "debug_check_compilation": ("debug", "compile_check"),
    "editor_run_scenario": ("play_scenario", "run"),
    "event_add_listener": ("unity_event", "add"),
    "event_get_listeners": ("unity_event", "list"),
    "model_get_mesh_info": ("asset_import", "mesh_info"),
    "scene_materials": ("scene_query", "materials"),
    "script_analyze": ("scene_query", "script_analyze"),
    "scriptableobject_create": ("scriptable_object", "create"),
    "scriptableobject_get_serialized_properties": ("scriptable_object", "get"),
    "scriptableobject_list_types": ("scriptable_object", "find"),
    "scriptableobject_set": ("scriptable_object", "set"),
    "scriptableobject_set_batch": ("scriptable_object", "set"),
    "scriptableobject_set_serialized_property": ("scriptable_object", "set_serialized"),
})

_ACTION_ARGS = {
    "component_copy_exact": {"exact": True},
    "component_get_serialized_properties": {"serialized": True},
    "component_set_serialized_property": {"serialized": True},
    "physics_create_material": {"mode": "create"},
    "physics_set_gravity": {"mode": "set"},
    "physics_set_layer_collision": {"mode": "set"},
    "physics_set_material": {"mode": "set"},
    "scriptableobject_get_serialized_properties": {"serialized": True},
    "scriptableobject_list_types": {"listTypes": True},
    "ui_add_layout_element": {"kind": "layout_element"},
    "ui_create_button": {"type": "button"},
    "ui_create_canvas": {"type": "canvas"},
    "ui_create_image": {"type": "image"},
    "ui_create_panel": {"type": "panel"},
    "ui_create_text": {"type": "text"},
}

_PREFAB_OPS = {
    "prefab_add_component": "add_component", "prefab_remove_component": "remove_component",
    "prefab_set_component_enabled": "set_component_enabled",
    "prefab_set_serialized_property": "set_serialized_property",
    "prefab_create_gameobject": "create_gameobject", "prefab_delete_gameobject": "delete_gameobject",
    "prefab_duplicate_gameobject": "duplicate_gameobject", "prefab_rename_gameobject": "rename_gameobject",
    "prefab_set_transform": "set_transform", "prefab_set_parent": "set_parent",
    "prefab_set_active": "set_active", "prefab_set_sibling_index": "set_sibling_index",
}
for _name in _PREFAB_OPS:
    _MAP[_name] = ("prefab_edit", None)
    _MAP[_name + "_batch"] = ("prefab_edit", None)
_MAP["prefab_edit_batch"] = ("prefab_edit", None)
_MAP["prefab_set_property"] = ("prefab_edit", None)

_OP_FIELDS = {
    "add_component": {"componentType", "gameObjectPath"},
    "remove_component": {"componentType", "gameObjectPath", "componentIndex"},
    "set_component_enabled": {"componentType", "enabled", "gameObjectPath", "componentIndex"},
    "set_serialized_property": {"componentType", "propertyPath", "gameObjectPath", "componentIndex", "value",
                                "assetPath", "referenceGameObjectPath", "referenceComponentType",
                                "referenceComponentIndex", "clearReference"},
    "create_gameobject": {"name", "parentPath", "rectTransform"},
    "delete_gameobject": {"gameObjectPath"},
    "duplicate_gameobject": {"gameObjectPath", "newName"},
    "rename_gameobject": {"gameObjectPath", "newName"},
    "set_transform": {"gameObjectPath", "posX", "posY", "posZ", "rotX", "rotY", "rotZ", "scaleX", "scaleY",
                      "scaleZ", "anchoredPosX", "anchoredPosY", "anchorMinX", "anchorMinY", "anchorMaxX",
                      "anchorMaxY", "pivotX", "pivotY", "sizeDeltaX", "sizeDeltaY"},
    "set_parent": {"gameObjectPath", "parentPath", "worldPositionStays"},
    "set_active": {"gameObjectPath", "active"},
    "set_sibling_index": {"gameObjectPath", "index"},
}
_LOCATORS = {"name", "instanceId", "entityId", "path"}


def _array(value, label):
    try:
        result = json.loads(value) if isinstance(value, str) else copy.deepcopy(value)
    except (ValueError, TypeError) as exc:
        raise CompatibilityError("%s must be a JSON array: %s" % (label, exc)) from exc
    if not isinstance(result, list) or any(not isinstance(item, dict) for item in result):
        raise CompatibilityError("%s must be an array of objects" % label)
    return result


def _only(args, allowed, label):
    unknown = set(args) - set(allowed)
    if unknown:
        raise CompatibilityError("%s cannot safely translate parameters: %s" % (label, ", ".join(sorted(unknown))))


def _prefab_op(name, args):
    op = _PREFAB_OPS.get(name)
    if not op:
        raise CompatibilityError("unsupported prefab edit operation %s" % name)
    _only(args, _OP_FIELDS[op], name)
    return dict({"op": op}, **copy.deepcopy(args))


def _prefab_args(name, args):
    if name == "prefab_set_property":
        _only(args, {"prefabPath", "componentType", "propertyName", "value", "assetReferencePath", "gameObjectName"}, name)
        # The two original cases address a concrete component on the root. Legacy
        # descendant-name search and assignable-type resolution have different semantics.
        component, member = args.get("componentType"), args.get("propertyName")
        asset = args.get("assetReferencePath")
        rigidbody_mass = component in ("Rigidbody", "UnityEngine.Rigidbody") and member == "mass" and not asset
        loot_table = component == "Loot" and member == "table" and bool(asset)
        if args.get("gameObjectName") or not (rigidbody_mass or loot_table):
            raise CompatibilityError("prefab_set_property child/type resolution has no equivalent for this fixture")
        op = {"op": "set_serialized_property", "componentType": component, "propertyPath": member}
        op.update({"assetPath": asset} if loot_table else {"value": args.get("value")})
        return {"prefabPath": args.get("prefabPath"), "ops": [op]}, "legacy_property"
    if name == "prefab_edit_batch":
        _only(args, {"prefabPath", "steps"}, name)
        ops = []
        for step in _array(args.get("steps"), "steps"):
            _only(step, {"skill", "args"}, "prefab edit step")
            if not isinstance(step.get("args"), dict):
                raise CompatibilityError("prefab edit step args must be an object")
            ops.append(_prefab_op(step.get("skill"), step["args"]))
        return {"prefabPath": args.get("prefabPath"), "ops": ops}, "prefab_steps"
    if name.endswith("_batch"):
        _only(args, {"items"}, name)
        op_name = name[:-6]
        items = []
        for item in _array(args.get("items"), "items"):
            path = item.pop("prefabPath", None)
            if not path:
                raise CompatibilityError("prefab batch item requires prefabPath")
            items.append({"prefabPath": path, "ops": [_prefab_op(op_name, item)]})
        return {"items": items}, "prefab_batch"
    body = copy.deepcopy(args)
    path = body.pop("prefabPath", None)
    return {"prefabPath": path, "ops": [_prefab_op(name, body)]}, "prefab_single"


def _material_args(name, args):
    body = copy.deepcopy(args)
    if name in ("material_set_color", "material_set_colors_batch"):
        if name.endswith("_batch"):
            _only(body, {"items", "propertyName"}, name)
            default_prop = body.get("propertyName")
            items = []
            for item in _array(body.get("items"), "items"):
                _only(item, _LOCATORS | {"r", "g", "b", "a", "propertyName"}, name)
                color = {channel: item.pop(channel, 1) for channel in ("r", "g", "b", "a")}
                prop = item.pop("propertyName", None) or default_prop
                if prop is not None:
                    color["propertyName"] = prop
                item["color"] = color
                items.append(item)
            return {"items": items}
        _only(body, _LOCATORS | {"r", "g", "b", "a", "intensity", "propertyName"}, name)
        color = {channel: body.pop(channel, 1) for channel in ("r", "g", "b", "a")}
        for key in ("intensity", "propertyName"):
            if key in body:
                color[key] = body.pop(key)
        body["color"] = color
    elif name == "material_set_emission":
        _only(body, _LOCATORS | {"r", "g", "b", "intensity", "enableEmission"}, name)
        emission = {channel: body.pop(channel, 1) for channel in ("r", "g", "b")}
        for key in ("intensity", "enableEmission"):
            if key in body:
                emission[key] = body.pop(key)
        body["emission"] = emission
    elif name == "material_set_gi_flags":
        _only(body, _LOCATORS | {"flags"}, name)
        body["giFlags"] = body.pop("flags", None)
    elif name == "material_set_shader":
        _only(body, _LOCATORS | {"shaderName"}, name)
        body["shader"] = body.pop("shaderName", None)
    return body


def _candidate_args(name, args, action):
    if name.startswith("prefab_") and name in _MAP and _MAP[name][0] == "prefab_edit":
        return _prefab_args(name, args)
    body = _material_args(name, args) if name.startswith("material_set_") else copy.deepcopy(args)
    body.update(_ACTION_ARGS.get(name, {}))
    if name == "component_set_serialized_property_batch":
        items = _array(body.get("items"), "items")
        for item in items:
            item["serialized"] = True
        body["items"] = items
    if "action" in body:
        raise CompatibilityError("legacy request unexpectedly already contains action")
    body["action"] = action
    return body, None


def _load_group(client, target):
    loaded = getattr(client, "_compat_groups", None)
    if loaded is None:
        loaded = client._compat_groups = set()
    if target in loaded:
        return
    names = [target] + sorted(name for name, (group, _action) in _MAP.items() if group == target)
    payload = client.get("/skills/schema", {"names": ",".join(names), "wire": "v2"})
    result = payload.get("result", payload)
    entries = result.get("skills") or []
    for entry in entries:
        if isinstance(entry, dict) and isinstance(entry.get("name"), str):
            client._schema[entry["name"]] = entry
    if not any(name in client._schema for name in names):
        raise CompatibilityError("schema probe returned no %s skills" % target)
    loaded.add(target)


def prepare(client, skill, args):
    """Return (skill, args, result_kind) for runner-owned requests only."""
    if skill not in _MAP:
        return skill, copy.deepcopy(args), None
    target, action = _MAP[skill]
    _load_group(client, target)
    if skill in client._schema:
        return skill, copy.deepcopy(args), None
    meta = client._schema.get(target)
    if not isinstance(meta, dict):
        raise CompatibilityError("neither %s nor %s is present in the editor schema" % (skill, target))
    if action is not None and action not in (meta.get("actions") or {}):
        raise CompatibilityError("%s schema has no %s action required for %s" % (target, action, skill))
    if action is None:
        params = meta.get("params") or meta.get("parameters") or {}
        names = set(params) if isinstance(params, dict) else {p.get("name") for p in params if isinstance(p, dict)}
        if not {"ops", "items"}.issubset(names):
            raise CompatibilityError("prefab_edit schema does not expose ops and items")
    body, result_kind = _candidate_args(skill, args, action)
    return target, body, result_kind


def steps(client, values):
    """Translate runner-owned batch/scenario steps without changing the supplied structure."""
    translated = []
    for step in values:
        step = copy.deepcopy(step)
        if not isinstance(step, dict) or not step.get("skill"):
            translated.append(step)
            continue
        name, args, kind = prepare(client, step["skill"], step.get("args") or {})
        if kind:
            raise CompatibilityError("prefab edit result reshaping is not supported inside batch/scenario steps")
        step["skill"], step["args"] = name, args
        translated.append(step)
    return translated


def restore_result(kind, result):
    """Keep the legacy fixture result shape where the new prefab API wraps an op."""
    if kind is None or not isinstance(result, dict):
        return result
    result = copy.deepcopy(result)
    if kind in ("prefab_single", "legacy_property"):
        rows = result.get("results")
        if not isinstance(rows, list) or len(rows) != 1 or not isinstance(rows[0], dict):
            raise CompatibilityError("prefab_edit returned no single-op result")
        row = rows[0]
        row["skill"] = "prefab_" + row.pop("op", "")
        if kind == "legacy_property":
            legacy = {"success": row.get("success"), "prefabPath": row.get("prefabPath"),
                      "gameObject": row.get("gameObject"), "component": (row.get("componentType") or "").rsplit(".", 1)[-1],
                      "property": row.get("propertyPath"), "valueSet": row.get("valueSet")}
            for key in ("valueRequested", "warnings"):
                if key in row:
                    legacy[key] = row[key]
            return legacy
        return row
    if kind == "prefab_steps":
        for row in result.get("results") or []:
            if isinstance(row, dict) and "op" in row:
                row["skill"] = "prefab_" + row.pop("op")
        result.pop("count", None)
    if kind == "prefab_batch":
        for group in result.get("results") or []:
            for row in group.get("results") or [] if isinstance(group, dict) else []:
                if isinstance(row, dict) and "op" in row:
                    row["skill"] = "prefab_" + row.pop("op")
    return result


# Producer:Betsy
