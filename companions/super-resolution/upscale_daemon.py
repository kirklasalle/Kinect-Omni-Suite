"""
Kinect Omni-Suite — Super-Resolution HTTP Daemon (127.0.0.1:8183)
Provides async GPU job orchestration (DirectML on GTX 1050 Ti) + real-time single-frame upscaling.
"""
import asyncio
import os
import threading
import time
import uuid
from typing import Dict

import cv2
import numpy as np
from aiohttp import web

from upscale_engine import (
    compute_output_dims,
    get_best_providers,
    list_available_models,
    process_upscale_job,
    upscale_tier1_rcas,
)

HOST = os.getenv("UPSCALE_DAEMON_HOST", "127.0.0.1")
PORT = int(os.getenv("UPSCALE_DAEMON_PORT", "8183"))

jobs: Dict[str, dict] = {}
cancel_flags: Dict[str, bool] = {}
jobs_lock = threading.Lock()


def run_job_thread(job_id: str, params: dict):
    def on_progress(cur: int, total: int, fps: float, backend: str):
        pct = (cur / max(1, total)) * 100.0
        eta = (total - cur) / max(0.01, fps)
        with jobs_lock:
            j = jobs.get(job_id)
            if j:
                j["current_frame"] = cur
                j["total_frames"] = total
                j["progress_percent"] = round(pct, 1)
                j["fps"] = round(fps, 2)
                j["eta_seconds"] = round(eta, 1)
                j["backend_used"] = backend
                j["message"] = f"Mastering frame {cur}/{total} ({fps:.2f} fps)..."

    def is_cancelled() -> bool:
        return cancel_flags.get(job_id, False)

    try:
        with jobs_lock:
            jobs[job_id]["state"] = "Running"
            jobs[job_id]["message"] = "Loading frames & DirectML model..."

        res = process_upscale_job(
            input_path=params.get("input_path", ""),
            output_path=params.get("output_path", ""),
            target_resolution=params.get("target_resolution", "Fhd1080p"),
            framing_mode=params.get("framing_mode", "SmartCrop16x9"),
            frame_kind=params.get("frame_kind", "RgbVideo"),
            quality_tier=params.get("quality_tier", "Tier3_WorldClassTemporalMaster"),
            model_name=params.get("model_name", ""),
            enable_temporal=bool(params.get("enable_temporal", True)),
            temporal_blend=float(params.get("temporal_blend", 0.35)),
            rcas_sharpness=float(params.get("rcas_sharpness", 0.35)),
            tile_size=int(params.get("tile_size", 384)),
            target_fps=int(params.get("target_fps", 30)),
            progress_cb=on_progress,
            cancel_check=is_cancelled,
        )

        with jobs_lock:
            j = jobs[job_id]
            j["state"] = res["state"]
            j["current_frame"] = res.get("current_frame", 0)
            j["total_frames"] = res.get("total_frames", 0)
            j["progress_percent"] = 100.0 if res["state"] == "Completed" else j["progress_percent"]
            j["fps"] = res.get("fps", 0.0)
            j["eta_seconds"] = 0.0
            j["output_path"] = res.get("output_path", "")
            j["backend_used"] = res.get("backend_used", "")
            j["message"] = (
                f"{res['state']}: {res.get('output_width')}x{res.get('output_height')} in {res.get('elapsed_s', 0)}s"
                if res["state"] == "Completed"
                else res["state"]
            )
    except Exception as ex:
        with jobs_lock:
            j = jobs.get(job_id)
            if j:
                j["state"] = "Failed"
                j["message"] = f"Error: {ex}"


async def handle_health(request: web.Request) -> web.Response:
    providers, label = get_best_providers()
    models = list_available_models()
    return web.json_response({
        "ok": True,
        "directml_available": any("Dml" in str(p) for p in providers),
        "active_provider": label,
        "models": models,
    })


async def handle_create_job(request: web.Request) -> web.Response:
    params = await request.json()
    job_id = uuid.uuid4().hex[:12]
    record = {
        "job_id": job_id,
        "state": "Queued",
        "progress_percent": 0.0,
        "current_frame": 0,
        "total_frames": 0,
        "fps": 0.0,
        "eta_seconds": 0.0,
        "output_path": params.get("output_path", ""),
        "backend_used": "",
        "message": "Queued",
    }
    with jobs_lock:
        jobs[job_id] = record
        cancel_flags[job_id] = False
    threading.Thread(target=run_job_thread, args=(job_id, params), daemon=True).start()
    return web.json_response(record, status=202)


async def handle_get_job(request: web.Request) -> web.Response:
    job_id = request.match_info["job_id"]
    with jobs_lock:
        rec = jobs.get(job_id)
    if not rec:
        return web.json_response({"error": "job not found"}, status=404)
    return web.json_response(rec)


async def handle_cancel_job(request: web.Request) -> web.Response:
    job_id = request.match_info["job_id"]
    with jobs_lock:
        if job_id not in jobs:
            return web.json_response({"error": "job not found"}, status=404)
        cancel_flags[job_id] = True
    return web.json_response({"ok": True, "job_id": job_id, "cancel_requested": True})


async def handle_upscale_frame(request: web.Request) -> web.Response:
    raw = await request.read()
    res = request.query.get("resolution", "1080p")
    framing = request.query.get("framing", "4x3")
    sharp = float(request.query.get("sharpness", "0.35"))
    arr = np.frombuffer(raw, dtype=np.uint8)
    img = cv2.imdecode(arr, cv2.IMREAD_COLOR)
    if img is None:
        return web.json_response({"error": "Invalid image bytes"}, status=400)
    dst_w, dst_h = compute_output_dims(res, framing)
    out = upscale_tier1_rcas(img, dst_w, dst_h, framing, sharp)
    ok, buf = cv2.imencode(".png", out)
    if not ok:
        return web.json_response({"error": "PNG encode failed"}, status=500)
    return web.Response(body=buf.tobytes(), content_type="image/png")


def main():
    app = web.Application(client_max_size=50 * 1024 * 1024)
    app.router.add_get("/health", handle_health)
    app.router.add_post("/v1/jobs", handle_create_job)
    app.router.add_get("/v1/jobs/{job_id}", handle_get_job)
    app.router.add_post("/v1/jobs/{job_id}/cancel", handle_cancel_job)
    app.router.add_post("/v1/upscale_frame", handle_upscale_frame)
    print(f"[UPSCALE] Kinect Omni-Suite Super-Resolution Daemon listening on http://{HOST}:{PORT}")
    web.run_app(app, host=HOST, port=PORT, print=None)


if __name__ == "__main__":
    main()
