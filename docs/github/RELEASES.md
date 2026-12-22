# Release Notes & Tagging Commands

Once you review, commit, and push `main`, run the commands below to publish all three milestone tags and GitHub Releases cleanly:

```powershell
git add .
git commit -m "feat: Kinect Omni-Suite v0.8.0 (Phases 1-3 complete)"
git push -u origin main

git tag -a v0.1.0 -m "Phase 1 — Core Engine, Cockpit Shell & Hardware Lab"
git tag -a v0.5.0 -m "Phase 2 — Complete SDK v1.8 Workbench & Full BodyParts3D X-Ray Mirror"
git tag -a v0.8.0 -m "Phase 3 — KinectBridge, REST API, MCP Server & Companion Ecosystem"
git push origin --tags

gh release create v0.1.0 --title "v0.1.0 — Core Engine, Cockpit Shell & Hardware Lab" --notes "Initial Phase 1 release: KinectCore (.NET 4.8.1 x64), 3 setup profiles (Desk/Full-Room/3D Scan), dark cyan/amber cockpit shell, debounced tilt motor controller, 3-axis accelerometer bubble level, Streams & Diagnostics Lab with hover 3D depth ruler, USB 2.0 bandwidth check, and 30 Hz Demo Sim Mode."
gh release create v0.5.0 --title "v0.5.0 — Complete SDK v1.8 Workbench & Full BodyParts3D X-Ray Mirror" --notes "Phase 2 release: Workspace 2 (offline BodyParts3D full human skeleton: 23 xray-mirror head/hand meshes + 14 post-cranial body segments, 42,380 tris, hinged jaw, 26 callout labels, CSV recording), Workspace 3 (Kinect Fusion AMP 3D scanner with .PLY colored default), Workspace 4 (depth-keyed Green-Screen Studio with alpha feather), Workspace 5 (4-mic polar radar + Option 3 default PCM voice hook + Speech v11 + System.Speech), and Workspace 6 (Touchless & Adaptive UI Lab)."
gh release create v0.8.0 --title "v0.8.0 — KinectBridge, REST API, MCP Server & Companion Ecosystem" --notes "Phase 3 release: Dual-plane KinectBridge (Layer 4A WebSockets, 16 kHz PCM, OBS Browser Source, fused OSC/UDP; Layer 4B local REST/OpenAPI + MCP Streamable HTTP /mcp + stateless Python stdio shim), System Tray daemon mode, 4 cockpit privacy guardrails with Bearer token & amber AGENT ACTIVE badge, plus 5 ready-to-run companion clients (Web/Three.js X-Ray dashboard, OBS overlay, Python AI/Whisper worker, Blender OSC receiver, MCP stdio shim)."

gh release create v1.0.0 --title "v1.0.0 — Applied Modes Suite (All 8 Workspaces Live)" --notes "Phase 4 release: All 8 workspaces live! Adds Workspace 7 (Applied Modes: Idea C Smart Desk Companion with TooNear guard & sit/stand auto-tilt, Idea D Workshop Display with timers/checklist/sunlight voice fallback, Idea E Night-Vision Spatial Sentry with 58.5 deg FOV radar & audio corroboration, Idea F1 Rehab/Fitness Kinetics with Inferred-skip & non-medical disclaimer, Idea F2 6-user PlayerIndex Interactive Art MIDI/OSC instrument). Adds 10th MCP tool kinect_sentry_control, REST /api/v1/sentry, OSC /kinect/art/note, and documents Phase 5 (v2.0.0) multi-generation hardware roadmap (Xbox One Kinect v2 + Azure/Orbbec)."

gh release create v1.1.0 --title "v1.1.0 — Hollywood Voice Stack (Parakeet TDT + Kokoro-82M)" --notes "Hollywood Voice Stack release: Ships Local Speed King (NVIDIA Parakeet TDT 0.6B v3 int8 ONNX ASR + Kokoro-82M ONNX TTS) as the active default with all 4 tiers hot-swappable (LocalSpeedKing, LocalVoiceCloning/Chatterbox, CloudCinema ElevenLabs/Cartesia, GeminiLiveNative), Full Voice Cockpit with local Ollama conversation + direct Kinect commands + spoken confirmations + graceful SAPI fallback, Python 3.12 daemon (companions/hollywood-voice/), REST /api/v1/voice/* & /api/v1/speech/ingest, and 11th MCP tool kinect_speak."

gh release create v1.2.0 --title "v1.2.0 — World-Class Super-Resolution & Mastering Studio" --notes "Adds Workspace 9 (Super-Resolution & Mastering Studio) scaling Kinect v1 640x480@30 to 720p, 1080p, and 2K (1440p) with Preserve 4:3 / 16:9 Smart-Crop / 16:9 Pillarbox framing across RGB, PNG sequences, Active IR, edge-preserving Depth, RGBA Green-Screen Mattes, and Paired RGB+Depth. Includes DirectML GPU daemon (companions/super-resolution/), Tier 1 real-time RCAS, Tier 2 fast neural CNN, Tier 3 DIS Optical-Flow multi-frame temporal fusion + tiled FP16 Real-ESRGAN (drop in any SPAN/HAT/SwinIR .onnx), built-in 30 FPS PNG recorder, real-time /stream/frame.png?upscale=, REST /api/v1/upscale/*, and 12th MCP tool kinect_upscale_video."

gh release create v1.3.0 --title "v1.3.0 — Universal Camera Device Inspector & Any-RGB-Webcam Support" --notes "Adds universal camera device selection (Kinect v1, any Windows UVC/DirectShow webcam, virtual camera like OBS, phone-camera bridge like DroidCam/Iriun/Camo, or Demo Sim), zero-dependency DirectShow capture + standard PC mic fallback for Hollywood Voice, World-Class Camera Device Inspector inside Workspace 1 (USB VID/PID, native formats, bandwidth, hardware control ranges, 9-workspace asset utilization matrix, JSON export), REST /api/v1/devices & /api/v1/devices/select, 13th MCP tool kinect_inspect_cameras, and Phase 6 (v3.0.0) Mobile Sensor Nodes & 3D Gaussian Splatting roadmap." --latest
```
