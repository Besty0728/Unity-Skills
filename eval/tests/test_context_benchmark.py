from __future__ import annotations

import contextlib
import gzip
import http.server
import io
import json
import threading
import unittest
from unittest import mock
from urllib.parse import parse_qs, urlsplit

import context_benchmark


class BenchmarkServer(http.server.BaseHTTPRequestHandler):
    seen: list[tuple[str, str, str | None]] = []
    instance = "fixture-instance"

    def log_message(self, *_args):
        pass

    def _send(self, payload, status=200):
        data = json.dumps(payload).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        parsed = urlsplit(self.path)
        self.seen.append(("GET", parsed.path + ("?" + parsed.query if parsed.query else ""), self.headers.get("X-Expect-Instance")))
        if parsed.path == "/health":
            self._send({"instanceId": self.instance, "currentMode": "bypass", "surfaceProfile": "full", "unityVersion": "fixture"})
        elif parsed.path == "/skills/recommend":
            self._send({"intents": []})
        elif parsed.path == "/skills/schema":
            selectors = parse_qs(parsed.query)["names"][0].split(",")
            skills = [{"name": key.split(":")[0], "actions": {key.split(":")[1]: {}}} for key in selectors]
            self._send({"filtered": True, "skills": skills})
        elif parsed.path == "/redirect":
            self.send_response(302)
            self.send_header("Location", "/health")
            self.end_headers()
        elif parsed.path == "/error":
            self._send({"status": "error", "errorCode": "UNKNOWN_PARAM"})
        elif parsed.path == "/gzip":
            data = gzip.compress(json.dumps({"large": "x" * 2000}).encode())
            self.send_response(200)
            self.send_header("Content-Encoding", "gzip")
            self.end_headers()
            self.wfile.write(data)
        elif parsed.path == "/skills":
            self._send({"skills": []})
        else:
            self._send({"error": "missing"}, 404)


class ContextBenchmarkTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        BenchmarkServer.seen.clear()
        cls.server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), BenchmarkServer)
        cls.thread = threading.Thread(target=cls.server.serve_forever, daemon=True)
        cls.thread.start()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.thread.join(timeout=2)
        cls.server.server_close()

    def test_health_mismatch_stops_before_other_reads(self):
        BenchmarkServer.seen.clear()
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr):
            result = context_benchmark.main([
                "--base-url", f"http://127.0.0.1:{self.server.server_port}",
                "--expect-instance", "wrong-instance", "--case", "signatures", "--tokenizer", "",
            ])
        self.assertEqual(result, 2)
        self.assertEqual(len(BenchmarkServer.seen), 1)
        self.assertIn("mismatch", stderr.getvalue())

    def test_signature_sample_collects_both_variants_and_pins_instance(self):
        BenchmarkServer.seen.clear()
        stdout = io.StringIO()
        with contextlib.redirect_stdout(stdout):
            result = context_benchmark.main([
                "--base-url", f"http://127.0.0.1:{self.server.server_port}",
                "--expect-instance", BenchmarkServer.instance, "--case", "signatures",
                "--tokenizer", "not-an-installed-tokenizer",
            ])
        self.assertEqual(result, 0)
        rows = [json.loads(line) for line in stdout.getvalue().splitlines()]
        sig_rows = [row for row in rows if row["case"] == "signatures"]
        self.assertEqual(len(sig_rows), 40)
        self.assertEqual(sum(row["variant"] == "full" for row in sig_rows), 20)
        self.assertEqual(sum(row["variant"] == "no-notes" for row in sig_rows), 20)
        self.assertTrue(all(row["body_tokens"] is None and row["shown_tokens"] is None for row in sig_rows))
        self.assertTrue(all(row["verification_ok"] for row in sig_rows))
        self.assertTrue(all(instance == BenchmarkServer.instance for _, _, instance in BenchmarkServer.seen))
        self.assertTrue(all(row["http_count"] == 1 and row["retries"] == 0 for row in sig_rows))

    def test_schema_merge_and_recommendation_query_shapes(self):
        BenchmarkServer.seen.clear()
        stdout = io.StringIO()
        with contextlib.redirect_stdout(stdout):
            result = context_benchmark.main([
                "--base-url", f"http://127.0.0.1:{self.server.server_port}",
                "--expect-instance", BenchmarkServer.instance, "--case", "schema-merge",
                "--case", "recommend-top", "--tokenizer", "",
            ])
        self.assertEqual(result, 0)
        paths = [path for method, path, _ in BenchmarkServer.seen if method == "GET"]
        self.assertIn("material:create,physics:material,scene:get_info", paths[1])
        rec_paths = [path for path in paths if path.startswith("/skills/recommend?")]
        self.assertEqual(len(rec_paths), 2)
        rec_query = parse_qs(urlsplit(rec_paths[0]).query)
        self.assertEqual(rec_query["intent"], ["create material", "create physics material", "get scene info"])
        self.assertEqual(rec_query["schemaScope"], ["top"])
        self.assertNotIn("schemaScope", parse_qs(urlsplit(rec_paths[1]).query))


    def test_measures_compressed_body_separately_from_tool_and_model_usage(self):
        collector = context_benchmark.Collector(
            f"http://127.0.0.1:{self.server.server_port}", BenchmarkServer.instance, 2, None)
        row, payload = collector.request("probe", "gzip", "/gzip")
        self.assertGreater(row["decoded_bytes"], row["wire_bytes"])
        self.assertEqual(payload["large"], "x" * 2000)
        self.assertIsNone(row["body_tokens"])

    def test_redirect_and_business_errors_are_reported_without_retry(self):
        BenchmarkServer.seen.clear()
        collector = context_benchmark.Collector(
            f"http://127.0.0.1:{self.server.server_port}", BenchmarkServer.instance, 2, None)
        for path in ("/redirect", "/error"):
            row, _ = collector.request("probe", "error", path)
            self.assertTrue(row["error"])
        self.assertEqual([path for _, path, _ in BenchmarkServer.seen], ["/redirect", "/error"])

    def test_missing_actions_cannot_count_as_verified(self):
        collector = mock.Mock()
        collector.request.return_value = ({"error": None}, {"filtered": True, "skills": []})
        row = context_benchmark._measure_get(collector, "signatures", "full", "/skills/schema?names=scene:get_info")
        self.assertFalse(row["verification_ok"])
        self.assertEqual(row["missing_selectors"], ["scene:get_info"])


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
