#!/usr/bin/env python3
"""Unit tests for check_code_architecture.py and build_code_graph.py."""
from __future__ import annotations

import os
import sys
import tempfile
import unittest

SCRIPTS_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
if SCRIPTS_DIR not in sys.path:
    sys.path.insert(0, SCRIPTS_DIR)

import build_code_graph as graph_mod
import check_code_architecture as arch

BOM = b"\xef\xbb\xbf"
TAIL = "\n\n// Producer:Betsy\n"


def _write_cs(root: str, rel: str, body: str, *, bom: bool = True, tail: bool = True) -> None:
    full = os.path.join(root, rel)
    os.makedirs(os.path.dirname(full), exist_ok=True)
    text = body + (TAIL if tail else "\n")
    raw = (BOM if bom else b"") + text.encode("utf-8")
    with open(full, "wb") as fh:
        fh.write(raw)


def _pad_class(name: str, total_lines: int, extra_lines: list[str] | None = None, usings: list[str] | None = None) -> str:
    head = [f"using {u};" for u in (usings or ["System"])]
    head += ["namespace UnitySkills", "{", f"    public static class {name}", "    {"]
    if extra_lines:
        head.extend(extra_lines)
    # Account for closing 2 braces + TAIL (\n\n// Producer:Betsy\n -> 2 extra lines).
    body_needed = max(0, total_lines - len(head) - 4)
    head.extend(["        public static int M() => 0;" if i == 0 else "        // pad" for i in range(body_needed)])
    head += ["    }", "}"]
    return "\n".join(head)


class CodeArchitectureTests(unittest.TestCase):
    def test_tier_classification(self):
        self.assertEqual(arch.classify("SkillsForUnity/Editor/UI/Controllers/TokenLevelSliderWidget.cs"), "ui")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Versioning/LocalGitSync.cs"), "versioning")
        self.assertEqual(arch.classify("SkillsForUnity/Runtime/Sample.cs"), "runtime")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/UISkills.cs"), "skill_facade")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/Modules/UI/UISkills.Widgets.cs"), "skill_facade")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/SkillsHttpServer.Batch.cs"), "core")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/AsyncJobService.cs"), "service")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/ShaderGraphReflectionHelper.cs"), "service")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/PrefabAssetEditor.cs"), "service")
        self.assertEqual(arch.classify("SkillsForUnity/Editor/Skills/SkillRouter.cs"), "core")

    def test_ratchet_blocks_new_oversized_and_growth_and_tightens_only(self):
        with tempfile.TemporaryDirectory() as tmp:
            _write_cs(tmp, "SkillsForUnity/Editor/Skills/BigService.cs", _pad_class("BigService", 850))
            _write_cs(tmp, "SkillsForUnity/Editor/Skills/SmallSkills.cs", _pad_class("SmallSkills", 200))

            measured = arch.measure(tmp)
            baseline = arch.init_baseline(measured)
            self.assertIn("SkillsForUnity/Editor/Skills/BigService.cs", baseline)
            self.assertNotIn("SkillsForUnity/Editor/Skills/SmallSkills.cs", baseline)
            arch.write_baseline(tmp, baseline)

            # Baseline itself passes.
            self.assertTrue(arch.run_check(tmp)["ok"])

            # Growing a baselined file fails.
            _write_cs(tmp, "SkillsForUnity/Editor/Skills/BigService.cs", _pad_class("BigService", 870))
            rep = arch.run_check(tmp)
            self.assertFalse(rep["ok"])
            self.assertEqual(rep["violations"][0]["rule"], arch.RULE_RATCHET)

            # Adding a new oversized file fails.
            _write_cs(tmp, "SkillsForUnity/Editor/Skills/BigService.cs", _pad_class("BigService", 850))
            _write_cs(tmp, "SkillsForUnity/Editor/UI/NewHugeController.cs", _pad_class("NewHugeController", 820))
            rep2 = arch.run_check(tmp)
            self.assertFalse(rep2["ok"])
            self.assertTrue(any(v["path"].endswith("NewHugeController.cs") for v in rep2["violations"]))

            # Shrinking tightens baseline and never raises it; dropping below cap removes entry.
            os.remove(os.path.join(tmp, "SkillsForUnity/Editor/UI/NewHugeController.cs"))
            _write_cs(tmp, "SkillsForUnity/Editor/Skills/BigService.cs", _pad_class("BigService", 820))
            tightened = arch.update_baseline(arch.measure(tmp), arch.load_baseline(tmp))
            self.assertEqual(tightened["SkillsForUnity/Editor/Skills/BigService.cs"]["max_lines"], 820)

            _write_cs(tmp, "SkillsForUnity/Editor/Skills/BigService.cs", _pad_class("BigService", 750))
            cleaned = arch.update_baseline(arch.measure(tmp), tightened)
            self.assertEqual(cleaned, {})

    def test_boundaries_and_comment_string_masking(self):
        with tempfile.TemporaryDirectory() as tmp:
            # Comments & strings mentioning LocalGitSync / UnityEditor must NOT trigger violations.
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/UI/Controllers/PureSliderMath.cs",
                'using System;\nnamespace UnitySkills {\n'
                '    // Mention LocalGitSync and UnityEditor in a comment\n'
                '    public static class PureSliderMath {\n'
                '        public static string Doc = "UnityEngine.UIElements GitCliRunner";\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/AlphaSkills.cs",
                "namespace UnitySkills { public static class AlphaSkills { } }",
            )
            rep = arch.run_check(tmp)
            self.assertTrue(rep["ok"], rep["violations"])

            # Real references MUST fail.
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/UI/Controllers/BadMath.cs",
                "using UnityEditor;\nnamespace UnitySkills { public static class BadMath { } }",
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/UI/BadUi.cs",
                "namespace UnitySkills { public static class BadUi { static void F() { AlphaSkills.ToString(); LocalGitSync.ToString(); } } }",
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/NoBomNoTail.cs",
                "namespace UnitySkills { public static class NoBomNoTail { } }",
                bom=False,
                tail=False,
            )
            rep2 = arch.run_check(tmp)
            rules = {v["rule"] for v in rep2["violations"]}
            self.assertIn(arch.RULE_MATH, rules)
            self.assertIn(arch.RULE_LAYERING, rules)
            self.assertIn(arch.RULE_VERSIONING, rules)
            self.assertIn(arch.RULE_ENCODING, rules)

    def test_build_code_graph_partial_aggregation_cycles_and_check(self):
        with tempfile.TemporaryDirectory() as tmp:
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/DemoSkills.cs",
                'namespace UnitySkills {\n'
                '    public static partial class DemoSkills {\n'
                '        [UnitySkill("demo_a", "A")]\n'
                '        public static void A() { HelperAlpha.Run(); }\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/DemoSkills.Extra.cs",
                'namespace UnitySkills {\n'
                '    public static partial class DemoSkills {\n'
                '        [UnitySkill("demo_b", "B")]\n'
                '        public static void B() { HelperBeta.Run(); }\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/HelperAlpha.cs",
                "namespace UnitySkills { public static class HelperAlpha { public static void Run() { HelperBeta.Run(); } } }",
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/HelperBeta.cs",
                "namespace UnitySkills { public static class HelperBeta { public static void Run() { HelperAlpha.Run(); } } }",
            )

            self.assertEqual(graph_mod.main([tmp, "--write"]), 0)
            self.assertEqual(graph_mod.main([tmp, "--check"]), 0)

            graph = graph_mod.build_graph(tmp)
            self.assertEqual(graph["summary"]["files"], 4)
            self.assertEqual(graph["summary"]["skills"], 2)
            demo = next(t for t in graph["types"] if t["name"] == "DemoSkills")
            self.assertTrue(demo["partial"])
            self.assertEqual(len(demo["files"]), 2)
            self.assertEqual(demo["skills"], ["demo_a", "demo_b"])
            self.assertIn(["HelperAlpha", "HelperBeta"], graph["cycles"])

            md = graph_mod.render_markdown(graph)
            self.assertIn("flowchart TD", md)
            self.assertIn("HelperAlpha", md)


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
