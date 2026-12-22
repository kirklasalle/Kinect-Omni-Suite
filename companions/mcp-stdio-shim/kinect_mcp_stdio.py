"""
Kinect Omni-Suite — Stateless MCP stdio Shim (Zero external dependencies!)
Proxies MCP JSON-RPC 2.0 messages over stdin/stdout to http://127.0.0.1:8181/mcp.
Stays alive cleanly even if the WPF cockpit restarts (reports "sensor_host_offline").

Example MCP client config:
{
  "mcpServers": {
    "kinect-omni-suite": {
      "command": "python",
      "args": ["d:/Projects/Kinect/companions/mcp-stdio-shim/kinect_mcp_stdio.py"]
    }
  }
}
"""
import json
import os
import sys
import urllib.error
import urllib.request

MCP_URL = os.environ.get("KINECT_MCP_URL", "http://127.0.0.1:8181/mcp")
BEARER_TOKEN = os.environ.get("KINECT_BEARER_TOKEN", "")


def forward_to_host(raw_line: str):
    req = urllib.request.Request(
        MCP_URL,
        data=raw_line.encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    if BEARER_TOKEN:
        req.add_header("Authorization", f"Bearer {BEARER_TOKEN}")
    with urllib.request.urlopen(req, timeout=10) as resp:
        return resp.read().decode("utf-8").strip()


def main():
    for line in sys.stdin:
        raw = line.strip()
        if not raw:
            continue
        try:
            msg = json.loads(raw)
        except Exception:
            continue
        msg_id = msg.get("id")
        try:
            reply = forward_to_host(raw)
            if reply:
                sys.stdout.write(reply + "\n")
                sys.stdout.flush()
        except Exception as exc:
            if msg_id is not None:
                offline = {
                    "jsonrpc": "2.0",
                    "id": msg_id,
                    "result": {
                        "isError": True,
                        "content": [{
                            "type": "text",
                            "text": f"sensor_host_offline: Kinect Omni-Suite Bridge unreachable at {MCP_URL} ({exc})"
                        }]
                    }
                }
                sys.stdout.write(json.dumps(offline) + "\n")
                sys.stdout.flush()


if __name__ == "__main__":
    main()
