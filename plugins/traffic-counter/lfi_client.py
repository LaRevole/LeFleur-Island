"""Minimal stdlib client for the LeFleur Island local Plugin API (127.0.0.1 HTTP/JSON)."""

from __future__ import annotations

import json
import os
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any


def default_discovery_path() -> Path:
    appdata = os.environ.get("APPDATA") or str(Path.home() / "AppData" / "Roaming")
    return Path(appdata) / "DynamicIsland" / "plugin-api.json"


def plugins_data_dir() -> Path:
    env_dir = os.environ.get("LFI_DATA_DIR")
    if env_dir:
        d = Path(env_dir)
    else:
        d = default_discovery_path().parent / "plugins-data"
    d.mkdir(parents=True, exist_ok=True)
    return d


class LfiClient:
    """Zero-dependency HTTP client with env-var (supervised mode) or plugin-api.json discovery."""

    def __init__(self, url: str | None = None, token: str | None = None, timeout: float = 2.0):
        env_url = os.environ.get("LFI_API_URL")
        env_token = os.environ.get("LFI_API_TOKEN")
        self._explicit_url = (url or env_url or "").rstrip("/") or None
        self._explicit_token = token or env_token or None
        self.timeout = timeout
        self._url = self._explicit_url or ""
        self._token = self._explicit_token or ""
        self._load_discovery()

    def _load_discovery(self) -> bool:
        if self._explicit_url and self._explicit_token:
            return True
        path = default_discovery_path()
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            if not self._explicit_url:
                self._url = str(data.get("url", "")).rstrip("/")
            if not self._explicit_token:
                self._token = str(data.get("token", ""))
            return bool(self._url and self._token)
        except Exception:
            return False

    def _request(self, method: str, path: str, payload: dict[str, Any] | None = None) -> dict[str, Any] | None:
        if not self._url or not self._token:
            if not self._load_discovery():
                return None

        url = f"{self._url}{path}"
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8") if payload is not None else None
        headers = {"Authorization": f"Bearer {self._token}"}
        if body is not None:
            headers["Content-Type"] = "application/json; charset=utf-8"

        req = urllib.request.Request(url, data=body, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=self.timeout) as resp:
                raw = resp.read().decode("utf-8", errors="replace")
                return json.loads(raw) if raw else {"ok": True}
        except urllib.error.HTTPError as e:
            # Token may have been regenerated: reload discovery once on 401.
            if e.code == 401 and not self._explicit_token and self._load_discovery():
                return None
            return None
        except Exception:
            # LFI might be closed or restarting — stay quiet.
            return None

    def set_pill(
        self,
        pill_id: str,
        text: str,
        *,
        icon: str = "\uE946",
        color: str = "",
        progress: float = -1,
        ttl_seconds: int = 60,
        priority: int = 10,
        url: str = "",
        tab: str = "",
    ) -> bool:
        res = self._request(
            "POST",
            "/api/v1/pill",
            {
                "id": pill_id,
                "text": text,
                "icon": icon,
                "color": color,
                "progress": progress,
                "ttlSeconds": ttl_seconds,
                "priority": priority,
                "url": url,
                "tab": tab,
            },
        )
        return bool(res and res.get("ok"))

    def clear_pill(self, pill_id: str) -> bool:
        res = self._request("DELETE", f"/api/v1/pill/{pill_id}")
        return bool(res and res.get("ok"))

    def toast(
        self,
        toast_id: str,
        title: str,
        text: str = "",
        *,
        icon: str = "\uE946",
        color: str = "",
        duration_ms: int = 5000,
        keep: bool = True,
        url: str = "",
        tab: str = "",
    ) -> bool:
        res = self._request(
            "POST",
            "/api/v1/toast",
            {
                "id": toast_id,
                "title": title,
                "text": text,
                "icon": icon,
                "color": color,
                "durationMs": duration_ms,
                "keep": keep,
                "url": url,
                "tab": tab,
            },
        )
        return bool(res and res.get("ok"))

    def get_state(self) -> dict[str, Any] | None:
        return self._request("GET", "/api/v1/state")
