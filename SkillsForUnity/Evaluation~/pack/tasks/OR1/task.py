"""A native Frame Debugger capture identifies a shader outlier in a row of renderers."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import PublicTask


class OR1(PublicTask):
    id = "OR1"
    tier = "challenge"
    minutes = 18
    requires = {"pipeline": "URP", "mode": "bypass", "dedicated": True, "packages": []}

    def build(self, ctx):
        rack = c.make_object(ctx, "RenderRack")
        camera = c.make_camera(ctx, "RackCamera", z=-9)
        steady = ctx.asset("Steady.mat")
        outlier = ctx.asset("Outlier.mat")
        lit = "Universal Render Pipeline/Lit"
        unlit = "Universal Render Pipeline/Unlit"
        for name, asset, shader in (("Steady", steady, lit), ("Outlier", outlier, unlit)):
            ctx.c.write("material", action="create", name=name, shaderName=shader, savePath=asset)
        odd = ctx.rng.randrange(5)
        refs = []
        for i in range(5):
            name = "Tile_%02d" % (i + 1)
            ref = c.make_object(ctx, name, rack, primitiveType="Cube", x=(i - 2) * 1.2)
            ctx.c.write("material", action="assign", materialPath=outlier if i == odd else steady, **V.address(ref))
            refs.append({"ref": ref, "path": ctx.path("RenderRack", name)})
        return {"tiles": refs, "match": refs[odd], "camera": camera, "rack": rack, "shared": steady,
                "shader": lit, "otherShader": unlit}

    def snapshot(self, ctx):
        h = ctx.handles
        ids = [ctx.root, h["camera"], h["rack"]] + [row["ref"] for row in h["tiles"]]
        return {"data": {"objects": [[ref, V.go_state(ctx.probe, ref)] for ref in ids],
                         "assets": V.asset_inventory(ctx.project_path, ctx.A)}}

    def prompt_vars(self, ctx):
        return {"shared": ctx.handles["shared"]}

    def answer_schema(self):
        return c.answer_fields(shader="string", objectPath="string", beforeJob="string", afterJob="string")


TASK = OR1()

# Producer:Betsy
