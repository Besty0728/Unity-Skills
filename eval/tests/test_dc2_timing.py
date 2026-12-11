"""FPS-independence and timing regression tests for DC2 (door state machine).

Covers both FakeEditorDC2 end-to-end scorecards (C1-C8 + X1-X3) and a faithful RuntimeScenarioService timing model
(zero-frame and single-frame step dispatch plus Time.maximumDeltaTime frame hitches) across 15-1000 FPS and all
three seeded travelSeconds values (2.5, 3.0, 3.5 s).
"""
import os
import sys
import unittest

TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(os.path.dirname(TESTS_DIR))
RUNNER_DIR = os.path.join(REPO_ROOT, "SkillsForUnity", "Evaluation~")
for _path in (TESTS_DIR, RUNNER_DIR):
    if _path not in sys.path:
        sys.path.insert(0, _path)

from runner.fake_dc2 import FakeEditorDC2, MAX_DELTA, move_towards  # noqa: E402
from runner.pack_offline import load_modules                       # noqa: E402
from runner.test_pack_dev_dc import DevOffline                     # noqa: E402

FPS_MATRIX = (15, 30, 60, 120, 240, 1000)
GATE_REGIME_FPS = (45, 48, 50, 53)
NON_DIVISOR_FPS = (15.1, 29.7, 53.0, 60.1, 119.3, 241.0, 1007.0)
SEEDS_BY_TRAVEL = {2.5: 7001, 3.0: 3, 3.5: 10536}


def clocked(fps):
    return type("ClockedDC2_%s" % str(fps).replace(".", "_"), (FakeEditorDC2,), {"fps": float(fps)})


def simulate_runtime_scenario(private, fps, travel, actual_travel=None, variant=None, step_ticks=1, scale_ticks=1,
                              hitch_wait_indices=(), hitch_seconds=0.6):
    """Simulate RuntimeScenarioService Play Mode execution of DC2's private plan at `fps`.

    Unlike FakeEditorDC2 (which charges two frames per invoke and an extra frame per wait), RuntimeScenarioService
    invokes synchronous skills in one editor tick and measures wait_seconds against wall-clock time while Unity clamps
    each frame's Time.deltaTime to Time.maximumDeltaTime (1/3 s). `step_ticks=0` models sub-frame EditorApplication.update
    ticks where only waits and `scale_ticks` advance game frames.
    """
    dt = 1.0 / float(fps)
    t = 0.0
    time_scale = 1.0
    door = {
        "o": 0.0, "state": "Closed", "T": float(travel if actual_travel is None else actual_travel),
        "motions": [], "timer": None, "goal": None, "dir": 0, "a": 0.0, "at": 0.0,
    }
    sample = (0.0, 0.0, "Closed")

    def tick_frame(real=None):
        nonlocal t, sample
        real_dt = dt if real is None else float(real)
        scaled = min(real_dt, MAX_DELTA) * time_scale
        t += scaled
        duration = door["T"]
        if variant == "anchor":
            if door["dir"]:
                door["o"] = min(1.0, max(0.0, door["a"] + door["dir"] * (t - door["at"]) / duration))
                if door["dir"] > 0 and door["o"] >= 1.0:
                    door["state"], door["dir"] = "Open", 0
                elif door["dir"] < 0 and door["o"] <= 0.0:
                    door["state"], door["dir"] = "Closed", 0
        elif variant in ("leak", "double"):
            alive = []
            for goal in door["motions"]:
                door["o"] = move_towards(door["o"], goal, scaled / duration)
                if door["o"] == goal:
                    door["state"] = "Open" if goal >= 1.0 else "Closed"
                else:
                    alive.append(goal)
            door["motions"] = alive
        elif variant == "coroutine":
            if door["goal"] is not None:
                goal = door["goal"]
                door["o"] = move_towards(door["o"], goal, scaled / duration)
                if door["o"] == goal:
                    door["state"], door["goal"] = ("Open" if goal >= 1.0 else "Closed"), None
        elif variant == "snap":
            if door["timer"] is not None:
                door["timer"] -= scaled
                if door["timer"] <= 1e-12:
                    goal = door["goal"]
                    door["o"], door["state"], door["timer"] = goal, ("Open" if goal >= 1.0 else "Closed"), None
        else:
            if variant == "frame-step":
                step = 1.0 / (10000.0 * duration)
            elif variant == "unscaled":
                step = real_dt / duration
            else:
                step = scaled / duration
            if door["state"] == "Opening":
                door["o"] = door["o"] + step if variant == "no-clamp" else min(1.0, door["o"] + step)
                if door["o"] >= 1.0:
                    door["state"] = "Open"
            elif door["state"] == "Closing":
                door["o"] = door["o"] - step if variant == "no-clamp" else max(0.0, door["o"] - step)
                if door["o"] <= 0.0:
                    door["state"] = "Closed"
        sample = (t, door["o"], door["state"])
        return real_dt

    def invoke_door(method):
        opening = method == "Open"
        moving, goal = ("Opening", 1.0) if opening else ("Closing", 0.0)
        same = ("Opening", "Open") if opening else ("Closing", "Closed")
        if variant == "open-restarts" and opening:
            door["o"], door["state"] = 0.0, "Opening"
            return
        if variant == "double":
            if door["o"] == goal:
                door["state"] = "Open" if goal >= 1.0 else "Closed"
                return
            door["state"] = moving
            door["motions"].append(goal)
            return
        if door["state"] in same:
            return
        if variant == "restart-reverse" and door["state"] in ("Closing", "Opening"):
            door["o"] = 0.0 if opening else 1.0
        door["state"] = moving
        if variant == "anchor":
            door["a"], door["at"], door["dir"] = door["o"], t, (1 if opening else -1)
        elif variant == "leak":
            door["motions"].append(goal)
        elif variant == "coroutine":
            door["goal"] = goal
            step = min(dt, MAX_DELTA) * time_scale / door["T"]
            door["o"] = move_towards(door["o"], goal, step)
            if door["o"] == goal:
                door["state"], door["goal"] = ("Open" if goal >= 1.0 else "Closed"), None
        elif variant == "snap":
            door["goal"], door["timer"] = goal, door["T"]

    for _ in range(3):
        tick_frame()

    records = []
    wait_seconds_seen = 0
    for index, item in enumerate(private.plan(travel)):
        kind = item[0]
        if kind == "wait_frames":
            for _ in range(item[1]):
                tick_frame()
            records.append({"index": index, "kind": "wait_frames", "passed": True, "actual": None})
        elif kind == "wait_seconds":
            target = float(item[1])
            spent = 0.0
            if wait_seconds_seen in hitch_wait_indices:
                spent += tick_frame(hitch_seconds)
            while spent < target:
                spent += tick_frame()
            wait_seconds_seen += 1
            records.append({"index": index, "kind": "wait_seconds", "passed": True, "actual": None})
        elif kind == "scale":
            for _ in range(scale_ticks):
                tick_frame()
            time_scale = float(item[1])
            records.append({"index": index, "kind": "invoke", "passed": True, "actual": {}})
        elif kind == "call":
            for _ in range(step_ticks):
                tick_frame()
            invoke_door(item[1])
            records.append({"index": index, "kind": "invoke", "passed": True, "actual": {}})
        elif kind == "read":
            for _ in range(step_ticks):
                tick_frame()
            actual = {
                "properties": [
                    {"propertyPath": "sampleTime", "value": sample[0]},
                    {"propertyPath": "sampleOpenness", "value": sample[1]},
                    {"propertyPath": "sampleState", "value": sample[2]},
                    {"propertyPath": "sampleCount", "value": 1},
                ]
            }
            records.append({"index": index, "kind": "read", "passed": True, "actual": actual})
        else:
            for _ in range(step_ticks):
                tick_frame()
            records.append({"index": index, "kind": "assert", "passed": True, "actual": True})

    rows = private.grade(records, travel)
    failed = {row["group"] for row in rows if not row["ok"]}
    return failed, rows


class DC2TimingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.task, cls.private, cls.solutions = load_modules("DC2")
        for travel, seed in SEEDS_BY_TRAVEL.items():
            assert cls.private.travel_seconds(seed) == travel, (seed, travel)

    def _run_fake(self, fps, seed, solver):
        run = DevOffline(self, "DC2", clocked(fps), seed, tier="challenge", track="dev")
        return run.verify(run.solve(solver)), run

    def test_plan_pre_freeze_waits_exceed_code_default_and_resist_hitches(self):
        self.assertEqual(self.private.TOL, 0.03)
        self.assertEqual(self.private.FROZEN_TOL, 1e-6)
        self.assertEqual(self.private.CODE_DEFAULT, 0.5)
        for travel in SEEDS_BY_TRAVEL:
            items = self.private.plan(travel)
            self.assertLessEqual(len(items), 100)
            opened = items.index(("read", "opened-from-closed", "X1"))
            opening_on = items.index(("read", "opening-on", "X3"))
            waits = [item[1] for item in items[opened + 1:opening_on] if item[0] == "wait_seconds"]
            self.assertTrue(waits)
            self.assertGreater(sum(waits), self.private.CODE_DEFAULT)
            # Even if every pre-freeze wait finishes in one hitched frame clamped to Time.maximumDeltaTime (1/3 s),
            # guaranteed game time still exceeds CODE_DEFAULT (0.5 s).
            self.assertGreater(sum(min(duration, MAX_DELTA) for duration in waits), self.private.CODE_DEFAULT)

    def test_reference_and_alternatives_pass_across_fps_matrix(self):
        cases = [("reference", self.solutions.reference)] + list(self.solutions.ALTERNATIVES)
        for travel, seed in SEEDS_BY_TRAVEL.items():
            for fps in FPS_MATRIX:
                for name, fn in cases:
                    with self.subTest(model="fake", travel=travel, fps=fps, case=name):
                        card, _run = self._run_fake(fps, seed, fn)
                        self.assertTrue(card.strict, card.as_dict())
                for step_ticks in (0, 1):
                    for variant in (None, "coroutine", "anchor"):
                        with self.subTest(model="runtime", travel=travel, fps=fps, ticks=step_ticks, variant=variant):
                            failed, _rows = simulate_runtime_scenario(
                                self.private, fps, travel, variant=variant, step_ticks=step_ticks)
                            self.assertEqual(failed, set())

    def test_default_only_fails_only_c3_x1_x3_across_fps_matrix(self):
        for travel, seed in SEEDS_BY_TRAVEL.items():
            for fps in FPS_MATRIX + GATE_REGIME_FPS:
                with self.subTest(model="fake", travel=travel, fps=fps):
                    card, _run = self._run_fake(fps, seed, self.solutions.default_only)
                    self.assertEqual(set(card.failed()), {"C3", "X1", "X3"})
                for step_ticks in (0, 1):
                    for variant in (None, "coroutine", "anchor"):
                        with self.subTest(model="runtime", travel=travel, fps=fps, ticks=step_ticks, variant=variant):
                            failed, rows = simulate_runtime_scenario(
                                self.private, fps, travel, actual_travel=self.private.CODE_DEFAULT, variant=variant,
                                step_ticks=step_ticks, scale_ticks=1)
                            by_label = {row["label"]: row for row in rows}
                            self.assertEqual(failed, {"X1", "X3"}, by_label["freeze"])
                            self.assertGreaterEqual(by_label["opening-on"]["reading"]["o"], 1.0 - 1e-6)
                            for label in ("freeze", "frozen", "half-speed", "full-speed"):
                                self.assertTrue(by_label[label]["ok"], by_label[label])

    def test_default_only_resists_frame_hitches_clamped_by_maximum_delta_time(self):
        for travel in SEEDS_BY_TRAVEL:
            for fps in (48, 240, 1000):
                for hitch_wait_indices in ((1,), (2,), (1, 2)):
                    with self.subTest(travel=travel, fps=fps, hitch_wait_indices=hitch_wait_indices):
                        failed, rows = simulate_runtime_scenario(
                            self.private, fps, travel, actual_travel=self.private.CODE_DEFAULT, step_ticks=0,
                            scale_ticks=1, hitch_wait_indices=hitch_wait_indices, hitch_seconds=0.6)
                        self.assertEqual(failed, {"X1", "X3"}, [r for r in rows if r["group"] == "X2"])

    def test_scaled_time_negatives_still_fail_x2_across_fps_matrix(self):
        neg_by_name = {neg.name: neg for neg in self.solutions.NEGATIVES}
        for travel, seed in SEEDS_BY_TRAVEL.items():
            for fps in FPS_MATRIX:
                for name, variant in (("unscaled_time", "unscaled"), ("frame_step", "frame-step")):
                    neg = neg_by_name[name]
                    with self.subTest(model="fake", travel=travel, fps=fps, negative=name):
                        card, _run = self._run_fake(fps, seed, neg.apply)
                        self.assertEqual(set(card.failed()), neg.expect_failed)
                    for step_ticks in (0, 1):
                        with self.subTest(model="runtime", travel=travel, fps=fps, ticks=step_ticks, negative=name):
                            failed, _rows = simulate_runtime_scenario(
                                self.private, fps, travel, variant=variant, step_ticks=step_ticks)
                            self.assertEqual(failed, neg.expect_failed)

    def test_other_runtime_negatives_preserve_expected_failures_across_fps_matrix(self):
        runtime_variants = (
            ("double_speed", "double", {"X2", "X3"}),
            ("coroutine_leak", "leak", {"X3"}),
            ("restart_on_reverse", "restart-reverse", {"X3"}),
            ("open_restarts", "open-restarts", {"X3"}),
            ("snap_after_wait", "snap", {"X1", "X2", "X3"}),
        )
        for travel in SEEDS_BY_TRAVEL:
            for fps in FPS_MATRIX:
                for step_ticks in (0, 1):
                    for name, variant, expected in runtime_variants:
                        with self.subTest(travel=travel, fps=fps, ticks=step_ticks, negative=name):
                            failed, _rows = simulate_runtime_scenario(
                                self.private, fps, travel, variant=variant, step_ticks=step_ticks)
                            self.assertEqual(failed, expected)
            for fps in NON_DIVISOR_FPS:
                with self.subTest(travel=travel, fps=fps, negative="no_clamp"):
                    failed, _rows = simulate_runtime_scenario(
                        self.private, fps, travel, variant="no-clamp", step_ticks=1)
                    self.assertEqual(failed, {"X1", "X3"})


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
