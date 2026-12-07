#!/usr/bin/env python3
"""Design-Doc Upstream Freshness Check (CI & local audit).

Parses the standardized HTML metadata comment in every `*-design/MODULE.md`
(and `unity-cli/MODULE.md` when present) under
`SkillsForUnity/unity-skills~/skills/`:

    <!-- version-anchor: pkg=<id> ver=<semver> source=<kind> [repo=...] [major=N] [ref=...] [path=...] [note=...] -->

Supported `source` kinds:
  - unity-registry        : https://packages.unity.com/<pkg> (`dist-tags.latest`, or latest stable in `major=N`)
  - openupm               : https://package.openupm.com/<pkg> (`dist-tags.latest`)
  - github-release        : GitHub API `/repos/<repo>/releases` (highest non-prerelease semver tag)
  - github-tag            : GitHub API `/repos/<repo>/tags` (highest stable semver tag)
  - github-package-json   : raw.githubusercontent.com/<repo>/<ref>/<path> JSON `version`
  - github-commit-release : GitHub API `/repos/<repo>/commits` (highest `release vX.Y.Z` / `vX.Y.Z` commit message)
  - manual                : tracked in inventory without automated polling

Usage:
    python3 -B .github/scripts/check_design_doc_freshness.py [repo_root] [--offline]
        [--fail-on-drift] [--json-out PATH] [--markdown-out PATH]
"""
from __future__ import annotations

import argparse
import dataclasses
import datetime
import gzip
import json
import os
import re
import sys
import urllib.error
import urllib.request
from typing import Any, Callable

SKILLS_REL_DIR = os.path.join("SkillsForUnity", "unity-skills~", "skills")
EXTRA_TRACKED_MODULES = ("unity-cli",)

ANCHOR_COMMENT_RE = re.compile(r"<!--\s*version-anchor:\s*(?P<body>.+?)\s*-->")
KV_TOKEN_RE = re.compile(r"([a-zA-Z_][a-zA-Z0-9_-]*)=([^\s]+)")
SEMVER_RE = re.compile(
    r"^[vV]?(?P<major>\d+)\.(?P<minor>\d+)(?:\.(?P<patch>\d+))?(?:-(?P<pre>[0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$"
)
COMMIT_VERSION_RE = re.compile(r"\bv?(?P<ver>\d+\.\d+\.\d+)\b")

VALID_SOURCES = frozenset(
    {
        "unity-registry",
        "openupm",
        "github-release",
        "github-tag",
        "github-package-json",
        "github-commit-release",
        "manual",
    }
)


@dataclasses.dataclass(frozen=True)
class VersionAnchor:
    module: str
    doc_path: str
    pkg: str
    ver: str
    source: str
    repo: str | None = None
    major: int | None = None
    ref: str | None = None
    path: str | None = None
    note: str | None = None


@dataclasses.dataclass
class FreshnessResult:
    module: str
    doc_path: str
    pkg: str | None
    anchored: str | None
    source: str | None
    latest: str | None
    status: str  # up_to_date | drift | manual | offline_ok | missing_anchor | invalid_anchor | error
    detail: str = ""

    def to_dict(self) -> dict[str, Any]:
        return {
            "module": self.module,
            "docPath": self.doc_path,
            "package": self.pkg,
            "anchored": self.anchored,
            "source": self.source,
            "latest": self.latest,
            "status": self.status,
            "detail": self.detail,
        }


def parse_semver(text: str | None) -> tuple[int, int, int, tuple[tuple[int, int | str], ...]] | None:
    """Parse a SemVer string into a comparable tuple; prereleases sort before stable."""
    if not text:
        return None
    m = SEMVER_RE.match(text.strip())
    if not m:
        return None
    major = int(m.group("major"))
    minor = int(m.group("minor"))
    patch = int(m.group("patch") or 0)
    pre_raw = m.group("pre")
    if not pre_raw:
        # Stable release sorts higher than any prerelease of the same core version.
        return (major, minor, patch, ((2, 0),))
    pre_parts: list[tuple[int, int | str]] = []
    for part in pre_raw.split("."):
        if part.isdigit():
            pre_parts.append((0, int(part)))
        else:
            pre_parts.append((1, part))
    return (major, minor, patch, tuple(pre_parts))


def is_prerelease(text: str | None) -> bool:
    if not text:
        return False
    m = SEMVER_RE.match(text.strip())
    return bool(m and m.group("pre"))


def normalize_version(text: str) -> str:
    s = text.strip()
    if s.startswith(("v", "V")):
        s = s[1:]
    return s


def compare_versions(a: str, b: str) -> int | None:
    """Return -1 if a < b, 0 if a == b, 1 if a > b, or None if unparsable."""
    pa = parse_semver(a)
    pb = parse_semver(b)
    if pa is None or pb is None:
        return None
    if pa < pb:
        return -1
    if pa > pb:
        return 1
    return 0


def parse_version_anchor(module: str, doc_path: str, content: str) -> tuple[VersionAnchor | None, str | None]:
    """Extract and validate `<!-- version-anchor: ... -->` from a MODULE.md file."""
    match = ANCHOR_COMMENT_RE.search(content)
    if not match:
        return None, "Missing `<!-- version-anchor: ... -->` comment"

    kv: dict[str, str] = {}
    for key, val in KV_TOKEN_RE.findall(match.group("body")):
        kv[key.lower()] = val

    pkg = kv.get("pkg")
    ver = kv.get("ver")
    source = kv.get("source")
    if not pkg or not ver or not source:
        return None, "version-anchor must define pkg, ver, and source"
    if source not in VALID_SOURCES:
        return None, f"Unknown version-anchor source '{source}'"
    if parse_semver(ver) is None:
        return None, f"Unparsable anchored version '{ver}'"

    major_val: int | None = None
    if "major" in kv:
        if not kv["major"].isdigit():
            return None, f"Invalid major='{kv['major']}'"
        major_val = int(kv["major"])

    repo = kv.get("repo")
    ref = kv.get("ref")
    path = kv.get("path")
    note = kv.get("note")

    if source in {"github-release", "github-tag", "github-commit-release"} and not repo:
        return None, f"source={source} requires repo=<owner/name>"
    if source == "github-package-json" and (not repo or not ref or not path):
        return None, "source=github-package-json requires repo, ref, and path"

    return (
        VersionAnchor(
            module=module,
            doc_path=doc_path,
            pkg=pkg,
            ver=normalize_version(ver),
            source=source,
            repo=repo,
            major=major_val,
            ref=ref,
            path=path,
            note=note,
        ),
        None,
    )


def discover_tracked_docs(repo_root: str) -> list[tuple[str, str]]:
    """Return sorted (module_name, relative_doc_path) pairs for all *-design modules + extras."""
    skills_dir = os.path.join(repo_root, SKILLS_REL_DIR)
    if not os.path.isdir(skills_dir):
        return []

    found: list[tuple[str, str]] = []
    for entry in sorted(os.listdir(skills_dir)):
        full_dir = os.path.join(skills_dir, entry)
        if not os.path.isdir(full_dir):
            continue
        if not (entry.endswith("-design") or entry in EXTRA_TRACKED_MODULES):
            continue
        doc = os.path.join(full_dir, "MODULE.md")
        if os.path.isfile(doc):
            rel = os.path.relpath(doc, repo_root).replace(os.sep, "/")
            found.append((entry, rel))
    return found


def default_http_get_json(url: str, timeout: float = 20.0) -> Any:
    headers = {
        "User-Agent": "UnitySkills-DesignDocFreshness/1.0",
        "Accept": "application/json",
        "Accept-Encoding": "gzip",
    }
    token = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if token and url.startswith("https://api.github.com/"):
        headers["Authorization"] = f"Bearer {token}"

    req = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        raw = resp.read()
        if resp.headers.get("Content-Encoding", "").lower() == "gzip" or raw.startswith(b"\x1f\x8b"):
            raw = gzip.decompress(raw)
        return json.loads(raw.decode("utf-8"))


def _highest_stable_semver(candidates: list[str], major: int | None = None) -> str | None:
    best_ver: str | None = None
    best_key = None
    for raw in candidates:
        if not raw or is_prerelease(raw):
            continue
        parsed = parse_semver(raw)
        if parsed is None:
            continue
        if major is not None and parsed[0] != major:
            continue
        if best_key is None or parsed > best_key:
            best_key = parsed
            best_ver = normalize_version(raw)
    return best_ver


def fetch_latest_version(
    anchor: VersionAnchor,
    http_get_json: Callable[[str], Any] = default_http_get_json,
) -> tuple[str | None, str]:
    """Fetch latest upstream version for an anchor. Returns (version_or_none, detail)."""
    if anchor.source == "manual":
        return None, f"manual tracking ({anchor.note or 'no automated registry'})"

    if anchor.source == "unity-registry":
        data = http_get_json(f"https://packages.unity.com/{anchor.pkg}")
        if anchor.major is not None:
            versions = list((data.get("versions") or {}).keys())
            latest = _highest_stable_semver(versions, major=anchor.major)
            return latest, f"unity-registry major={anchor.major}"
        latest = (data.get("dist-tags") or {}).get("latest")
        if latest:
            return normalize_version(str(latest)), "unity-registry dist-tags.latest"
        versions = list((data.get("versions") or {}).keys())
        return _highest_stable_semver(versions), "unity-registry versions"

    if anchor.source == "openupm":
        data = http_get_json(f"https://package.openupm.com/{anchor.pkg}")
        latest = (data.get("dist-tags") or {}).get("latest")
        if latest:
            return normalize_version(str(latest)), "openupm dist-tags.latest"
        versions = list((data.get("versions") or {}).keys())
        return _highest_stable_semver(versions, major=anchor.major), "openupm versions"

    if anchor.source == "github-release":
        data = http_get_json(f"https://api.github.com/repos/{anchor.repo}/releases?per_page=20")
        tags = [
            str(r.get("tag_name") or "")
            for r in (data if isinstance(data, list) else [])
            if not r.get("prerelease") and not r.get("draft")
        ]
        latest = _highest_stable_semver(tags, major=anchor.major)
        return latest, f"github-release {anchor.repo}"

    if anchor.source == "github-tag":
        data = http_get_json(f"https://api.github.com/repos/{anchor.repo}/tags?per_page=30")
        tags = [str(t.get("name") or "") for t in (data if isinstance(data, list) else [])]
        latest = _highest_stable_semver(tags, major=anchor.major)
        return latest, f"github-tag {anchor.repo}"

    if anchor.source == "github-package-json":
        url = f"https://raw.githubusercontent.com/{anchor.repo}/{anchor.ref}/{anchor.path}"
        data = http_get_json(url)
        ver = data.get("version") if isinstance(data, dict) else None
        return (normalize_version(str(ver)) if ver else None), f"github-package-json {anchor.repo}@{anchor.ref}"

    if anchor.source == "github-commit-release":
        data = http_get_json(f"https://api.github.com/repos/{anchor.repo}/commits?per_page=30")
        candidates: list[str] = []
        for item in (data if isinstance(data, list) else []):
            msg = ((item.get("commit") or {}).get("message") or "").splitlines()[0]
            if "release" in msg.lower() or msg.lower().startswith("v"):
                for m in COMMIT_VERSION_RE.finditer(msg):
                    candidates.append(m.group("ver"))
        latest = _highest_stable_semver(candidates, major=anchor.major)
        return latest, f"github-commit-release {anchor.repo}"

    return None, f"unsupported source: {anchor.source}"


def audit_freshness(
    repo_root: str,
    offline: bool = False,
    http_get_json: Callable[[str], Any] = default_http_get_json,
) -> list[FreshnessResult]:
    results: list[FreshnessResult] = []
    for module, rel_doc in discover_tracked_docs(repo_root):
        abs_doc = os.path.join(repo_root, rel_doc)
        with open(abs_doc, "r", encoding="utf-8") as fh:
            content = fh.read()

        anchor, parse_err = parse_version_anchor(module, rel_doc, content)
        if anchor is None:
            status = "missing_anchor" if parse_err and "Missing" in parse_err else "invalid_anchor"
            results.append(
                FreshnessResult(
                    module=module,
                    doc_path=rel_doc,
                    pkg=None,
                    anchored=None,
                    source=None,
                    latest=None,
                    status=status,
                    detail=parse_err or "Invalid anchor",
                )
            )
            continue

        if anchor.source == "manual":
            results.append(
                FreshnessResult(
                    module=module,
                    doc_path=rel_doc,
                    pkg=anchor.pkg,
                    anchored=anchor.ver,
                    source=anchor.source,
                    latest=None,
                    status="manual",
                    detail=anchor.note or "manual check",
                )
            )
            continue

        if offline:
            results.append(
                FreshnessResult(
                    module=module,
                    doc_path=rel_doc,
                    pkg=anchor.pkg,
                    anchored=anchor.ver,
                    source=anchor.source,
                    latest=None,
                    status="offline_ok",
                    detail="anchor syntax valid (offline)",
                )
            )
            continue

        try:
            latest, detail = fetch_latest_version(anchor, http_get_json=http_get_json)
        except (urllib.error.URLError, TimeoutError, ValueError, OSError, KeyError) as exc:
            results.append(
                FreshnessResult(
                    module=module,
                    doc_path=rel_doc,
                    pkg=anchor.pkg,
                    anchored=anchor.ver,
                    source=anchor.source,
                    latest=None,
                    status="error",
                    detail=f"{type(exc).__name__}: {exc}",
                )
            )
            continue

        if not latest:
            results.append(
                FreshnessResult(
                    module=module,
                    doc_path=rel_doc,
                    pkg=anchor.pkg,
                    anchored=anchor.ver,
                    source=anchor.source,
                    latest=None,
                    status="error",
                    detail=f"No stable version returned ({detail})",
                )
            )
            continue

        cmp_val = compare_versions(latest, anchor.ver)
        if cmp_val is None:
            status = "error"
            detail = f"Cannot compare latest '{latest}' vs anchored '{anchor.ver}'"
        elif cmp_val > 0:
            status = "drift"
            detail = f"Upstream {latest} > anchored {anchor.ver} ({detail})"
        else:
            status = "up_to_date"
            detail = f"Up to date ({detail})"

        results.append(
            FreshnessResult(
                module=module,
                doc_path=rel_doc,
                pkg=anchor.pkg,
                anchored=anchor.ver,
                source=anchor.source,
                latest=latest,
                status=status,
                detail=detail,
            )
        )
    return results


def summarize_results(results: list[FreshnessResult]) -> dict[str, int]:
    counts: dict[str, int] = {
        "total": len(results),
        "up_to_date": 0,
        "drift": 0,
        "manual": 0,
        "offline_ok": 0,
        "missing_anchor": 0,
        "invalid_anchor": 0,
        "error": 0,
    }
    for r in results:
        counts[r.status] = counts.get(r.status, 0) + 1
    return counts


def render_markdown(results: list[FreshnessResult], checked_at: str) -> str:
    summary = summarize_results(results)
    lines = [
        "## Design Doc Freshness Matrix",
        "",
        f"- Checked at: `{checked_at}`",
        (
            f"- Summary: **{summary['total']}** tracked | "
            f"**{summary['up_to_date']}** up-to-date | "
            f"**{summary['drift']}** drift | "
            f"**{summary['manual']}** manual | "
            f"**{summary['error']}** fetch error | "
            f"**{summary['missing_anchor'] + summary['invalid_anchor']}** invalid/missing anchor"
        ),
        "",
        "| Module | Package | Anchored | Upstream | Source | Status | Detail |",
        "|--------|---------|----------|----------|--------|--------|--------|",
    ]
    for r in results:
        lines.append(
            f"| `{r.module}` | `{r.pkg or '-'}` | `{r.anchored or '-'}` | "
            f"`{r.latest or '-'}` | `{r.source or '-'}` | **{r.status}** | {r.detail} |"
        )
    lines.append("")
    return "\n".join(lines)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Audit *-design/MODULE.md version anchors against upstream registries.")
    parser.add_argument("repo_root", nargs="?", default=".", help="Repository root directory")
    parser.add_argument("--offline", action="store_true", help="Validate anchor metadata locally without network calls")
    parser.add_argument("--fail-on-drift", action="store_true", help="Exit with code 2 if any doc has upstream drift")
    parser.add_argument("--json-out", help="Write structured JSON report to this path")
    parser.add_argument("--markdown-out", help="Write Markdown matrix report to this path")
    args = parser.parse_args(argv)

    checked_at = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    results = audit_freshness(args.repo_root, offline=args.offline)
    summary = summarize_results(results)
    md = render_markdown(results, checked_at)

    if args.json_out:
        payload = {
            "checkedAt": checked_at,
            "offline": args.offline,
            "summary": summary,
            "results": [r.to_dict() for r in results],
        }
        with open(args.json_out, "w", encoding="utf-8") as fh:
            json.dump(payload, fh, indent=2)
            fh.write("\n")

    if args.markdown_out:
        with open(args.markdown_out, "w", encoding="utf-8") as fh:
            fh.write(md)

    print(md)

    if summary["missing_anchor"] > 0 or summary["invalid_anchor"] > 0:
        return 1
    if args.fail_on_drift and summary["drift"] > 0:
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

# Producer:Betsy
