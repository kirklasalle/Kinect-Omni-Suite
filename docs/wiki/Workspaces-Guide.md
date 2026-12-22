# Workspaces Guide

| # | Workspace | Phase | Key Controls |
| :-: | :--- | :---: | :--- |
| 1 | **Streams, Lab & Camera Device Inspector** | v1.3 | Universal source selector (Kinect v1, any RGB webcam / virtual / phone cam, Demo Sim), deep hardware inspector (VID/PID, formats, bandwidth, controls, 9-workspace matrix, JSON export), RGB/IR/Depth, 3D ruler, snapshots. |
| 2 | **Body, Face & X-Ray Mirror** | v0.5 | Real BodyParts3D skull + hinged jaw (`JawLower`) + brain + muscles + eyes + 14 full-body segments, 20-joint telemetry skeleton (`Inferred` amber filter), 26 labels, X-Ray Lens, joint angles, CSV recorder. |
| 3 | **3D Fusion Scanner Studio** | v0.5 | GTX 1050 Ti AMP volume, *Handheld Orbit* (primary), *Experimental Turntable*, *Head Bust*, *Room Corner*, alignment-energy gauge, `.PLY` (colored) / `.OBJ` / `.STL` export. |
| 4 | **Green-Screen Studio** | v0.5 | Single-user depth-keyed matting, alpha-feather slider, 5 backdrops, PNG cutout export. |
| 5 | **Audio Radar & Hollywood Voice Studio** | v1.1 | Polar beamforming radar (`-50°..+50°`), waveform/RMS + VAD scope, **Hollywood Voice Stack** (**Local Speed King DEFAULT**: Parakeet TDT 0.6B v3 + Kokoro-82M ONNX; 4 hot-swappable tiers), local Ollama chat, direct Kinect voice commands, Option 2 Kinect v11 & Option 1 `System.Speech`, auto-rearm counter. |
| 6 | **Touchless & Adaptive UI Lab** | v0.5 | Hysteresis *Far / Mid / Near* distance zones, `InteractionStream` hand cursor + grip feedback, 2-point calibration, sunlight Voice-Only fallback. |
| 7 | **Applied Modes (All 5 Live)** | v1.0 | **C** Smart Desk Companion (`TooNear` guard + sit↔stand tilt), **D** Workshop Display (timers, checklist, sunlight voice fallback), **E** Night-Vision Spatial Sentry (58.5° FOV radar, pet filter, audio corroboration), **F1** Rehab/Fitness Kinetics (`Inferred`-skip + non-medical disclaimer), and **F2** 6-user `PlayerIndex` Interactive Art (`/kinect/art/note` OSC). |
| 8 | **Bridge & Agent Hub** | v1.3 | Start/Stop dual-plane server, LAN toggle, Bearer token, 4 privacy switches, OSC/UDP target, System Tray daemon, live audit log, 13 MCP tools. |
| 9 | **Super-Resolution & Mastering Studio** | v1.2 | **640×480 → 720p / 1080p / 2K (1440p)** across RGB, PNG seq, Active IR, Depth (edge-preserving), RGBA Matte & Paired RGB+Depth; Preserve 4:3 / 16:9 Smart-Crop / 16:9 Pillarbox; Tier 1 RCAS, Tier 2 Fast Neural DirectML, Tier 3 DIS Optical-Flow + tiled FP16 Real-ESRGAN (drop-in SPAN/HAT/SwinIR ONNX); live 30 FPS PNG recorder. |
