![Kinect Omni-Suite — Open-Source Spatial Workbench](docs/assets/banner-option-b-workbench-humanity.jpg)

# Kinect Omni-Suite

**Turn a classic Kinect for Windows v1 into a dark-mode telemetry cockpit: live 3D BodyParts3D X-Ray Mirror, GPU 3D scanner, OBS depth-keyed green-screen, Blender mocap rig, and MCP-powered spatial eye for AI agents.**

![Version](https://img.shields.io/badge/version-v1.2.0%20Super--Res%20Studio-00E5FF?style=for-the-badge)
![Platform](https://img.shields.io/badge/.NET%20Framework-4.8.1%20x64-512BD4?style=for-the-badge&logo=dotnet)
![SDK](https://img.shields.io/badge/Kinect%20SDK-v1.8%20%2B%20Toolkit-0078D4?style=for-the-badge)
![MCP](https://img.shields.io/badge/MCP-Streamable%20HTTP%20%2B%20stdio-FFB300?style=for-the-badge)
![License](https://img.shields.io/badge/license-MIT%20%2B%20CC%20BY--SA%202.1%20JP-00E676?style=for-the-badge)

> **Why buy a \$1,500 depth rig when a \$30 Kinect v1 still has an IR projector, Near Mode down to 0.4 m, 4-mic beamforming, and a motorized tilt actuator?** Kinect Omni-Suite gives it a modern 2026 command center—native WPF desktop performance up front, WebSocket/OSC/REST/MCP hub underneath.

---

## What You Get Inside One Dark-Mode Cockpit

| Workspace | Feature | Highlights |
| :--- | :--- | :--- |
| **1. Lab** | **Streams & Diagnostics** | RGB (`640×480@30` / `1280×960@12`), Active IR (with tactical cyan tint), Depth (Colorized / Raw mm / Player Index / Coordinate Overlay), Split/PiP compare, **pixel-hover 3D `(X, Y, Z)` depth ruler**, USB 2.0 bandwidth health, and PNG+JSON snapshots. |
| **2. Body** | **BodyParts3D X-Ray Mirror & Kinetics** | **100% offline scientific full human skeleton** (`cranium`, hinged `jaw` driven by `JawLower`, `cerebrum`, `hindbrain`, `muscles`, `eyes` from `xray-mirror` + **14 BodyParts3D post-cranial segments / 42,380 tris** from `organui/skeleton-3d`), 20-joint telemetry skeleton (`Inferred` joints in amber), 26 callout labels, Hand-Tracked X-Ray Lens, 6 Animation Unit meters, joint angles, and CSV recording. |
| **3. Scan** | **3D Fusion Scanner Studio** | GPU-accelerated (`AMP`) volumetric reconstruction: **Handheld Orbit** (primary), *Experimental Turntable*, *Portrait Head Bust*, *Room Corner*, alignment-energy health gauge, `CameraPoseFinder`, and **`.PLY` (vertex color default) / `.OBJ` / binary `.STL`** export. |
| **4. Matte** | **Green-Screen Studio** | Depth-keyed RGBA foreground cutout (no physical green screen!), alpha-feather edge smoothing, 5 backdrops (`ChromaGreen`, `ChromaBlue`, `DarkStudio`, `DeepCyanGrid`, checkerboard), and PNG cutout export. |
| **5. Audio** | **4-Mic Radar & Hollywood Voice Stack** | Polar beamforming radar (`-50°` to `+50°`), waveform/RMS + VAD scope, **Hollywood Voice Stack Studio** (**Local Speed King DEFAULT**: NVIDIA Parakeet TDT 0.6B v3 ONNX ASR + Kokoro-82M ONNX TTS; hot-swappable with Chatterbox Turbo, ElevenLabs/Cartesia Cloud Cinema, and Gemini Live API), local **Ollama (`llama3.2:3b`)** conversation, direct Kinect voice commands, and graceful SAPI fallback. |
| **6. Touch** | **Touchless & Adaptive UI Lab** | Hysteresis-smoothed *Far / Mid / Near* distance zones morphing UI scale dynamically, `InteractionStream` air-grip cursor, 2-point calibration, and **Voice-Only Sunlight Washout Fallback**. |
| **7. Apps** | **Applied Modes *(All 5 Live!)*** | **Idea C** Desk Companion (`TooNear` guard + sit/stand auto-tilt), **Idea D** Workshop Display (timers, checklist, sunlight voice fallback), **Idea E** Night-Vision Spatial Sentry (58.5° FOV radar, pet filter, audio corroboration), **Idea F1** Rehab/Fitness Kinetics (`Inferred`-skip + non-medical disclaimer), and **Idea F2** 6-user `PlayerIndex` Interactive Art (`/kinect/art/note` OSC). |
| **8. Bridge** | **Universal Hub & MCP Agent Server** | Tray-capable dual-plane server: **Layer 4A** (WebSocket telemetry, `16 kHz` PCM, OBS Browser Source, `?upscale=720p\|1080p\|2k`, fused OSC/UDP incl. `/kinect/art/note`) + **Layer 4B** (REST/OpenAPI `/api/v1/...` incl. `/api/v1/voice/*` & `/api/v1/upscale/*`, **12 MCP tools** incl. `kinect_sentry_control`, `kinect_speak`, `kinect_upscale_video` + `stdio` shim), 4 opt-in privacy switches, Bearer token, amber `AGENT ACTIVE` badge & audit log. |
| **9. Upscale** | **Super-Resolution & Mastering Studio** | Scales Kinect v1 `640×480@30` → **720p, 1080p, and 2K (1440p)** across **all frame types** (RGB, PNG seq, Active IR, edge-preserving Depth, RGBA Matte, Paired RGB+Depth) & **all 3 framing modes** (`Preserve 4:3`, `16:9 Smart-Crop`, `16:9 Pillarbox`). **Tier 1** real-time RCAS, **Tier 2** fast DirectML neural (`realesr-general-x4v3`), **Tier 3** DIS Optical-Flow multi-frame temporal fusion + tiled FP16 Real-ESRGAN (drop in any SPAN/HAT/SwinIR `.onnx`). Built-in 30 FPS PNG recorder! |

---

## Physical Setup Profiles

![3 Physical Setup Profiles — Desk, Full-Room, and 3D Scan Orbit](docs/assets/guide-physical-profiles.jpg)

---

## BodyParts3D X-Ray Mirror & Real-Time Anatomy

![BodyParts3D X-Ray Mirror Split Registration Study](docs/assets/guide-xray-anatomy-pipeline.jpg)

---

## 4-Layer Architecture

![Kinect Omni-Suite 4-Layer Architecture & MCP Ecosystem](docs/assets/dev-architecture-ecosystem.jpg)

```mermaid
flowchart LR
    HW["Kinect for Windows v1<br/>or Demo Sim / .xed"] --> L1["Layer 1: KinectCore<br/>Profiles · Arbiter · Tilt Queue · Pipelines"]
    L1 --> L2["Layer 2: Hardware Deck<br/>Tilt · Bubble Level · Pro Camera · HUD"]
    L1 --> L3["Layer 3: WPF Cockpit<br/>Workspaces 1–8"]
    L1 --> L4A["Layer 4A: Data Plane<br/>WebSocket · 16 kHz PCM · OSC · OBS"]
    L1 <--> L4B["Layer 4B: Control & Agent Plane<br/>REST /api/v1 · MCP /mcp · Guardrails"]
```

---

## Companion Ecosystem (`companions/`)

| Companion | Path | Protocol |
| :--- | :--- | :--- |
| **Modern Web / Three.js 3D Dashboard** | [`companions/web-dashboard/index.html`](companions/web-dashboard/index.html) | WebSocket + REST + Fresnel X-Ray GLSL shader |
| **Zero-Plugin OBS Browser Source** | [`companions/obs-overlay/matte.html`](companions/obs-overlay/matte.html) | `http://127.0.0.1:8181/obs/matte?stream=matte` |
| **Python AI Agent & Option 3 Voice Worker** | [`companions/python-ai-agent/`](companions/python-ai-agent/) | `ws://.../ws/telemetry` + `ws://.../ws/audio-pcm` |
| **Hollywood Voice Stack Daemon (Parakeet + Kokoro-82M)** | [`companions/hollywood-voice/`](companions/hollywood-voice/) | `http://127.0.0.1:8182` (`/health`, `/v1/speak`, `/v1/config`, `/v1/transcribe_wav`) |
| **Super-Resolution & Mastering Studio (DirectML GPU)** | [`companions/super-resolution/`](companions/super-resolution/) | `http://127.0.0.1:8183` (`/health`, `/v1/jobs`, `/v1/upscale_frame`) + `cli.py` |
| **Blender OSC / UDP Mocap Receiver** | [`companions/blender-mocap/kinect_osc_receiver.py`](companions/blender-mocap/kinect_osc_receiver.py) | UDP port `9000` (Skeleton + Face 6-DOF/AUs + Hands) |
| **MCP `stdio` Shim (Zero Deps)** | [`companions/mcp-stdio-shim/kinect_mcp_stdio.py`](companions/mcp-stdio-shim/kinect_mcp_stdio.py) | `stdio` JSON-RPC 2.0 → `http://127.0.0.1:8181/mcp` |

### Quick MCP Client Setup
```json
{
  "mcpServers": {
    "kinect-omni-suite": {
      "command": "python",
      "args": ["d:/Projects/Kinect/companions/mcp-stdio-shim/kinect_mcp_stdio.py"]
    }
  }
}
```
> **Safety first:** Camera captures, audio transcripts, and physical tilt/profile/fusion control all default to **OFF** inside **Workspace 8**. Flip only the scopes you trust—every tool call flashes the amber **`AGENT ACTIVE`** pill and logs to the live audit trail.

---

## Quick Start

### Prerequisites
- Windows 10/11 (x64) with **.NET Framework 4.8.1** targeting pack & SDK
- **Kinect for Windows SDK v1.8** + **Developer Toolkit v1.8.0** *(optional for Demo Sim Mode!)*
- Kinect for Windows v1 (commercial) unlocks Near Mode, IR emitter toggle, and Pro Camera Settings; Xbox 360 Kinect degrades gracefully.

### Build & Run
```powershell
dotnet build KinectOmniSuite.sln -c Debug -p:Platform=x64
.\tests\KinectCore.Tests\bin\x64\Debug\net481\KinectCore.Tests.exe
.\src\KinectOmniSuite\bin\x64\Debug\net481\KinectOmniSuite.exe
```
No physical Kinect plugged in? It automatically boots into **30 Hz Demo Sim Mode** so you can test every single workspace immediately.

---

## Hardware Showcase & Roadmap

![Kinect 360 (v1) & Xbox One (v2) Studio Blueprint](docs/assets/banner-option-a-studio-blueprint.jpg)

> **Current release (`v1.2.0`):** **All 9 workspaces live** — **Hollywood Voice Stack** (**Local Speed King DEFAULT**) + **World-Class Super-Resolution & Mastering Studio** (640×480 → 720p/1080p/2K, DirectML GPU, DIS Optical-Flow temporal fusion, 12 MCP tools) for **Kinect for Windows v1** (SDK v1.8) with graceful degradation for **Kinect for Xbox 360 (v1)**.

### Phase 5 (`v2.0.0`) — Multi-Generation Hardware Roadmap
| Generation / Backend | Depth & RGB | Bodies / Face | Key Architectural Note |
| :--- | :--- | :--- | :--- |
| **`KinectBackend.V1`** *(Current)* | `640×480` Structured Light + `640×480` / `1280×960` RGB | 20-joint / 2 bodies + 6 silhouettes | Motorized tilt (`-27°..+27°`), Near Mode, USB 2.0 |
| **`KinectBackend.V2`** *(Xbox One)* | `512×424` ToF + `1080p@30` RGB (simultaneous IR) | 25-joint / 6 full bodies + HD Face (1,347 verts) | Requires USB 3.0 PC Adapter (Intel/Renesas host) |
| **`KinectBackend.OrbbecAzure`** | Azure Kinect DK / Orbbec Femto Bolt ToF + 4K RGB | 32-joint multi-body tracker | Modern USB 3 / USB-C continuation path |

All backends will plug into **`KinectCore.Abstractions`** so `Microsoft.Kinect.dll` v1.8 and v2.0 never collide—and **`KinectBridge` (REST, MCP, OSC, OBS, Web Dashboard)** stays 100% unchanged.

---

## Documentation & Community
- **Full Design & Due-Diligence Blueprint:** [`KINECT_MASTER_DESIGN_NOTES.md`](KINECT_MASTER_DESIGN_NOTES.md)
- **Wiki Pages:** [`docs/wiki/`](docs/wiki/)
- **Releases & Changelog:** [`docs/github/RELEASES.md`](docs/github/RELEASES.md)
- **Community Discussions:** Join us in the **Discussions** tab!

---

## Attributions & Licenses
- **Application Code:** MIT License ([`LICENSE`](LICENSE)) — © 2026 Kirk LaSalle
- **3D Anatomical Models (`Assets/Anatomy/`):** **BodyParts3D, © The Database Center for Life Science**, licensed under **CC BY-SA 2.1 Japan** — see [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).
- **X-Ray Mirror Head/Hand Meshes, Labels & Fresnel Shader Concepts:** [`Hashem-Al-Ghaili/xray-mirror`](https://github.com/Hashem-Al-Ghaili/xray-mirror) (MIT)
- **Post-Cranial Full Body Skeleton Source:** [`organui/skeleton-3d`](https://github.com/organui/skeleton-3d) (MIT code; CC BY-SA 2.1 JP model)
