"""
PC-wide Daily / Monthly Network Traffic Counter plugin for LeFleur Island.

Uses Windows `iphlpapi.dll` `GetIfTable2` via ctypes (zero subprocess spawning, <1 ms per sample, ~0% CPU).
Counts total RX/TX across all physical/hardware network interfaces (Ethernet, Wi-Fi, USB tethering, cellular)
while excluding software loopback and tunnel adapters to prevent double-counting.
Persists totals atomically in %APPDATA%\\DynamicIsland\\plugins\\traffic-stats.json.
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import sys
import time
from datetime import datetime
from pathlib import Path
from typing import Any

from lfi_client import LfiClient, plugins_data_dir

PILL_ID = "traffic"
ICON_NET = "\uE968"  # Network / globe-data glyph
IF_TYPE_SOFTWARE_LOOPBACK = 24
IF_TYPE_TUNNEL = 131
FLAG_HARDWARE_INTERFACE = 0x01
FLAG_FILTER_INTERFACE = 0x02


class GUID(ctypes.Structure):
    _fields_ = [
        ("Data1", wt.DWORD),
        ("Data2", wt.WORD),
        ("Data3", wt.WORD),
        ("Data4", ctypes.c_ubyte * 8),
    ]


class MIB_IF_ROW2(ctypes.Structure):
    """Exact Windows x64 layout (1352 bytes)."""

    _fields_ = [
        ("InterfaceLuid", ctypes.c_uint64),
        ("InterfaceIndex", wt.DWORD),
        ("InterfaceGuid", GUID),
        ("Alias", ctypes.c_wchar * 257),
        ("Description", ctypes.c_wchar * 257),
        ("PhysicalAddressLength", wt.ULONG),
        ("PhysicalAddress", ctypes.c_ubyte * 32),
        ("PermanentPhysicalAddress", ctypes.c_ubyte * 32),
        ("Mtu", wt.ULONG),
        ("Type", wt.ULONG),
        ("TunnelType", wt.ULONG),
        ("MediaType", wt.ULONG),
        ("PhysicalMediumType", wt.ULONG),
        ("AccessType", wt.ULONG),
        ("DirectionType", wt.ULONG),
        ("InterfaceAndOperStatusFlags", ctypes.c_ubyte),
        ("OperStatus", wt.ULONG),
        ("AdminStatus", wt.ULONG),
        ("MediaConnectState", wt.ULONG),
        ("NetworkGuid", GUID),
        ("ConnectionType", wt.ULONG),
        ("TransmitLinkSpeed", ctypes.c_uint64),
        ("ReceiveLinkSpeed", ctypes.c_uint64),
        ("InOctets", ctypes.c_uint64),
        ("InUcastPkts", ctypes.c_uint64),
        ("InNUcastPkts", ctypes.c_uint64),
        ("InDiscards", ctypes.c_uint64),
        ("InErrors", ctypes.c_uint64),
        ("InUnknownProtos", ctypes.c_uint64),
        ("InUcastOctets", ctypes.c_uint64),
        ("InMulticastOctets", ctypes.c_uint64),
        ("InBroadcastOctets", ctypes.c_uint64),
        ("OutOctets", ctypes.c_uint64),
        ("OutUcastPkts", ctypes.c_uint64),
        ("OutNUcastPkts", ctypes.c_uint64),
        ("OutDiscards", ctypes.c_uint64),
        ("OutErrors", ctypes.c_uint64),
        ("OutUcastOctets", ctypes.c_uint64),
        ("OutMulticastOctets", ctypes.c_uint64),
        ("OutBroadcastOctets", ctypes.c_uint64),
        ("OutQLen", ctypes.c_uint64),
    ]


class MIB_IF_TABLE2(ctypes.Structure):
    _fields_ = [
        ("NumEntries", wt.ULONG),
        ("Table", MIB_IF_ROW2 * 1),
    ]


def read_hardware_counters() -> dict[str, tuple[int, int]]:
    """Returns {interface_luid_hex: (rx_bytes, tx_bytes)} for all non-loopback, non-tunnel hardware NICs."""
    iphlpapi = ctypes.windll.iphlpapi
    iphlpapi.GetIfTable2.argtypes = [ctypes.POINTER(ctypes.POINTER(MIB_IF_TABLE2))]
    iphlpapi.GetIfTable2.restype = wt.DWORD
    iphlpapi.FreeMibTable.argtypes = [ctypes.c_void_p]

    table_ptr = ctypes.POINTER(MIB_IF_TABLE2)()
    rc = iphlpapi.GetIfTable2(ctypes.byref(table_ptr))
    if rc != 0 or not table_ptr:
        return {}

    result: dict[str, tuple[int, int]] = {}
    try:
        count = table_ptr.contents.NumEntries
        # Offset of Table[0] in MIB_IF_TABLE2 (4-byte NumEntries + 4-byte padding for 8-byte alignment).
        base = ctypes.addressof(table_ptr.contents.Table)
        row_size = ctypes.sizeof(MIB_IF_ROW2)
        for i in range(count):
            row = MIB_IF_ROW2.from_address(base + i * row_size)
            flags = row.InterfaceAndOperStatusFlags
            if not (flags & FLAG_HARDWARE_INTERFACE):
                continue
            if flags & FLAG_FILTER_INTERFACE:
                continue
            if row.Type in (IF_TYPE_SOFTWARE_LOOPBACK, IF_TYPE_TUNNEL):
                continue
            key = f"{row.InterfaceLuid:016x}"
            result[key] = (int(row.InOctets), int(row.OutOctets))
    finally:
        iphlpapi.FreeMibTable(table_ptr)
    return result


def format_bytes(n: int | float) -> str:
    val = float(max(0, n))
    if val < 1024 ** 2:
        return f"{val / 1024:.0f} КБ"
    if val < 1024 ** 3:
        return f"{val / (1024 ** 2):.0f} МБ"
    if val < 10 * 1024 ** 3:
        return f"{val / (1024 ** 3):.2f} ГБ"
    return f"{val / (1024 ** 3):.1f} ГБ"


class TrafficStore:
    def __init__(self, path: Path):
        self.path = path
        now = datetime.now()
        self.state: dict[str, Any] = {
            "day": now.strftime("%Y-%m-%d"),
            "month": now.strftime("%Y-%m"),
            "dayRx": 0,
            "dayTx": 0,
            "monthRx": 0,
            "monthTx": 0,
            "lastCounters": {},
            "warned80": False,
            "warned100": False,
        }
        self._load()

    def _load(self) -> None:
        try:
            if self.path.exists():
                loaded = json.loads(self.path.read_text(encoding="utf-8"))
                if isinstance(loaded, dict):
                    self.state.update(loaded)
        except Exception:
            pass

    def save(self) -> None:
        try:
            tmp = self.path.with_suffix(".tmp")
            tmp.write_text(json.dumps(self.state, ensure_ascii=False, indent=2), encoding="utf-8")
            os.replace(tmp, self.path)
        except Exception:
            pass

    def update(self, counters: dict[str, tuple[int, int]], now: datetime | None = None) -> tuple[int, int]:
        now = now or datetime.now()
        day_key = now.strftime("%Y-%m-%d")
        month_key = now.strftime("%Y-%m")

        if self.state.get("month") != month_key:
            self.state["month"] = month_key
            self.state["monthRx"] = 0
            self.state["monthTx"] = 0
            self.state["warned80"] = False
            self.state["warned100"] = False

        if self.state.get("day") != day_key:
            self.state["day"] = day_key
            self.state["dayRx"] = 0
            self.state["dayTx"] = 0

        last: dict[str, list[int]] = self.state.get("lastCounters") or {}
        d_rx = 0
        d_tx = 0
        first_run = len(last) == 0

        for key, (rx, tx) in counters.items():
            if not first_run and key in last and len(last[key]) == 2:
                prev_rx, prev_tx = int(last[key][0]), int(last[key][1])
                # Handle NIC reset / reboot cleanly.
                d_rx += (rx - prev_rx) if rx >= prev_rx else rx
                d_tx += (tx - prev_tx) if tx >= prev_tx else tx
            elif not first_run:
                # Newly plugged NIC (e.g. USB tether): baseline first sample to avoid counting pre-plugin bytes.
                pass

        self.state["lastCounters"] = {k: [v[0], v[1]] for k, v in counters.items()}
        self.state["dayRx"] = int(self.state.get("dayRx", 0)) + d_rx
        self.state["dayTx"] = int(self.state.get("dayTx", 0)) + d_tx
        self.state["monthRx"] = int(self.state.get("monthRx", 0)) + d_rx
        self.state["monthTx"] = int(self.state.get("monthTx", 0)) + d_tx
        return d_rx, d_tx


def main() -> int:
    ap = argparse.ArgumentParser(description="PC-wide daily/monthly traffic counter plugin for LeFleur Island")
    ap.add_argument("--url", default=None, help="LFI API base URL override")
    ap.add_argument("--token", default=None, help="LFI API bearer token override")
    ap.add_argument("--mode", choices=("day", "month", "both"), default="both")
    ap.add_argument("--interval", type=int, default=10, help="Polling interval in seconds (min 2)")
    ap.add_argument("--monthly-limit-gb", type=float, default=0.0, help="Optional monthly quota in GB for ring & alerts")
    ap.add_argument("--once", action="store_true", help="Sample once, push pill, print summary, and exit")
    args = ap.parse_args()

    interval = max(2, args.interval)
    store = TrafficStore(plugins_data_dir() / "traffic-stats.json")
    client = LfiClient(url=args.url, token=args.token)
    last_save = 0.0

    try:
        while True:
            counters = read_hardware_counters()
            store.update(counters)

            day_rx = store.state["dayRx"]
            day_tx = store.state["dayTx"]
            day_total = day_rx + day_tx
            month_total = store.state["monthRx"] + store.state["monthTx"]

            if args.mode == "day":
                pill_text = f"↓ {format_bytes(day_rx)} · ↑ {format_bytes(day_tx)}"
            elif args.mode == "month":
                pill_text = f"Мес: {format_bytes(month_total)}"
            else:
                pill_text = f"День {format_bytes(day_total)} · Мес {format_bytes(month_total)}"

            progress = -1.0
            color = "#0A84FF"
            if args.monthly_limit_gb > 0:
                limit_bytes = args.monthly_limit_gb * (1024 ** 3)
                ratio = month_total / limit_bytes
                progress = min(1.0, max(0.0, ratio))
                if ratio >= 1.0:
                    color = "#FF453A"
                    if not store.state.get("warned100"):
                        store.state["warned100"] = True
                        client.toast(
                            "traffic-limit",
                            "Лимит трафика исчерпан",
                            f"За месяц: {format_bytes(month_total)} из {args.monthly_limit_gb:.0f} ГБ",
                            icon=ICON_NET,
                            color="#FF453A",
                            keep=True,
                        )
                elif ratio >= 0.8:
                    color = "#FF9F0A"
                    if not store.state.get("warned80"):
                        store.state["warned80"] = True
                        client.toast(
                            "traffic-limit",
                            "80% месячного лимита трафика",
                            f"Израсходовано {format_bytes(month_total)} из {args.monthly_limit_gb:.0f} ГБ",
                            icon=ICON_NET,
                            color="#FF9F0A",
                            keep=True,
                        )

            client.set_pill(
                PILL_ID,
                pill_text,
                icon=ICON_NET,
                color=color,
                progress=progress,
                ttl_seconds=max(30, interval * 3),
                priority=8,
            )

            now_m = time.monotonic()
            if args.once or now_m - last_save >= 30.0:
                store.save()
                last_save = now_m

            if args.once:
                print(
                    f"MIB_IF_ROW2 size={ctypes.sizeof(MIB_IF_ROW2)} | "
                    f"Hardware NICs={len(counters)} | "
                    f"Day: ↓{format_bytes(day_rx)} ↑{format_bytes(day_tx)} | "
                    f"Month: {format_bytes(month_total)}"
                )
                return 0

            time.sleep(interval)
    except KeyboardInterrupt:
        store.save()
        client.clear_pill(PILL_ID)
        return 0


if __name__ == "__main__":
    sys.exit(main())
