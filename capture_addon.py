"""Minimal mitmproxy addon: keep only printer credentials, never replay requests."""
import asyncio
import json
import os
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit

from mitmproxy import ctx, http


def extract_credentials(body, query_sid=None):
    if not isinstance(body, dict):
        raise ValueError("Request body must be an object")
    sn = str(body.get("device_sn") or "").strip()
    sid = str(body.get("sid") or query_sid or "").strip()
    account = body.get("account_type")
    if not sn or not sid or isinstance(account, bool):
        raise ValueError("Missing device_sn, sid, or account_type")
    if account is None or str(account).strip() == "":
        raise ValueError("Missing account_type")
    account_number = int(str(account))
    if account_number < 0 or account_number > 2147483647:
        raise ValueError("Invalid account_type")
    return {"device_sn": sn, "sid": sid, "account_type": account_number}


def atomic_json(path, data):
    temporary = path.with_suffix(".tmp")
    temporary.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(temporary, path)


class PrinterCapture:
    def __init__(self):
        self.directory = Path(os.environ["WECHAT_SID_SESSION"])
        self.directory.mkdir(parents=True, exist_ok=True)
        self.pending = {}
        self.state = {"state": "starting", "requests": 0, "tls_errors": 0}

    def report(self, state=None):
        if state:
            self.state["state"] = state
        self.state["updated_at"] = datetime.now(timezone.utc).isoformat()
        atomic_json(self.directory / "status.json", self.state)

    def running(self):
        self.report("ready")
        self.control_task = asyncio.create_task(self.monitor())

    async def monitor(self):
        # Independent of the GUI: never leave a forgotten proxy running forever.
        for _ in range(1800):
            if (self.directory / "stop").exists():
                self.report("stopped")
                ctx.master.shutdown()
                return
            await asyncio.sleep(0.5)
        self.report("timed_out")
        ctx.master.shutdown()

    def request(self, flow: http.HTTPFlow):
        if flow.request.pretty_host.lower() != "payapp.wechatpay.cn":
            return
        self.state["requests"] += 1
        if urlsplit(flow.request.path).path.rstrip("/") != "/smartqr/printerad/printad":
            self.report()
            return
        try:
            body = json.loads(flow.request.get_text(strict=False))
            self.pending[flow.id] = extract_credentials(body, flow.request.query.get("sid"))
            self.report("waiting_response")
        except (ValueError, TypeError, OverflowError):
            self.report("invalid_fields")

    def response(self, flow: http.HTTPFlow):
        credentials = self.pending.pop(flow.id, None)
        if credentials:
            # Publish only after the real print request has returned.
            atomic_json(self.directory / "device.json", credentials)
            self.state["http_status"] = flow.response.status_code
            self.report("captured")

    def error(self, flow: http.HTTPFlow):
        credentials = self.pending.pop(flow.id, None)
        if credentials:
            atomic_json(self.directory / "device.json", credentials)
            self.report("captured_network_error")

    def tls_failed_client(self, data):
        self.state["tls_errors"] += 1
        self.report("tls_error")


addons = [PrinterCapture()]
