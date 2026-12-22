# Hollywood-Grade Voice Stack (`v1.1.0` — Shipped!) & Roadmap

**Local Speed King** (`Parakeet TDT 0.6B v3 int8 ONNX` ASR + `Kokoro-82M v1.0 ONNX` TTS) is shipped as the **default active voice engine** via `companions/hollywood-voice/voice_daemon.py` (`http://127.0.0.1:8182`), with **all 4 tiers hot-swappable** inside Workspace 5, full local Ollama (`llama3.2:3b`) conversation, direct Kinect command routing, echo-guard muting, and graceful Windows SAPI fallback:

| Stack Tier | Enum Value | ASR (Listen) | TTS (Speak) | Status |
| :--- | :--- | :--- | :--- | :--- |
| **Local Speed King *(DEFAULT)*** | `LocalSpeedKing` | NVIDIA Parakeet TDT 0.6B v3 (`sherpa-onnx` int8) | **Kokoro-82M v1.0** (`kokoro-onnx`) | **Installed & Active Default** |
| **Local Voice Cloning** | `LocalVoiceCloning` | Parakeet TDT 0.6B v3 | Chatterbox Turbo (`127.0.0.1:8880`) | Hot-swappable |
| **Cloud Cinema Grade** | `CloudCinema` | Parakeet TDT 0.6B v3 | ElevenLabs Flash v2.5 / Cartesia Sonic | Hot-swappable (in-memory API key) |
| **End-to-End Native** | `GeminiLiveNative` | Gemini Live API | Gemini Live API | Hot-swappable (in-memory API key) |

Run one-time installer: `powershell -ExecutionPolicy Bypass -File companions\hollywood-voice\setup_hollywood_voice.ps1`

## Phase 4 (`v1.0.0`) — Shipped!
- Smart Desk Companion (Idea C) with `TooNear` (<40 cm) false-lock guard & discrete sit↔stand tilt
- Hands-Free Workshop Command Display (Idea D) with timers, checklist & sunlight voice fallback
- Spatial Night-Vision Radar & Sentry (Idea E) + 10th MCP tool `kinect_sentry_control`
- Rehab / Fitness Form Kinetics (Idea F1) with `Inferred`-joint skipping & non-medical disclaimer
- 6-User `PlayerIndex` Interactive Art & Spatial Instrument (Idea F2) emitting OSC `/kinect/art/note`

## Next Up: Phase 5 (`v2.0.0`) — Multi-Generation Hardware Support
| Backend Assembly | Hardware | Highlights |
| :--- | :--- | :--- |
| **`KinectCore.Abstractions`** | All | Shared SDK-free DTOs (`ISensorBackend`, frames, telemetry) — zero breaking changes to `KinectBridge` |
| **`KinectBackend.V1`** | Kinect v1 (K4W / Xbox 360) | SDK v1.8, motorized tilt (`-27°..+27°`), Near Mode, USB 2.0 |
| **`KinectBackend.V2`** | **Xbox One Kinect v2** | SDK v2.0, USB 3.0 PC Adapter (Intel/Renesas host), 1080p RGB, 512×424 ToF, 25-joint × 6 bodies, HD Face (1,347 vertices) |
| **`KinectBackend.OrbbecAzure`** | Azure Kinect DK / Orbbec Femto Bolt | Modern ToF depth, 4K RGB, 32-joint body tracking |

*Note:* SDK v1.8 and v2.0 both define `Microsoft.Kinect.dll` with colliding namespaces—splitting into dedicated backend assemblies isolates them cleanly.

## Phase 6 (`v3.0.0`) — Mobile Sensor Nodes & 3D Gaussian Splatting (3DGS)
- **Phone Camera Bridge / Native Mobile App:** Leverage high-ISO low-light phone cameras, gyro/IMUs, iOS Pro LiDAR, and Android ARCore Depth API streamed wirelessly over Wi-Fi / WebRTC into `KinectBridge`.
- **3D Gaussian Splatting (Workspace 3):** Export posed RGB frames + camera intrinsics (`COLMAP` / `transforms.json` for `gsplat` / `Nerfstudio` / `Brush`) alongside Kinect Fusion voxel meshes for photorealistic lighting, reflections, and handheld walk-arounds.
