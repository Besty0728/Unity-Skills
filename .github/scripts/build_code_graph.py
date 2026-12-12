#!/usr/bin/env python3
"""Static C# Code Graph Generator for UnitySkills.

Zero-dependency Python analyzer that parses production C# files and EditMode tests
under SkillsForUnity/, aggregates partial types, extracts [UnitySkill] entries and
method rosters, computes type/file/test dependency edges, detects strongly connected
components (Tarjan SCC), scores architectural hotspots, and writes deterministic outputs:
  - docs/code-graph.json         (compact machine-readable graph for query_graph.py)
  - docs/architecture-graph.md   (human-readable Mermaid flowchart + hotspot/cycle summary)

Usage:
    python3 .github/scripts/build_code_graph.py [repo_root] --write
    python3 .github/scripts/build_code_graph.py [repo_root] --check
"""
from __future__ import annotations

import json
import os
import re
import sys

from check_code_architecture import (
    TIER_CAPS,
    classify,
    count_lines,
    decode,
    hard_cap,
    mask_cs,
    production_files,
    read_bytes,
)

GRAPH_JSON_REL = "docs/code-graph.json"
GRAPH_MD_REL = "docs/architecture-graph.md"
TESTS_EDITOR_REL = "SkillsForUnity/Tests/Editor"

_NAMESPACE_RE = re.compile(r"\bnamespace\s+([A-Za-z_][A-Za-z0-9_.]*)")
_TYPE_DECL_RE = re.compile(
    r"\b(?:public|internal|private|protected)\s+"
    r"(?:(?:static|sealed|abstract|unsafe|readonly|ref)\s+)*"
    r"(?P<partial>partial\s+)?"
    r"(?:(?:static|sealed|abstract|unsafe|readonly|ref)\s+)*"
    r"(?P<kind>class|struct|interface|enum)\s+"
    r"(?P<name>[A-Za-z_][A-Za-z0-9_]*)"
)
_SKILL_ATTR_RE = re.compile(r'\[\s*UnitySkill\s*\(\s*"([^"]+)"')
_TEST_ATTR_RE = re.compile(r"\[\s*(?:TestFixture|Test|TestCase|UnityTest)\b")
_TEST_SKILL_CALL_RE = re.compile(
    r'(?:Execute|ExecuteSkill|CallSkill|RunSkill|TryExecute)\s*\(\s*"([a-z][a-z0-9_]+)"'
)
_METHOD_RE = re.compile(
    r"(?m)^\s*(?:public|internal|private|protected)\s+"
    r"(?:(?:static|virtual|override|abstract|async|extern|unsafe|new|sealed|readonly)\s+)*"
    r"[A-Za-z_][A-Za-z0-9_<>,.\[\]\?\s]*\s+"
    r"([A-Za-z_][A-Za-z0-9_]*)\s*(?:<[^>]+>)?\s*\("
)
_IDENT_RE = re.compile(r"\b[A-Z][A-Za-z0-9_]{2,}\b")

# Common BCL / Unity type names that collide with nested/helper class names if not filtered.
_NOISE_TYPE_NAMES = {
    "Action", "Array", "Attribute", "Boolean", "Byte", "Camera", "Color", "Component",
    "Context", "Cursor", "Debug", "Delegate", "Dictionary", "Directory", "Double", "Entry",
    "Enum", "Error", "Event", "Exception", "File", "Float", "Func", "GameObject", "Group",
    "Guid", "HashSet", "Header", "Image", "Int32", "Int64", "Item", "Key", "Label", "Layer",
    "Layout", "Light", "List", "Log", "Material", "Math", "Mathf", "Matrix4x4", "Mesh",
    "Mode", "Node", "Object", "Option", "Path", "Point", "Position", "Property", "Quaternion",
    "Range", "Rect", "Record", "Result", "Row", "Rule", "Scene", "Scope", "Section",
    "Settings", "Shader", "Single", "Size", "Snapshot", "Source", "State", "Status",
    "Stream", "String", "Style", "Target", "Task", "Text", "Texture", "Texture2D", "Thread",
    "Time", "Token", "Transform", "Type", "Uri", "Value", "Vector2", "Vector3", "Vector4",
    "Version", "View", "Window",
}

_TIER_ORDER = ("ui", "core", "service", "skill_facade", "versioning", "runtime")
_TIER_LABELS = {
    "ui": "Editor UI",
    "core": "Core / Infra",
    "service": "Services / Helpers",
    "skill_facade": "Skill Facades",
    "versioning": "Versioning",
    "runtime": "Runtime",
}


def _strip_brace_depth(masked: str) -> list[tuple[int, str, str, bool]]:
    """Return top-level / namespace-level type declarations (brace depth <= 1)."""
    results = []
    depth_at = {}
    depth = 0
    pos = 0
    matches = list(_TYPE_DECL_RE.finditer(masked))
    for m in matches:
        chunk = masked[pos:m.start()]
        depth += chunk.count("{") - chunk.count("}")
        pos = m.start()
        depth_at[m.start()] = depth
    for m in matches:
        d = depth_at[m.start()]
        if d <= 1:
            results.append((d, m.group("name"), m.group("kind"), bool(m.group("partial"))))
    return results


def _unique_ordered(items: list[str]) -> list[str]:
    seen: set[str] = set()
    out: list[str] = []
    for item in items:
        if item not in seen:
            seen.add(item)
            out.append(item)
    return out


def _test_editor_files(root: str) -> list[str]:
    """Repo-relative POSIX paths of EditMode test .cs files under SkillsForUnity/Tests/Editor/."""
    base = os.path.join(root, TESTS_EDITOR_REL)
    if not os.path.isdir(base):
        return []
    result = []
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = sorted(d for d in dirnames if not d.startswith(".") and not d.endswith("~"))
        for f in filenames:
            if f.endswith(".cs"):
                rel = os.path.relpath(os.path.join(dirpath, f), root).replace(os.sep, "/")
                result.append(rel)
    return sorted(result)


def _tarjan_scc(nodes: list[str], adj: dict[str, set[str]]) -> list[list[str]]:
    """Deterministic Tarjan SCC returning only real cycles (size >= 2)."""
    index_counter = 0
    stack: list[str] = []
    on_stack: set[str] = set()
    indices: dict[str, int] = {}
    lowlink: dict[str, int] = {}
    sccs: list[list[str]] = []

    sys.setrecursionlimit(max(sys.getrecursionlimit(), len(nodes) * 4 + 1000))

    def strongconnect(v: str) -> None:
        nonlocal index_counter
        indices[v] = index_counter
        lowlink[v] = index_counter
        index_counter += 1
        stack.append(v)
        on_stack.add(v)

        for w in sorted(adj.get(v, ())):
            if w not in indices:
                strongconnect(w)
                lowlink[v] = min(lowlink[v], lowlink[w])
            elif w in on_stack:
                lowlink[v] = min(lowlink[v], indices[w])

        if lowlink[v] == indices[v]:
            comp = []
            while True:
                w = stack.pop()
                on_stack.remove(w)
                comp.append(w)
                if w == v:
                    break
            if len(comp) >= 2:
                sccs.append(sorted(comp))

    for node in sorted(nodes):
        if node not in indices:
            strongconnect(node)
    sccs.sort(key=lambda c: (-len(c), c[0]))
    return sccs


def build_graph(root: str) -> dict:
    """Analyze production C# and EditMode test files under SkillsForUnity/ and build the code graph."""
    files = production_files(root)
    raw_records: list[dict] = []
    type_registry: dict[str, dict] = {}
    skill_to_types: dict[str, set[str]] = {}
    masked_by_file: dict[str, str] = {}

    for rel in files:
        data = read_bytes(root, rel)
        src = decode(data)
        masked = mask_cs(src)
        masked_by_file[rel] = masked

        tier = classify(rel)
        loc = count_lines(data)
        ns_match = _NAMESPACE_RE.search(masked)
        namespace = ns_match.group(1) if ns_match else ""
        # Extract [UnitySkill("...")] from unmasked source so string literals are intact.
        skills = sorted(set(_SKILL_ATTR_RE.findall(src)))
        methods_raw = _METHOD_RE.findall(masked)
        methods_unique = _unique_ordered(methods_raw)
        declared = _strip_brace_depth(masked)
        type_names = sorted({name for _, name, _, _ in declared})

        for _, name, kind, is_partial in declared:
            entry = type_registry.setdefault(name, {
                "name": name,
                "kind": kind,
                "partial": is_partial,
                "namespace": namespace,
                "files": [],
                "tier": tier,
                "loc": 0,
                "methods": 0,
                "skills": [],
            })
            if is_partial:
                entry["partial"] = True
            if rel not in entry["files"]:
                entry["files"].append(rel)
            entry["loc"] += loc
            entry["methods"] += len(methods_raw)
            for s in skills:
                if s not in entry["skills"]:
                    entry["skills"].append(s)
                skill_to_types.setdefault(s, set()).add(name)

        raw_records.append({
            "path": rel,
            "tier": tier,
            "loc": loc,
            "hardCap": hard_cap(tier),
            "overCap": loc > hard_cap(tier),
            "namespace": namespace,
            "types": type_names,
            "skills": skills,
            "methodCount": len(methods_raw),
            "methods": methods_unique,
        })

    # Normalize aggregated type registry.
    for entry in type_registry.values():
        entry["files"].sort()
        entry["skills"].sort()

    # Build type-name -> owning files map, excluding ambiguous noise identifiers.
    known_types = {
        name: entry for name, entry in type_registry.items()
        if name not in _NOISE_TYPE_NAMES and len(name) >= 4
    }

    # Resolve type-level and file-level cross-references.
    type_edges_map: dict[tuple[str, str], int] = {}
    file_edges_map: dict[tuple[str, str], int] = {}
    file_tier = {r["path"]: r["tier"] for r in raw_records}

    for rec in raw_records:
        rel = rec["path"]
        masked = masked_by_file[rel]
        own_types = set(rec["types"])
        primary_type = rec["types"][0] if rec["types"] else os.path.splitext(os.path.basename(rel))[0]

        counts: dict[str, int] = {}
        for m in _IDENT_RE.finditer(masked):
            ident = m.group(0)
            if ident in own_types or ident not in known_types:
                continue
            counts[ident] = counts.get(ident, 0) + 1

        for target_type, weight in counts.items():
            if primary_type != target_type:
                key = (primary_type, target_type)
                type_edges_map[key] = type_edges_map.get(key, 0) + weight
            for target_file in known_types[target_type]["files"]:
                if target_file != rel:
                    fkey = (rel, target_file)
                    file_edges_map[fkey] = file_edges_map.get(fkey, 0) + weight

    # Compute fan-in / fan-out & hotspot scores per file node.
    fan_out_files: dict[str, set[str]] = {r["path"]: set() for r in raw_records}
    fan_in_files: dict[str, set[str]] = {r["path"]: set() for r in raw_records}
    for (src_f, dst_f) in file_edges_map:
        fan_out_files[src_f].add(dst_f)
        fan_in_files[dst_f].add(src_f)

    nodes = []
    for rec in raw_records:
        rel = rec["path"]
        fo = len(fan_out_files[rel])
        fi = len(fan_in_files[rel])
        hotspot = round((rec["loc"] / rec["hardCap"]) * (1.0 + 0.15 * fo + 0.05 * rec["methodCount"]), 2)
        node = dict(rec)
        node["fanOut"] = fo
        node["fanIn"] = fi
        node["hotspotScore"] = hotspot
        nodes.append(node)

    # Index EditMode test fixtures and map them to referenced production types / skills.
    tests_out: list[dict] = []
    tested_types: set[str] = set()
    for trel in _test_editor_files(root):
        tdata = read_bytes(root, trel)
        tsrc = decode(tdata)
        tmasked = mask_cs(tsrc)
        if not _TEST_ATTR_RE.search(tmasked):
            continue
        declared = _strip_brace_depth(tmasked)
        fixtures = sorted({
            name for _, name, kind, _ in declared
            if kind == "class" and not name.endswith("Base")
        })
        if not fixtures:
            fixtures = [os.path.splitext(os.path.basename(trel))[0]]

        target_counts: dict[str, int] = {}
        for m in _IDENT_RE.finditer(tmasked):
            ident = m.group(0)
            if ident in known_types:
                target_counts[ident] = target_counts.get(ident, 0) + 1
        for skill_name in _TEST_SKILL_CALL_RE.findall(tsrc):
            for tname in skill_to_types.get(skill_name, ()):
                if tname in known_types:
                    target_counts[tname] = target_counts.get(tname, 0) + 2

        ranked_targets = [
            name for name, _ in sorted(target_counts.items(), key=lambda kv: (-kv[1], kv[0]))
        ]
        tested_types.update(ranked_targets)
        tests_out.append({
            "path": trel,
            "fixtures": fixtures,
            "targets": ranked_targets,
        })

    # Detect type-level cycles (more meaningful than file-level partial cross-refs).
    type_adj: dict[str, set[str]] = {}
    for (src_t, dst_t) in type_edges_map:
        type_adj.setdefault(src_t, set()).add(dst_t)
    type_cycles = _tarjan_scc(list(known_types.keys()), type_adj)

    # Aggregate tier-to-tier dependency edges.
    tier_edges_map: dict[tuple[str, str], int] = {}
    for (src_f, dst_f) in file_edges_map:
        st, dt = file_tier[src_f], file_tier[dst_f]
        if st != dt:
            tier_edges_map[(st, dt)] = tier_edges_map.get((st, dt), 0) + 1

    tier_summary = {}
    for t in _TIER_ORDER:
        t_nodes = [n for n in nodes if n["tier"] == t]
        tier_summary[t] = {
            "label": _TIER_LABELS[t],
            "files": len(t_nodes),
            "loc": sum(n["loc"] for n in t_nodes),
            "softCap": TIER_CAPS[t][0],
            "hardCap": TIER_CAPS[t][1],
            "overCap": sum(1 for n in t_nodes if n["overCap"]),
        }

    hotspots = sorted(nodes, key=lambda n: (-n["hotspotScore"], -n["loc"], n["path"]))[:20]
    hotspot_rows = [
        {
            "path": h["path"],
            "tier": h["tier"],
            "loc": h["loc"],
            "hardCap": h["hardCap"],
            "methodCount": h["methodCount"],
            "fanOut": h["fanOut"],
            "fanIn": h["fanIn"],
            "hotspotScore": h["hotspotScore"],
        }
        for h in hotspots
    ]

    node_index = {n["path"]: idx for idx, n in enumerate(nodes)}
    # Compact indexed edges: [srcNodeIdx, dstNodeIdx, weight] cuts JSON size by ~80%.
    edges = [
        [node_index[src_f], node_index[dst_f], w]
        for (src_f, dst_f), w in sorted(file_edges_map.items())
    ]
    tier_edges = [
        {"from": st, "to": dt, "fileEdges": count}
        for (st, dt), count in sorted(tier_edges_map.items())
    ]
    types_out = [type_registry[k] for k in sorted(type_registry)]
    total_fixtures = sum(len(t["fixtures"]) for t in tests_out)

    return {
        "version": 2,
        "summary": {
            "files": len(nodes),
            "loc": sum(n["loc"] for n in nodes),
            "types": len(types_out),
            "partialTypes": sum(1 for t in types_out if t["partial"]),
            "skills": sum(len(n["skills"]) for n in nodes),
            "overCapFiles": sum(1 for n in nodes if n["overCap"]),
            "fileEdges": len(edges),
            "typeCycles": len(type_cycles),
            "testFiles": len(tests_out),
            "testFixtures": total_fixtures,
            "testedTypes": len(tested_types),
        },
        "tiers": tier_summary,
        "tierEdges": tier_edges,
        "hotspots": hotspot_rows,
        "cycles": type_cycles,
        "types": types_out,
        "nodes": nodes,
        "tests": tests_out,
        "edges": edges,
    }


def render_markdown(graph: dict) -> str:
    """Render deterministic docs/architecture-graph.md with Mermaid flowchart and tables."""
    s = graph["summary"]
    lines = [
        "# UnitySkills Architecture & Code Graph",
        "",
        "> Auto-generated by `.github/scripts/build_code_graph.py` (compact index in `docs/code-graph.json`).",
        "> Query partial slices, impact & targeted tests via: `python3 .github/scripts/query_graph.py <TypeOrFile>`",
        "",
        "## Summary",
        "",
        f"- **Production C# Files**: {s['files']} ({s['loc']:,} LOC)",
        f"- **Top-Level Types**: {s['types']} ({s['partialTypes']} partial types aggregated)",
        f"- **Over Hard-Cap Files**: {s['overCapFiles']}",
        f"- **Cross-File Dependency Edges**: {s['fileEdges']}",
        f"- **Type-Level Cycle Groups (SCC)**: {s['typeCycles']}",
        f"- **EditMode Tests Mapped**: {s['testFiles']} files / {s['testFixtures']} fixtures covering {s['testedTypes']}/{s['types']} types",
        "",
        "## Layered Dependency Flowchart",
        "",
        "```mermaid",
        "flowchart TD",
    ]

    for t in _TIER_ORDER:
        info = graph["tiers"][t]
        if info["files"] == 0:
            continue
        label = f"{info['label']} ({info['files']} files, {info['loc']:,} LOC, overCap={info['overCap']})"
        lines.append(f'    {t}["{label}"]')

    for edge in graph["tierEdges"]:
        lines.append(f'    {edge["from"]} -->|"{edge["fileEdges"]} edges"| {edge["to"]}')

    lines.extend([
        "```",
        "",
        "## Tier Breakdown",
        "",
        "| Tier | Files | LOC | Soft Cap | Hard Cap | Over Cap |",
        "| :--- | ---: | ---: | ---: | ---: | ---: |",
    ])
    for t in _TIER_ORDER:
        info = graph["tiers"][t]
        lines.append(
            f"| `{t}` ({info['label']}) | {info['files']} | {info['loc']:,} | {info['softCap']} | {info['hardCap']} | {info['overCap']} |"
        )

    lines.extend([
        "",
        "## Top 15 Architectural Hotspots",
        "",
        "| Rank | File | Tier | LOC / Cap | Methods | Fan-Out | Fan-In | Score |",
        "| ---: | :--- | :--- | ---: | ---: | ---: | ---: | ---: |",
    ])
    for idx, h in enumerate(graph["hotspots"][:15], 1):
        lines.append(
            f"| {idx} | `{h['path']}` | `{h['tier']}` | {h['loc']} / {h['hardCap']} | "
            f"{h['methodCount']} | {h['fanOut']} | {h['fanIn']} | {h['hotspotScore']:.2f} |"
        )

    lines.extend(["", "## Type-Level Cycle Groups (SCC)", ""])
    if not graph["cycles"]:
        lines.append("No type-level dependency cycles detected.")
    else:
        for idx, comp in enumerate(graph["cycles"], 1):
            preview = ", ".join(f"`{t}`" for t in comp[:12])
            extra = f" ... (+{len(comp) - 12} more)" if len(comp) > 12 else ""
            lines.append(f"{idx}. **{len(comp)} types**: {preview}{extra}")
    lines.append("")
    return "\n".join(lines)


def _dump_compact(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":"))


def serialize_json(graph: dict) -> str:
    """Line-oriented compact JSON: one line per record for small size (~200 KB) and clean git diffs."""
    lines = ["{"]
    lines.append(f'  "version": {graph["version"]},')
    lines.append(f'  "summary": {_dump_compact(graph["summary"])},')

    lines.append('  "tiers": {')
    tier_items = list(graph["tiers"].items())
    for idx, (k, v) in enumerate(tier_items):
        comma = "," if idx + 1 < len(tier_items) else ""
        lines.append(f'    {json.dumps(k)}: {_dump_compact(v)}{comma}')
    lines.append("  },")

    for section in ("tierEdges", "hotspots", "cycles", "types", "nodes", "tests"):
        items = graph[section]
        if not items:
            lines.append(f'  "{section}": [],')
            continue
        lines.append(f'  "{section}": [')
        for idx, item in enumerate(items):
            comma = "," if idx + 1 < len(items) else ""
            lines.append(f"    {_dump_compact(item)}{comma}")
        lines.append("  ],")

    # Pack indexed edges 12 per line so git diffs stay readable without 4,500 lines of boilerplate.
    edges = graph["edges"]
    if not edges:
        lines.append('  "edges": []')
    else:
        lines.append('  "edges": [')
        chunk_size = 12
        for start in range(0, len(edges), chunk_size):
            chunk = edges[start:start + chunk_size]
            body = ",".join(_dump_compact(e) for e in chunk)
            comma = "," if start + chunk_size < len(edges) else ""
            lines.append(f"    {body}{comma}")
        lines.append("  ]")

    lines.append("}")
    return "\n".join(lines) + "\n"


def main(argv: list[str] | None = None) -> int:
    args = list(sys.argv[1:] if argv is None else argv)
    flags = {a for a in args if a.startswith("--")}
    unknown = flags - {"--write", "--check"}
    if unknown or ({"--write", "--check"} <= flags):
        print("Usage: build_code_graph.py [repo_root] (--write | --check)", file=sys.stderr)
        return 2
    if not flags:
        flags.add("--check")
    positional = [a for a in args if not a.startswith("--")]
    root = os.path.abspath(positional[0] if positional else ".")

    graph = build_graph(root)
    json_text = serialize_json(graph)
    md_text = render_markdown(graph)

    json_path = os.path.join(root, GRAPH_JSON_REL)
    md_path = os.path.join(root, GRAPH_MD_REL)

    if "--write" in flags:
        os.makedirs(os.path.dirname(json_path), exist_ok=True)
        with open(json_path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(json_text)
        with open(md_path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(md_text)
        s = graph["summary"]
        print(
            f"Wrote {GRAPH_JSON_REL} and {GRAPH_MD_REL}: "
            f"{s['files']} files, {s['types']} types, {s['fileEdges']} edges, "
            f"{s['testFiles']} test files, {s['overCapFiles']} over-cap."
        )
        return 0

    stale = []
    for rel, path, expected in ((GRAPH_JSON_REL, json_path, json_text), (GRAPH_MD_REL, md_path, md_text)):
        if not os.path.isfile(path):
            stale.append(f"{rel} (missing)")
            continue
        with open(path, "r", encoding="utf-8") as fh:
            actual = fh.read()
        if actual != expected:
            stale.append(f"{rel} (stale)")

    if stale:
        print(
            "Code graph artifacts out of date: " + ", ".join(stale) +
            ". Run: python3 .github/scripts/build_code_graph.py --write",
            file=sys.stderr,
        )
        return 1

    s = graph["summary"]
    print(
        f"Code graph check passed: {s['files']} files, {s['types']} types, "
        f"{s['fileEdges']} edges, {s['testFiles']} test files."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())

# Producer:Betsy
