#!/usr/bin/env python3
"""End-to-end loopback tests for unity_skills.py's stdlib-only HTTP transport (zero requests dependency)."""
from __future__ import annotations

import gzip
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import importlib.util
import json
from pathlib import Path
import socket
import sys
import threading
import time
import unittest
from unittest import mock

CLIENT = Path(__file__).resolve().parents[3] / "SkillsForUnity/unity-skills~/scripts/unity_skills.py"


def load_client_without_requests(module_name: str = "unity_skills_stdlib_only"):
    """Load unity_skills.py while blocking `import requests` to prove zero third-party dependency."""
    with mock.patch.dict(sys.modules, {"requests": None}):
        spec = importlib.util.spec_from_file_location(module_name, CLIENT)
        module = importlib.util.module_from_spec(spec)
        dont_write = sys.dont_write_bytecode
        sys.dont_write_bytecode = True
        try:
            spec.loader.exec_module(module)
        finally:
            sys.dont_write_bytecode = dont_write
    return module


class _LoopbackHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    connection_ids = []
    post_count = 0

    def log_message(self, format, *args):
        return

    def _send_json(self, status: int, payload: dict, *, use_gzip: bool = False, extra_headers=None):
        raw = json.dumps(payload).encode("utf-8")
        headers = {"Content-Type": "application/json; charset=utf-8", "X-Unity-Instance": "Loopback_1"}
        if use_gzip:
            raw = gzip.compress(raw)
            headers["Content-Encoding"] = "gzip"
        if extra_headers:
            headers.update(extra_headers)
        headers["Content-Length"] = str(len(raw))
        self.send_response(status)
        for key, value in headers.items():
            self.send_header(key, value)
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        self.__class__.connection_ids.append(id(self.connection))
        if self.path == "/health":
            self._send_json(200, {"status": "ok", "instanceId": "Loopback_1"})
            return
        if self.path == "/gzip":
            self._send_json(200, {"status": "ok", "compressed": True}, use_gzip=True)
            return
        if self.path == "/redirect":
            self.send_response(302)
            self.send_header("Location", "/health")
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        if self.path == "/slow":
            time.sleep(0.35)
            self._send_json(200, {"status": "ok"})
            return
        self._send_json(404, {"status": "error", "error": "not found"})

    def do_POST(self):
        self.__class__.post_count += 1
        length = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(length) if length > 0 else b""
        if self.path.startswith("/skill/drop"):
            # Drop the socket right after receiving the write body, simulating a mid-write crash/reload.
            self.close_connection = True
            self.connection.close()
            return
        if self.path.startswith("/skill/echo"):
            parsed = json.loads(body.decode("utf-8"))
            self._send_json(200, {"status": "success", "result": {"echo": parsed}})
            return
        self._send_json(404, {"status": "error", "error": "unknown route"})


class StdlibTransportTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.sdk = load_client_without_requests()
        cls.server = ThreadingHTTPServer(("127.0.0.1", 0), _LoopbackHandler)
        cls.port = cls.server.server_address[1]
        cls.base_url = f"http://127.0.0.1:{cls.port}"
        cls.thread = threading.Thread(target=cls.server.serve_forever, daemon=True)
        cls.thread.start()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()
        cls.thread.join(timeout=2)

    def setUp(self):
        _LoopbackHandler.connection_ids.clear()
        _LoopbackHandler.post_count = 0

    def test_module_loads_without_requests_and_exposes_no_requests_dependency(self):
        self.assertFalse(hasattr(self.sdk, "requests"))

    def test_keep_alive_reuse_gzip_and_redirect_control(self):
        with self.sdk._HttpSession() as session:
            r1 = session.get(f"{self.base_url}/health", timeout=2)
            r2 = session.get(f"{self.base_url}/gzip", timeout=2)
            r3 = session.get(f"{self.base_url}/redirect", timeout=2, allow_redirects=False)
            r4 = session.get(f"{self.base_url}/redirect", timeout=2, allow_redirects=True)

        self.assertEqual(r1.status_code, 200)
        self.assertEqual(r1.headers.get("x-unity-instance"), "Loopback_1")
        self.assertTrue(r2.json()["compressed"])
        self.assertEqual(_LoopbackHandler.connection_ids[0], _LoopbackHandler.connection_ids[1],
                         "Sequential GETs to the same host:port should reuse the keep-alive socket.")
        self.assertEqual(r3.status_code, 302)
        self.assertEqual(r3.headers.get("Location"), "/health")
        self.assertEqual(r4.status_code, 200)
        self.assertEqual(r4.json()["instanceId"], "Loopback_1")

    def test_read_timeout_raises_http_timeout_error(self):
        with self.sdk._HttpSession() as session:
            with self.assertRaises(self.sdk.HttpTimeoutError):
                session.get(f"{self.base_url}/slow", timeout=0.05)

    def test_post_dropped_after_send_marks_outcome_unknown_and_never_replays(self):
        client = self.sdk.UnitySkills(url=self.base_url, expect_instance="Loopback_1", timeout=2)
        self.addCleanup(client._session.close)

        ok = client.call("echo", action="ping", value=42)
        self.assertTrue(ok["success"])
        self.assertEqual(ok["echo"]["value"], 42)

        _LoopbackHandler.post_count = 0
        dropped = client.call("drop", action="mutate", _retries=3)
        self.assertFalse(dropped["success"])
        self.assertTrue(dropped.get("requestOutcomeUnknown"))
        self.assertEqual(dropped.get("transportError"), "connection")
        self.assertEqual(_LoopbackHandler.post_count, 1, "Dropped write must never be replayed.")

    def test_connection_refused_is_classified_as_before_send(self):
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as probe:
            probe.bind(("127.0.0.1", 0))
            unused_port = probe.getsockname()[1]

        client = self.sdk.UnitySkills(url=f"http://127.0.0.1:{unused_port}", timeout=1)
        self.addCleanup(client._session.close)
        result = client.call("echo", action="ping", _retries=0)
        self.assertFalse(result["success"])
        self.assertEqual(result.get("transportError"), "connection")
        self.assertNotIn("requestOutcomeUnknown", result)

    def test_connect_timeout_is_classified_as_before_send_connection_error(self):
        client = self.sdk.UnitySkills(url=self.base_url, expect_instance="Loopback_1", timeout=1)
        self.addCleanup(client._session.close)
        with mock.patch("http.client.HTTPConnection.connect", side_effect=socket.timeout("timed out")):
            result = client.call("echo", action="ping", _retries=0)
        self.assertFalse(result["success"])
        self.assertEqual(result.get("transportError"), "connection")
        self.assertNotIn("requestOutcomeUnknown", result)


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
