# 4-Layer System Architecture

![Kinect Omni-Suite 4-Layer Architecture & MCP Ecosystem](https://raw.githubusercontent.com/kirklasalle/Kinect-Omni-Suite/main/docs/assets/dev-architecture-ecosystem.jpg)

Kinect Omni-Suite enforces strict decoupling: WPF UI code never touches `Microsoft.Kinect` directly.

## Layers
1. **Layer 1 — `KinectCore` (Headless `.NET 4.8.1 x64` Engine)**
   - Hot-plug sensor lifecycle + automatic **30 Hz Demo Sim** fallback
   - 3 one-click Physical Setup Profiles: **Desk**, **Full-Room**, **Handheld / 3D Scan**
   - Stream & Conflict Arbiter (RGB↔IR mutual exclusion, active-workspace isolation)
   - Debounced tilt motor queue (`-27°..+27°`, `>=1,350 ms` cooldown)
   - `AudioResetRequired` recovery signal for SDK v1.x skeleton-toggle audio reset bug
2. **Layer 2 — Persistent Hardware Control Deck & Telemetry HUD**
   - Always-accessible right rail: Tilt slider/presets/amber cooldown LED, 3-axis accelerometer bubble level, Near/IR/Seated/Skeleton toggles, smoothing presets, Pro Camera settings, and rolling event log.
3. **Layer 3 — Modular WPF Workspaces (`1`–`8`)**
   - Dark-mode engineering cockpit (`#0B0E12` canvas, `#12171E` panels, `#00E5FF` cyan telemetry, `#FFB300` amber warnings/alerts).
   - Only the active workspace runs its heavy pipeline so CPU/GPU stay responsive.
4. **Layer 4 — `KinectBridge` (Dual-Plane, Tray-Capable Daemon)**
   - **4A Data Plane (High-Frequency Push):** WebSockets (`/ws/telemetry`, `/ws/audio-pcm`), OBS Browser Source (`/obs/matte`, `/obs/ir`), and OSC/UDP mocap + interactive art (port `9000`).
   - **4B Control & Agent Plane (Request/Response):** Local REST/OpenAPI (`/api/v1/...`, incl. `/api/v1/sentry`), MCP Streamable HTTP (`POST /mcp` — 10 tools), and stateless Python `stdio` shim.

## Phase 5 Multi-Gen Split (`v2.0.0` Planned)
SDK v1.8 and SDK v2.0 both ship `Microsoft.Kinect.dll` with colliding namespaces. Phase 5 splits Layer 1 into:
- `KinectCore.Abstractions` (SDK-free DTOs + `ISensorBackend`)
- `KinectBackend.V1` (Kinect v1 / Xbox 360)
- `KinectBackend.V2` (Xbox One Kinect v2 via USB 3.0 PC Adapter)
- `KinectBackend.OrbbecAzure` (Azure Kinect DK / Orbbec Femto Bolt)

Layers 2–4 remain unchanged because every backend emits identical normalized telemetry and frames.
