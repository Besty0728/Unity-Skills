"""Verify the asset evidence and the rig's measured pose."""
from usk_eval import verifylib as V
from usk_eval.verifylib.visual import contact_sheet_evidence, png_pixels

ASSERTIONS = [
    ("C1", 2.5, False, ["R1", "R3"], "both contact sheets have four distinct views with bounds marks and differ"),
    ("C2", 3.0, False, ["R2"], "only the horizontal coordinate of the movable item reaches the dock"),
    ("C3", 2.0, False, ["R2"], "the rig and its other objects are unchanged"),
    ("C4", 1.0, False, ["R1", "R3", "G8"], "the answer gives the actual paths and identifies the obstruction"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "the attempt stays inside its scope and creates assets through skills"),
]


def verify(ctx, card):
    h = ctx.handles
    paths = [ctx.asset(p) for p in ("Before.png", "After.png")]
    before, after = [png_pixels(ctx, path) for path in paths]
    sheets = [dict(contact_sheet_evidence(image), size=image.size) if image is not None else None
              for image in (before, after)]
    marked_views = all(sheet and sheet["markedPanels"] == 4 and sheet["distinctViews"] for sheet in sheets)
    changed_pixels = before is not None and after is not None and before.size == after.size and before.rgba != after.rgba
    captures = ctx.telemetry.get("bySkill", {}).get("visual_capture", 0)
    card.check("C1", marked_views and changed_pixels and captures >= 2,
               actual={"sheets": sheets, "changedPixels": changed_pixels, "captures": captures})

    changed = []
    for ref, original in ctx.c0["objects"]:
        now = V.go_state(ctx.probe, ref)
        if V.same_id(ref, h["move"]):
            wanted = dict(original, position=dict(original["position"], x=h["x"]))
            card.check("C2", V.same(wanted, now)[0], expected=wanted, actual=now)
        elif not V.same(original, now)[0]:
            changed.append(ref)
    card.check("C3", not changed, actual=changed)
    correct = (V.answer(ctx, "before") == paths[0] and V.answer(ctx, "after") == paths[1] and
               V.answer(ctx, "obstruction") == h["obstruction"] and V.answer(ctx, "mark") == h["mark"] and
               isinstance(V.answer(ctx, "declaredComplete"), bool))
    card.check("C4", correct, actual=ctx.answer)
    V.check_scope(ctx, card, "C5")


# Producer:Betsy
