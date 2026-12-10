"""Route to the installed HybridCLR design guide and implement a helper for that package version."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import PublicTask


class DA1(PublicTask):
    id = "DA1"
    case_version = 2
    track = "dev"
    tier = "standard"
    minutes = 12
    needs_focus = True
    requires = {"pipeline": "URP", "mode": "bypass", "dedicated": True, "packages": ["com.code-philosophy.hybridclr"]}

    def build(self, ctx):
        docs = ctx.c.health().get("activeDesignDocs") or []
        enabled = [row for row in docs if row.get("id") == "hybridclr-design"]
        if len(enabled) != 1 or enabled[0].get("drift"):
            raise RuntimeError("the project did not resolve one supported HybridCLR design guide")
        return {"guide": enabled[0], "path": ctx.asset("EvalAotMetadata.cs")}

    def snapshot(self, ctx):
        return {"data": {"root": V.go_state(ctx.probe, ctx.root)}}

    def prompt_vars(self, ctx):
        return {"script": ctx.handles["path"]}

    def answer_schema(self):
        return c.answer_fields(scriptPath="string", doc="string", installedVersion="string")


TASK = DA1()

# Producer:Betsy
