"""
Kinect Omni-Suite — Python AI Agent Companion Client
Subscribes to Layer 4A WebSocket telemetry and demonstrates Layer 4B REST / MCP calls.
Requires: pip install websockets
"""
import asyncio
import json
import urllib.request

BASE_HTTP = "http://127.0.0.1:8181"
WS_TELEMETRY = "ws://127.0.0.1:8181/ws/telemetry"


def get_status():
    with urllib.request.urlopen(f"{BASE_HTTP}/api/v1/status", timeout=3) as resp:
        return json.loads(resp.read().decode("utf-8"))


async def stream_telemetry():
    import websockets
    async with websockets.connect(WS_TELEMETRY) as ws:
        print(f"Connected to {WS_TELEMETRY}")
        async for message in ws:
            data = json.loads(message)
            dist = data.get("primaryUserDistanceMeters", 0.0)
            audio = data.get("audio") or {}
            print(f"Users={data.get('activeUsers', 0)} Dist={dist:.2f}m Tilt={data.get('elevationAngle', 0)}° "
                  f"AudioSrc={audio.get('SourceAngleDeg', 0):.1f}° VAD={audio.get('VadActive', False)}")


if __name__ == "__main__":
    print("Initial REST Status:", json.dumps(get_status().get("bridge", {}), indent=2))
    asyncio.run(stream_telemetry())
