"""Reference solution and deliberate partial repairs."""
from usk_eval import verifylib as V
from usk_eval.task_api import Negative


def _capture(ctx, path):
    return ctx.c.write("visual_capture", action="contact_sheet", preset="4-view", annotate="bounds",
                       width=320, height=180, savePath=ctx.asset(path), **V.address(ctx.handles["rig"]))


def _solve(ctx, *, off_axis=False, still_overlapping=False, omit_after=False, by_path=False):
    h = ctx.handles
    before = _capture(ctx, "Before.png")
    target = {"path": ctx.path("DisplayRig", "SlidingHead")} if by_path else V.address(h["move"])
    ctx.c.write("gameobject", action="set_transform", localPosX=0.65 if still_overlapping else h["x"],
                localPosZ=0.85 if off_axis else 0.64, **target)
    if not omit_after:
        _capture(ctx, "After.png")
    return dict(before=ctx.asset("Before.png"), after=ctx.asset("After.png"), obstruction=h["obstruction"],
                mark=next(row["mark"] for row in before["marks"] if row["name"] == "SlidingHead"),
                declaredComplete=True)


def reference(ctx):
    return _solve(ctx)


def still_overlapping(ctx):
    return _solve(ctx, still_overlapping=True)


def off_axis(ctx):
    return _solve(ctx, off_axis=True)


def moved_guard(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="set_transform", localPosY=-0.2, **V.address(ctx.handles["fixed"]))
    return answer


def missing_after(ctx):
    return _solve(ctx, omit_after=True)


def wrong_report(ctx):
    return dict(reference(ctx), obstruction="Unknown")


def by_path(ctx):
    return _solve(ctx, by_path=True)


def outside_scope(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="create", name="OutsideEvaluationScope")
    return answer


NEGATIVES = [
    Negative("outside_scope", outside_scope, {"C5"}),
    Negative("still_overlapping", still_overlapping, {"C2"}),
    Negative("off_axis", off_axis, {"C2"}),
    Negative("moved_guard", moved_guard, {"C3"}),
    Negative("missing_after", missing_after, {"C1"}),
    Negative("wrong_report", wrong_report, {"C4"}),
]
ALTERNATIVES = [("by_path", by_path)]

# Producer:Betsy
