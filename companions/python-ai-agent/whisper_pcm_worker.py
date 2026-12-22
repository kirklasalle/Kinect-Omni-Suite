"""
Kinect Omni-Suite — Option 3 Speech Runtime Worker (16 kHz / 16-bit / Mono PCM)
Connects to ws://127.0.0.1:8181/ws/audio-pcm and buffers live beamformed Kinect audio
for local ASR engines such as:
  - NVIDIA Parakeet TDT 0.6B v3 (via sherpa-onnx / speaches)  [Fastest / zero silence hallucination]
  - faster-whisper (large-v3-turbo)                           [99+ languages]
  - Future Hollywood-grade voice loop (Parakeet + Kokoro-82M / Chatterbox / ElevenLabs)

Recommended venv: Python 3.11 or 3.12 for broadest CUDA / ONNX wheel support.
Requires: pip install websockets
"""
import asyncio
import wave

WS_PCM_URL = "ws://127.0.0.1:8181/ws/audio-pcm"
SAMPLE_RATE = 16000
CHANNELS = 1
SAMPLE_WIDTH = 2  # 16-bit


async def capture_clip(seconds=5, out_wav="kinect_clip.wav"):
    import websockets
    target_bytes = SAMPLE_RATE * SAMPLE_WIDTH * CHANNELS * seconds
    buf = bytearray()
    async with websockets.connect(WS_PCM_URL) as ws:
        print(f"Capturing {seconds}s of 16 kHz beamformed Kinect PCM from {WS_PCM_URL}...")
        while len(buf) < target_bytes:
            chunk = await ws.recv()
            if isinstance(chunk, (bytes, bytearray)):
                buf.extend(chunk)
    with wave.open(out_wav, "wb") as wf:
        wf.setnchannels(CHANNELS)
        wf.setsampwidth(SAMPLE_WIDTH)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(buf[:target_bytes])
    print(f"Saved {out_wav} ({len(buf[:target_bytes])} bytes). Ready for Parakeet / faster-whisper!")


if __name__ == "__main__":
    asyncio.run(capture_clip())
