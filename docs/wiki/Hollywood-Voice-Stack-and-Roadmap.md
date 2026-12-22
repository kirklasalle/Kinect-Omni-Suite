# Hollywood-Grade Voice Stack & Roadmap

Option 3 (`LocalAiWhisperPcm` — `16 kHz / 16-bit / Mono` ring buffer) is active by default so we can plug in the ultimate voice stack cleanly via `ws://127.0.0.1:8181/ws/audio-pcm` and `IVoiceResponseEngine`:

| Stack Tier | ASR (Listen) | TTS (Speak) | Latency / Quality | Best Fit |
| :--- | :--- | :--- | :--- | :--- |
| **Local Speed King** | NVIDIA Parakeet TDT 0.6B v3 (`sherpa-onnx` / `speaches`) | Kokoro-82M (`kokoro-fastapi`) | ~100–150 ms total, zero silence hallucinations, ~2 GB VRAM | 100% private, blazing fast on desktop |
| **Local Voice Cloning** | Parakeet TDT 0.6B v3 | Chatterbox Turbo | ~165 ms TTFB, 3-second zero-shot cloning | Custom character / Jarvis voice locally |
| **Cloud Cinema Grade** | Parakeet / Deepgram | ElevenLabs Flash v2.5 or Cartesia Sonic | ~75–100 ms API, unmatched emotional polish | Absolute Hollywood realism |
| **End-to-End Native** | Gemini Live API | Gemini Live API | Real-time bidirectional voice + vision | Multimodal conversational agent |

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
