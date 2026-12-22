# Hollywood Voice Stack Daemon (`v1.1.0`)

Powers **Kinect Omni-Suite's** Full Voice Cockpit with **Local Speed King** as the active default:
- **ASR (Listen):** **NVIDIA Parakeet TDT 0.6B v3 (int8 ONNX)** via `sherpa-onnx`
- **TTS (Speak):** **Kokoro-82M v1.0 (ONNX)** via `kokoro-onnx`
- **Hot-Swappable Tiers:**
  1. `LocalSpeedKing` *(default, 100% offline)*
  2. `LocalVoiceCloning` *(Chatterbox Turbo / OpenAI-compatible local TTS endpoint)*
  3. `CloudCinema` *(ElevenLabs Flash v2.5 or Cartesia Sonic)*
  4. `GeminiLiveNative` *(Gemini Live API hook)*

## One-Time Setup
```powershell
powershell -ExecutionPolicy Bypass -File .\setup_hollywood_voice.ps1
```
This creates `.venv` (Python 3.12 via `uv`), installs dependencies, and downloads Kokoro-82M + Parakeet TDT 0.6B v3 int8 into `models/` (gitignored).

## Run
```powershell
.\.venv\Scripts\python.exe .\voice_daemon.py
```
Listens on `http://127.0.0.1:8182` (`/health`, `/v1/config`, `/v1/speak`, `/v1/transcribe_wav`) and subscribes to `ws://127.0.0.1:8181/ws/audio-pcm` for live beamforming audio with echo-guard muting.
