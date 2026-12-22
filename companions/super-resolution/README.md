# Super-Resolution & Mastering Studio (`v1.2.0`)

Scales **Kinect v1 `640×480 @ 30 FPS`** footage and frames into **720p, 1080p, and 2K (1440p)** using **DirectML GPU acceleration** (works natively on NVIDIA GTX 1050 Ti 4 GB VRAM without CUDA `sm_61` conflicts).

## Quality Tiers
1. **Tier 1 (`Tier1_RealtimeShaderRcas`)** — Real-time Lanczos4 + AMD-style RCAS contrast-adaptive sharpening.
2. **Tier 2 (`Tier2_FastNeuralDirectMl`)** — Fast neural CNN (`realesr-general-x4v3.onnx`) via DirectML.
3. **Tier 3 (`Tier3_WorldClassTemporalMaster`)** — **DIS Dense Optical-Flow Multi-Frame Temporal Fusion** (anti-flicker + real sub-pixel detail recovery) + tiled FP16 Real-ESRGAN (or **any drop-in `.onnx` model** like SPAN, HAT-L, DAT, SwinIR, 4x-UltraSharp placed in `models/`).

## One-Time Setup
```powershell
powershell -ExecutionPolicy Bypass -File .\setup_super_resolution.ps1
```

## Run Daemon (for Workspace 9)
```powershell
.\.venv\Scripts\python.exe .\upscale_daemon.py
```

## Standalone CLI
```powershell
.\.venv\Scripts\python.exe .\cli.py --input capture.mp4 --res Qhd2K1440p --framing SmartCrop16x9 --tier Tier3_WorldClassTemporalMaster
```
