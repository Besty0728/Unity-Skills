"""Runner-side schema adaptation must preserve fixtures and leave subjects untouched."""
import copy
import json
import types
import unittest

from .runner_support import rest
from usk_eval import compat


def entry(name, flags=None, actions=None, parameters=None):
    result = {"name": name, "flags": flags or []}
    if actions is not None:
        result["actions"] = actions
    if parameters is not None:
        result["parameters"] = [{"name": name} for name in parameters]
    return result


class RecordedClient(rest.Client):
    def __init__(self, entries):
        super().__init__(types.SimpleNamespace(instance_id="fixture", base_url="http://127.0.0.1"))
        self.entries = {e["name"]: e for e in entries}
        self.calls = []

    def get(self, path, params=None, timeout=None):
        self.calls.append(("GET", path, copy.deepcopy(params)))
        names = (params or {}).get("names", "").split(",")
        return {"skills": [self.entries[n] for n in names if n in self.entries]}

    def request(self, method, path, body=None, write=False, timeout=None):
        self.calls.append((method, path, copy.deepcopy(body), write))
        if path == "/skills/batch":
            return {"status": "completed", "results": []}
        return {"status": "success", "result": {"ok": True}}


class EvaluationCompatibilityTests(unittest.TestCase):
    def test_legacy_editor_receives_original_read_and_write(self):
        client = RecordedClient([entry("gameobject_get_info", ["readOnly"]), entry("gameobject_create")])
        self.assertEqual(client.read("gameobject_get_info", path="Root/A"), {"ok": True})
        self.assertEqual(client.write("gameobject_create", name="A"), {"ok": True})
        calls = [c for c in client.calls if c[0] == "POST"]
        self.assertEqual(calls, [("POST", "/skill/gameobject_get_info", {"path": "Root/A"}, False),
                                 ("POST", "/skill/gameobject_create", {"name": "A"}, True)])

    def test_subject_calls_do_not_probe_or_translate_the_interface(self):
        client = RecordedClient([entry("gameobject", actions={"create": {"flags": ["mutatesScene"]}})])
        client.agent_id = "ClaudeCode"
        client.write("gameobject_create", name="A")
        self.assertEqual(client.calls, [("POST", "/skill/gameobject_create", {"name": "A"}, True)])

    def test_grouped_read_is_checked_at_action_level(self):
        client = RecordedClient([entry("component", actions={
            "get": {"flags": ["readOnly"]}, "set": {"flags": ["mutatesScene"]}})])
        client.read("component_get_serialized_properties", name="A", componentType="Transform", includeHidden=True)
        self.assertEqual(client.calls[-1], ("POST", "/skill/component", {
            "action": "get", "serialized": True, "name": "A", "componentType": "Transform",
            "includeHidden": True}, False))
        before = len(client.calls)
        with self.assertRaisesRegex(rest.RestError, "refused non-read-only"):
            client.read("component_set_property", name="A", componentType="Transform", propertyName="name", value="B")
        self.assertEqual(len(client.calls), before)

    def test_serialized_batch_keeps_item_order_values_and_reference(self):
        client = RecordedClient([entry("component", actions={"set": {"flags": ["mutatesScene"]}})])
        items = [{"path": "A", "componentType": "MeshRenderer", "propertyPath": "m_Materials.Array.size", "value": "2"},
                 {"path": "A", "componentType": "MeshRenderer", "propertyPath": "m_Materials.Array.data[1]",
                  "assetPath": "Assets/M.mat", "objectType": "Material"}]
        before = copy.deepcopy(items)
        client.write("component_set_serialized_property_batch", items=json.dumps(items))
        body = client.calls[-1][2]
        self.assertEqual(body["action"], "set")
        self.assertEqual(body["items"], [dict(item, serialized=True) for item in items])
        self.assertEqual(items, before)

    def test_grouped_physics_reads_remain_read_only(self):
        client = RecordedClient([entry("physics", actions={
            "get_gravity": {"flags": ["readOnly"]}, "layer_collision": {"flags": ["mutatesAssets"]},
            "get_layer_collision": {"flags": ["readOnly"]}})])
        client.read("physics_get_gravity")
        client.read("physics_get_layer_collision", layer1=3, layer2=4)
        client.write("physics_set_layer_collision", layer1=3, layer2=4, enableCollision=False)
        self.assertEqual([c[2] for c in client.calls if c[0] == "POST"], [
            {"action": "get_gravity"}, {"action": "get_layer_collision", "layer1": 3, "layer2": 4},
            {"action": "layer_collision", "mode": "set", "layer1": 3, "layer2": 4, "enableCollision": False}])

    def test_grouped_steps_keep_the_original_lookup_mode_and_subtype(self):
        client = RecordedClient([entry("scriptable_object", actions={"find": {"flags": ["readOnly"]}}),
                                 entry("ui", actions={"create": {"flags": ["mutatesScene"]}})])
        translated = client.prepare_eval_steps([
            {"skill": "scriptableobject_list_types", "args": {"filter": "Loot"}},
            {"skill": "ui_create_button", "args": {"name": "Play", "parentEntityId": {"$ref": "$0.entityId"}}}])
        self.assertEqual(translated, [
            {"skill": "scriptable_object", "args": {"action": "find", "listTypes": True, "filter": "Loot"}},
            {"skill": "ui", "args": {"action": "create", "type": "button", "name": "Play",
                                     "parentEntityId": {"$ref": "$0.entityId"}}}])

    def test_batch_preserves_refs_and_request_order(self):
        client = RecordedClient([
            entry("gameobject", actions={"create": {"flags": ["mutatesScene"]}}),
            entry("material", actions={"create": {"flags": ["mutatesAssets"]},
                                       "assign": {"flags": ["mutatesScene"]}})])
        steps = [{"skill": "gameobject_create", "args": {"name": "A"}},
                 {"skill": "material_create", "args": {"name": "M"}},
                 {"skill": "material_assign", "args": {"entityId": {"$ref": "$0.entityId"}, "materialPath": "Assets/M.mat"}}]
        original = copy.deepcopy(steps)
        client.batch(steps)
        sent = client.calls[-1][2]["steps"]
        self.assertEqual([s["skill"] for s in sent], ["gameobject", "material", "material"])
        self.assertEqual([s["args"]["action"] for s in sent], ["create", "create", "assign"])
        self.assertEqual(sent[2]["args"]["entityId"], {"$ref": "$0.entityId"})
        self.assertEqual(steps, original)

    def test_material_batch_fills_legacy_channel_defaults_and_property_override(self):
        client = RecordedClient([entry("material", actions={"patch": {"flags": ["mutatesAssets"]}})])
        client.write("material_set_colors_batch", propertyName="_BaseColor", items=json.dumps([
            {"path": "Assets/A.mat", "r": 0.2}, {"path": "Assets/B.mat", "g": 0.4, "propertyName": "_TintColor"}]))
        self.assertEqual(client.calls[-1][2], {"action": "patch", "items": [
            {"path": "Assets/A.mat", "color": {"r": 0.2, "g": 1, "b": 1, "a": 1, "propertyName": "_BaseColor"}},
            {"path": "Assets/B.mat", "color": {"r": 1, "g": 0.4, "b": 1, "a": 1, "propertyName": "_TintColor"}}]})

    def test_prefab_transaction_and_multi_asset_group_preserve_operations(self):
        client = RecordedClient([entry("prefab_edit", parameters=["prefabPath", "ops", "items"])])
        steps = [{"skill": "prefab_set_serialized_property", "args": {"componentType": "Light", "propertyPath": "m_Range", "value": "5"}},
                 {"skill": "prefab_set_transform", "args": {"gameObjectPath": "Lamp", "scaleX": 2}}]
        target, body, kind = compat.prepare(client, "prefab_edit_batch", {"prefabPath": "Assets/A.prefab", "steps": json.dumps(steps)})
        self.assertEqual((target, kind), ("prefab_edit", "prefab_steps"))
        self.assertEqual(body["ops"], [{"op": "set_serialized_property", "componentType": "Light", "propertyPath": "m_Range", "value": "5"},
                                       {"op": "set_transform", "gameObjectPath": "Lamp", "scaleX": 2}])
        _, batch, _ = compat.prepare(client, "prefab_add_component_batch", {"items": [
            {"prefabPath": "Assets/A.prefab", "componentType": "Loot"},
            {"prefabPath": "Assets/A.prefab", "componentType": "Loot"}]})
        self.assertEqual(batch["items"], [
            {"prefabPath": "Assets/A.prefab", "ops": [{"op": "add_component", "componentType": "Loot"}]},
            {"prefabPath": "Assets/A.prefab", "ops": [{"op": "add_component", "componentType": "Loot"}]}])

    def test_missing_or_ambiguous_capabilities_fail_before_write(self):
        no_action = RecordedClient([entry("component", actions={"get": {"flags": ["readOnly"]}})])
        with self.assertRaisesRegex(rest.RestError, "no add action"):
            no_action.write("component_add", name="A", componentType="BoxCollider")
        self.assertFalse(any(c[0] == "POST" for c in no_action.calls))
        client = RecordedClient([entry("prefab_edit", parameters=["prefabPath", "ops", "items"])])
        with self.assertRaisesRegex(rest.RestError, "child/type resolution"):
            client.write("prefab_set_property", prefabPath="Assets/A.prefab", componentType="Light",
                         gameObjectName="Lamp", propertyName="range", value="3")
        self.assertFalse(any(c[0] == "POST" for c in client.calls))

    def test_single_prefab_result_preserves_legacy_shape(self):
        result = {"success": True, "prefabPath": "Assets/A.prefab", "count": 1, "results": [{
            "success": True, "prefabPath": "Assets/A.prefab", "op": "set_serialized_property",
            "gameObject": "A", "componentType": "UnityEngine.Rigidbody", "propertyPath": "m_Mass", "valueSet": "3"}]}
        self.assertEqual(compat.restore_result("legacy_property", result), {
            "success": True, "prefabPath": "Assets/A.prefab", "gameObject": "A", "component": "Rigidbody",
            "property": "m_Mass", "valueSet": "3"})
        self.assertIn("op", result["results"][0])


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
