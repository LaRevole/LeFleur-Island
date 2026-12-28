"""
Safe, strictly read-only Disk Health plugin for LeFleur Island.

Design principles ("очень осторожно"):
  - 100% read-only: never writes to monitored drives, never locks volumes, never runs chkdsk/raw IOCTLs.
  - Only checks fixed local drives (DRIVE_FIXED = 3), ignoring USB sticks, optical drives, and network shares.
  - Gentle cadence: free space every 5 min (shutil.disk_usage), physical disk HealthStatus every 30 min.
  - Temperature polling (Get-StorageReliabilityCounter) is opt-in via --read-temps.
  - Optional smartctl check is strictly opt-in via --use-smartctl and passes `-n standby` so sleeping HDDs never wake.
  - Alerts only when a real issue is detected, with a 4-hour cooldown per (drive, issue).
"""

from __future__ import annotations

import argparse
import ctypes
import json
import shutil
import subprocess
import sys
import time
from dataclasses import dataclass
from typing import Any

from lfi_client import LfiClient

DRIVE_FIXED = 3
ALERT_COOLDOWN_SEC = 4 * 3600
FREE_SPACE_INTERVAL_SEC = 5 * 60
HEALTH_INTERVAL_SEC = 30 * 60

PILL_ID = "disk-health"
ICON_DISK = "\uEDA2"   # Storage / drive glyph
ICON_WARN = "\uE7BA"   # Warning triangle


@dataclass
class Issue:
    key: str
    severity: str  # "warn" | "crit"
    title: str
    detail: str


def list_fixed_drives() -> list[str]:
    """Returns mounted fixed Windows drive roots like ['C:\\', 'D:\\']."""
    drives: list[str] = []
    try:
        mask = ctypes.windll.kernel32.GetLogicalDrives()
        for i in range(26):
            if not (mask & (1 << i)):
                continue
            root = f"{chr(ord('A') + i)}:\\"
            if ctypes.windll.kernel32.GetDriveTypeW(root) == DRIVE_FIXED:
                drives.append(root)
    except Exception:
        pass
    return drives


def check_free_space(min_free_gb: float, min_free_pct: float) -> tuple[list[Issue], list[str]]:
    issues: list[Issue] = []
    summaries: list[str] = []
    for root in list_fixed_drives():
        try:
            usage = shutil.disk_usage(root)
            if usage.total <= 0:
                continue
            free_gb = usage.free / (1024 ** 3)
            free_pct = (usage.free / usage.total) * 100.0
            letter = root[:2]
            summaries.append(f"{letter} {free_gb:.1f} ГБ ({free_pct:.0f}%)")
            if free_gb <= min_free_gb or free_pct <= min_free_pct:
                sev = "crit" if free_gb <= max(2.0, min_free_gb * 0.3) or free_pct <= 3.0 else "warn"
                issues.append(
                    Issue(
                        key=f"space:{letter}",
                        severity=sev,
                        title=f"Мало места на {letter}",
                        detail=f"Свободно {free_gb:.1f} ГБ ({free_pct:.0f}%)",
                    )
                )
        except Exception:
            continue
    return issues, summaries


def _run_ps_json(script: str, timeout: float = 12.0) -> list[dict[str, Any]]:
    try:
        creationflags = 0x08000000  # CREATE_NO_WINDOW
        proc = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script],
            capture_output=True,
            text=True,
            timeout=timeout,
            creationflags=creationflags,
        )
        if proc.returncode != 0 or not proc.stdout.strip():
            return []
        data = json.loads(proc.stdout)
        if isinstance(data, list):
            return [x for x in data if isinstance(x, dict)]
        return [data] if isinstance(data, dict) else []
    except Exception:
        return []


def check_physical_disks(read_temps: bool, temp_warn: int, temp_crit: int) -> tuple[list[Issue], int]:
    """Reads Windows Storage HealthStatus (strictly read-only)."""
    issues: list[Issue] = []
    if read_temps:
        ps = (
            "Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object { "
            "$c = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; "
            "[PSCustomObject]@{ "
            "Name = $_.FriendlyName; Health = [string]$_.HealthStatus; "
            "Op = [string]$_.OperationalStatus; Media = [string]$_.MediaType; "
            "Temp = if ($c) { $c.Temperature } else { $null }; "
            "Wear = if ($c) { $c.Wear } else { $null } "
            "} } | ConvertTo-Json -Compress"
        )
    else:
        ps = (
            "Get-PhysicalDisk -ErrorAction SilentlyContinue | "
            "Select-Object @{N='Name';E={$_.FriendlyName}},"
            "@{N='Health';E={[string]$_.HealthStatus}},"
            "@{N='Op';E={[string]$_.OperationalStatus}},"
            "@{N='Media';E={[string]$_.MediaType}} | ConvertTo-Json -Compress"
        )

    disks = _run_ps_json(ps, timeout=14.0)
    for d in disks:
        name = str(d.get("Name") or "Disk").strip()
        health = str(d.get("Health") or "").strip()
        op = str(d.get("Op") or "").strip()
        if health and health.lower() != "healthy":
            sev = "crit" if health.lower() == "unhealthy" else "warn"
            issues.append(
                Issue(
                    key=f"health:{name}",
                    severity=sev,
                    title="Проблема со здоровьем диска",
                    detail=f"{name}: {health}" + (f" ({op})" if op else ""),
                )
            )
        temp = d.get("Temp")
        if isinstance(temp, (int, float)) and 0 < temp < 150:
            if temp >= temp_crit:
                issues.append(
                    Issue(
                        key=f"temp:{name}",
                        severity="crit",
                        title="Перегрев диска",
                        detail=f"{name}: {int(temp)}°C",
                    )
                )
            elif temp >= temp_warn:
                issues.append(
                    Issue(
                        key=f"temp:{name}",
                        severity="warn",
                        title="Повышена температура диска",
                        detail=f"{name}: {int(temp)}°C",
                    )
                )
        wear = d.get("Wear")
        if isinstance(wear, (int, float)) and wear >= 90:
            issues.append(
                Issue(
                    key=f"wear:{name}",
                    severity="warn" if wear < 98 else "crit",
                    title="Высокий износ SSD",
                    detail=f"{name}: износ {int(wear)}%",
                )
            )
    return issues, len(disks)


def check_smartctl_optional(temp_warn: int, temp_crit: int) -> list[Issue]:
    """Optional read-only smartctl check; always passes `-n standby` so sleeping drives never spin up."""
    if not shutil.which("smartctl"):
        return []
    issues: list[Issue] = []
    creationflags = 0x08000000
    try:
        scan = subprocess.run(
            ["smartctl", "--scan", "-j"],
            capture_output=True,
            text=True,
            timeout=8.0,
            creationflags=creationflags,
        )
        devices = json.loads(scan.stdout).get("devices", []) if scan.stdout.strip() else []
    except Exception:
        return []

    for dev in devices[:8]:
        path = dev.get("name")
        if not path:
            continue
        try:
            proc = subprocess.run(
                ["smartctl", "-n", "standby", "-H", "-A", "-j", path],
                capture_output=True,
                text=True,
                timeout=10.0,
                creationflags=creationflags,
            )
            if not proc.stdout.strip():
                continue
            data = json.loads(proc.stdout)
            smart_ok = data.get("smart_status", {}).get("passed")
            model = str(data.get("model_name") or path)
            if smart_ok is False:
                issues.append(
                    Issue(
                        key=f"smart:{path}",
                        severity="crit",
                        title="SMART сообщает об ошибке",
                        detail=f"{model}: FAILED",
                    )
                )
            temp = data.get("temperature", {}).get("current")
            if isinstance(temp, (int, float)) and temp >= temp_warn:
                issues.append(
                    Issue(
                        key=f"smarttemp:{path}",
                        severity="crit" if temp >= temp_crit else "warn",
                        title="Высокая температура диска",
                        detail=f"{model}: {int(temp)}°C",
                    )
                )
        except Exception:
            continue
    return issues


def main() -> int:
    ap = argparse.ArgumentParser(description="Safe read-only Disk Health plugin for LeFleur Island")
    ap.add_argument("--url", default=None, help="LFI API base URL override")
    ap.add_argument("--token", default=None, help="LFI API bearer token override")
    ap.add_argument("--min-free-gb", type=float, default=10.0)
    ap.add_argument("--min-free-pct", type=float, default=10.0)
    ap.add_argument("--temp-warn", type=int, default=60)
    ap.add_argument("--temp-crit", type=int, default=70)
    ap.add_argument("--read-temps", action="store_true", help="Opt-in: read StorageReliabilityCounter temperature/wear")
    ap.add_argument("--use-smartctl", action="store_true", help="Opt-in: use smartctl -n standby if installed")
    ap.add_argument("--show-pill", action="store_true", help="Show a compact pill even when all disks are healthy")
    ap.add_argument("--once", action="store_true", help="Run a single check, print summary, and exit")
    args = ap.parse_args()

    client = LfiClient(url=args.url, token=args.token)
    last_alert: dict[str, float] = {}
    last_health_check = 0.0
    cached_health_issues: list[Issue] = []
    disk_count = 0

    try:
        while True:
            now = time.monotonic()
            space_issues, space_summaries = check_free_space(args.min_free_gb, args.min_free_pct)

            if args.once or now - last_health_check >= HEALTH_INTERVAL_SEC:
                health_issues, disk_count = check_physical_disks(args.read_temps, args.temp_warn, args.temp_crit)
                if args.use_smartctl:
                    health_issues.extend(check_smartctl_optional(args.temp_warn, args.temp_crit))
                cached_health_issues = health_issues
                last_health_check = now

            all_issues = cached_health_issues + space_issues

            for issue in all_issues:
                prev = last_alert.get(issue.key, 0.0)
                if args.once or (now - prev >= ALERT_COOLDOWN_SEC):
                    last_alert[issue.key] = now
                    color = "#FF453A" if issue.severity == "crit" else "#FF9F0A"
                    client.toast(
                        f"disk-{issue.key}",
                        issue.title,
                        issue.detail,
                        icon=ICON_WARN,
                        color=color,
                        duration_ms=7000,
                        keep=True,
                        tab="system",
                    )

            if all_issues:
                worst = "crit" if any(i.severity == "crit" for i in all_issues) else "warn"
                color = "#FF453A" if worst == "crit" else "#FF9F0A"
                text = all_issues[0].detail if len(all_issues) == 1 else f"Диски: {len(all_issues)} предупрежд."
                client.set_pill(PILL_ID, text, icon=ICON_WARN, color=color, ttl_seconds=FREE_SPACE_INTERVAL_SEC + 60, priority=25, tab="system")
            elif args.show_pill:
                label = f"Диски OK ({disk_count})" if disk_count else "Диски OK"
                client.set_pill(PILL_ID, label, icon=ICON_DISK, color="#30D158", ttl_seconds=FREE_SPACE_INTERVAL_SEC + 60, priority=5, tab="system")
            else:
                client.clear_pill(PILL_ID)

            if args.once:
                print(f"Drives checked: {len(space_summaries)} fixed, {disk_count} physical | Issues: {len(all_issues)}")
                for s in space_summaries:
                    print(f"  - {s}")
                for i in all_issues:
                    print(f"  ! [{i.severity}] {i.title}: {i.detail}")
                return 0

            time.sleep(FREE_SPACE_INTERVAL_SEC)
    except KeyboardInterrupt:
        client.clear_pill(PILL_ID)
        return 0


if __name__ == "__main__":
    sys.exit(main())
