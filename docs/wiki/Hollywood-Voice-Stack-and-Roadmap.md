# Hollywood-Grade Voice Stack & Roadmap

Option 3 (`LocalAiWhisperPcm` — `16 kHz / 16-bit / Mono` ring buffer) is active by default so we can plug in the ultimate voice stack cleanly via `ws://127.0.0.1:8181/ws/audio-pcm` and `IVoiceResponseEngine`:

| Stack Tier | ASR (Listen) | TTS (Speak) | Latency / Quality | Best Fit |
| :--- | :--- | :--- | :--- | :--- |
| **Local Speed King** | NVIDIA Parakeet TDT 0.6B v3 (`sherpa-onnx` / `speaches`) | Kokoro-82M (`kokoro-fastapi`) | ~100–150 ms total, zero silence hallucinations, ~2 GB VRAM | 100% private, blazing fast on desktop |
| **Local Voice Cloning** | Parakeet TDT 0.6B v3 | Chatterbox Turbo | ~165 ms TTFB, 3-second zero-shot cloning | Custom character / Jarvis voice locally |
| **Cloud Cinema Grade** | Parakeet / Deepgram | ElevenLabs Flash v2.5 or Cartesia Sonic | ~75–100 ms API, unmatched emotional polish | Absolute Hollywood realism |
| **End-to-End Native** | Gemini Live API | Gemini Live API | Real-time bidirectional voice + vision | Multimodal conversational agent |

## Next Up: Phase 4 (`v1.0.0`)
- Smart Desk Companion (Idea C)
- Hands-Free Workshop Command Display (Idea D)
- Spatial Night-Vision Radar & Sentry (Idea E)
- Rehab / Fitness Form Kinetics (Idea F1) & 6-User Interactive Art Lab (Idea F2)
