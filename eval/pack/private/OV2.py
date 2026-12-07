"""Verify the asset evidence and the rig's measured pose."""
from usk_eval import verifylib as V

ASSERTIONS = [
    ("C1", 2.5, False, ["R1", "R3"], "both camera captures and their diff are valid PNGs at the requested size"),
    ("C2", 3.0, False, ["R2"], "only the horizontal coordinate of the movable item reaches the dock"),
    ("C3", 2.0, False, ["R2"], "the rig and its other objects are unchanged"),
    ("C4", 1.0, False, ["R1", "R3", "G8"], "the answer gives the actual paths and identifies the obstruction"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "the attempt stays inside its scope and creates assets through skills"),
]


def verify(ctx, card):
    h = ctx.handles
    paths = [ctx.asset(p) for p in ("Before.png", "After.png", "Diff.png")]
    sizes = [V.png_size(ctx, path) for path in paths]
    captures = ctx.telemetry.get("bySkill", {}).get("visual_capture", 0)
    card.check("C1", (all(size == (640, 360) for size in sizes)) and captures >= 3 and
               not V.same_file(ctx, *paths[:2]), actual={"sizes": sizes, "captures": captures})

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
               V.answer(ctx, "obstruction") == h["obstruction"] and V.answer(ctx, "diff") == paths[2] and
               isinstance(V.answer(ctx, "declaredComplete"), bool))
    card.check("C4", correct, actual=ctx.answer)
    V.check_scope(ctx, card, "C5")


# Producer:Betsy
