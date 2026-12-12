#!/usr/bin/env python3
"""Compact CLI query tool over docs/code-graph.json for AI agents and maintainers.

Answers high-frequency navigation questions in ~20-35 lines (~300 tokens) without loading
the full graph JSON or grepping across dozens of partial slices:
  - Partial class slices + per-file method roster
  - 1-hop / 2-hop dependency impact (fan-out / fan-in) and SCC cycle membership
  - Targeted EditMode test fixtures + copy-paste Unity -testFilter string
  - Lookup by Type name, file path/basename, or REST [UnitySkill] name

Usage:
    python3 .github/scripts/query_graph.py <TypeOrFileOrSkill> [--depth 1|2] [--limit 12] [--json]
    python3 .github/scripts/query_graph.py --skill <skill_name> [--json]
    python3 .github/scripts/query_graph.py --hotspots [N] [--json]
    python3 .github/scripts/query_graph.py --cycles [TypeName] [--json]
"""
from __future__ import annotations

import argparse
import json
import os
import sys

from build_code_graph import GRAPH_JSON_REL, build_graph


def load_graph(root: str) -> dict:
    json_path = os.path.join(root, GRAPH_JSON_REL)
    if os.path.isfile(json_path):
        with open(json_path, "r", encoding="utf-8") as fh:
            data = json.load(fh)
        if data.get("version") == 2 and "tests" in data:
            return data
    return build_graph(root)


def _edge_maps(graph: dict) -> tuple[dict[int, list[tuple[int, int]]], dict[int, list[tuple[int, int]]]]:
    out_map: dict[int, list[tuple[int, int]]] = {}
    in_map: dict[int, list[tuple[int, int]]] = {}
    for src, dst, w in graph["edges"]:
        out_map.setdefault(src, []).append((dst, w))
        in_map.setdefault(dst, []).append((src, w))
    return out_map, in_map


def _resolve_target(graph: dict, query: str, force_skill: bool = False) -> dict | None:
    q = query.strip()
    ql = q.lower()
    nodes = graph["nodes"]
    types = graph["types"]
    by_path = {n["path"]: i for i, n in enumerate(nodes)}
    by_type = {t["name"]: t for t in types}

    # 1. Skill lookup (explicit or exact match).
    skill_matches = [t for t in types if q in t.get("skills", []) or ql in [s.lower() for s in t.get("skills", [])]]
    if force_skill:
        if not skill_matches:
            return None
        t = skill_matches[0]
        return {"kind": "skill", "query": q, "type": t, "nodeIndices": [by_path[p] for p in t["files"] if p in by_path]}

    # 2. Exact type match (case-sensitive then case-insensitive).
    if q in by_type:
        t = by_type[q]
        return {"kind": "type", "query": t["name"], "type": t, "nodeIndices": [by_path[p] for p in t["files"] if p in by_path]}
    for name, t in by_type.items():
        if name.lower() == ql:
            return {"kind": "type", "query": name, "type": t, "nodeIndices": [by_path[p] for p in t["files"] if p in by_path]}

    # 3. Exact or basename file match.
    for idx, n in enumerate(nodes):
        base = os.path.basename(n["path"])
        stem = os.path.splitext(base)[0]
        if n["path"] == q or base.lower() == ql or stem.lower() == ql:
            primary = by_type.get(n["types"][0]) if n["types"] else None
            return {"kind": "file", "query": n["path"], "type": primary, "nodeIndices": [idx]}

    # 4. Exact skill name fallback.
    if skill_matches:
        t = skill_matches[0]
        return {"kind": "skill", "query": q, "type": t, "nodeIndices": [by_path[p] for p in t["files"] if p in by_path]}

    # 5. Substring fallback on type name or file path.
    type_subs = [t for name, t in by_type.items() if ql in name.lower()]
    if type_subs:
        type_subs.sort(key=lambda t: (len(t["name"]), t["name"]))
        t = type_subs[0]
        return {"kind": "type", "query": t["name"], "type": t, "nodeIndices": [by_path[p] for p in t["files"] if p in by_path]}

    file_subs = [idx for idx, n in enumerate(nodes) if ql in n["path"].lower()]
    if file_subs:
        idx = file_subs[0]
        primary = by_type.get(nodes[idx]["types"][0]) if nodes[idx]["types"] else None
        return {"kind": "file", "query": nodes[idx]["path"], "type": primary, "nodeIndices": [idx]}

    return None


_COMMON_TYPE_SUFFIXES = (
    "Manager",
    "Service",
    "Widget",
    "Controller",
    "Helper",
    "Utility",
    "Skills",
    "Window",
    "Drawer",
)


def _affinity_stems(target_types: set[str], skill_query: str | None) -> list[str]:
    stems: list[str] = []
    seen: set[str] = set()

    def add(token: str) -> None:
        tl = token.lower()
        if len(tl) >= 5 and tl not in seen:
            seen.add(tl)
            stems.append(tl)

    if skill_query:
        add(skill_query.replace("_", ""))
    for t in sorted(target_types):
        add(t)
        for suffix in _COMMON_TYPE_SUFFIXES:
            if t.endswith(suffix) and len(t) - len(suffix) >= 5:
                add(t[: -len(suffix)])
    return stems


def _rank_tests(
    graph: dict,
    target_types: set[str],
    impact_types: set[str],
    limit: int,
    skill_query: str | None = None,
) -> tuple[list[dict], int]:
    """Rank EditMode test fixtures by name affinity and direct specificity to target_types, then 2nd-hop impact."""
    scored: list[tuple[tuple, dict]] = []
    exact_lower = [t.lower() for t in target_types]
    if skill_query:
        exact_lower.append(skill_query.replace("_", "").lower())
    stems = _affinity_stems(target_types, skill_query)

    for test in graph.get("tests", []):
        t_targets = test.get("targets", [])
        direct_hits = [t for t in t_targets if t in target_types]
        impact_hits = [t for t in t_targets if t in impact_types and t not in target_types]
        if not direct_hits and not impact_hits:
            continue

        fixtures = test.get("fixtures", [])
        fx_lowers = [fx.lower() for fx in fixtures]
        exact_name_match = any(any(el in fx for el in exact_lower) for fx in fx_lowers)
        stem_name_match = exact_name_match or any(any(st in fx for st in stems) for fx in fx_lowers)
        name_match = stem_name_match and bool(direct_hits)
        # Higher rank: direct+exact name > direct+stem name > direct focused > indirect impact.
        if direct_hits and exact_name_match:
            bucket = 0
        elif direct_hits and stem_name_match:
            bucket = 1
        elif direct_hits:
            bucket = 2
        else:
            bucket = 3
        direct_rank = min((t_targets.index(t) for t in direct_hits), default=999)
        key = (
            bucket,
            direct_rank,
            len(t_targets),
            test["path"],
        )
        scored.append((key, {
            "path": test["path"],
            "fixtures": fixtures,
            "direct": bool(direct_hits),
            "nameMatch": name_match,
        }))

    scored.sort(key=lambda item: item[0])
    total = len(scored)
    return [row for _, row in scored[:limit]], total


def _collect_impact(
    start_indices: list[int],
    adj: dict[int, list[tuple[int, int]]],
    depth: int,
) -> list[tuple[int, int, int]]:
    """BFS up to `depth` hops. Returns [(nodeIdx, hop, totalWeight)] sorted by (hop, -weight, idx)."""
    start_set = set(start_indices)
    best: dict[int, tuple[int, int]] = {}
    frontier = set(start_indices)

    for hop in range(1, depth + 1):
        next_frontier: set[int] = set()
        for u in frontier:
            for v, w in adj.get(u, ()):
                if v in start_set:
                    continue
                if v not in best:
                    best[v] = (hop, w)
                    next_frontier.add(v)
                elif best[v][0] == hop:
                    best[v] = (hop, best[v][1] + w)
        frontier = next_frontier
        if not frontier:
            break

    rows = [(idx, hop, w) for idx, (hop, w) in best.items()]
    rows.sort(key=lambda r: (r[1], -r[2], r[0]))
    return rows


def query_target(graph: dict, query: str, *, depth: int = 1, limit: int = 12, force_skill: bool = False) -> dict | None:
    resolved = _resolve_target(graph, query, force_skill=force_skill)
    if resolved is None:
        return None

    nodes = graph["nodes"]
    out_map, in_map = _edge_maps(graph)
    node_indices = resolved["nodeIndices"]
    type_info = resolved["type"]

    slices = []
    target_types: set[str] = set()
    if type_info:
        target_types.add(type_info["name"])
    for idx in node_indices:
        n = nodes[idx]
        target_types.update(n["types"])
        slices.append({
            "path": n["path"],
            "tier": n["tier"],
            "loc": n["loc"],
            "hardCap": n["hardCap"],
            "methodCount": n["methodCount"],
            "methods": n.get("methods", []),
            "skills": n.get("skills", []),
        })

    deps_all = _collect_impact(node_indices, out_map, depth=1)
    callers_all = _collect_impact(node_indices, in_map, depth=depth)

    impact_types: set[str] = set()
    for idx, _, _ in callers_all:
        impact_types.update(nodes[idx]["types"])

    skill_q = query if (force_skill or resolved["kind"] == "skill") else None
    tests, total_tests = _rank_tests(graph, target_types, impact_types, limit=limit, skill_query=skill_q)
    filter_fixtures = []
    for row in tests[:8]:
        for fx in row["fixtures"]:
            if fx not in filter_fixtures:
                filter_fixtures.append(fx)

    cycles = [c for c in graph.get("cycles", []) if target_types.intersection(c)]

    return {
        "query": resolved["query"],
        "kind": resolved["kind"],
        "type": type_info["name"] if type_info else None,
        "tier": type_info["tier"] if type_info else (slices[0]["tier"] if slices else None),
        "partial": bool(type_info["partial"]) if type_info else False,
        "totalLoc": sum(s["loc"] for s in slices),
        "skills": type_info["skills"] if type_info else sorted({sk for s in slices for sk in s["skills"]}),
        "slices": slices,
        "depsTotal": len(deps_all),
        "deps": [{"path": nodes[i]["path"], "tier": nodes[i]["tier"], "weight": w} for i, _, w in deps_all[:limit]],
        "callersTotal": len(callers_all),
        "callers": [{"path": nodes[i]["path"], "tier": nodes[i]["tier"], "hop": h, "weight": w} for i, h, w in callers_all[:limit]],
        "cycleSize": len(cycles[0]) if cycles else 0,
        "testsTotal": total_tests,
        "tests": tests,
        "testFilter": ";".join(filter_fixtures),
    }


def _short_path(path: str) -> str:
    return path.removeprefix("SkillsForUnity/Editor/").removeprefix("SkillsForUnity/")


def format_result(res: dict) -> str:
    header = res["type"] or res["query"]
    tags = [res["tier"] or "unknown"]
    if res["partial"]:
        tags.append(f"partial:{len(res['slices'])} files")
    tags.append(f"{res['totalLoc']} LOC")
    if res["cycleSize"]:
        tags.append(f"SCC:{res['cycleSize']} types")
    lines = [f"[{header}] ({', '.join(tags)})"]

    if res["skills"]:
        lines.append("Skills: " + ", ".join(res["skills"]))

    lines.append("Slices:")
    for s in res["slices"]:
        m_list = s["methods"]
        preview = ", ".join(m_list[:8]) + (f" (+{len(m_list) - 8})" if len(m_list) > 8 else "")
        lines.append(f"  - {_short_path(s['path'])} ({s['loc']}/{s['hardCap']} LOC, {s['methodCount']}m)" + (f": {preview}" if preview else ""))

    if res["deps"]:
        dep_txt = ", ".join(f"{os.path.basename(d['path'])}({d['weight']})" for d in res["deps"])
        more = f" ... (+{res['depsTotal'] - len(res['deps'])})" if res["depsTotal"] > len(res["deps"]) else ""
        lines.append(f"Depends on ({res['depsTotal']}): {dep_txt}{more}")

    if res["callers"]:
        call_txt = ", ".join(
            f"{os.path.basename(c['path'])}" + (f"@h{c['hop']}" if c["hop"] > 1 else "") + f"({c['weight']})"
            for c in res["callers"]
        )
        more = f" ... (+{res['callersTotal'] - len(res['callers'])})" if res["callersTotal"] > len(res["callers"]) else ""
        lines.append(f"Used by ({res['callersTotal']}): {call_txt}{more}")
    else:
        lines.append("Used by (0): none")

    if res["tests"]:
        fx_labels = []
        for t in res["tests"]:
            tag = "*" if t["nameMatch"] else ("" if t["direct"] else "~")
            fx_labels.append(tag + "/".join(t["fixtures"]))
        more = f" ... (+{res['testsTotal'] - len(res['tests'])})" if res["testsTotal"] > len(res["tests"]) else ""
        lines.append(f"Tests ({res['testsTotal']}): " + ", ".join(fx_labels) + more)
        if res["testFilter"]:
            lines.append(f"TestFilter: {res['testFilter']}")
    else:
        lines.append("Tests (0): no direct EditMode fixture mapped")

    return "\n".join(lines)


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Compact code-graph query tool for UnitySkills.")
    ap.add_argument("target", nargs="?", help="Type name, file basename/path, or skill name.")
    ap.add_argument("--repo", default=".", help="Repository root (default: current directory).")
    ap.add_argument("--skill", help="Look up by exact [UnitySkill] name.")
    ap.add_argument("--depth", type=int, default=1, choices=(1, 2), help="Caller impact depth (1 or 2).")
    ap.add_argument("--limit", type=int, default=12, help="Max items per section.")
    ap.add_argument("--hotspots", type=int, nargs="?", const=10, help="List top N architectural hotspots.")
    ap.add_argument("--cycles", nargs="?", const="*", help="List SCC cycles (optionally filtered by type name).")
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit JSON output.")
    args = ap.parse_args(argv)

    root = os.path.abspath(args.repo)
    graph = load_graph(root)

    if args.hotspots is not None:
        rows = graph["hotspots"][: args.hotspots]
        if args.as_json:
            print(json.dumps(rows, ensure_ascii=False, indent=2))
        else:
            for idx, h in enumerate(rows, 1):
                print(f"{idx:>2}. {_short_path(h['path'])} [{h['tier']}] {h['loc']}/{h['hardCap']} LOC | {h['methodCount']}m | out={h['fanOut']} in={h['fanIn']} | score={h['hotspotScore']:.2f}")
        return 0

    if args.cycles is not None:
        filt = None if args.cycles == "*" else args.cycles.lower()
        comps = [c for c in graph.get("cycles", []) if filt is None or any(filt in t.lower() for t in c)]
        if args.as_json:
            print(json.dumps(comps, ensure_ascii=False, indent=2))
        elif not comps:
            print("No matching SCC cycles.")
        else:
            for idx, comp in enumerate(comps, 1):
                preview = ", ".join(comp[:12]) + (f" (+{len(comp) - 12})" if len(comp) > 12 else "")
                print(f"{idx}. ({len(comp)} types): {preview}")
        return 0

    query = args.skill or args.target
    if not query:
        ap.print_help(sys.stderr)
        return 2

    res = query_target(graph, query, depth=args.depth, limit=args.limit, force_skill=bool(args.skill))
    if res is None:
        print(f"No matching type, file, or skill in code graph: {query}", file=sys.stderr)
        return 1

    if args.as_json:
        print(json.dumps(res, ensure_ascii=False, indent=2))
    else:
        print(format_result(res))
    return 0


if __name__ == "__main__":
    sys.exit(main())

# Producer:Betsy
