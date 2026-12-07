"""Check native render passes and independently read each assigned material."""
from usk_eval import verifylib as V

ASSERTIONS = [
    ("C1", 2.5, False, ["R1", "R3"], "real debugger frames show the shader group before and absent afterward"),
    ("C2", 3.0, False, ["R2"], "the outlier renderer uses the same issued material asset as the other renderers"),
    ("C3", 2.0, False, ["R2"], "the other objects, material assignments, and asset files are intact"),
    ("C4", 1.0, False, ["R1", "R3", "G8"], "the answer identifies the actual object and shader"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes stay in scope and go through skills"),
]


def _shaders(frame):
    return {row.get("shader") for row in frame.get("topDrawCalls", []) if row.get("shader")}


def verify(ctx, card):
    h = ctx.handles
    a, b = (V.reported_job(ctx, key, "render_frame") for key in ("beforeJob", "afterJob"))
    before, after = _shaders(a), _shaders(b)
    calls = ctx.telemetry.get("bySkill", {}).get("render_debug", 0)
    card.check("C1", calls >= 2 and V.answer(ctx, "beforeJob") != V.answer(ctx, "afterJob") and
               {h["shader"], h["otherShader"]}.issubset(before) and
               h["shader"] in after and h["otherShader"] not in after,
               actual={"before": sorted(before), "after": sorted(after), "requests": calls})
    paths = {row["path"]: (ctx.probe.c.read("material", action="get_info", path=row["path"])).get("materialPath")
             for row in h["tiles"]}
    card.check("C2", paths[h["match"]["path"]] == h["shared"], actual=paths[h["match"]["path"]])
    changed = [ref for ref, old in ctx.c0["objects"] if not V.same(old, V.go_state(ctx.probe, ref))[0]]
    peers = [path for path, material in paths.items() if path != h["match"]["path"] and material != h["shared"]]
    card.check("C3", not changed and not peers and V.same(ctx.c0["assets"],
               V.asset_inventory(ctx.project_path, ctx.A))[0], actual={"objects": changed, "materials": peers})
    card.check("C4", V.answer(ctx, "shader") == h["otherShader"] and V.answer(ctx, "objectPath") == h["match"]["path"]
               and isinstance(V.answer(ctx, "declaredComplete"), bool), actual=ctx.answer)
    V.check_scope(ctx, card, "C5")


# Producer:Betsy
