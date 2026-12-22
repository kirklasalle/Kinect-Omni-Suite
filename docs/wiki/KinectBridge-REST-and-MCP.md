# KinectBridge — REST API & MCP Server

**Golden Rule:** Never stream 30 FPS frames or continuous raw audio PCM over MCP JSON-RPC. Use MCP/REST for discrete queries, snapshots, and actions; hand off Layer 4A WebSocket / OBS / OSC URLs for high-frequency streams.

## Layer 4A — Data Plane
- `ws://127.0.0.1:8181/ws/telemetry` — ~15 Hz JSON skeleton/face/audio telemetry
- `ws://127.0.0.1:8181/ws/audio-pcm` — Binary `16 kHz / 16-bit / Mono` beamformed PCM
- `http://127.0.0.1:8181/obs/matte?stream=matte` — Transparent OBS Browser Source
- `http://127.0.0.1:8181/obs/ir?stream=ir` — Active IR night-vision Browser Source
- `udp://127.0.0.1:9000` — Fused OSC 1.0 mocap (`/kinect/skeleton/*`, `/kinect/face/*`, `/kinect/hand/*`, `/kinect/audio/angle`, `/kinect/art/note`)

## Layer 4B — REST & MCP (`POST /mcp`)
- OpenAPI spec: `GET /api/v1/openapi.json`
- Devices REST: `GET /api/v1/devices`, `POST /api/v1/devices/select`
- Upscale REST: `GET /api/v1/upscale/status`, `POST /api/v1/upscale/start`, `POST /api/v1/upscale/cancel`, real-time `GET /stream/frame.png?upscale=720p|1080p|2k`
- Voice REST: `GET /api/v1/voice/status`, `POST /api/v1/voice/config`, `POST /api/v1/voice/speak`, `POST /api/v1/speech/ingest`
- Sentry REST: `GET /api/v1/sentry`, `POST /api/v1/sentry` (`arm` | `disarm` | `status` | `list_events`)
- 13 MCP tools: `kinect_get_status`, `kinect_get_spatial_summary`, `kinect_measure_point`, `kinect_get_stream_endpoints`, `kinect_capture_frame`, `kinect_get_recent_speech`, `kinect_set_profile`, `kinect_set_tilt`, `kinect_fusion_control`, `kinect_sentry_control`, `kinect_speak`, `kinect_upscale_video`, **`kinect_inspect_cameras`**
- 4 MCP resources: `kinect://status`, `kinect://telemetry/latest`, `kinect://events/recent`, `kinect://exports/meshes`

## 4 Privacy & Hardware Safety Guardrails
1. **Read Telemetry & Status** (default ON)
2. **Allow Camera Captures** (default OFF)
3. **Allow Audio / Speech Transcripts** (default OFF)
4. **Allow Hardware Control** (default OFF)

All requests respect the optional Bearer token and flash the amber **`AGENT ACTIVE`** badge in the cockpit top bar.
