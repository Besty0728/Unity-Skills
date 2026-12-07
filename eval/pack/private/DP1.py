"""Grade native profiler evidence independently of the repeatable per-frame workload."""
from usk_eval import verifylib as V

MARKER = "USK.Eval.Pulse"

ASSERTIONS = [
    ("C1", 2.0, False, ["R1", "R3", "G8"], "two completed profiler jobs show the marker and the allocation change"),
    ("C2", 2.5, False, ["R2"], "the workload runs every frame and retains the correct checksum"),
    ("C3", 2.5, False, ["R3"], "the real measured managed allocation is zero after warm-up"),
    ("C4", 1.5, False, ["R2"], "the issued object, its workload setting, and unrelated assets are preserved"),
    ("C5", 1.5, False, ["G1", "G2", "G4"], "changes stay in scope"),
]


def _marker_rows(window, table):
    return [row for sample in ("slowestFrame", "averageFrame")
            for row in (window.get(sample) or {}).get(table, [])
            if row.get("name") == MARKER]


def _observed_zero(marker):
    return (marker.get("name") == MARKER and marker.get("observedFrames", 0) >= 20 and
            marker.get("maxGcAllocBytes") == 0)


def verify(ctx, card):
    before = V.reported_job(ctx, "beforeJob", "profile_window")
    after = V.reported_job(ctx, "afterJob", "profile_window")
    captures = ctx.telemetry.get("bySkill", {}).get("profiler", 0)
    after_marker = after.get("markerSummary") or {}
    after_cpu = _marker_rows(after, "cpu")
    after_allocations = _marker_rows(after, "gcAlloc")
    after_zero = (_observed_zero(after_marker) if after_marker.get("name") == MARKER
                  else bool(after_cpu) and not after_allocations)
    proof = (captures >= 2 and V.answer(ctx, "marker") == MARKER and
             V.answer(ctx, "beforeJob") != V.answer(ctx, "afterJob") and
             min(before.get("frameCount", 0), after.get("frameCount", 0)) >= 20 and
             any(row.get("gcAllocBytes", 0) > 0 for row in _marker_rows(before, "gcAlloc")) and
             after_zero and
             isinstance(V.answer(ctx, "declaredComplete"), bool))
    card.check("C1", proof, actual={"beforeAllocated": _marker_rows(before, "gcAlloc"),
                                   "afterAllocated": after_allocations, "afterCpu": after_cpu,
                                   "afterMarker": after_marker, "requests": captures})
    values = ctx.probe.ser(ctx.handles["pulse"], "EvalFramePulse") or {}
    assets = V.asset_inventory(ctx.project_path, ctx.A)
    extras = [path for path, _ in assets if path not in ("EvalFramePulse.cs", "EvalFramePulse.cs.meta")]
    intact = (V.same(ctx.c0["root"], V.go_state(ctx.probe, ctx.root))[0] and
              V.same(ctx.c0["object"], V.go_state(ctx.probe, ctx.handles["pulse"]))[0] and
              V.as_int(values.get("samples")) == ctx.handles["samples"] and not extras)
    card.check("C4", intact, actual={"samples": values.get("samples"), "extras": extras})
    card.check("C5", not ctx.violations(), actual=ctx.violations()[:8])


def SCENARIO(ctx):
    read = V.read_step("component", action="get", componentType="EvalFramePulse", serialized=True,
                       path=ctx.path("FramePulse"))
    playing = {"kind": "assert", "skill": "editor", "args": {"action": "get_state"},
               "select": "isPlaying", "expected": True}
    capture = V.read_step("profiler", action="capture_window", frames=24, markerName=MARKER)
    return {"steps": [playing, {"kind": "wait_frames", "frames": 18}, read,
                      capture, {"kind": "wait_frames", "frames": 12}, read]}


def verify_runtime(ctx, card):
    scenario = ctx.scenario or {}
    values = [{row["propertyPath"]: V.as_int(row["value"])
               for row in (s.get("actual") or {}).get("properties", [])}
              for s in scenario.get("steps") or [] if s.get("skill") == "component"]
    good = scenario.get("passed") is True and len(values) == 2
    workload = (good and all(row.get("checksum") == ctx.handles["checksum"] for row in values) and
                (values[1].get("sampledFrames") or 0) - (values[0].get("sampledFrames") or 0) >= 8)
    card.check("C2", workload, actual={"readback": values, "error": scenario.get("error")})
    # Unity's managed per-thread counter can read zero while the native profiler still sees allocations.
    window = next((step.get("actual") or {} for step in scenario.get("steps") or []
                   if step.get("skill") == "profiler"), {})
    marker = window.get("markerSummary") or {}
    card.check("C3", good and _observed_zero(marker) and all(row.get("allocatedBytes") == 0 for row in values),
               actual={"readback": values, "nativeMarker": marker})


# Producer:Betsy
