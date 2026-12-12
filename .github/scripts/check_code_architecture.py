#!/usr/bin/env python3
"""Code Architecture Check (CI) — 代码体量棘轮 + 依赖边界守卫.

检查项：
1. 体量棘轮：生产 C# 按分层（tier）设软/硬行数上限。基线（.github/code-size-baseline.json）里的存量超限文件
   只许降不许涨；基线之外的文件一旦超过硬上限即失败；介于软硬上限之间只告警。
2. 依赖边界（先用注释/字符串掩码分词器，再匹配，注释和字符串里的名字不算引用）：
   - VersioningBoundary：LocalGitSync / GitCliRunner 只能出现在 Editor/Versioning/ 内。
   - UiToSkillLayering：Editor/UI/** 不得直接引用 *Skills 门面类型（已核实的存量调用点见 UI_FACADE_LEGACY）。
   - PureMathIsolation：*Math.cs 不得引用 UnityEditor / UnityEngine.UIElements。
   - EncodingTailGuard：生产 .cs 必须以 UTF-8 BOM 开头、以 "\\n\\n// Producer:Betsy\\n" 结尾。

用法：
    python3 .github/scripts/check_code_architecture.py [仓库根目录，默认当前目录] [--json]
    python3 .github/scripts/check_code_architecture.py --init-baseline     # 按当前仓库重新生成基线
    python3 .github/scripts/check_code_architecture.py --update-baseline   # 只收紧：取 min(旧, 现) 并删除已达标条目，绝不上调
"""
from __future__ import annotations

import fnmatch
import json
import os
import re
import sys

from scan_floor import tracked_files

SOURCE_ROOT = "SkillsForUnity"
BASELINE_REL = ".github/code-size-baseline.json"

# tier -> (soft cap, hard cap)
TIER_CAPS = {
    "ui": (600, 800),
    "versioning": (600, 800),
    "runtime": (600, 800),
    "skill_facade": (800, 1000),
    "service": (600, 800),
    "core": (600, 800),
}

INFRA_PREFIXES = (
    "SkillsHttpServer", "SkillsLogger", "SkillsModeManager", "SkillsAuditLog", "SkillsCommon",
    "SkillsLocalization", "SkillsSurfaceProfile", "SkillsTokenLevel", "SkillsAnalytics",
)
FACADE_PATTERNS = ("*Skills.cs", "*Skills.*.cs")
SERVICE_PATTERNS = (
    "*Service*.cs", "*Helper*.cs", "*Store*.cs", "*Detector*.cs", "*Adapter*.cs",
    "*Utility*.cs", "*Capture*.cs", "*Codec*.cs",
)
SERVICE_EDITOR_SUFFIX_DIR = SOURCE_ROOT + "/Editor/Skills/"  # `*Editor.cs` counts as a service only here

VERSIONING_DIR = SOURCE_ROOT + "/Editor/Versioning/"
VERSIONING_ONLY_TYPES = ("LocalGitSync", "GitCliRunner")

# Verified legacy callers of a *Skills facade from Editor/UI/**: repo-relative path -> facade types it may keep using.
# New UI code must go through a service instead; this table only ever shrinks.
UI_FACADE_LEGACY = {
    "SkillsForUnity/Editor/UI/Controllers/EvaluationTabController.cs": {"ProjectSkills"},
}

# Production files that predate the BOM rule and carry none. Fix the file, then delete the entry; never add one.
BOM_LEGACY = {
    "SkillsForUnity/Editor/Skills/SkillsLogger.cs",
    "SkillsForUnity/Editor/Skills/SkillInstaller.cs",
    "SkillsForUnity/Editor/Skills/AgentInstructionService.cs",
}

BOM = b"\xef\xbb\xbf"
TAIL = b"\n\n// Producer:Betsy\n"

RULE_RATCHET = "CodeSizeRatchet"
RULE_VERSIONING = "VersioningBoundary"
RULE_LAYERING = "UiToSkillLayering"
RULE_MATH = "PureMathIsolation"
RULE_ENCODING = "EncodingTailGuard"
RULE_FLOOR = "ScanFloor"


# --------------------------------------------------------------------------- C# comment / string masking

_CODE_TOKEN = re.compile(r"//|/\*|[$@]*\"|'")
_HOLE_TOKEN = re.compile(r"//|/\*|[$@]*\"|'|[{}():]")


class _Masker:
    """Blanks comments and string/char literal contents with spaces. Output has the same length and the same
    newlines as the input, so offsets and line numbers carry over. Interpolation holes stay code."""

    def __init__(self, src: str):
        self.s = src
        self.n = len(src)
        self.out = list(src)

    def blank(self, a: int, b: int) -> None:
        out = self.out
        for k in range(a, b):
            if out[k] != "\n" and out[k] != "\r":
                out[k] = " "

    def run(self) -> str:
        self.code(0, False)
        return "".join(self.out)

    def code(self, i: int, in_hole: bool) -> int:
        s, n = self.s, self.n
        token = _HOLE_TOKEN if in_hole else _CODE_TOKEN
        braces = parens = 0
        while i < n:
            m = token.search(s, i)
            if not m:
                return n
            t = m.group()
            i = m.start()
            if t == "//":
                j = s.find("\n", i)
                j = n if j < 0 else j
                self.blank(i, j)
                i = j
            elif t == "/*":
                j = s.find("*/", i + 2)
                j = n if j < 0 else j + 2
                self.blank(i, j)
                i = j
            elif t == "'":
                i = self.char_literal(i)
            elif t.endswith('"'):
                i = self.string(m.end(), t[:-1])
            elif t == "{":
                braces += 1
                i += 1
            elif t == "}":
                if braces == 0:
                    return i
                braces -= 1
                i += 1
            elif t == "(":
                parens += 1
                i += 1
            elif t == ")":
                parens = max(0, parens - 1)
                i += 1
            else:  # ":" inside an interpolation hole
                if braces == 0 and parens == 0:  # format specifier runs to the closing brace
                    j = s.find("}", i)
                    j = n if j < 0 else j
                    self.blank(i, j)
                    return j
                i += 1
        return n

    def char_literal(self, i: int) -> int:
        s, n = self.s, self.n
        j = i + 1
        if j < n and s[j] == "\\":
            j += 2
            while j < n and s[j] not in "'\n" and j - i < 12:
                j += 1
        else:
            j += 1
        if j < n and s[j] == "'":
            self.blank(i + 1, j)
            return j + 1
        return i + 1  # not a char literal after all

    def string(self, i: int, prefix: str) -> int:
        """i is the index right after the opening quote; returns the index right after the literal."""
        s, n = self.s, self.n
        verbatim, interp = "@" in prefix, "$" in prefix
        if not verbatim and s.startswith('""', i):  # raw string literal: opening run of 3+ quotes
            q, j = 3, i + 2
            while j < n and s[j] == '"':
                q += 1
                j += 1
            end = s.find('"' * q, j)
            if end < 0:
                self.blank(j, n)
                return n
            self.blank(j, end)
            return end + q
        seg = i
        while i < n:
            c = s[i]
            if c == '"':
                if verbatim and s.startswith('""', i):
                    i += 2
                    continue
                self.blank(seg, i)
                return i + 1
            if c == "\\" and not verbatim:
                i += 2
                continue
            if c == "\n" and not verbatim:  # unterminated literal: stop at the line end
                self.blank(seg, i)
                return i
            if interp and c == "{":
                if s.startswith("{{", i):
                    i += 2
                    continue
                self.blank(seg, i + 1)
                i = self.code(i + 1, True)
                if i < n:
                    self.out[i] = " "
                    i += 1
                seg = i
                continue
            i += 1
        self.blank(seg, n)
        return n


def mask_cs(src: str) -> str:
    """Source with comments and literal contents blanked; same length, same line structure."""
    return _Masker(src).run()


def line_of(text: str, pos: int) -> int:
    return text.count("\n", 0, pos) + 1


# --------------------------------------------------------------------------- scanning and classification


def classify(rel: str) -> str:
    """Tier of a repo-relative POSIX path of a production .cs file."""
    if rel.startswith(SOURCE_ROOT + "/Editor/UI/"):
        return "ui"
    if rel.startswith(VERSIONING_DIR):
        return "versioning"
    if rel.startswith(SOURCE_ROOT + "/Runtime/"):
        return "runtime"
    name = rel.rsplit("/", 1)[-1]
    if not name.startswith(INFRA_PREFIXES) and any(fnmatch.fnmatchcase(name, p) for p in FACADE_PATTERNS):
        return "skill_facade"
    if any(fnmatch.fnmatchcase(name, p) for p in SERVICE_PATTERNS):
        return "service"
    if rel.startswith(SERVICE_EDITOR_SUFFIX_DIR) and name.endswith("Editor.cs"):
        return "service"
    return "core"


def facade_type_name(rel: str) -> str:
    return rel.rsplit("/", 1)[-1].split(".", 1)[0]


def is_production_dir(name: str) -> bool:
    return not (name.startswith(".") or name.endswith("~") or name in ("Tests", "eval", ".releases"))


def production_files(root: str) -> list[str]:
    """Repo-relative POSIX paths of production .cs files under SkillsForUnity/, sorted."""
    result = []
    base = os.path.join(root, SOURCE_ROOT)
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = sorted(d for d in dirnames if is_production_dir(d))
        for f in filenames:
            if f.endswith(".cs"):
                rel = os.path.relpath(os.path.join(dirpath, f), root).replace(os.sep, "/")
                result.append(rel)
    return sorted(result)


def read_bytes(root: str, rel: str) -> bytes:
    with open(os.path.join(root, rel), "rb") as fh:
        return fh.read()


def count_lines(data: bytes) -> int:
    n = data.count(b"\n")
    return n if data.endswith(b"\n") or not data else n + 1


def decode(data: bytes) -> str:
    return data.decode("utf-8-sig", errors="replace")


def hard_cap(tier: str) -> int:
    return TIER_CAPS[tier][1]


def soft_cap(tier: str) -> int:
    return TIER_CAPS[tier][0]


# --------------------------------------------------------------------------- baseline


def load_baseline(root: str) -> dict:
    path = os.path.join(root, BASELINE_REL)
    if not os.path.isfile(path):
        return {}
    with open(path, "r", encoding="utf-8") as fh:
        data = json.load(fh)
    return {k: {"tier": v["tier"], "max_lines": int(v["max_lines"])} for k, v in data.items()}


def write_baseline(root: str, entries: dict) -> None:
    path = os.path.join(root, BASELINE_REL)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(json.dumps(entries, indent=2, sort_keys=True, ensure_ascii=False) + "\n")


def measure(root: str) -> dict:
    """rel -> {"tier", "lines"} for every production file."""
    return {rel: {"tier": classify(rel), "lines": count_lines(read_bytes(root, rel))} for rel in production_files(root)}


def init_baseline(measured: dict) -> dict:
    return {
        rel: {"tier": m["tier"], "max_lines": m["lines"]}
        for rel, m in sorted(measured.items())
        if m["lines"] > hard_cap(m["tier"])
    }


def update_baseline(measured: dict, baseline: dict) -> dict:
    """Ratchet down only: never adds, never raises. Fixed or deleted files drop out."""
    result = {}
    for rel, entry in sorted(baseline.items()):
        m = measured.get(rel)
        if m is None or m["lines"] <= hard_cap(m["tier"]):
            continue
        result[rel] = {"tier": m["tier"], "max_lines": min(entry["max_lines"], m["lines"])}
    return result


# --------------------------------------------------------------------------- checks


def _violation(rule: str, path: str, message: str, line: int = 0) -> dict:
    return {"rule": rule, "path": path, "line": line, "message": message}


def check_ratchet(measured: dict, baseline: dict) -> tuple[list, list, list]:
    violations, warnings, notes = [], [], []
    for rel, m in sorted(measured.items()):
        lines, tier = m["lines"], m["tier"]
        soft, hard = TIER_CAPS[tier]
        entry = baseline.get(rel)
        if entry is not None:
            if lines > entry["max_lines"]:
                violations.append(_violation(
                    RULE_RATCHET, rel,
                    f"{lines} lines > baseline {entry['max_lines']} ({tier}, hard cap {hard}); shrink it, the baseline never grows"))
            elif lines <= hard:
                notes.append(f"{rel}: {lines} <= {hard} ({tier}); run --update-baseline to drop it from the baseline")
        elif lines > hard:
            violations.append(_violation(
                RULE_RATCHET, rel, f"{lines} lines > hard cap {hard} ({tier}); split it, new oversized files are not baselined"))
        elif lines > soft:
            warnings.append(f"{rel}: {lines} lines > soft cap {soft} ({tier}, hard cap {hard})")
    for rel in sorted(baseline):
        if rel not in measured:
            notes.append(f"{rel}: baseline entry has no file; run --update-baseline to drop it")
    return violations, warnings, notes


def check_boundaries(root: str, files: list[str]) -> list:
    violations = []
    facades = sorted({facade_type_name(r) for r in files if classify(r) == "skill_facade"})
    facade_re = re.compile(r"\b(" + "|".join(map(re.escape, facades)) + r")\b") if facades else None
    versioning_re = re.compile(r"\b(" + "|".join(VERSIONING_ONLY_TYPES) + r")\b")
    unity_ui_re = re.compile(r"\bUnityEditor\b|\bUnityEngine\s*\.\s*UIElements\b")

    for rel in files:
        data = read_bytes(root, rel)
        name = rel.rsplit("/", 1)[-1]

        if not data.startswith(BOM) and rel not in BOM_LEGACY:
            violations.append(_violation(RULE_ENCODING, rel, "must start with a UTF-8 BOM"))
        if not data.endswith(TAIL):
            violations.append(_violation(RULE_ENCODING, rel, "must end with a blank line, '// Producer:Betsy' and a newline"))

        masked = mask_cs(decode(data))

        if not rel.startswith(VERSIONING_DIR):
            for m in versioning_re.finditer(masked):
                violations.append(_violation(
                    RULE_VERSIONING, rel, f"{m.group(1)} may only be used inside Editor/Versioning/ (go through LocalSelfUpdateService)",
                    line_of(masked, m.start())))

        if name.endswith("Math.cs"):
            for m in unity_ui_re.finditer(masked):
                violations.append(_violation(
                    RULE_MATH, rel, f"pure math file must not reference {m.group().replace(' ', '')}", line_of(masked, m.start())))

        if rel.startswith(SOURCE_ROOT + "/Editor/UI/") and facade_re:
            allowed = UI_FACADE_LEGACY.get(rel, set())
            for m in facade_re.finditer(masked):
                if m.group(1) not in allowed:
                    violations.append(_violation(
                        RULE_LAYERING, rel, f"UI must not reference the {m.group(1)} facade; route it through a service",
                        line_of(masked, m.start())))
    return violations


def check_scan_floor(root: str, files: list[str]) -> list:
    if not files:
        return [_violation(RULE_FLOOR, SOURCE_ROOT, f"scanned 0 production .cs files under {SOURCE_ROOT}")]
    tracked = tracked_files(root, SOURCE_ROOT, (".cs",))
    if tracked is None:
        return []
    tracked = {t for t in tracked if t.split("/")[1:2] != ["Tests"]}
    missed = sorted(tracked - set(files))
    if missed:
        return [_violation(RULE_FLOOR, SOURCE_ROOT, f"scanned {len(files)} files but git tracks {len(tracked)} production files; missed e.g. {missed[:3]}")]
    return []


def run_check(root: str) -> dict:
    files = production_files(root)
    measured = {rel: {"tier": classify(rel), "lines": count_lines(read_bytes(root, rel))} for rel in files}
    baseline = load_baseline(root)
    violations, warnings, notes = check_ratchet(measured, baseline)
    violations += check_boundaries(root, files)
    violations += check_scan_floor(root, files)
    tiers = {}
    for m in measured.values():
        t = tiers.setdefault(m["tier"], {"files": 0, "lines": 0, "over_hard": 0})
        t["files"] += 1
        t["lines"] += m["lines"]
        t["over_hard"] += m["lines"] > hard_cap(m["tier"])
    return {
        "ok": not violations,
        "files": len(files),
        "baseline": len(baseline),
        "tiers": dict(sorted(tiers.items())),
        "violations": violations,
        "warnings": warnings,
        "notes": notes,
    }


def print_report(report: dict) -> None:
    for v in report["violations"]:
        loc = f"{v['path']}:{v['line']}" if v["line"] else v["path"]
        print(f"[FAIL] {v['rule']}: {loc}: {v['message']}")
    for w in report["warnings"]:
        print(f"[WARN] {w}")
    for n in report["notes"]:
        print(f"[NOTE] {n}")
    if report["ok"]:
        print(f"Code architecture check passed: {report['files']} production files, {report['baseline']} baselined, "
              f"{len(report['warnings'])} soft-cap warnings.")
    else:
        print(f"Code architecture check FAILED: {len(report['violations'])} violations.")


def main(argv: list[str] | None = None) -> int:
    args = list(sys.argv[1:] if argv is None else argv)
    flags = {a for a in args if a.startswith("--")}
    unknown = flags - {"--json", "--init-baseline", "--update-baseline"}
    if unknown:
        print(f"Unknown option(s): {sorted(unknown)}", file=sys.stderr)
        return 2
    positional = [a for a in args if not a.startswith("--")]
    root = os.path.abspath(positional[0] if positional else ".")

    if "--init-baseline" in flags or "--update-baseline" in flags:
        files = production_files(root)
        if not files:
            print(f"No production .cs files under {os.path.join(root, SOURCE_ROOT)}", file=sys.stderr)
            return 1
        measured = {rel: {"tier": classify(rel), "lines": count_lines(read_bytes(root, rel))} for rel in files}
        if "--init-baseline" in flags:
            entries = init_baseline(measured)
            verb = "Initialised"
        else:
            entries = update_baseline(measured, load_baseline(root))
            verb = "Updated"
        write_baseline(root, entries)
        print(f"{verb} {BASELINE_REL}: {len(entries)} entries.")
        return 0

    if not os.path.isdir(os.path.join(root, SOURCE_ROOT)):
        print(f"{SOURCE_ROOT}/ not found under {root}", file=sys.stderr)
        return 1
    report = run_check(root)
    if "--json" in flags:
        print(json.dumps(report, indent=2, ensure_ascii=False))
    else:
        print_report(report)
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    sys.exit(main())

# Producer:Betsy
