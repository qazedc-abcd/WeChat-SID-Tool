"""Exercise the shipped binary against a loopback HTTP mock, not real printers.

Does not change the system proxy or trust store. All credentials are dummy data.
"""
import http.client
import json
import os
import socket
import subprocess
import sys
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

ROOT = Path(__file__).resolve().parent
PACKAGE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "dist" / "WeChat-SID-Tool-windows-x64"
checks = []
requests_received = []


class Mock(BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        requests_received.append((self.path, body))
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", "11")
        self.end_headers()
        self.wfile.write(b'{"ok":true}')

    def log_message(self, *_):
        pass


def read_json(path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (FileNotFoundError, ValueError):
        return {}


def wait_for(predicate, timeout=20):
    start = time.monotonic()
    while time.monotonic() - start < timeout:
        if predicate():
            return
        time.sleep(0.1)
    raise AssertionError("Timed out waiting for test state")


def main():
    mock = ThreadingHTTPServer(("127.0.0.1", 0), Mock)
    mock_thread = threading.Thread(target=mock.serve_forever, daemon=True)
    mock_thread.start()
    with tempfile.TemporaryDirectory(prefix="SID 工具 验证 ") as temp:
        session = Path(temp)
        with socket.socket() as reserve:
            reserve.bind(("127.0.0.1", 0))
            port = reserve.getsockname()[1]
        env = dict(os.environ, WECHAT_SID_SESSION=str(session))
        child = subprocess.Popen([
            str(PACKAGE / "runtime" / "mitmdump.exe"),
            "--mode", "regular", "--listen-host", "127.0.0.1", "--listen-port", str(port),
            "--allow-hosts", r"^payapp\.wechatpay\.cn(:443)?$",
            "--set", "flow_detail=0", "--set", "termlog_verbosity=error",
            "--set", f"confdir={session / 'certs'}", "-s", str(PACKAGE / "capture_addon.py"),
        ], env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            wait_for(lambda: read_json(session / "status.json").get("state") == "ready")
            checks.append("bundled runtime and addon launch in a path containing Chinese characters and spaces")
            def send(body, host="payapp.wechatpay.cn", route="/smartqr/printerad/printad"):
                payload = body.encode("utf-8") if isinstance(body, str) else json.dumps(body, ensure_ascii=False).encode("utf-8")
                conn = http.client.HTTPConnection("127.0.0.1", port, timeout=5)
                conn.request("POST", f"http://127.0.0.1:{mock.server_port}{route}", body=payload,
                             headers={"Host": host, "Content-Type": "application/json", "Connection": "close"})
                response = conn.getresponse()
                assert response.status == 200
                response.read()
                conn.close()
            send({"device_sn": "IGNORE", "sid": "IGNORE", "account_type": 2}, host="other.example.test")
            assert not (session / "device.json").exists()
            checks.append("unrelated hosts do not produce credentials")
            send({"device_sn": "IGNORE", "sid": "IGNORE", "account_type": 2}, route="/not-a-print-endpoint")
            assert not (session / "device.json").exists()
            checks.append("unrelated paths do not produce credentials")
            send("{invalid json")
            wait_for(lambda: read_json(session / "status.json").get("state") == "invalid_fields")
            assert not (session / "device.json").exists()
            checks.append("malformed requests do not produce credentials")
            send({"device_sn": "SMOKE_测试", "sid": "DUMMY_SID", "account_type": 2, "ad_content": {"private_text": "MUST_NOT_SAVE"}})
            wait_for(lambda: (session / "device.json").exists())
            credentials = read_json(session / "device.json")
            assert credentials == {"device_sn": "SMOKE_测试", "sid": "DUMMY_SID", "account_type": 2}, credentials
            assert read_json(session / "status.json")["http_status"] == 200
            assert "MUST_NOT_SAVE" not in (session / "device.json").read_text(encoding="utf-8")
            checks.append("real proxy request and response produce only the three requested fields")
            send({"device_sn": "QUERY_TEST", "account_type": 0}, route="/smartqr/printerad/printad?sid=QUERY%2BSID")
            wait_for(lambda: read_json(session / "device.json").get("device_sn") == "QUERY_TEST")
            assert read_json(session / "device.json") == {"device_sn": "QUERY_TEST", "sid": "QUERY+SID", "account_type": 0}
            checks.append("URL query SID and account_type zero supported by shipped runtime")
            assert len(requests_received) == 5, requests_received
            checks.append("each test request forwarded once; no extra printing or replay")
            (session / "stop").write_text("stop")
            child.wait(timeout=6)
            assert child.returncode == 0
            checks.append("graceful stop marker shuts down the proxy")
        except Exception:
            child.kill()
            stdout, stderr = child.communicate(timeout=5)
            print(stdout.decode(errors="replace"))
            print(stderr.decode(errors="replace"))
            raise
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=5)
            mock.shutdown()
            mock.server_close()
    report = {"passed": True, "checks": checks, "system_proxy_modified": False, "real_printer_contacted": False}
    (ROOT / "runtime-verification.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
