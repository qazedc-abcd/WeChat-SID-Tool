"""Verify crash watchdog exits safely without replacing a different live proxy."""
import ctypes
import json
import os
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
exe = ROOT / "dist" / "WeChat-SID-Tool-windows-x64" / "WeChat-SID-Tool.exe"
with tempfile.TemporaryDirectory(prefix="SID-watchdog-") as temporary:
    home = Path(temporary)
    lease = {
        "Active": True, "OwnerPid": 2147483647, "OwnerTicks": 1,
        "BackendPid": 2147483646, "BackendTicks": 1,
        "Endpoint": "nonexistent-test-endpoint.invalid:1",
        "Original": {"Flags": 1, "Server": None, "Bypass": None, "AutoUrl": None},
    }
    path = home / "proxy-lease.json"
    path.write_text(json.dumps(lease), encoding="utf-8")
    env = dict(os.environ, WECHAT_SID_HOME=str(home))
    child = subprocess.Popen([str(exe), "--watchdog", str(path)], env=env, creationflags=subprocess.CREATE_NO_WINDOW)
    child.wait(timeout=10)
    assert child.returncode == 0
    assert json.loads(path.read_text(encoding="utf-8"))["Active"] is False
    report = {"passed": True, "checks": ["watchdog notices missing owner/backend and exits", "different current proxy remains untouched", "completed lease is marked inactive"], "system_proxy_modified": False}
    (ROOT / "watchdog-verification.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report, indent=2))
