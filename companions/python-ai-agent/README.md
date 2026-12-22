# Python AI Agent & Option 3 Voice Worker

Connects directly to **Kinect Omni-Suite Layer 4A (`KinectBridge`)**.

## Setup (Recommended: Python 3.11 or 3.12 venv)
```bash
pip install websockets
# Optional local Hollywood-grade ASR / TTS engines:
# pip install faster-whisper sherpa-onnx sounddevice
```

## Run
1. Open **Kinect Omni-Suite** → **Workspace 8 (Bridge & Agent Hub)** → click **START BRIDGE**.
2. Stream live spatial telemetry:
   ```bash
   python kinect_ai_client.py
   ```
3. Capture live `16 kHz / 16-bit / Mono` beamformed Kinect PCM for Parakeet / faster-whisper:
   ```bash
   python whisper_pcm_worker.py
   ```
