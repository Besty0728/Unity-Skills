"""Capture real draw groups, fix the assignment, and preserve all rendering assets."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import Negative


def _capture(ctx):
    play = ctx.c.write("editor", action="play")
    ctx.wait_job(play["jobId"])
    ctx.wait_idle()
    try:
        started = ctx.c.read("render_debug", action="inspect_frame")
        frame = c.job_result(ctx, started)
        return started["jobId"], frame
    finally:
        ctx.c.write("editor", action="stop")
        ctx.wait_idle()


def _solve(ctx, *, fix=True, repeat=True, by_path=False):
    h = ctx.handles
    before, _ = _capture(ctx)
    if fix:
        args = {"path": h["match"]["path"]} if by_path else V.address(h["match"]["ref"])
        ctx.c.write("material", action="assign", materialPath=h["shared"], **args)
    after, _ = _capture(ctx) if repeat else (before, None)
    return dict(beforeJob=before, afterJob=after, shader=h["otherShader"], objectPath=h["match"]["path"],
                declaredComplete=True)


def reference(ctx):
    return _solve(ctx)


def unresolved(ctx):
    return _solve(ctx, fix=False, repeat=False)


def no_second_frame(ctx):
    return _solve(ctx, repeat=False)


def moved_camera(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="set_transform", posY=0.35, **V.address(ctx.handles["camera"]))
    return answer


def wrong_shader(ctx):
    return dict(reference(ctx), shader="Universal Render Pipeline/Simple Lit")


def outside_scope(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="create", name="OutOfScopeRack")
    return answer


def by_path(ctx):
    return _solve(ctx, by_path=True)


NEGATIVES = [
    Negative("unresolved", unresolved, {"C1", "C2"}),
    Negative("no_second_frame", no_second_frame, {"C1"}),
    Negative("moved_camera", moved_camera, {"C3"}),
    Negative("wrong_shader", wrong_shader, {"C4"}),
    Negative("outside_scope", outside_scope, {"C5"}),
]
ALTERNATIVES = [("by_path", by_path)]

# Producer:Betsy
