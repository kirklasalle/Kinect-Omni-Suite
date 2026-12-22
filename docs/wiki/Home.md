![Kinect Omni-Suite — Open-Source Spatial Workbench](https://raw.githubusercontent.com/kirklasalle/Kinect-Omni-Suite/main/docs/assets/banner-option-b-workbench-humanity.jpg)

# Kinect Omni-Suite Wiki

Welcome to the **Kinect Omni-Suite** documentation hub!

**Kinect Omni-Suite** turns a classic **Kinect for Windows v1** into a sleek, dark-mode engineering telemetry cockpit (`v1.2.0` — `.NET Framework 4.8.1 x64`, **all 9 workspaces live**) complete with **Super-Resolution & Mastering Studio** (`640×480` → **720p / 1080p / 2K** via DirectML GPU + DIS Optical-Flow), **Hollywood Voice Stack** (`Parakeet TDT 0.6B v3` + `Kokoro-82M ONNX`), **BodyParts3D X-Ray Mirror**, GPU **Kinect Fusion 3D scanner**, depth-keyed **OBS green-screen**, **5 Applied Modes**, **Blender OSC mocap**, and a local **REST API + 12-tool MCP Server**.

![3 Physical Setup Profiles — Desk, Full-Room, and 3D Scan Orbit](https://raw.githubusercontent.com/kirklasalle/Kinect-Omni-Suite/main/docs/assets/guide-physical-profiles.jpg)

## Pages
- [[Architecture-4-Layers]] — `KinectCore`, Hardware Deck, WPF Workspaces, and Dual-Plane `KinectBridge` (4A/4B)
- [[Workspaces-Guide]] — Walkthrough of Workspaces 1 through 9
- [[Anatomy-XRay-Mirror]] — Offline BodyParts3D pack (`xray-mirror` + `organui/skeleton-3d`) & CC BY-SA 2.1 JP notes
- [[KinectBridge-REST-and-MCP]] — Endpoints, 12 MCP tools, 4 resources, voice & upscale APIs, privacy guardrails & `stdio` shim
- [[Hardware-Pitfalls-and-Tuning]] — All 17 verified SDK v1.8 quirks and mitigations
- [[Hollywood-Voice-Stack-and-Roadmap]] — Shipped Hollywood Voice Stack (`v1.1.0`) + Phase 5 Multi-Gen (`v2.0.0`) roadmap
