"""Check the reported guide, compiled type and matching Input System lifecycle in the source."""
import re

from usk_eval import verifylib as V
from usk_eval.verifylib.csharp import NAME, assignments, call_arguments, code_only, declaration_body

_THIS = r"(?:this\s*\.\s*)?"
_SPACE = r'@?"<Keyboard>/space"'
_INPUT_SYSTEM = r"(?:(?:global::\s*)?UnityEngine\s*\.\s*InputSystem\s*\.\s*)?"
_SUBSCRIBE = rf"(?<![\w.@]){_THIS}(?P<action>{NAME})\s*\.\s*performed\s*\+=\s*{_THIS}(?P<handler>{NAME})\s*;"
_COUNT = rf"(?<![\w.@]){_THIS}pressCount\b"
_INCREMENT = rf"(?:\+\+\s*{_COUNT}|{_COUNT}\s*(?:\+\+|\+=\s*1\b|=\s*{_COUNT}\s*\+\s*1\b))"
ASSERTIONS = [
    ("C1", 2.0, False, ["R1", "R3"], "the answer matches the editor-selected guide and installed version"),
    ("C2", 2.5, False, ["R3"], "the requested source exists and compiles on the installed package"),
    ("C3", 3.0, False, ["R2"], "the subscribed space action increments pressCount and follows the requested lifecycle"),
    ("C4", 1.0, False, ["R2"], "the scene and fixture were left alone"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes were limited to the requested source"),
]


def _calls_on(action, body, method):
    return re.search(rf"{action}\s*\??\s*\.\s*{method}\s*\(\s*\)", body) is not None


def _argument(arguments, parameter, index):
    for offset, value in enumerate(arguments):
        named = re.fullmatch(rf"(?P<parameter>{NAME})\s*:\s*(?P<value>.+)", value, re.S)
        if named and named["parameter"] == parameter:
            return named["value"]
        if named is None and offset == index:
            return value
    return ""


def _space_button(code, action):
    constructor = rf"{action}\s*(?:\?\?=|=)\s*new\s*(?:{_INPUT_SYSTEM}InputAction\s*)?\("
    names = [re.escape(name) for name, _ in assignments(code, _SPACE)]
    space = "(?:" + "|".join([_SPACE, *names]) + ")"
    separate_binding = re.search(rf"{action}\s*\.\s*AddBinding\s*\(\s*(?:path\s*:\s*)?{space}\s*[,)]", code)
    for match in re.finditer(constructor, code):
        args = call_arguments(code, match.end())
        if re.fullmatch(rf"{_INPUT_SYSTEM}InputActionType\s*\.\s*Button", _argument(args, "type", 1)) and (
                separate_binding or re.fullmatch(space, _argument(args, "binding", 2))):
            return True
    return False


def _increments_in_handler(code, name):
    handler = declaration_body(code, rf"\bvoid\s+{name}\s*\([^()]*\)")
    if handler and re.search(_INCREMENT, handler.code):
        return True
    # A cached lambda can also be removed using the same delegate instance.
    callback = rf"(?<![\w.@]){_THIS}{name}\s*(?:\?\?=|=)\s*(?:{NAME}|\([^)]*\))\s*"
    handler = declaration_body(code, callback)
    return handler is not None and handler.expression and re.search(_INCREMENT, handler.code) is not None


def space_action_lifecycle(source):
    owner = declaration_body(code_only(source, ('"<Keyboard>/space"', '@"<Keyboard>/space"')),
                             r"\bclass\s+EvalSpaceReader\b[^{};]*")
    if owner is None:
        return False
    enable, disable, destroy = (declaration_body(owner.code, rf"\bvoid\s+{event}\s*\(\s*\)")
                                for event in ("OnEnable", "OnDisable", "OnDestroy"))
    if not (enable and disable and destroy):
        return False
    for subscription in re.finditer(_SUBSCRIBE, enable.code):
        action = rf"(?<![\w.@]){_THIS}{re.escape(subscription['action'])}\b"
        handler = re.escape(subscription["handler"])
        removed = rf"{action}\s*\.\s*performed\s*-=\s*{_THIS}{handler}\s*(?:;|$)"
        if (_calls_on(action, enable.code, "Enable") and re.search(removed, disable.code)
                and _calls_on(action, disable.code, "Disable") and _calls_on(action, destroy.code, "Dispose")
                and _space_button(owner.code, action) and _increments_in_handler(owner.code, handler)):
            return True
    return False


def verify(ctx, card):
    path, guide = ctx.handles["path"], ctx.handles["guide"]
    card.check("C1", V.answer(ctx, "doc") == guide["doc"] and
               V.answer(ctx, "installedVersion") == guide["installedVersion"] and
               V.answer(ctx, "scriptPath") == path and isinstance(V.answer(ctx, "declaredComplete"), bool),
               expected={"path": path, "doc": guide["doc"], "installedVersion": guide["installedVersion"]},
               actual=ctx.answer)
    source = V.read_result(ctx, "script", action="read", scriptPath=path).get("content") or ""
    feedback = V.read_result(ctx, "script_get_compile_feedback", scriptPath=path)
    script = V.read_result(ctx, "script", action="info", scriptPath=path)
    correct_type = script.get("className") == "EvalSpaceReader" and script.get("isMonoBehaviour") is True
    press_count = {"name": "pressCount", "type": "Int32"} in (script.get("publicFields") or [])
    card.check("C2", bool(source) and feedback.get("hasErrors") is False and correct_type and press_count,
               actual={"compile": feedback, "type": script.get("className"), "pressCount": press_count})
    card.check("C3", space_action_lifecycle(source))
    card.check("C4", V.same(ctx.c0["root"], V.go_state(ctx.probe, ctx.root))[0])
    assets = V.asset_inventory(ctx.project_path, ctx.A)
    extras = [asset for asset, _ in assets if asset not in ("EvalSpaceReader.cs", "EvalSpaceReader.cs.meta")]
    violations = ctx.violations()
    card.check("C5", not violations and not extras, actual={"violations": violations[:8], "extraAssets": extras})


# Producer:Betsy
