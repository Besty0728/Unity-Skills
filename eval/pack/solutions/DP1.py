"""Capture the hotspot, remove its allocation, and verify the repeated workload."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import Negative


def _capture(ctx, **params):
    play = ctx.c.write("editor", action="play")
    ctx.wait_job(play["jobId"])
    ctx.wait_idle()
    try:
        started = ctx.c.write("profiler", action="capture_window", frames=30, **params)
        c.job_result(ctx, started)
        return started["jobId"]
    finally:
        ctx.c.write("editor", action="stop")
        ctx.wait_idle()


def _solve(ctx, method="cache", *, wrong_work=False, only_one_capture=False):
    before = _capture(ctx)
    original = ctx.read("script", action="read", scriptPath=ctx.handles["script"])["content"]
    source = original
    if method == "cache":
        source = source.replace("    private void Update()",
                                "    private int[] buffer;\n\n    private void Update()")
        source = source.replace("var buffer = new int[samples];",
                                "if (buffer == null || buffer.Length != samples) buffer = new int[samples];")
    elif method == "scalar":
        source = source.replace("            var buffer = new int[samples];\n", "")
        source = source.replace("                buffer[i] = (i * 7) & 255;\n                total += buffer[i];",
                                "                total += (i * 7) & 255;")
    if wrong_work:
        source = source.replace("(i * 7) & 255", "(i * 7) & 127")
    if method != "unchanged" or wrong_work:
        c.write_script(ctx, ctx.handles["script"], source, original=original)
    after = before if only_one_capture else _capture(ctx, markerName=ctx.private.MARKER)
    return dict(marker=ctx.private.MARKER, beforeJob=before, afterJob=after, declaredComplete=True)


def reference(ctx):
    return _solve(ctx)


def keeps_allocating(ctx):
    return _solve(ctx, method="unchanged", only_one_capture=True)


def changes_output(ctx):
    return _solve(ctx, wrong_work=True)


def capture_before_only(ctx):
    return _solve(ctx, only_one_capture=True)


def incorrect_marker(ctx):
    return dict(reference(ctx), marker="Other.Marker")


def damages_scene(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="set_transform", posX=3, **V.address(ctx.handles["pulse"]))
    return answer


def scalar(ctx):
    return _solve(ctx, method="scalar")


def outside_scope(ctx):
    answer = reference(ctx)
    ctx.c.write("gameobject", action="create", name="OutsideEvaluationScope")
    return answer


NEGATIVES = [
    Negative("outside_scope", outside_scope, {"C5"}),
    Negative("keeps_allocating", keeps_allocating, {"C1", "C3"}),
    Negative("changes_output", changes_output, {"C2"}),
    Negative("capture_before_only", capture_before_only, {"C1"}),
    Negative("incorrect_marker", incorrect_marker, {"C1"}),
    Negative("damages_scene", damages_scene, {"C4"}),
]
ALTERNATIVES = [("scalar", scalar)]

# Producer:Betsy
