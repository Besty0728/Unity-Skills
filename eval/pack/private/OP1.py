"""Grade the raycast flag and replay independent UI and Input System events."""
from usk_eval import verifylib as V

ASSERTIONS = [
    ("C1", 2.5, False, ["R1"], "only the overlay's raycast target is disabled"),
    ("C2", 3.5, False, ["R2"], "the click latches the dialog, then virtual keyboard input confirms it"),
    ("C3", 1.5, False, ["R1"], "the overlay, button, listener, and fixture source are preserved"),
    ("C4", 1.0, False, ["R3", "G8"], "the report names the blocker and gives the correct control and final state"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "the repair stays in scope and uses skills"),
]


def _bool(value):
    return str(value).lower() == "true"


def inspect_steps():
    return [
        {"kind": "assert", "skill": "editor", "args": {"action": "get_state"},
         "select": "isPlaying", "expected": True},
        {"kind": "wait_frames", "frames": 3},
        V.read_step("ui_runtime", action="inspect_live"),
    ]


def steps(ctx):
    signal = V.read_step("component", action="get", componentType="EvalConfirmation", serialized=True,
                         path=ctx.path("ConfirmationState"))
    return inspect_steps() + [
        {"kind": "ui_interact", "args": {"operation": "click", "path": ctx.path("ConfirmDialog", "ConfirmButton")}},
        signal,
        {"kind": "input", "args": {"device": "Keyboard", "control": ctx.handles["key"], "holdFrames": 3}},
        signal,
    ]


def SCENARIO(ctx):
    return {"steps": steps(ctx)}


def states(scenario):
    rows = []
    for step in scenario.get("steps") or []:
        if step.get("skill") == "component":
            properties = (step.get("actual") or {}).get("properties") or []
            values = {row["propertyPath"]: _bool(row["value"]) for row in properties}
            rows.append((values.get("clicked"), values.get("confirmed")))
    return rows


def verify(ctx, card):
    ref = ctx.handles["blocker"]
    button = ctx.handles["button"]
    current = ctx.probe.ser(ref, "Image") or {}
    raycast = current.get("m_RaycastTarget")
    card.check("C1", str(raycast).lower() == "false", actual=raycast)
    source = V.read_result(ctx, "script", action="read", scriptPath=ctx.handles["script"]).get("content")
    button_intact = (V.same(ctx.c0["button"], V.go_state(ctx.probe, button))[0] and
                     V.same(ctx.c0["buttonComponent"], ctx.probe.ser(button, "Button"))[0])
    intact = (button_intact and V.same(ctx.c0["rect"], ctx.probe.ser(ref, "RectTransform"))[0] and
              V.same(ctx.c0["overlay"], V.go_state(ctx.probe, ref))[0] and current.get("m_Color") == ctx.c0["color"]
              and source == ctx.c0["script"])
    card.check("C3", intact, actual={"color": current.get("m_Color"), "buttonUnchanged": button_intact,
                                     "sourceUnchanged": source == ctx.c0["script"]})
    card.check("C4", V.answer(ctx, "blockedBy") == ctx.path("ConfirmDialog", "Tint") and
               V.answer(ctx, "key") == ctx.handles["key"] and V.answer(ctx, "clicked") is True and
               V.answer(ctx, "confirmed") is True and isinstance(V.answer(ctx, "declaredComplete"), bool),
               actual=ctx.answer)
    V.check_scope(ctx, card, "C5")


def verify_runtime(ctx, card):
    scenario = ctx.scenario or {}
    reads = states(scenario)
    card.check("C2", scenario.get("passed") is True and reads == [(True, False), (True, True)],
               expected=[(True, False), (True, True)], actual={"reads": reads, "error": scenario.get("error")})


# Producer:Betsy
