"""
Minimal self-hosted E2EE WebSocket relay server for LeFleur Island (LFI Connect / RelayDropTransport).

Routes opaque AES-256-GCM envelopes strictly in memory between peers sharing the same hashed room ID.
Stores ZERO files, ZERO message history, and cannot decrypt any traffic.

Usage:
    pip install websockets
    python server.py --host 0.0.0.0 --port 29350
"""

from __future__ import annotations

import argparse
import asyncio
import json
from collections import defaultdict
from urllib.parse import parse_qs, urlparse

import websockets

ROOMS: dict[str, dict[str, object]] = defaultdict(dict)


async def handler(ws):
    req_path = getattr(getattr(ws, "request", None), "path", None) or getattr(ws, "path", "")
    qs = parse_qs(urlparse(req_path).query)
    room = (qs.get("room") or [""])[0][:64]
    peer_id = (qs.get("id") or [""])[0][:64]
    if not room or not peer_id:
        await ws.close(code=1008, reason="missing room or id")
        return

    peers = ROOMS[room]
    peers[peer_id] = ws
    try:
        async for raw in ws:
            if not isinstance(raw, str) or len(raw) > 256 * 1024:
                continue
            try:
                env = json.loads(raw)
            except Exception:
                continue
            to = env.get("to", "*")
            if to == "*":
                for pid, other in list(peers.items()):
                    if pid != peer_id:
                        try:
                            await other.send(raw)
                        except Exception:
                            pass
            else:
                target = peers.get(to)
                if target is not None:
                    try:
                        await target.send(raw)
                    except Exception:
                        pass
    finally:
        if peers.get(peer_id) is ws:
            peers.pop(peer_id, None)
        if not peers:
            ROOMS.pop(room, None)


async def main() -> None:
    ap = argparse.ArgumentParser(description="LeFleur Island E2EE WebSocket Relay Server")
    ap.add_argument("--host", default="0.0.0.0")
    ap.add_argument("--port", type=int, default=29350)
    args = ap.parse_args()
    async with websockets.serve(handler, args.host, args.port, max_size=256 * 1024):
        print(f"LFI Relay listening on ws://{args.host}:{args.port}/ws")
        await asyncio.Future()


if __name__ == "__main__":
    asyncio.run(main())
