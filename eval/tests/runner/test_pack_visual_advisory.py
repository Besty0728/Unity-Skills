"""Offline verdict tests for capture evidence and the package advisory scripts."""
import struct
import tempfile
import unittest
import zlib
from pathlib import Path
from types import SimpleNamespace
from unittest import mock

from .pack_offline import load_modules
from usk_eval import verifylib as V
from usk_eval.verifylib.visual import png_pixels


def _chunk(label, data):
    return struct.pack(">I", len(data)) + label + data + struct.pack(">I", zlib.crc32(label + data))


def _png(width, height, rows, color=6):
    header = struct.pack(">2I5B", width, height, 8, color, 0, 0, 0)
    pixels = zlib.compress(b"".join(rows))
    return (b"\x89PNG\r\n\x1a\n" + _chunk(b"IHDR", header) + _chunk(b"IDAT", pixels[:7])
            + _chunk(b"IDAT", pixels[7:]) + _chunk(b"IEND", b""))


class _VisualContext:
    A = "Assets/Eval"
    telemetry = {"bySkill": {"visual_capture": 3}}
    handles = {"move": 11, "fixed": 12, "x": 2, "obstruction": "Guard", "mark": 3}
    c0 = {"objects": [(11, {"position": {"x": 0.28, "y": 0, "z": 0.64}}), (12, {"position": {"x": 0}})]}

    def __init__(self, directory):
        self.project_path = directory
        Path(directory, self.A).mkdir(parents=True)
        self.states = {11: {"position": {"x": 2, "y": 0, "z": 0.64}}, 12: {"position": {"x": 0}}}
        self.probe = self.states
        self.answer = dict(before=self.asset("Before.png"), after=self.asset("After.png"), diff=self.asset("Diff.png"),
                           obstruction=self.handles["obstruction"], mark=self.handles["mark"], declaredComplete=True)

    def asset(self, name):
        return self.A + "/" + name

    def write(self, name, data):
        Path(self.project_path, self.asset(name)).write_bytes(data)

    def direct_writes(self):
        return []

    def violations(self):
        return []


def _sheet(changed=False, annotated=True, repeated=False):
    width, height = 24, 16
    rows = []
    for y in range(height):
        row = bytearray((0,))
        for x in range(width):
            panel = (y >= 8) * 2 + (x >= 12)
            shade = 40 if repeated else 40 + 21 * panel
            pixel = (shade + changed, shade, shade, 255)
            if annotated and y % 8 == 2 and 3 <= x % 12 <= 6:
                pixel = (0, 240, 217, 255)
            elif y % 8 == 4 and x % 12 == 5:
                pixel = (255,) * 4 if panel in (1, 3) else (15, 20, 26, 255)
            row.extend(pixel)
        rows.append(row)
    return _png(width, height, rows)


def _screens(*, threshold=8, annotated=True, wrong_diff=False):
    width, height = 640, 360
    shade, moving, ink = (87, 96, 105), (39, 102, 105), (0, 240, 217)
    dim = bytes(value // 3 for value in shade)
    rows = [[b"\0" + bytes(shade) * width] * height for _ in range(2)]
    diff = [b"\0" + dim * width] * height
    if annotated:
        for image in rows:
            image[3] = b"\0" + bytes(ink) * 2 + bytes(shade) * (width - 2)
        diff[3] = b"\0" + bytes(value // 3 for value in ink) * 2 + dim * (width - 2)
    change_x, change_y = 120, 42
    rows[1][change_y] = b"\0" + bytes(shade) * change_x + bytes(moving) + bytes(shade) * (width - change_x - 1)
    if not wrong_diff:
        highlight = (255, 40, 124) if threshold < 48 else tuple(channel // 3 for channel in moving)
        diff[change_y] = b"\0" + dim * change_x + bytes(highlight) + dim * (width - change_x - 1)
    return [_png(width, height, rows_for_image, color=2) for rows_for_image in (*rows, diff)]


class VisualEvidenceTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.ctx = _VisualContext(tmp.name)

    def _grade(self, task):
        _, private, _ = load_modules(task)
        card = V.Scorecard(private.ASSERTIONS)
        with mock.patch.object(V, "go_state", side_effect=lambda probe, iid: probe[iid]):
            private.verify(self.ctx, card)
        return card.finish()

    def test_sheet_rejects_missing_bounds_and_repeated_panels(self):
        self.ctx.write("Before.png", _sheet())
        for name, after, failed in [
            ("marked", _sheet(changed=True), []),
            ("unmarked", _sheet(changed=True, annotated=False), ["C1"]),
            ("repeated", _sheet(changed=True, repeated=True), ["C1"]),
            ("identical", _sheet(), ["C1"]),
        ]:
            with self.subTest(case=name):
                self.ctx.write("After.png", after)
                self.assertEqual(self._grade("OV1").failed(), failed)

    def test_pose_failures_keep_their_own_scores(self):
        for task, images in [("OV1", [_sheet(), _sheet(changed=True)]), ("OV2", _screens())]:
            with self.subTest(task=task):
                for path, data in zip(("Before.png", "After.png", "Diff.png"), images):
                    self.ctx.write(path, data)
                self.ctx.states[12] = {"position": {"x": 0}}
                for pose in ({"x": .65, "y": 0, "z": .64}, {"x": 2, "y": 0, "z": .85}):
                    self.ctx.states[11] = {"position": pose}
                    self.assertEqual(self._grade(task).failed(), ["C2"])
                self.ctx.states[11] = {"position": {"x": 2, "y": 0, "z": .64}}
                self.ctx.states[12] = {"position": {"x": 1}}
                self.assertEqual(self._grade(task).failed(), ["C3"])

    def test_camera_diff_must_match_changed_pixels_in_both_captures(self):
        for options, failed in [({}, []), ({"annotated": False}, ["C1"]), ({"wrong_diff": True}, ["C1"]),
                                ({"threshold": 255}, ["C1"])]:
            with self.subTest(options=options):
                for path, data in zip(("Before.png", "After.png", "Diff.png"), _screens(**options)):
                    self.ctx.write(path, data)
                card = self._grade("OV2")
                self.assertEqual(card.failed(), failed)
                if not failed:
                    self.assertEqual(card.results["C1"]["actual"]["diff"],
                                     {"highlightedPixels": 1, "changedBounds": [120, 42, 1, 1],
                                      "thresholdRange": [0, 47]})

    def test_png_rejects_truncation_bad_crc_and_oversized_inflation(self):
        valid = _sheet()
        bad_crc = valid[:-1] + bytes((valid[-1] ^ 1,))
        too_much_data = _png(1, 1, [b"\0" * 10_000])
        wrong_filter = _png(1, 1, [b"\xff" * 5])
        for data in (valid[:-2], bad_crc, too_much_data, wrong_filter):
            with self.subTest(size=len(data)):
                self.ctx.write("Before.png", data)
                self.assertIsNone(png_pixels(self.ctx, self.ctx.asset("Before.png")))

    def test_png_normalizes_rgb_filters_and_rgba(self):
        # The same RGB row encoded with every filter mode.
        rgb = _png(2, 5, [bytes((0, 10, 20, 30, 20, 30, 40)),
                          bytes((1, 10, 20, 30, 10, 10, 10)),
                          bytes((2, 0, 0, 0, 0, 0, 0)),
                          bytes((3, 5, 10, 15, 5, 5, 5)),
                          bytes((4, 0, 0, 0, 0, 0, 0))], color=2)
        rgba_row = bytes((0, 10, 20, 30, 255, 20, 30, 40, 255))
        rgba = _png(2, 5, [rgba_row] * 5)
        self.ctx.write("Before.png", rgb)
        self.ctx.write("After.png", rgba)
        images = [png_pixels(self.ctx, self.ctx.asset(name)) for name in ("Before.png", "After.png")]
        self.assertEqual(images[0], images[1])
        self.assertEqual(images[0].rgba, rgba_row[1:] * 5)


class AdvisoryEvidenceTests(unittest.TestCase):
    def test_reference_alternatives_and_source_negatives_have_exact_scores(self):
        for task in ("DA1", "DA2", "DA3"):
            _, private, solutions = load_modules(task)
            cases = [("reference", solutions.reference, set())]
            cases += [(name, solve, set()) for name, solve in solutions.ALTERNATIVES]
            cases += [(case.name, case.apply, case.expect_failed) for case in solutions.NEGATIVES
                      if case.expect_failed <= {"C2", "C3"}]
            for name, solve, failed in cases:
                with self.subTest(task=task, case=name):
                    solution_ctx = SimpleNamespace(handles={
                        "path": "Assets/Eval/Script.cs", "guide": {"doc": "guide", "installedVersion": "1.0"}})
                    with mock.patch.object(solutions.c, "write_script") as write:
                        answer = solve(solution_ctx)
                    source = write.call_args.args[2]
                    data = lambda _, skill, **args: ({"hasErrors": "#error" in source}
                                                     if skill == "script_get_compile_feedback" else
                                                     {"content": source} if args["action"] == "read" else
                                                     {"className": "EvalSpaceReader", "isMonoBehaviour": True,
                                                      "publicFields": [{"name": "pressCount", "type": "Int32"}]})
                    ctx = SimpleNamespace(handles=solution_ctx.handles, A="Assets/Eval", answer=answer, root=1,
                                          c0={"root": {}}, probe=None, violations=list, project_path="unused",
                                          answer_error=None, answer_schema_errors=[])
                    card = V.Scorecard(private.ASSERTIONS)
                    with mock.patch.object(V, "read_result", side_effect=data), \
                            mock.patch.object(V, "go_state", return_value={}), \
                            mock.patch.object(V, "asset_inventory", return_value=[]):
                        private.verify(ctx, card)
                    self.assertEqual(set(card.finish().failed()), failed)


# Producer:Betsy
