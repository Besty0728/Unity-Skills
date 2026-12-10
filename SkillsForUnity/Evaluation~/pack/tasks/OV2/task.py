"""Repair an occluded indicator in a camera view and document the changed pixels."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import PublicTask


class OV2(PublicTask):
    id = "OV2"
    case_version = 2
    tier = "standard"
    minutes = 12
    requires = {"pipeline": "URP", "mode": "bypass", "dedicated": True, "packages": []}

    def build(self, ctx):
        rig = c.make_object(ctx, "DisplayRig")
        x = ctx.rng.choice((2.0, 2.25, 2.5))
        fixed = c.make_object(ctx, "ForegroundPanel", rig, primitiveType="Cube", scaleX=1.5, scaleY=1.65)
        moving = c.make_object(ctx, "StatusTile", rig, primitiveType="Cube", x=0.28, z=0.64,
                               scaleX=0.95, scaleY=0.7, scaleZ=0.65)
        marker = c.make_object(ctx, "RightAnchor", rig, primitiveType="Sphere", x=x, y=-1.0, z=0.64,
                               scaleX=0.32, scaleY=0.32, scaleZ=0.32)
        c.make_camera(ctx, "ReviewCamera", z=-8)
        return {"rig": rig, "move": moving, "fixed": fixed, "marker": marker, "x": x,
                "obstruction": "ForegroundPanel"}

    def snapshot(self, ctx):
        root = V.go_state(ctx.probe, ctx.root)
        refs = root["children"] + [ctx.root, ctx.handles["move"], ctx.handles["fixed"], ctx.handles["marker"]]
        return {"data": {"objects": [[ref, V.go_state(ctx.probe, ref)] for ref in dict.fromkeys(refs)]}}

    def prompt_vars(self, ctx):
        result = dict(rig=ctx.path("DisplayRig"), move=ctx.path("DisplayRig", "StatusTile"),
                      marker=ctx.path("DisplayRig", "RightAnchor"), before=ctx.asset("Before.png"),
                      after=ctx.asset("After.png"))
        result.update(camera=ctx.path("ReviewCamera"), diff=ctx.asset("Diff.png"))
        return result

    def answer_schema(self):
        return c.answer_fields(before="string", after="string", obstruction="string", diff="string")


TASK = OV2()

# Producer:Betsy
