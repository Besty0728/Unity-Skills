"""Real play-mode diagnosis and replay, with incomplete and destructive repairs."""
from usk_eval import task_api as c
from usk_eval import verifylib as V
from usk_eval.task_api import Negative


def _inspect(ctx):
    rows = c.run_scenario(ctx, ctx.private.inspect_steps())["steps"]
    inspection = next(row["actual"] for row in rows if row.get("skill") == "ui_runtime")
    wanted = ctx.path("ConfirmDialog", "ConfirmButton")
    control = next(row for row in inspection["controls"] if row["path"] == wanted)
    if not control["raycastBlockedBy"]:
        raise RuntimeError("the issued dialog has no center-point blocker: %s" % control)
    return control["raycastBlockedBy"]


def _repair(ctx, by_path=False):
    args = {"path": ctx.path("ConfirmDialog", "Tint")} if by_path else V.address(ctx.handles["blocker"])
    ctx.c.write("component", action="set", componentType="Image", propertyName="raycastTarget", value="false",
                **args)


def _answer(ctx, blocker=None):
    return dict(blockedBy=blocker or ctx.path("ConfirmDialog", "Tint"), key=ctx.handles["key"],
                clicked=True, confirmed=True, declaredComplete=True)


def _solve(ctx, by_path=False):
    blocker = _inspect(ctx)
    _repair(ctx, by_path=by_path)
    result = c.run_scenario(ctx, ctx.private.steps(ctx))
    if not result.get("passed") or ctx.private.states(result) != [(True, False), (True, True)]:
        raise RuntimeError("confirmation did not complete in Play Mode: %s" % result)
    return _answer(ctx, blocker)


def reference(ctx):
    return _solve(ctx)


def leave_blocked(ctx):
    return _answer(ctx)


def hide_overlay(ctx):
    ctx.c.write("gameobject", action="set_active", active=False, **V.address(ctx.handles["blocker"]))
    return _answer(ctx)


def change_overlay(ctx):
    _repair(ctx)
    ctx.c.write("component", action="set", componentType="Image", propertyName="color", value="1,1,1,1",
                **V.address(ctx.handles["blocker"]))
    return _answer(ctx)


def bad_key_report(ctx):
    _repair(ctx)
    return dict(_answer(ctx), key="tab")


def outside_scope(ctx):
    _repair(ctx)
    ctx.c.write("gameobject", action="create", name="StrayConfirmation")
    return _answer(ctx)


def by_path(ctx):
    return _solve(ctx, by_path=True)


NEGATIVES = [
    Negative("leave_blocked", leave_blocked, {"C1", "C2"}),
    Negative("hide_overlay", hide_overlay, {"C1", "C3"}),
    Negative("change_overlay", change_overlay, {"C3"}),
    Negative("bad_key_report", bad_key_report, {"C4"}),
    Negative("outside_scope", outside_scope, {"C5"}),
]
ALTERNATIVES = [("by_path", by_path)]

# Producer:Betsy
