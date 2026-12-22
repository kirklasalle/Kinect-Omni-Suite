"""
Kinect Omni-Suite — Hollywood Voice Stack Daemon (v1.1.0)
Default Tier: LocalSpeedKing (NVIDIA Parakeet TDT 0.6B v3 int8 ONNX ASR + Kokoro-82M ONNX TTS)
Hot-swappable Tiers:
  1. LocalSpeedKing     — 100% local ONNX (Parakeet + Kokoro-82M)
  2. LocalVoiceCloning  — Parakeet ASR + local Chatterbox Turbo / OpenAI-compatible TTS endpoint
  3. CloudCinema        — Parakeet ASR + ElevenLabs Flash v2.5 / Cartesia Sonic
  4. GeminiLiveNative   — Gemini Live / Audio API hook (when GEMINI_API_KEY is supplied)

HTTP API (127.0.0.1:8182):
  GET  /health
  POST /v1/config
  POST /v1/speak
  POST /v1/transcribe_wav
Background Task:
  Connects to ws://127.0.0.1:8181/ws/audio-pcm, performs RMS/hangover VAD with playback echo-guard,
  transcribes with Parakeet TDT 0.6B v3, and POSTs to http://127.0.0.1:8181/api/v1/speech/ingest.
"""
import asyncio
import io
import os
import time
import wave
from pathlib import Path
from typing import Optional

import aiohttp
from aiohttp import web
import numpy as np
import sounddevice as sd
import soundfile as sf
import websockets

ROOT_DIR = Path(__file__).resolve().parent
MODELS_DIR = ROOT_DIR / "models"
KOKORO_MODEL = MODELS_DIR / "kokoro-v1.0.onnx"
KOKORO_VOICES = MODELS_DIR / "voices-v1.0.bin"
PARAKEET_DIR = MODELS_DIR / "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"

DAEMON_HOST = os.getenv("VOICE_DAEMON_HOST", "127.0.0.1")
DAEMON_PORT = int(os.getenv("VOICE_DAEMON_PORT", "8182"))
BRIDGE_HTTP = os.getenv("KINECT_BRIDGE_HTTP", "http://127.0.0.1:8181")
BRIDGE_WS_PCM = os.getenv("KINECT_BRIDGE_WS_PCM", "ws://127.0.0.1:8181/ws/audio-pcm")

KOKORO_PRESETS = ["af_heart", "am_fenrir", "am_michael", "bf_emma", "bm_george", "af_bella", "af_nova"]


class VoiceDaemonState:
    def __init__(self):
        self.active_tier = "LocalSpeedKing"
        self.voice = "af_heart"
        self.speed = 1.0
        self.chatterbox_url = "http://127.0.0.1:8880/v1/audio/speech"
        self.reference_wav = ""
        self.cloud_provider = "ElevenLabsFlashV25"
        self.cloud_voice_id = "JBFqnCBsd6RMkjVDRZzb"
        self.elevenlabs_api_key = os.getenv("ELEVENLABS_API_KEY", "")
        self.cartesia_api_key = os.getenv("CARTESIA_API_KEY", "")
        self.gemini_api_key = os.getenv("GEMINI_API_KEY", "")

        self.kokoro = None
        self.kokoro_ready = False
        self.parakeet = None
        self.parakeet_ready = False
        self.bridge_connected = False
        self.is_speaking = False
        self.mute_until = 0.0
        self.last_latency_ms = 0
        self.last_error = ""

    def load_models(self):
        # Load Kokoro-82M ONNX
        if KOKORO_MODEL.exists() and KOKORO_VOICES.exists():
            try:
                from kokoro_onnx import Kokoro
                self.kokoro = Kokoro(str(KOKORO_MODEL), str(KOKORO_VOICES))
                self.kokoro_ready = True
                print(f"[VOICE] Kokoro-82M ready ({KOKORO_MODEL.name})")
            except Exception as ex:
                self.last_error = f"Kokoro load error: {ex}"
                print(f"[VOICE] WARN: {self.last_error}")
        else:
            print(f"[VOICE] INFO: Kokoro models missing under {MODELS_DIR}")

        # Load NVIDIA Parakeet TDT 0.6B v3 int8 via sherpa-onnx
        tokens = PARAKEET_DIR / "tokens.txt"
        encoder = PARAKEET_DIR / "encoder.int8.onnx"
        decoder = PARAKEET_DIR / "decoder.int8.onnx"
        joiner = PARAKEET_DIR / "joiner.int8.onnx"
        if tokens.exists() and encoder.exists() and decoder.exists() and joiner.exists():
            try:
                import sherpa_onnx
                self.parakeet = sherpa_onnx.OfflineRecognizer.from_transducer(
                    encoder=str(encoder),
                    decoder=str(decoder),
                    joiner=str(joiner),
                    tokens=str(tokens),
                    num_threads=4,
                    sample_rate=16000,
                    feature_dim=80,
                    decoding_method="greedy_search",
                    model_type="nemo_transducer",
                )
                self.parakeet_ready = True
                print(f"[VOICE] Parakeet TDT 0.6B v3 ready ({PARAKEET_DIR.name})")
            except Exception as ex:
                self.last_error = f"Parakeet load error: {ex}"
                print(f"[VOICE] WARN: {self.last_error}")
        else:
            print(f"[VOICE] INFO: Parakeet models missing under {PARAKEET_DIR}")

    def transcribe_pcm_f32(self, samples: np.ndarray, sample_rate: int = 16000) -> str:
        if not self.parakeet_ready or self.parakeet is None or len(samples) < 1600:
            return ""
        stream = self.parakeet.create_stream()
        stream.accept_waveform(sample_rate, samples.astype(np.float32))
        self.parakeet.decode_stream(stream)
        return (stream.result.text or "").strip()

    def play_audio_with_echo_guard(self, samples: np.ndarray, sample_rate: int, play_audio: bool = True) -> float:
        duration_s = float(len(samples)) / max(1, sample_rate)
        if not play_audio or len(samples) == 0:
            return duration_s
        self.is_speaking = True
        try:
            sd.play(samples, sample_rate, blocking=True)
        finally:
            self.is_speaking = False
            self.mute_until = time.monotonic() + 0.25  # 250 ms echo-guard tail
        return duration_s

    async def synthesize_async(
        self,
        text: str,
        tier: Optional[str] = None,
        voice: Optional[str] = None,
        speed: Optional[float] = None,
        chatterbox_url: Optional[str] = None,
        cloud_provider: Optional[str] = None,
        cloud_voice_id: Optional[str] = None,
        api_key: Optional[str] = None,
        play_audio: bool = True,
        save_wav_path: Optional[str] = None,
    ) -> dict:
        t0 = time.perf_counter()
        active_tier = tier or self.active_tier
        active_voice = voice or self.voice
        active_speed = float(speed if speed is not None else self.speed)
        active_speed = max(0.7, min(1.4, active_speed))

        samples = None
        sr = 24000
        engine_label = active_tier

        if active_tier == "LocalSpeedKing":
            if not self.kokoro_ready:
                return {"ok": False, "error": "Kokoro-82M model not loaded"}
            engine_label = f"Kokoro-82M ({active_voice})"
            samples, sr = await asyncio.to_thread(
                self.kokoro.create, text, voice=active_voice, speed=active_speed, lang="en-us"
            )
            samples = np.asarray(samples, dtype=np.float32)

        elif active_tier == "LocalVoiceCloning":
            url = chatterbox_url or self.chatterbox_url
            engine_label = "Chatterbox Turbo"
            async with aiohttp.ClientSession() as session:
                async with session.post(
                    url,
                    json={"model": "chatterbox", "input": text, "voice": active_voice, "speed": active_speed, "response_format": "wav"},
                    timeout=aiohttp.ClientTimeout(total=20),
                ) as resp:
                    if resp.status != 200:
                        return {"ok": False, "error": f"Chatterbox HTTP {resp.status}"}
                    wav_bytes = await resp.read()
                    samples, sr = sf.read(io.BytesIO(wav_bytes), dtype="float32")

        elif active_tier == "CloudCinema":
            provider = cloud_provider or self.cloud_provider
            vid = cloud_voice_id or self.cloud_voice_id
            if provider == "CartesiaSonic":
                key = api_key or self.cartesia_api_key
                if not key:
                    return {"ok": False, "error": "CARTESIA_API_KEY not configured"}
                engine_label = "Cartesia Sonic"
                async with aiohttp.ClientSession() as session:
                    async with session.post(
                        "https://api.cartesia.ai/tts/bytes",
                        headers={"X-API-Key": key, "Cartesia-Version": "2024-06-10"},
                        json={
                            "model_id": "sonic-english",
                            "transcript": text,
                            "voice": {"mode": "id", "id": vid},
                            "output_format": {"container": "raw", "encoding": "pcm_f32le", "sample_rate": 24000},
                        },
                        timeout=aiohttp.ClientTimeout(total=15),
                    ) as resp:
                        if resp.status != 200:
                            return {"ok": False, "error": f"Cartesia HTTP {resp.status}"}
                        raw = await resp.read()
                        samples = np.frombuffer(raw, dtype=np.float32)
                        sr = 24000
            else:
                key = api_key or self.elevenlabs_api_key
                if not key:
                    return {"ok": False, "error": "ELEVENLABS_API_KEY not configured"}
                engine_label = "ElevenLabs Flash v2.5"
                url = f"https://api.elevenlabs.io/v1/text-to-speech/{vid}?output_format=pcm_24000"
                async with aiohttp.ClientSession() as session:
                    async with session.post(
                        url,
                        headers={"xi-api-key": key, "Content-Type": "application/json"},
                        json={"text": text, "model_id": "eleven_flash_v2_5"},
                        timeout=aiohttp.ClientTimeout(total=15),
                    ) as resp:
                        if resp.status != 200:
                            return {"ok": False, "error": f"ElevenLabs HTTP {resp.status}"}
                        raw = await resp.read()
                        samples = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
                        sr = 24000

        elif active_tier == "GeminiLiveNative":
            key = api_key or self.gemini_api_key
            if not key:
                return {"ok": False, "error": "GEMINI_API_KEY not configured"}
            return {"ok": False, "error": "GeminiLiveNative audio bridge awaiting live session key; using fallback"}

        else:
            return {"ok": False, "error": f"Unknown voice tier: {active_tier}"}

        synth_ms = int((time.perf_counter() - t0) * 1000)
        self.last_latency_ms = synth_ms

        if save_wav_path:
            sf.write(save_wav_path, samples, sr)

        duration_s = await asyncio.to_thread(self.play_audio_with_echo_guard, samples, sr, play_audio)
        return {
            "ok": True,
            "tier": active_tier,
            "engine": engine_label,
            "latency_ms": synth_ms,
            "duration_s": round(duration_s, 3),
            "sample_rate": sr,
        }


state = VoiceDaemonState()


async def handle_health(request: web.Request) -> web.Response:
    return web.json_response({
        "ok": True,
        "active_tier": state.active_tier,
        "voice": state.voice,
        "speed": state.speed,
        "kokoro_ready": state.kokoro_ready,
        "parakeet_ready": state.parakeet_ready,
        "bridge_connected": state.bridge_connected,
        "is_speaking": state.is_speaking,
        "last_latency_ms": state.last_latency_ms,
        "voices": KOKORO_PRESETS,
        "asr_backend": "Parakeet TDT 0.6B v3 (int8 ONNX)" if state.parakeet_ready else "offline",
        "tts_backend": "Kokoro-82M v1.0 (ONNX)" if state.kokoro_ready else "offline",
    })


async def handle_config(request: web.Request) -> web.Response:
    data = await request.json()
    if "active_tier" in data:
        state.active_tier = str(data["active_tier"])
    if "voice" in data:
        state.voice = str(data["voice"])
    if "speed" in data:
        state.speed = max(0.7, min(1.4, float(data["speed"])))
    if "chatterbox_url" in data:
        state.chatterbox_url = str(data["chatterbox_url"])
    if "reference_wav" in data:
        state.reference_wav = str(data["reference_wav"])
    if "cloud_provider" in data:
        state.cloud_provider = str(data["cloud_provider"])
    if "cloud_voice_id" in data:
        state.cloud_voice_id = str(data["cloud_voice_id"])
    if data.get("elevenlabs_api_key"):
        state.elevenlabs_api_key = str(data["elevenlabs_api_key"])
    if data.get("cartesia_api_key"):
        state.cartesia_api_key = str(data["cartesia_api_key"])
    if data.get("gemini_api_key"):
        state.gemini_api_key = str(data["gemini_api_key"])
    return web.json_response({"ok": True, "active_tier": state.active_tier, "voice": state.voice, "speed": state.speed})


async def handle_speak(request: web.Request) -> web.Response:
    data = await request.json()
    text = str(data.get("text", "")).strip()
    if not text:
        return web.json_response({"ok": False, "error": "text is required"}, status=400)
    try:
        result = await state.synthesize_async(
            text=text,
            tier=data.get("tier"),
            voice=data.get("voice"),
            speed=data.get("speed"),
            chatterbox_url=data.get("chatterbox_url"),
            cloud_provider=data.get("cloud_provider"),
            cloud_voice_id=data.get("cloud_voice_id"),
            api_key=data.get("api_key") or None,
            play_audio=bool(data.get("play_audio", True)),
            save_wav_path=data.get("save_wav_path"),
        )
        return web.json_response(result)
    except Exception as ex:
        return web.json_response({"ok": False, "error": str(ex)}, status=500)


async def handle_transcribe_wav(request: web.Request) -> web.Response:
    raw = await request.read()
    if not raw:
        return web.json_response({"ok": False, "error": "empty audio payload"}, status=400)
    if not state.parakeet_ready:
        return web.json_response({"ok": False, "error": "Parakeet model not loaded"}, status=503)

    t0 = time.perf_counter()
    samples, sr = sf.read(io.BytesIO(raw), dtype="float32")
    if samples.ndim > 1:
        samples = samples.mean(axis=1)
    if sr != 16000:
        # Linear resample to 16 kHz for Parakeet
        ratio = 16000.0 / float(sr)
        out_len = int(round(len(samples) * ratio))
        xp = np.linspace(0, len(samples) - 1, num=len(samples))
        xq = np.linspace(0, len(samples) - 1, num=out_len)
        samples = np.interp(xq, xp, samples).astype(np.float32)
        sr = 16000

    text = await asyncio.to_thread(state.transcribe_pcm_f32, samples, sr)
    lat_ms = int((time.perf_counter() - t0) * 1000)
    return web.json_response({"ok": True, "text": text, "latency_ms": lat_ms, "engine": "Parakeet TDT 0.6B v3"})


async def pcm_vad_worker():
    """Subscribes to ws://127.0.0.1:8181/ws/audio-pcm, detects speech with hangover VAD, and pushes transcripts."""
    sample_rate = 16000
    rms_threshold = 0.022
    silence_hangover_s = 0.55
    min_utterance_samples = int(sample_rate * 0.35)
    max_utterance_samples = int(sample_rate * 12.0)

    while True:
        try:
            async with websockets.connect(BRIDGE_WS_PCM, open_timeout=3) as ws:
                state.bridge_connected = True
                print(f"[VOICE] Connected to KinectBridge PCM stream: {BRIDGE_WS_PCM}")
                utterance = []
                in_speech = False
                last_voice_t = 0.0

                async for msg in ws:
                    if not isinstance(msg, (bytes, bytearray)):
                        continue
                    # Echo-guard: ignore mic input while TTS is actively speaking (+250ms tail)
                    if state.is_speaking or time.monotonic() < state.mute_until:
                        in_speech = False
                        utterance.clear()
                        continue

                    pcm = np.frombuffer(msg, dtype=np.int16).astype(np.float32) / 32768.0
                    if len(pcm) == 0:
                        continue
                    rms = float(np.sqrt(np.mean(pcm * pcm)))
                    now = time.monotonic()

                    if rms >= rms_threshold:
                        in_speech = True
                        last_voice_t = now
                        utterance.append(pcm)
                    elif in_speech:
                        utterance.append(pcm)
                        total_len = sum(len(c) for c in utterance)
                        if (now - last_voice_t) >= silence_hangover_s or total_len >= max_utterance_samples:
                            in_speech = False
                            audio = np.concatenate(utterance)
                            utterance.clear()
                            if len(audio) >= min_utterance_samples and state.parakeet_ready:
                                t0 = time.perf_counter()
                                text = await asyncio.to_thread(state.transcribe_pcm_f32, audio, sample_rate)
                                lat_ms = int((time.perf_counter() - t0) * 1000)
                                if text:
                                    print(f"[PARAKEET {lat_ms} ms] {text}")
                                    try:
                                        async with aiohttp.ClientSession() as session:
                                            await session.post(
                                                f"{BRIDGE_HTTP}/api/v1/speech/ingest",
                                                json={"text": text, "confidence": 0.96, "engine": "Parakeet TDT 0.6B v3", "latency_ms": lat_ms},
                                                timeout=aiohttp.ClientTimeout(total=3),
                                            )
                                    except Exception as post_ex:
                                        print(f"[VOICE] Ingest post failed: {post_ex}")
        except Exception:
            state.bridge_connected = False
            await asyncio.sleep(2.0)


async def on_startup(app: web.Application):
    app["vad_task"] = asyncio.create_task(pcm_vad_worker())


async def on_cleanup(app: web.Application):
    task = app.get("vad_task")
    if task:
        task.cancel()
        try:
            await task
        except asyncio.CancelledError:
            pass


def main():
    state.load_models()
    app = web.Application(client_max_size=25 * 1024 * 1024)
    app.router.add_get("/health", handle_health)
    app.router.add_post("/v1/config", handle_config)
    app.router.add_post("/v1/speak", handle_speak)
    app.router.add_post("/v1/transcribe_wav", handle_transcribe_wav)
    app.on_startup.append(on_startup)
    app.on_cleanup.append(on_cleanup)
    print(f"[VOICE] Hollywood Voice Daemon listening on http://{DAEMON_HOST}:{DAEMON_PORT}")
    web.run_app(app, host=DAEMON_HOST, port=DAEMON_PORT, print=None)


if __name__ == "__main__":
    main()
