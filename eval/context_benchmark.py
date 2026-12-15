#!/usr/bin/env python3
"""Collect reproducible, read-only UnitySkills context and HTTP measurements."""

from __future__ import annotations

import argparse
import gzip
import hashlib
import ipaddress
from importlib import metadata
import json
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from pathlib import Path
from typing import Any


SELECTORS = (
    "material:create", "physics:material", "scene:get_info", "scene:get_hierarchy",
    "light:create", "camera:create", "prefab:instantiate", "ui:create", "test:run",
    "asset:create_folder", "script:read", "navmesh:bake", "animator:create_controller",
    "physics:raycast", "scene:load", "material:patch", "console:get_logs",
    "prefab:get_hierarchy", "physics:get_gravity", "asset:find",
)
MERGED_SELECTORS = "material:create,physics:material,scene:get_info"
INTENTS = ("create material", "create physics material", "get scene info")


def _tokenizer(name: str):
    if not name:
        return None, None
    try:
        import tiktoken  # type: ignore

        enc = tiktoken.get_encoding(name)
        return enc, metadata.version("tiktoken")
    except (ImportError, OSError, ValueError, KeyError) as exc:
        return None, f"unavailable: {type(exc).__name__}"


def _tokens(enc: Any, value: str) -> int | None:
    return len(enc.encode(value, disallowed_special=())) if enc is not None else None


def _git_info(repo: Path, override: str | None) -> tuple[str | None, str | None]:
    if override:
        sha = override
    else:
        try:
            sha = subprocess.check_output(
                ["git", "-C", str(repo), "rev-parse", "HEAD"], text=True, stderr=subprocess.DEVNULL
            ).strip()
        except (OSError, subprocess.CalledProcessError):
            sha = None
    try:
        status = subprocess.check_output(
            ["git", "-C", str(repo), "status", "--short"], text=True, stderr=subprocess.DEVNULL
        )
        changes = sum(bool(line.strip()) for line in status.splitlines())
        diff_summary = f"{changes} changed path(s)"
    except (OSError, subprocess.CalledProcessError):
        diff_summary = None
    return sha, diff_summary


class Collector:
    def __init__(self, base_url: str, expected_instance: str, timeout: float, enc: Any):
        self.base_url = base_url.rstrip("/")
        self.expected_instance = expected_instance
        self.timeout = timeout
        self.enc = enc
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect())

    @staticmethod
    def _loopback_url(url: str) -> bool:
        try:
            parsed = urllib.parse.urlsplit(url)
            host = parsed.hostname
            if (not host or parsed.scheme != "http" or parsed.username is not None or
                    parsed.path.strip("/") or parsed.query or parsed.fragment or not parsed.port):
                return False
            if host.lower() == "localhost":
                return True
            return ipaddress.ip_address(host).is_loopback
        except ValueError:
            return False

    def request(self, case: str, variant: str, path: str, body: bytes | None = None) -> tuple[dict, Any]:
        method = "GET" if body is None else "POST"
        headers = {"Accept": "application/json", "Accept-Encoding": "gzip", "X-Expect-Instance": self.expected_instance}
        if body is not None:
            headers["Content-Type"] = "application/json; charset=utf-8"
        request = urllib.request.Request(self.base_url + path, data=body, headers=headers, method=method)
        start = time.perf_counter()
        status: int | None = None
        raw = b""
        error = None
        response_headers: Any = {}
        try:
            with self.opener.open(request, timeout=self.timeout) as response:
                status = response.status
                raw = response.read()
                response_headers = response.headers
        except urllib.error.HTTPError as exc:
            status = exc.code
            raw = exc.read()
            response_headers = exc.headers
            error = f"HTTP {exc.code}"
        except (urllib.error.URLError, TimeoutError, OSError) as exc:
            error = f"{type(exc).__name__}: {exc}"
        elapsed = round((time.perf_counter() - start) * 1000, 3)
        decoded = raw
        if str(response_headers.get("Content-Encoding", "")).lower() == "gzip":
            try:
                decoded = gzip.decompress(raw)
            except (OSError, EOFError) as exc:
                error = f"gzip decode: {exc}"
        text = decoded.decode("utf-8", errors="replace")
        try:
            payload = json.loads(text)
        except json.JSONDecodeError:
            payload = None
            error = error or "non-JSON response"
        if not isinstance(payload, dict) or _is_business_error(payload):
            error = error or "unexpected or failed response"
        row = {
            "case": case, "variant": variant, "method": method, "path": path, "status": status,
            "wire_bytes": len(raw), "decoded_bytes": len(decoded), "http_count": 1,
            "body_tokens": _tokens(self.enc, text), "elapsed_ms": elapsed,
            "retries": 0, "error": error,
        }
        return row, payload


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def _is_business_error(payload: Any) -> bool:
    return isinstance(payload, dict) and (
        bool(payload.get("errorCode")) or payload.get("status") in ("failed", "error") or
        (payload.get("dryRun") is True and bool(payload.get("failed"))) or
        (payload.get("error") not in (None, "", False)) or
        payload.get("success") is False
    )


def _measure_get(collector: Collector, case: str, variant: str, path: str) -> dict:
    row, payload = collector.request(case, variant, path)
    if row["error"]:
        return row
    if case in ("signatures", "schema-merge"):
        names = urllib.parse.parse_qs(urllib.parse.urlsplit(path).query)["names"][0].split(",")
        actual = {f"{entry.get('name')}:{action}" for entry in payload.get("skills") or []
                  if isinstance(entry, dict) for action in entry.get("actions") or {}}
        # Hidden actions are a capability difference. A smaller empty response is not an improvement.
        row["missing_selectors"] = [name for name in names if name not in actual]
        row["verification_ok"] = payload.get("filtered") is True and not row["missing_selectors"]
    elif case == "recommend-top":
        targets = []
        for item in payload.get("intents") or []:
            top = next(iter(item.get("results") or []), {})
            action = next(iter(top.get("matchedActions") or []), None)
            schema = top.get("schema") or (payload.get("schemas") or {}).get(top.get("schemaRef"), {})
            targets.append(f"{top.get('name')}:{action}" if action in (schema.get("actions") or {}) else None)
        row["top_selectors"] = targets
        row["verification_ok"] = targets == MERGED_SELECTORS.split(",")
    return row


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-url", default="http://127.0.0.1:8090", help="UnitySkills loopback URL only")
    parser.add_argument("--expect-instance", required=True, help="instanceId expected from /health")
    parser.add_argument("--skill-root", type=Path, help="directory containing shipped SKILL.md (defaults to this checkout)")
    parser.add_argument("--git-sha", help="label a frozen baseline or candidate SHA; otherwise read HEAD")
    parser.add_argument("--case", action="append", choices=("root-docs", "signatures", "schema-merge", "recommend-top"), help="repeatable; default: all four")
    parser.add_argument("--variant", choices=("all", "full", "no-notes"), default="all", help="signature notes variant")
    parser.add_argument("--tokenizer", default="o200k_base", help="tiktoken encoding name; absent tiktoken means token counts are null")
    parser.add_argument("--token-level", help="optional explicit four-tier setting label if /health does not expose it")
    parser.add_argument("--model", help="model label; does not imply model usage data")
    parser.add_argument("--output", type=Path, help="append JSONL; stdout when omitted")
    parser.add_argument("--timeout", type=float, default=15.0)
    parser.add_argument("--include-dryrun", action="store_true", help="also issue one explicit mode=dryRun POST preview")
    args = parser.parse_args(argv)

    if not Collector._loopback_url(args.base_url):
        parser.error("--base-url must use a loopback host (localhost, 127.0.0.1, or ::1)")

    script = Path(__file__).resolve()
    repo = script.parent.parent
    skill_root = args.skill_root.resolve() if args.skill_root else repo / "SkillsForUnity" / "unity-skills~"
    enc, tokenizer_version = _tokenizer(args.tokenizer)
    sha, diff_summary = _git_info(repo, args.git_sha)
    run_id = str(uuid.uuid4())
    collector = Collector(args.base_url, args.expect_instance, args.timeout, enc)

    # The first network call is health. Pin every following request to that instance.
    health_row, health = collector.request("health", "initial-handshake", "/health")
    result_instance = health.get("instanceId") if isinstance(health, dict) else None
    if health_row["error"] or health_row["status"] != 200 or result_instance != args.expect_instance:
        error = {"error": "health check failed or instanceId mismatch", "health_status": health_row["status"],
                 "expected_instance": args.expect_instance, "actual_instance": result_instance}
        print(json.dumps(error, ensure_ascii=False), file=sys.stderr)
        return 2

    profile = health.get("surfaceProfile")
    mode = health.get("currentMode")
    token_level = health.get("tokenLevel") or args.token_level
    cases = args.case or ["root-docs", "signatures", "schema-merge", "recommend-top"]
    common = {
        "run": run_id, "git_sha": sha, "diff_summary": diff_summary,
        "unity": health.get("unityVersion") or health.get("unity"),
        "instance_id": result_instance, "model": args.model,
        "tokenizer": args.tokenizer, "tokenizer_version": tokenizer_version,
        "profile": profile, "mode": mode, "token_level": token_level,
        "health": {key: health.get(key) for key in ("instanceId", "currentMode", "surfaceProfile", "dryRunPolicy", "assembliesLoadedAtUtc") if key in health},
        "shown_tokens": None, "task_ok": None, "verification_ok": None,
        "tool_turns": None, "model_input_cached_tokens": None,
        "model_input_uncached_tokens": None, "model_output_tokens": None,
        "model_reasoning_tokens": None,
    }
    output: list[dict[str, Any]] = [{**common, **health_row}]

    if "root-docs" in cases:
        doc = skill_root / "SKILL.md"
        if doc.is_file():
            raw = doc.read_bytes()
            text_doc = raw.decode("utf-8-sig")
            output.append({**common, "case": "root-docs", "variant": "local-entry",
                           "document": "SKILL.md", "sha256": hashlib.sha256(raw).hexdigest(),
                           "decoded_bytes": len(raw), "body_tokens": _tokens(enc, text_doc),
                           "http_count": 0,
                           "wire_bytes": 0, "elapsed_ms": 0, "retries": 0,
                           "task_ok": None, "verification_ok": None})
        else:
            output.append({**common, "case": "root-docs", "variant": "local-entry", "error": f"missing {doc.name}"})
        for name, path in (("directory", "/skills"), ("v2-summary", "/skills?summary=1&wire=v2"), ("full-schema", "/skills/schema?wire=v2")):
            row = _measure_get(collector, "root-docs", name, path)
            output.append({**common, **row})

    if "signatures" in cases:
        variants = ("full", "no-notes") if args.variant == "all" else (args.variant,)
        for variant in variants:
            suffix = "&notes=0" if variant == "no-notes" else ""
            for selector in SELECTORS:
                names = urllib.parse.quote(selector, safe=":")
                row = _measure_get(collector, "signatures", variant, f"/skills/schema?wire=v2&names={names}{suffix}")
                output.append({**common, **row, "selector": selector})

    if "schema-merge" in cases:
        names = urllib.parse.quote(MERGED_SELECTORS, safe=",:")
        for variant, suffix in (("notes", ""), ("no-notes", "&notes=0")):
            row = _measure_get(collector, "schema-merge", "three-selectors-one-get-" + variant,
                               f"/skills/schema?wire=v2&names={names}{suffix}")
            output.append({**common, **row, "selectors": MERGED_SELECTORS})

    if "recommend-top" in cases:
        for variant, scope in (("schemaScope-top", "top"), ("schemaScope-omitted", None)):
            params = [("intent", text) for text in INTENTS] + [
                ("includeSchema", "true"), ("topN", "3"), ("wire", "v2")
            ]
            if scope is not None:
                params.append(("schemaScope", scope))
            query = urllib.parse.urlencode(params)
            row = _measure_get(collector, "recommend-top", variant, f"/skills/recommend?{query}")
            output.append({**common, **row, "intents": list(INTENTS)})

    if args.include_dryrun:
        body = json.dumps({"steps": [{"skill": "gameobject", "args": {"action": "create", "name": "ContextBenchmarkDryRun", "primitiveType": "Cube"}}]}, separators=(",", ":")).encode()
        row, _ = collector.request("dryrun", "explicit-v2-preview", "/skills/batch?mode=dryRun&wire=v2", body)
        output.append({**common, **row})

    failures = any(row.get("error") for row in output)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        with args.output.open("a", encoding="utf-8") as stream:
            for row in output:
                stream.write(json.dumps(row, ensure_ascii=False, separators=(",", ":")) + "\n")
    else:
        for row in output:
            print(json.dumps(row, ensure_ascii=False, separators=(",", ":")))
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())

# Producer:Betsy
