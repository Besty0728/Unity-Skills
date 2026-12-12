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
import query_graph as query_mod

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

    def test_code_graph_v2_tests_mapping_and_query_graph_cli(self):
        with tempfile.TemporaryDirectory() as tmp:
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/Modules/Rendering/DemoVisualSkills.cs",
                'namespace UnitySkills {\n'
                '    public static partial class DemoVisualSkills {\n'
                '        [UnitySkill("demo_capture", "Capture")]\n'
                '        public static void Capture() { DemoCoreService.Run(); }\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/Skills/Services/DemoCoreService.cs",
                'namespace UnitySkills {\n'
                '    public static class DemoCoreService {\n'
                '        public static void Run() { DemoPureMath.Clamp(); }\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Editor/UI/Controllers/DemoPureMath.cs",
                'namespace UnitySkills {\n'
                '    public static class DemoPureMath {\n'
                '        public static int Clamp() => 1;\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Tests/Editor/Core/DemoCaptureTests.cs",
                'using NUnit.Framework;\nnamespace UnitySkills.Tests {\n'
                '    [TestFixture]\n'
                '    public class DemoCaptureTests {\n'
                '        [Test] public void RunsSkill() { SkillRouter.Execute("demo_capture", "{}"); }\n'
                '    }\n}',
            )
            _write_cs(
                tmp,
                "SkillsForUnity/Tests/Editor/Core/DemoCoreServiceTests.cs",
                'using NUnit.Framework;\nnamespace UnitySkills.Tests {\n'
                '    [TestFixture]\n'
                '    public class DemoCoreServiceTests {\n'
                '        [Test] public void CallsService() { DemoCoreService.Run(); }\n'
                '    }\n}',
            )

            self.assertEqual(graph_mod.main([tmp, "--write"]), 0)
            self.assertEqual(graph_mod.main([tmp, "--check"]), 0)

            graph = query_mod.load_graph(tmp)
            self.assertEqual(graph["version"], 2)
            self.assertEqual(graph["summary"]["testFiles"], 2)
            self.assertEqual(graph["summary"]["testFixtures"], 2)
            self.assertTrue(all(isinstance(e, list) and len(e) == 3 for e in graph["edges"]))

            # Skill query maps Execute("demo_capture") test directly and ranks it first.
            by_skill = query_mod.query_target(graph, "demo_capture", force_skill=True)
            self.assertIsNotNone(by_skill)
            self.assertEqual(by_skill["type"], "DemoVisualSkills")
            self.assertIn("DemoCaptureTests", by_skill["testFilter"])
            self.assertEqual(by_skill["slices"][0]["methods"], ["Capture"])

            # 2-hop caller impact on leaf pure-math class discovers callers & indirect test.
            by_math = query_mod.query_target(graph, "DemoPureMath", depth=2)
            self.assertIsNotNone(by_math)
            caller_bases = [os.path.basename(c["path"]) for c in by_math["callers"]]
            self.assertIn("DemoCoreService.cs", caller_bases)
            self.assertIn("DemoVisualSkills.cs", caller_bases)
            self.assertIn("DemoCoreServiceTests", by_math["testFilter"])

            rendered = query_mod.format_result(by_math)
            self.assertIn("[DemoPureMath]", rendered)
            self.assertIn("TestFilter:", rendered)

            # CLI exit codes for valid & missing targets.
            self.assertEqual(query_mod.main(["--repo", tmp, "DemoCoreService"]), 0)
            self.assertEqual(query_mod.main(["--repo", tmp, "--skill", "demo_capture", "--json"]), 0)
            self.assertEqual(query_mod.main(["--repo", tmp, "--hotspots", "2"]), 0)
            self.assertEqual(query_mod.main(["--repo", tmp, "--cycles"]), 0)
            self.assertEqual(query_mod.main(["--repo", tmp, "DoesNotExistType"]), 1)


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
