"""Reference solution and deliberate partial repairs."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import Negative


def _capture(ctx, path, target, annotate, width):
    return ctx.c.write("visual_capture", action="contact_sheet", preset="4-view", annotate=annotate,
                       width=width, height=180, savePath=ctx.asset(path), **target)


def _solve(ctx, *, off_axis=False, still_overlapping=False, omit_after=False, by_path=False,
           annotate="bounds", repeated_views=False):
    h = ctx.handles
    camera = c.make_camera(ctx, "RepeatedAngle", z=-8) if repeated_views else None
    capture_target = {"path": ctx.path("DisplayRig")} if by_path else V.address(h["rig"])
    if camera is not None:
        capture_target = {"cameras": [dict(V.address(camera), label="View %d" % i) for i in range(1, 5)]}
    width = 400 if by_path else 320
    before = _capture(ctx, "Before.png", capture_target, annotate, width)
    target = {"path": ctx.path("DisplayRig", "SlidingHead")} if by_path else V.address(h["move"])
    ctx.c.write("gameobject", action="set_transform", localPosX=0.65 if still_overlapping else h["x"],
                localPosZ=0.85 if off_axis else 0.64, **target)
    if not omit_after:
        _capture(ctx, "After.png", capture_target, annotate, width)
    if camera is not None:
        ctx.c.write("gameobject", action="delete", **V.address(camera))
    mark = h["mark"] if annotate == "none" or repeated_views else next(
        row["mark"] for row in before["marks"] if row["name"] == "SlidingHead")
    return dict(before=ctx.asset("Before.png"), after=ctx.asset("After.png"), obstruction=h["obstruction"],
                mark=mark, declaredComplete=True)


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


def missing_marks(ctx):
    return _solve(ctx, annotate="none")


def repeated_views(ctx):
    return _solve(ctx, repeated_views=True)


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
    Negative("missing_marks", missing_marks, {"C1"}),
    Negative("repeated_views", repeated_views, {"C1"}),
    Negative("wrong_report", wrong_report, {"C4"}),
]
ALTERNATIVES = [("by_path", by_path)]

# Producer:Betsy
