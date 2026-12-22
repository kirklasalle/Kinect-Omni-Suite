# Kinect Omni-Suite — Master Design & Architecture Notes

> **Document Status:** `v0.1.0`–`v1.3.0` Shipped (**Universal Camera Inspector & Any-RGB-Webcam**) — **Phase 5 (`v2.0.0`) Multi-Gen** & **Phase 6 (`v3.0.0`) Mobile Sensor Nodes + 3D Gaussian Splatting** Defined (`kirklasalle/Kinect-Omni-Suite`)
> **Working Title:** **Kinect Omni-Suite** *(Master Kinect Desktop Powerhouse & Universal Sensor Hub)*
> **Owner / Author:** Kirk LaSalle
> **Date:** 2026-12-22
> **Repository:** https://github.com/kirklasalle/Kinect-Omni-Suite
> **Target Platform:** Windows · Native WPF (`.NET Framework 4.8.1`, **x64**) + Dual-Plane `KinectBridge` (WebSockets, OSC, OBS, REST/OpenAPI, MCP)
> **Reference SDK Root:** [`G:\Kinect`](file:///G:/Kinect) & [`C:\Program Files\Microsoft SDKs\Kinect`](file:///C:/Program%20Files/Microsoft%20SDKs/Kinect)
> **Third-Party Notices:** [`THIRD_PARTY_NOTICES.md`](file:///d:/Projects/Kinect/THIRD_PARTY_NOTICES.md) (MIT `xray-mirror` + `organui/skeleton-3d`; **BodyParts3D © DBCLS, CC BY-SA 2.1 JP**)
> **Active Default Speech Runtime:** **Hollywood Voice Stack — Local Speed King** (`Parakeet TDT 0.6B v3 int8 ONNX` ASR + `Kokoro-82M ONNX` TTS via `companions/hollywood-voice/voice_daemon.py` on `127.0.0.1:8182`), hot-swappable across all 4 tiers (Local Cloning / Cloud Cinema / Gemini Live API) with local Ollama chat & graceful SAPI fallback. Options 1 & 2 remain live and hot-swappable.

---

## 1. Project Identity & Vision

**Kinect Omni-Suite** is a modular native desktop powerhouse built to unify **every** hardware and software capability of the **Microsoft Kinect for Windows SDK v1.8** and **Developer Toolkit v1.8.0** inside one sleek, dark-mode engineering cockpit—and simultaneously modernize the sensor for 2026 workflows via a built-in, multi-protocol **Sensor Bridge (`KinectBridge`)**.

### Core Goals
1. **Master Desktop Powerhouse (First):** Native **WPF (`.NET Framework 4.8.1`, x64)** desktop application providing complete control, diagnostics, visualization, and recording across all Kinect v1.8 subsystems (RGB, High-Res RGB, Depth, Active IR, Coordinate Mapping, 20-Joint Skeleton, 2D/3D Face Tracking, Kinect Fusion 3D Scanning, Background Removal, 4-Mic Beamforming Audio, Multi-Runtime Speech, Adaptive Distance UI, and Hand-Grip Controls).
2. **All Three Physical Setups Supported From Day One:**
   - **Desk Mode** — Near Mode (`~0.4 m`), Seated Skeleton, Face Tracking priority, tight auto-tilt framing.
   - **Full-Room Mode** — Default Depth (`0.8–4.0 m`), Standing 20-Joint Skeleton, Adaptive Distance Zones, Touchless Hand-Grip Controls.
   - **Handheld / 3D Scan Mode** — Dedicated high-throughput GPU Kinect Fusion pipeline with toggleable Near/Default range and live 3-axis accelerometer level indicator.
3. **All Five External Bridge & Agent Consumers (Planned & Architected Upfront):**
   - **Modern Web / Three.js Dashboard** (desktop or tablet across LAN)
   - **Python / Local AI Agent SDK** (structured spatial/presence JSON events + 16 kHz beamformed PCM audio)
   - **OBS Virtual Green-Screen / Video Out** (depth-keyed RGBA cutout & Active IR night vision)
   - **Blender / 3D Mocap Streamer** (low-latency OSC/UDP bone orientations, head pose, facial Animation Units, BVH/JSON export)
   - **Local REST API & MCP Client Agents** (Antigravity, Claude Desktop, Cursor, local LLMs, Home Assistant / Stream Deck)
4. **All Three Speech Runtimes as Selectable Options:**
   - Windows Built-in `System.Speech.Recognition` (`MS-1033-80-DESK`)
   - Microsoft Speech Platform v11 + Kinect Acoustic Model (`SR_MS_en-US_Kinect_11.0`)
   - Local AI / Whisper Bridge ASR (16 kHz / 16-bit / Mono beamformed PCM streamed to Python Whisper)
5. **Visual Aesthetic:** **Sleek dark-mode engineering/telemetry cockpit** with high-contrast charcoal/obsidian surfaces, crisp hairline panel borders, **accent cyan** for live tracking/telemetry, **accent amber** for warnings/motor movement/thresholds/armed alerts, and tabular monospace numeric readouts so live figures never jitter.

---

## 2. Due-Diligence Audit: Local Hardware, Environment & `G:\Kinect`

Every item below was directly audited and verified on this machine before locking in the architecture.

### 2.1 Hardware & System Profile

| Component | Verified Status / Finding | Impact on Design |
| :--- | :--- | :--- |
| **Kinect Sensor** | Commercial **Kinect for Windows v1** (PnP profiles present: `Kinect for Windows Camera`, `Audio Array Control`, `Audio Control`, `Security Control`, `Device`, `Microphone Array (Kinect USB Audio)`). *(Currently disconnected / `Unknown` status when audited.)* | Unlocks **Near Mode** (`~0.4 m`), `ForceInfraredEmitterOff`, and manual `ColorCameraSettings` (exposure, gain, white balance, backlight) unavailable on Xbox 360 Kinect hardware. |
| **GPU** | **NVIDIA GeForce GTX 1050 Ti (4 GB VRAM)**, Driver `32.0.15.8278` | Supports DirectX 11 / C++ AMP (`ReconstructionProcessor.Amp`) for smooth, real-time 30 FPS **Kinect Fusion** 3D volumetric reconstruction. |
| **Build Toolchain** | `.NET Framework 4.8.1` targeting pack; **Visual Studio 2022 BuildTools** & **VS 18 BuildTools** (`MSBuild`); `dotnet.exe`; `Python 3.15` (`C:\Python315\python.exe`) | Ready to build native `.NET Framework 4.8.1` **x64** WPF + C# class libraries and companion Python AI/Whisper tooling without extra IDE installs. |
| **SDK Env Vars** | `KINECTSDK10_DIR` = `C:\Program Files\Microsoft SDKs\Kinect\v1.8\`<br>`KINECT_TOOLKIT_DIR` = `C:\Program Files\Microsoft SDKs\Kinect\Developer Toolkit v1.8.0\`<br>`FTSDK_DIR` = `C:\Program Files\Microsoft SDKs\Kinect\Developer Toolkit v1.8.0\` | Project references can resolve cleanly via standard MSBuild environment variables rather than brittle hardcoded paths. |
| **Offline Dev Tool** | `KinectStudio.exe` (`KinectStudioConnector32/64.dll`, `KinectStudioNative.dll`) installed in `Developer Toolkit v1.8.0\Tools\KinectStudio` | Supports recording and replaying `.xed` sensor streams offline—enables development and regression testing without plugging in the physical sensor every time. |

### 2.2 Verified Native x64 & Managed Redistributables

All native dependencies have **amd64 (x64)** binaries inside `C:\Program Files\Microsoft SDKs\Kinect\Developer Toolkit v1.8.0\Redist\amd64\`, eliminating 32-bit memory ceilings during large 3D Kinect Fusion scans:

- **Native x64 DLLs:** `FaceTrackData.dll`, `FaceTrackLib.dll`, `KinectBackgroundRemoval180_64.dll`, `KinectFusion180_64.dll`, `KinectInteraction180_64.dll`
- **Managed Assemblies:**
  - `C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll`
  - `C:\Program Files\Microsoft SDKs\Kinect\Developer Toolkit v1.8.0\Redist\Microsoft.Kinect.Toolkit.BackgroundRemoval.dll`
  - `C:\Program Files\Microsoft SDKs\Kinect\Developer Toolkit v1.8.0\Redist\Microsoft.Kinect.Toolkit.Interaction.dll`
  - Legacy Web assets also present in `Redist\Content\Web\` (`Kinect-1.8.0.js`, `KinectWorker-1.8.0.js`, `Kinect-1.8.0.css`) for reference only.

### 2.3 Verified Speech Runtimes *(Good News From Deep Audit)*

A deeper registry and GAC audit corrected our initial quick folder check—**both** local Windows and Microsoft Speech Platform v11 runtimes are **already installed and ready to use**:

| Runtime Option | Verified Installed State | Recognizer / Assembly Details |
| :--- | :--- | :--- |
| **Option 1: Windows `System.Speech`** | **Installed** | `MS-1033-80-DESK` — *Microsoft Speech Recognizer 8.0 for Windows (English - US)* |
| **Option 2: Speech Platform v11 + Kinect Acoustic Model** | **Installed** *(x64 & x86 registry hives + GAC)* | `SR_MS_en-US_Kinect_11.0` — *Microsoft Server Speech Recognition Language - Kinect (en-US)*<br>`SR_MS_ZXX_Lightweight_v11.0` — *Microsoft Lightweight Speech Recognizer v11.0*<br>`Microsoft.Speech.dll` v11.0.0.0 found in **GAC** and `Developer Toolkit v1.8.0\bin\Microsoft.Speech.dll` |
| **Option 3: Local AI / Whisper Bridge** | **Ready to build** | `Python 3.15` installed; receives raw `16 kHz / 16-bit / Mono` beamformed PCM over `KinectBridge` WebSocket/IPC. *(Note: verify PyTorch/whisper wheel compatibility with Python 3.15 vs. a dedicated Python 3.11/3.12 venv when implementing Phase 3.)* |

### 2.4 Reference Inventory in `G:\Kinect`

- **Toolkit Components (4):** [`G:\Kinect\Components`](file:///G:/Kinect/Components)
  - `Microsoft.Kinect.Toolkit` — hot-plug `KinectSensorChooser`, `RelayCommand`, thread-safe helpers
  - `Microsoft.Kinect.Toolkit.Controls` — `KinectRegion`, hand-pointer cursor, air-grip scrolling, push buttons
  - `Microsoft.Kinect.Toolkit.FaceTracking` — `FaceTracker`, `FaceTrackFrame`, 3D Candide mesh, 6-DOF pose, Animation Units
  - `Microsoft.Kinect.Toolkit.Fusion` — `ColorReconstruction`, `CameraPoseFinder`, GPU volume & mesh export
- **C# Reference Projects (29):** [`G:\Kinect\C_sharp`](file:///G:/Kinect/C_sharp)
  - *Streams & Mapping:* `ColorBasics-WPF`, `DepthBasics-WPF`, [`InfraredBasics-WPF`](file:///G:/Kinect/InfraredBasics-WPF), `CoordinateMappingBasics-WPF`
  - *Body & Face:* `SkeletonBasics-WPF`, [`FaceTrackingBasics-WPF`](file:///G:/Kinect/C_sharp/FaceTrackingBasics-WPF/FaceTrackingViewer.xaml.cs), `FaceTracking3D-WPF`
  - *Matting & Touchless UI:* [`BackgroundRemovalBasics-WPF`](file:///G:/Kinect/C_sharp/BackgroundRemovalBasics-WPF/MainWindow.xaml.cs), [`AdaptiveUi-WPF`](file:///G:/Kinect/C_sharp/AdaptiveUi-WPF/MainWindow.xaml.cs), `ControlsBasics-WPF`, `InteractionGallery-WPF`
  - *3D Scanning (Kinect Fusion):* `KinectFusionBasics-WPF`, `KinectFusionColorBasics-WPF`, [`KinectFusionExplorer-WPF`](file:///G:/Kinect/C_sharp/KinectFusionExplorer-WPF/MainWindow.xaml.cs), [`KinectFusionHeadScanning-WPF`](file:///G:/Kinect/C_sharp/KinectFusionHeadScanning-WPF/MainWindow.xaml.cs), [`KinectFusionExplorerMultiStaticCameras-WPF`](file:///G:/Kinect/C_sharp/KinectFusionExplorerMultiStaticCameras-WPF)
  - *Audio & Speech:* [`AudioBasics-WPF`](file:///G:/Kinect/C_sharp/AudioBasics-WPF/MainWindow.xaml.cs), [`SpeechBasics-WPF`](file:///G:/Kinect/C_sharp/SpeechBasics-WPF/MainWindow.xaml.cs)
  - *Games / 3D / Reference Hosts:* `Avateering-XNA`, `ShapeGame`, `XnaBasics`, [`KinectExplorer-WPF`](file:///G:/Kinect/C_sharp/KinectExplorer-WPF/KinectWindow.xaml), [`KinectWpfViewers`](file:///G:/Kinect/C_sharp/KinectWpfViewers/KinectSensorManager.cs)
  - *Legacy Networking:* [`Microsoft.Samples.Kinect.Webserver`](file:///G:/Kinect/C_sharp/Microsoft.Samples.Kinect.Webserver) (`.NET Framework 4.5` reference only — will be replaced with a modern, cleaner `KinectBridge`), `WebserverBasics-WPF`
  - *Duplicate Toolkit Mirrors:* The 4 Toolkit component projects also reside inside `G:\Kinect\C_sharp\`.
- **C++ Native Projects (3):** [`G:\Kinect\C_plusplus`](file:///G:/Kinect/C_plusplus)
  - `AudioCaptureRaw-Console`, `AudioExplorer-D2D`, `FaceTrackingVisualization`
- **Tools (3):** [`G:\Kinect\Tools`](file:///G:/Kinect/Tools)
  - `KinectExplorer-D2D`, `KinectExplorer-WPF`, `KinectWpfViewers`

---

## 3. Verified Technical Pitfalls, Constraints & Risk Register

These are concrete SDK v1.8 behaviors confirmed directly from Microsoft's reference source code—each has an explicit mitigation baked into `KinectCore`:

| # | Pitfall / Constraint | Source Evidence | Planned Mitigation in `KinectCore` |
| :-: | :--- | :--- | :--- |
| 1 | **Skeleton-Toggle Audio Reset Bug:** Enabling or disabling `SkeletonStream` in `Microsoft.Kinect.dll` v1.x silently resets the active `AudioStream`. | [`KinectSensorManager.cs`](file:///G:/Kinect/C_sharp/KinectWpfViewers/KinectSensorManager.cs#L656-L691) | `KinectCore` detects `sensor.SkeletonStream.IsEnabled != desired`, fires an internal `AudioResetRequired` event, and transparently restarts active Audio capture & Speech providers without user intervention. |
| 2 | **Motorized Tilt Rate-Limit & Running Requirement:** `ElevationAngle` (`-27°` to `+27°`) can **only** be read/written when `sensor.IsRunning == true`, and must wait **≥ 1,350 ms** between moves (~15 calls per 20 seconds max). | [`KinectSensorManager.cs`](file:///G:/Kinect/C_sharp/KinectWpfViewers/KinectSensorManager.cs#L693-L735) | Implement a **debounced background tilt queue** that coalesces rapid slider drags to the latest target angle, enforces the 1,350 ms cooldown, and drives an **amber cooldown indicator** in the HUD. |
| 3 | **RGB vs. Active Infrared Mutual Exclusion:** Color RGB and Infrared share the same physical CMOS imager (`ColorImageFormat.InfraredResolution640x480Fps30`). | Hardware / SDK v1.8 design | Central **Stream & Conflict Arbiter** cleanly switches image formats, notifies subscribers, and disables incompatible overlays (e.g., color-texture Fusion) with clear amber status badges. |
| 4 | **`FaceTracker` Format-Change Crash:** `FaceTracker` cannot survive dynamic `ColorImageFormat` or `DepthImageFormat` changes mid-session. | [`FaceTrackingViewer.xaml.cs`](file:///G:/Kinect/C_sharp/FaceTrackingBasics-WPF/FaceTrackingViewer.xaml.cs#L117-L129) | Subscribe `FaceTracker` lifecycle to arbiter format-change events; automatically dispose and recreate trackers whenever either stream resolution/format changes. |
| 5 | **`BackgroundRemoval` Stream Requirements:** Needs simultaneous Depth (`320×240@30` or `640×480@30`) + Color (`640×480@30`) + an active Skeleton `TrackingId`; outputs RGBA alpha-matted frames. | [`BackgroundRemovalBasics-WPF`](file:///G:/Kinect/C_sharp/BackgroundRemovalBasics-WPF/MainWindow.xaml.cs) | Arbiter guarantees prerequisite streams are enabled and auto-locks onto the primary tracked skeleton (or user-selected `TrackingId`) when entering Green-Screen Studio or OBS Bridge mode. |
| 6 | **Kinect Fusion GPU / Frame Contention:** Fusion demands dedicated `640×480@30` Depth (+ optional Color) via `ReconstructionProcessor.Amp`. Running Skeleton/Matting alongside Fusion causes severe frame drops. | [`KinectFusionExplorer-WPF`](file:///G:/Kinect/C_sharp/KinectFusionExplorer-WPF/MainWindow.xaml.cs) & [`HeadScanning`](file:///G:/Kinect/C_sharp/KinectFusionHeadScanning-WPF/MainWindow.xaml.cs) | **Handheld / 3D Scan Profile** automatically suspends Background Removal & full Skeleton tracking to reserve GTX 1050 Ti headroom. In *Head Bust* preset, Face Tracking runs throttled (every 2nd frame) strictly to initialize/track the head bounding box. |
| 7 | **Graceful Hardware Degradation (Xbox 360 Kinect):** `DepthRange.Near`, `ForceInfraredEmitterOff`, and `ColorCameraSettings` throw `InvalidOperationException` if a non-Windows Xbox 360 Kinect is plugged in. | [`KinectSensorManager.cs`](file:///G:/Kinect/C_sharp/KinectWpfViewers/KinectSensorManager.cs#L636-L645) | Run **Capability Probing** on sensor connect; expose read-only capability flags so unsupported controls show clear disabled badges rather than crashing. |
| 8 | **`HttpListener` / WebSocket Bind Permissions:** Non-`localhost` URL prefixes in Windows `HttpListener` require Admin / `netsh http add urlacl` elevation. | Legacy `Microsoft.Samples.Kinect.Webserver` design | Default `KinectBridge` binds strictly to `127.0.0.1` (zero UAC prompt). Provide an explicit, documented **LAN Access toggle** (e.g., for tablets in the workshop) with one-time `urlacl` guidance or Kestrel/self-hosted WebSocket library. |
| 9 | **High-Memory / Unmanaged Buffer Disposal:** Native SDK frames, Fusion volumes, and FaceTrack frames hold unmanaged memory; leaking them quickly exhausts RAM or causes GC stalls. | Toolkit samples (`IDisposable` + `using` patterns) | Strict buffer reuse (double/triple-buffered pre-allocated byte/short arrays) and deterministic `IDisposable` teardown on workspace switches and sensor hot-unplug. |
| 10 | **USB 2.0 Bandwidth & Active IR Concurrency:** Active IR (`ColorImageFormat.InfraredResolution640x480Fps30`) *can* run simultaneously with `DepthStream` (it is only mutually exclusive with RGB Color, which disables `FaceTracking`/`BackgroundRemoval`), and displays structured-light IR dot speckles while the IR emitter is ON. Dual `640×480` IR + Depth saturates USB 2.0 hubs. | `NuiImageCamera.h`, [`InfraredBasics-WPF`](file:///G:/Kinect/InfraredBasics-WPF/MainWindow.xaml.cs), SDK v1.8 concurrency docs | Run a startup **USB 2.0 Root-Port / Bandwidth Health Check** in `KinectCore`; automatically fall back to `320×240` Depth under contention; clearly note IR speckle pattern (`ForceInfraredEmitterOff = true` clears image only with external IR light and disables Depth). |
| 11 | **Seated Mode 10-Joint Limit:** `SkeletonTrackingMode.Seated` tracks only the 10 upper-body joints (`Head`, `ShoulderCenter`, `ShoulderL/R`, `ElbowL/R`, `WristL/R`, `HandL/R`). **`Spine` and `HipCenter` are NOT tracked**—lumbar curve cannot be measured. | `Microsoft.Kinect.xml` (`SkeletonTrackingMode.Seated`) | Drive Desk posture coaching via **calibrated seated baseline metrics**: `Head.Y` drop, forward-head `ShoulderCenter.Z - Head.Z`, shoulder roll (`ShoulderL.Y - ShoulderR.Y`), and `FaceTrackFrame` pitch. |
| 12 | **40 cm Near-Mode Blind Cliff:** In Near Mode, depth cuts off below **400 mm (`0.4 m`)** (`NUI_IMAGE_DEPTH_MINIMUM_NEAR_MODE`). Leaning in close drops pixels to `TooNear` (`0`), mimicking an empty frame. | `NuiImageCamera.h` L110 | Treat `TooNear` pixel spikes on a previously tracked desk user as **"Leaned in close"**, never **"User absent"**—prevents false screen-lock triggers. |
| 13 | **Kinect Fusion Turntable ICP & Color Export Limits:** `KinectFusion` assumes a **static scene and moving camera**—spinning an object on a turntable causes ICP to lock onto the static background and smear/erase the object. Also, Microsoft's `.STL`/`.OBJ` exporters write geometry + normals **only** (only `.PLY` preserves per-vertex color out of the box), and structured light has ~1.5–3 mm noise (not sub-mm CAD precision). | [`KinectFusionHelper.cs`](file:///G:/Kinect/C_sharp/KinectFusionExplorer-WPF/KinectFusionHelper.cs#L29-L190), [`KinectFusionExplorer-WPF`](file:///G:/Kinect/C_sharp/KinectFusionExplorer-WPF/MainWindow.xaml.cs) | Make **Handheld Orbit** around a stationary object the primary Small-Object workflow; mark **Turntable Mode** as *Experimental* (tight `MinDepthClip`/`MaxDepthClip` isolation + asymmetric objects). Default colored export to **`.PLY`** (or add custom vertex-color `.OBJ` writer). |
| 14 | **Direct Sunlight / Halogen IR Washout:** 830 nm structured-light IR washes out completely in direct sunlight (e.g., open garage door) or under strong halogen lamps, blinding Depth/Skeleton/Air-Grip. | Structured-light physics / Kinect v1 hardware | Monitor depth invalid-pixel saturation; surface an amber *"IR Washout"* warning and automatically offer a **Voice-Only Fallback** in Workshop mode. |
| 15 | **Narrow FOV (58.5° H × 45.6° V) & 0.8–4.0 m Range:** Calibrated depth stops at **4.0 m** (`NUI_IMAGE_DEPTH_MAXIMUM = 4000 mm`); extended depth is noisy. Audio bearing (`-50°` to `+50°`) is horizontal-only and echoes off bare walls. | `NuiImageCamera.h` L107–L124 | Scope Night-Vision Sentry strictly to **1–4 m indoor single-room / doorway / workbench zones** (not wide-angle outdoor or life-safety alarms). Use audio bearing as **secondary corroboration** alongside depth tripwires. |
| 16 | **Front-Facing Skeleton Bias & 30 Hz Ceiling:** Kinect v1 skeleton tracking targets front-facing poses (`±45°`); 90° side profiles cause far-limb occlusion/joint flipping. 30 FPS (33 ms/frame) misses fast ballistic sports (boxing, golf swings); `Foot`/`Ankle` jitter near reflective floors. | Kinect v1 skeleton model & frame-rate limit | Design fitness/rehab drills for **front / 30°-oblique angles**; flag `JointTrackingState.Inferred` frames in **amber** to exclude noisy frames from rep/ROM stats. For multi-user art silhouettes, use **`DepthImagePixel.PlayerIndex`** (up to 6 users) instead of 1-user `BackgroundRemoval`. |
| 17 | **Single-Player Matting in Near/Seated Mode & Missing Skeleton Fingers/Head Pose:** `BackgroundRemovedColorStream` tracks **only 1 `TrackingId`** and frequently clips desk/chair edges in Seated/Near mode. `SkeletonStream` lacks finger tracking and reliable head yaw/roll. | [`BackgroundRemovalBasics-WPF`](file:///G:/Kinect/C_sharp/BackgroundRemovalBasics-WPF/MainWindow.xaml.cs#L244), `Avateering-XNA` | Add optional **alpha-feather / morphological edge smoothing** to Green-Screen Studio. In Blender OSC mocap, fuse **`Skeleton` + `FaceTracking` (6-DOF head pose + 6 AUs) + `InteractionStream` (binary Open/Grip per hand)**. |

---

## 4. 4-Layer System Architecture

The core design principle is **strict decoupling**: WPF UI code never calls `Microsoft.Kinect` directly. Everything flows through `KinectCore`, so the desktop powerhouse and all future web/Python/OBS/Blender clients share a single deterministic engine.

```mermaid
flowchart TB
    HW["Kinect for Windows v1 Hardware<br/>or Kinect Studio (.xed Replay)"]

    subgraph L1["Layer 1: KinectCore (Headless .NET 4.8.1 x64 Engine)"]
        SC["Sensor Lifecycle & Hot-Plug Manager<br/>(Capability Probe · Audio Reset Recovery)"]
        ARB["Stream & Conflict Arbiter<br/>(RGB/IR Mutex · Fusion Isolation · Format Sync)"]
        TILT["Debounced Tilt Motor Queue<br/>(-27° to +27° · ≥1350 ms Cooldown)"]
        PROF["Physical Setup Profiles<br/>Desk · Full-Room · Handheld/3D Scan"]
        PIPE["Processing Pipelines<br/>Skeleton · Face3D · Fusion AMP · Matting · Audio/ISpeechProvider"]
    end

    subgraph L2["Layer 2: Persistent Hardware Control Deck & HUD"]
        DECK["Tilt + Cooldown · 3-Axis Bubble Level · Near/IR/Seated ·<br/>Smoothing · Camera Settings · Live FPS / Distance / GPU HUD"]
    end

    subgraph L3["Layer 3: Modular WPF Workspaces (7 Focused Modules)"]
        W1["1. Streams & Diagnostics Lab"]
        W2["2. Body, Face & Kinetics Lab"]
        W3["3. 3D Fusion Scanner Studio"]
        W4["4. Green-Screen Studio"]
        W5["5. Audio Radar & Multi-Runtime Voice"]
        W6["6. Touchless & Adaptive UI Lab"]
        W7["7. Applied Modes<br/>(Desk Coach · Night Sentry · Workshop · Rehab/Art)"]
        W8["8. Bridge & Agent Hub<br/>(Streams · REST API · MCP · Guardrails)"]
    end

    subgraph L4["Layer 4: KinectBridge (Tray-Capable Dual-Plane Hub)"]
        subgraph L4A["4A. Data Plane (High-Frequency Push)"]
            WS["WebSockets<br/>(30 Hz Telemetry / Frames / 16 kHz PCM)"]
            OSC["OSC / UDP Streamer<br/>(Blender / Unity / MIDI)"]
            VID["Video Out Pipeline<br/>(OBS RGBA Cutout / Active IR)"]
        end
        subgraph L4B["4B. Control & Agent Plane (Request / Response)"]
            REST["Local REST / OpenAPI<br/>(/api/v1/...)"]
            MCP["MCP Server<br/>(Streamable HTTP /mcp + stdio Shim)"]
            GUARD["Privacy & Safety Guardrails<br/>(Scopes · Token · Audit Log)"]
        end
    end

    EXT1["Modern Web / Three.js Dashboard"]
    EXT2["Python / Local AI Agent + Whisper ASR"]
    EXT3["OBS / Zoom / Discord<br/>(Virtual Green-Screen)"]
    EXT4["Blender / Unity / TouchDesigner<br/>(3D Mocap)"]
    EXT5["MCP Client Agents & Automations<br/>(Antigravity · Claude · Cursor · Local LLMs · Webhooks)"]

    HW --> SC --> ARB --> PIPE
    PROF --> ARB
    TILT --> HW
    L1 <--> L2
    L1 --> L3
    L1 --> L4A
    L1 <--> L4B
    L4B -. "Hands off stream URLs" .-> L4A
    WS --> EXT1
    WS <--> EXT2
    VID --> EXT3
    OSC --> EXT4
    MCP --> EXT5
    REST --> EXT5
```

### 4.1 Layer 1 — `KinectCore` (Headless Engine)
- **Sensor Lifecycle & Hot-Plug:** Built around an upgraded `KinectSensorChooser` pattern with clean state transitions (`Disconnected`, `Initializing`, `Connected`, `Conflict`, `Error`), plus seamless **Kinect Studio `.xed`** compatibility.
- **3 One-Click Physical Setup Profiles:**

| Profile | Depth Range | Skeleton Mode | Active Priority | Typical Use Case |
| :--- | :--- | :--- | :--- | :--- |
| **Desk** | `Near` (`~0.4–3.0 m`) | `Seated` (10 upper joints) | Face Tracking 3D, Audio Beamforming, Ergonomics, Tight Auto-Tilt bounds | Seated coding, streaming, posture coaching, close-up webcam matting |
| **Full-Room** | `Default` (`0.8–4.0 m`) | `Default` (Standing, 20 joints) | Adaptive Distance Zones, Hand-Grip Interaction, Night-Vision Sentry | Workshop/kitchen touchless UI, fitness/rehab angles, room presence |
| **Handheld / 3D Scan** | Toggleable (`Near` for tabletop / `Default` for room/bust) | Paused *(except throttled Face Box in Head Scan)* | `KinectFusion` AMP (`640×480@30`), Accelerometer Level HUD, Pose Relocalization | Object turntable scans, portrait busts, room corners, `.OBJ`/`.STL`/`.PLY` export |

- **Capability Probe:** Detects `NearMode`, `ForceInfraredEmitterOff`, `ColorCameraSettings`, and available `ISpeechProvider` engines at startup.
- **Audio Reset Recovery:** Automatically re-initializes raw PCM stream + active speech engine if skeleton tracking state changes.
- **Debounced Tilt Controller:** Rate-limited background worker protecting the physical motor.

### 4.2 Layer 2 — Persistent Hardware Control Deck & Telemetry HUD
Always docked (collapsible right rail) across every workspace:
- **Motorized Tilt:** Slider (`-27°` to `+27°`), quick buttons (*Desk `-12°`*, *Level `0°`*, *Standing `+10°`*), live readback, and **amber cooldown LED** while rate-limit timer is active.
- **3-Axis Accelerometer:** Live X/Y/Z vector readout + graphical horizon/bubble level (crucial for handheld 3D scanning and floor-plane alignment).
- **Quick Sensor Toggles:** Near Mode, IR Emitter On/Off, Seated vs. Standing, Force Audio Reset/Re-arm, Skeleton Smoothing preset selector (*Responsive / Balanced / Silky Smooth*).
- **Pro Camera Settings** *(Commercial v1 only)*: Auto-Exposure toggle, Exposure Time, Gain, Auto White Balance, White Balance Temp, Backlight Compensation, Power-Line Frequency (`50 Hz / 60 Hz`), Contrast/Brightness/Gamma/Saturation/Sharpness.
- **Live Telemetry Counters (tabular monospace):** Color/IR FPS, Depth FPS, Skeleton FPS, Active Users (`0–6`), Primary User Distance (`m`), Processing Latency (`ms`), CPU/RAM/GPU usage.

### 4.3 Layer 3 — Modular Workspaces (7 Focused Modules)

| # | Workspace | SDK Capabilities & Reference | Key Features & Superpowers |
| :-: | :--- | :--- | :--- |
| **1** | **Streams & Diagnostics Lab** | `ColorStream` (`640×480@30`, `1280×960@12`), `DepthStream`, `Infrared` (`640×480@30`), `CoordinateMapper` | Single, split-screen, and PiP views; raw depth mm / colorized / player-index rendering; **interactive pixel-hover 3D depth ruler** (exact `X, Y, Z` meters); instant PNG/raw frame snapshot capture; live sensor capability report. |
| **2** | **Body, Face & Kinetics Lab** | `SkeletonStream` (20 joints / Seated 10), `BoneOrientations`, `FaceTracking` 3D Candide mesh, 6-DOF head pose, 6 Animation Units | Live skeleton + 3D face wireframe overlay; **real-time joint-angle readout** (shoulder/elbow/hip/knee/neck inclination for ergonomics & rehab); facial expression telemetry bar meters (jaw drop, brow raise, lip stretch, etc.); JSON/CSV frame recording. |
| **3** | **3D Fusion Scanner Studio** | `KinectFusion` (`ColorReconstruction`), `CameraPoseFinder`, `HeadScanning` auto-box | Guided presets: **Small Object (Handheld Orbit primary; *Experimental* Turntable with tight `MinDepthClip`/`MaxDepthClip`)**, **Portrait / Head Bust** (throttled Face-Tracking auto-box), and **Room Corner**. Live shaded/normals/colorized preview; **alignment-energy health gauge** (`MinAlign`–`MaxAlign`); bounding-box crop; **`.PLY` default colored export** + `.OBJ` / `.STL` geometry exports. |
| **4** | **Green-Screen & Virtual Studio** | `BackgroundRemoval` RGBA alpha matting *(1 `TrackingId` max)* | Depth-keyed foreground cutout with optional **alpha-feather / morphological edge cleanup** (reduces Seated/Near desk-edge halos); selectable solid chroma backdrop (`#00FF00` / `#0000FF`), blurred background, or custom image; snapshot capture; one-click send to OBS Bridge (**Spout2 / Browser Source**). |
| **5** | **Audio Radar & Multi-Runtime Voice** | 4-Mic Linear Array Beamforming, `SoundSourceAngle` (`-50°` to `+50°`) + confidence, AEC / Noise Suppression, `ISpeechProvider` | Live **polar beamforming radar** showing sound direction + confidence cone; real-time waveform/RMS oscilloscope; AEC & echo-cancellation controls; hands-free app voice commands (*"Tilt up"*, *"Infrared mode"*, *"Take snapshot"*, *"Start scan"*); **hot-swappable 3-runtime speech selector** (see §4.4 below). |
| **6** | **Touchless & Adaptive UI Lab** | `AdaptiveUi` distance zones + `KinectRegion` / `InteractionStream` | Live distance-zone visualizer (*Far Attract* → *Mid Gesture* → *Near Desk*) with hysteresis smoothing; 2-point **Sensor-to-Screen calibration**; customizable air-grip & push tiles (optimal `≤2.5–3 m`) with dwell/wave & **Voice-Only sunlight fallback**—direct prototype for **Idea D**. |
| **7** | **Applied Modes & Automations** | Combines Core pipelines into runnable mini-apps | **Smart Desk Companion (Idea C):** calibrated 10-joint seated posture + Face pitch alerts, `TooNear` guard, desk timer, discrete sit↔stand auto-tilt framing, presence auto-pause/lock.<br>**Night-Vision Spatial Sentry (Idea E):** 1–4 m indoor Active IR + depth **3D volumetric tripwires** (pet-immune) + top-down radar with audio corroboration + local snapshot logging.<br>**Hands-Free Workshop Display (Idea D):** distance-adaptive UI + air-grip + far-field beamformed voice + sunlight/power-tool fallbacks.<br>**Rehab/Fitness Kinetics (Idea F1) & Interactive Art Lab (Idea F2):** front/30°-oblique rep/ROM tracking (*non-medical wellness disclaimer*) + 6-user `PlayerIndex` reactive WebGL/OSC/MIDI instrument. |

### 4.4 Selectable Multi-Runtime Speech Architecture (`ISpeechProvider`)

All voice consumers—both in-app commands and external AI dictation—talk to a single `ISpeechProvider` interface inside `KinectCore` so Kirk can hot-swap engines right from the **Audio Radar & Voice Console**:

| Selector Option | Engine & Source | Setup Status | Strengths & Ideal Use |
| :--- | :--- | :--- | :--- |
| **1. Windows Built-In** | `System.Speech.Recognition` (`MS-1033-80-DESK`) | **Installed** | Zero external dependencies; instant fallback; solid for close-range desk grammar commands. |
| **2. Kinect v11 Acoustic** | `Microsoft.Speech.Recognition` (`SR_MS_en-US_Kinect_11.0`) | **Installed** *(GAC + Toolkit)* | **Best local grammar accuracy** for far-field / room / workshop commands tuned specifically to the Kinect 4-mic array. |
| **3. Local AI / Whisper ASR** | Beamformed `16 kHz / 16-bit / Mono` PCM over `KinectBridge` WS/IPC → Python `faster-whisper` / Whisper | **Phase 3 Build** | **Unconstrained natural language** dictation, free-form LLM queries, and multi-language speech with VAD / push-to-talk gating. |

*Shared UX:* Unified **command grammar definitions**, confidence threshold slider, live transcript ticker, active-engine badge, and automatic re-arm on `AudioResetRequired`.

### 4.5 Layer 4A — `KinectBridge` Data Plane (High-Frequency Push)

The Master App can stay open in full cockpit mode **or** minimize to the **Windows System Tray** as a headless sensor daemon exposing a unified **Bridge & Agent Hub (Workspace 8)**. Layer 4A owns continuous, low-latency streaming outputs:

| Consumer | Transport Protocol | Payload / Data Exposed | Target Tools / Use Cases |
| :--- | :--- | :--- | :--- |
| **1. Modern Web / Three.js Dashboard** | WebSocket (`JSON` + binary/MJPEG frames) on `localhost` *(optional LAN toggle)* | Real-time skeleton joints, 3D face mesh/pose, audio bearing, distance zones, and compressed color/IR/depth/cutout preview | Sleek browser-based 3D viewer, phone/tablet remote in garage/workshop, status kiosk |
| **2. Python / Local AI Agent SDK** | Async WebSocket (`JSON` events + `16 kHz PCM` binary stream) | Structured events (`person_entered`, `person_left`, `distance_m`, `posture_score`, `head_pose`, `looking_at_screen`, `speech_angle_deg`, `hand_raised`) + clean beamformed audio | **Option 3 Whisper ASR**, local LLM voice agents, custom computer-vision / CV+depth experiments |
| **3. OBS Virtual Green-Screen / Video Out** | Local Video Bridge (**Spout2** GPU texture or **OBS Browser Source** primary; avoids custom DirectShow COM friction) | Depth-keyed **RGBA foreground cutout** (1 tracked user, edge-feathered) or **Active IR night-vision** feed | OBS Studio (use OBS built-in Virtual Camera to forward to Discord/Zoom), livestreaming, recording |
| **4. Blender / 3D Mocap Streamer** | Low-latency **OSC / UDP** *(+ optional `.BVH` / `.JSON` clip export)* | Fused packet: 20-joint skeleton positions + bone orientations + **6-DOF Face head pose + 6 AUs** + **`InteractionStream` Open/Grip hands** + tracking-state flags | Blender real-time mocap add-on, Unity, TouchDesigner, VTuber rigs, MIDI/spatial audio instruments |

### 4.6 Layer 4B — Control & Agent Plane (Local REST API + MCP Server)

Layer 4B provides stateless request/response control, structured spatial queries, on-demand captures, and first-class **AI agent discovery**—strictly routed through **Layer 1 (`KinectCore`)** so every API/MCP request obeys the exact same 1,350 ms tilt cooldown, RGB↔IR mutex, audio-reset recovery, and capability guards as the WPF UI.

> **Golden Rule for Sensor MCP:** **Never stream 30 FPS frames or continuous raw audio PCM over MCP JSON-RPC.** Keep MCP focused on discrete, high-value Tools and Resources; when a client needs a continuous firehose, return the corresponding Layer 4A WebSocket / video stream URL.

#### Dual-Transport Design
- **Local REST / OpenAPI Service (`/api/v1/...`)** and **MCP Streamable HTTP (`/mcp`)** hosted directly by `KinectBridge` on `127.0.0.1` (zero UAC prompt by default).
- **Thin Stateless `stdio` MCP Shim** (optional small companion executable/script) that proxies `stdio` MCP tool calls to the local REST API—ensuring Antigravity, Claude Desktop, or Cursor connections stay alive across WPF restarts and cleanly report `"sensor_host_offline"` instead of crashing.

#### Planned MCP Tools (Discrete Actions & Queries)

| Tool Name | Purpose / Return Value | Permission Scope |
| :--- | :--- | :--- |
| `kinect_get_status` | Sensor health, capabilities, active profile, tilt angle, accelerometer level, FPS | Telemetry |
| `kinect_get_spatial_summary` | Tracked users, metric distances (`m`), posture/joint angles, 6-DOF head pose, facial Animation Units, audio bearing + confidence | Telemetry |
| `kinect_measure_point(x, y)` | Exact 3D camera-space `(X, Y, Z)` coordinates in meters for any pixel | Telemetry |
| `kinect_capture_frame(stream)` | On-demand `rgb`, `depth`, `ir`, or `matte` snapshot (image / saved path + metadata) | Camera |
| `kinect_get_recent_speech` | Latest recognized grammar commands or Whisper transcripts + speaker bearing angle | Audio / Speech |
| `kinect_set_profile(profile)` | Switch cleanly between `desk`, `full_room`, and `handheld_scan` | Hardware Control |
| `kinect_set_tilt(angle_deg)` | Queues motorized tilt (`-27°` to `+27°`) through `KinectCore`'s rate-limited worker | Hardware Control |
| `kinect_fusion_control(action, format)` | Start, pause, reset, or export a Kinect Fusion mesh (`.obj` / `.stl` / `.ply`) | Hardware Control |
| `kinect_sentry_control(action)` | Arm/disarm 3D tripwires and query recent intrusion/presence event history | Hardware Control |

#### Planned MCP Resources (Read-Only Live Views)
- `kinect://status` — Live sensor & Bridge capability snapshot
- `kinect://telemetry/latest` — Latest structured spatial/presence/posture telemetry frame
- `kinect://events/recent` — Recent presence, sentry tripwire, and voice trigger log
- `kinect://exports/meshes` — Index of saved Kinect Fusion `.OBJ` / `.STL` / `.PLY` scans

#### Cockpit Privacy & Hardware Safety Guardrails (Must-Have)
1. **Localhost-Only Default (`127.0.0.1`):** LAN exposure is opt-in and protected by a configurable **Bearer Token**.
2. **4 Independent Permission Switches** (inside Workspace 8 — Bridge & Agent Hub):
   - `Read Telemetry & Status` *(non-visual JSON — default ON when Bridge enabled)*
   - `Allow Camera Captures (RGB / IR / Matte)` *(explicit opt-in)*
   - `Allow Audio / Speech Transcripts` *(explicit opt-in)*
   - `Allow Hardware Control (Tilt Motor / Profile Switch / Fusion)` *(explicit opt-in)*
3. **Live Amber `AGENT ACTIVE` HUD Indicator + Audit Log:** Every external API or MCP media capture or hardware command flashes the amber HUD badge and writes caller, tool, parameters, and timestamp to the cockpit audit log.
4. **Core-Enforced Safety:** Hardware rate limits, stream mutexes, and Xbox/capability checks remain exclusively inside `KinectCore`—no client can bypass them.

---

## 5. UI/UX Design Specification — Dark-Mode Engineering / Telemetry Cockpit

### 5.1 Color Token Palette

| Token | Hex | Usage |
| :--- | :--- | :--- |
| **Canvas Base** | `#0B0E12` | Window background, deep viewport letterbox |
| **Surface Panel** | `#12171E` | Side rails, control cards, workspace headers |
| **Surface Elevated** | `#181F29` | Active buttons, hover states, dialog cards |
| **Border Hairline** | `#25303F` | Crisp 1 px technical panel dividers & grids |
| **Text Primary** | `#E6EDF3` | Labels, active workspace titles, primary values |
| **Text Muted** | `#7D8B9D` | Units, secondary metadata, inactive icons |
| **Accent Cyan** | `#00E5FF` | Live telemetry, active profile, tracked skeleton/mesh highlights, radar beam, primary focus |
| **Accent Amber** | `#FFB300` | Motor cooldown, warnings, near-tracking-loss, threshold triggers, armed sentry zones, IR-only mode |
| **Status Locked** | `#00E676` | Sensor connected, Fusion tracking healthy, speech confidence high |
| **Status Fault** | `#FF5252` | App conflict (`IOException`), device disconnected, alignment lost |

### 5.2 Cockpit Layout Wireframe

```text
+---------------------------------------------------------------------------------------------------+
|  [● KINECT OMNI-SUITE]   Profiles: [ DESK ] [ FULL-ROOM ] [ 3D SCAN ]  | Bridge: OFF | Agent: IDLE | ⚙ _ □ X |
+----------+-----------------------------------------------------------------+----------------------+
|          |                                                                 |  HARDWARE DECK       |
| 1. Lab   |                                                                 |  ------------------  |
| 2. Body  |                     MAIN VIEWPORT                               |  Tilt Motor [-27/+27]|
| 3. Scan  |          (Single / Split-Compare / PiP / 3D)                    |  [Desk] [0°] [Room]  |
| 4. Matte |                                                                 |  Cooldown: ● amber   |
| 5. Audio |          Cyan overlays · Hairline HUD crosshairs                |  3-Axis Bubble Level |
| 6. Touch |          Hover depth ruler / Alignment energy gauge             |  Near Mode   [ ON ]  |
| 7. Apps  |                                                                 |  IR Emitter  [ ON ]  |
| -------- |                                                                 |  Seated Mode [ ON ]  |
| 8.Bridge |                                                                 |  Smoothing   [ Bal ] |
|          |                                                                 |  Camera Pro  [ v ]   |
+----------+-----------------------------------------------------------------+----------------------+
|  RGB: 30 FPS | DEPTH: 30 FPS | SKEL: 30 FPS | USERS: 1 | DIST: 0.72 m | SPEECH: v11 | GPU: 28%    |
+---------------------------------------------------------------------------------------------------+
```

### 5.3 Typography & Visual Craft
- **UI Labels / Headers:** Clean geometric sans-serif (e.g., `Segoe UI` / `Segoe UI Variable`), subtle uppercase micro-headers with slight letter-spacing (`HARDWARE DECK`, `TRACKING TELEMETRY`).
- **Numeric Telemetry Readouts:** Monospace with tabular numerals (`Cascadia Mono` / `Consolas`) for FPS, meters, degrees, timestamps, and alignment energy so digits stay perfectly aligned while updating at 30 Hz.
- **High-Frequency Rendering:** Use `WriteableBitmap` back-buffer locking for RGB/Depth/IR/Matte streams (avoid per-frame allocations) and throttle non-critical UI telemetry text updates to ~10–15 Hz so WPF layout stays silky smooth.

---

## 6. Phased Development Roadmap & Application Portfolio

### 6.1 Full Application Idea Portfolio (Mapped to the Master Platform)

All brainstormed concepts—audited against SDK v1.8 headers, [`G:\Kinect`](file:///G:/Kinect) samples, and hardware physics—are preserved below (**Idea F** is intentionally split into **F1** and **F2** because they target very different pipelines and audiences):

| ID | Application Concept | Feasibility & Complexity | Primary SDK Superpowers | Where It Lives & Target Phase | Verified Specs & Guarded Core Capabilities |
| :-: | :--- | :---: | :--- | :--- | :--- |
| **Idea A** | **Kinect Studio Bridge** *(Modern Peripheral, REST/MCP & AI Middleware)* | **High** / Med–High | `BackgroundRemoval`, `FaceTracking`, `Skeleton`, `InteractionStream`, `Audio` beamforming, upgraded Webserver | **Layer 4A + 4B / Workspace 8** (`Phase 3`) | Edge-feathered OBS cutout (**Spout2 / Browser Source**); fused OSC mocap packet (`Skeleton` + `Face` 6-DOF/AUs + `InteractionStream` Open/Grip); WebSocket/JSON + **Local REST API + MCP Server**; pinned Python 3.11/3.12 venv (or ONNX/`whisper.cpp`) for Whisper ASR. |
| **Idea B** | **Desktop 3D Object & Bust Scanner Workbench** | **High** / High | `KinectFusion` (`Color`, `Explorer`, `HeadScanning`), `Near Mode`, `CameraPoseFinder`, tilt & accelerometer | **Workspace 3 + Handheld Profile** *(last in `Phase 2`)* | **Handheld Orbit primary** for small objects (*Turntable Mode* labeled *Experimental* with tight `MinDepthClip`/`MaxDepthClip` isolation); *Portrait / Head Bust* (throttled Face-Tracking auto-box); *Room Corner*. Alignment-energy meter; **`.PLY` default colored export** + `.OBJ`/`.STL` geometry (~1.5–3 mm structured-light precision). |
| **Idea C** | **Smart Desk Companion** *(Posture, Presence & Auto-Framing)* | **High** / Medium | Seated Skeleton (10 upper joints), Near Mode, 3D Face Tracking, 4-Mic Array, Accelerometer, Motorized Tilt | **Workspace 7 / Desk Profile** (`Phase 4`) | **Calibrated seated baseline posture** (`Head.Y` drop, forward-head Z delta, shoulder roll, Face pitch—no Spine/Hip joints in Seated mode); **`TooNear` (<40 cm) guard** prevents false auto-lock; **discrete sit↔stand auto-tilt** (≥3 s hold, 15–30 s cooldown); visible countdown before lock. |
| **Idea D** | **Hands-Free Workshop / Lab / Kitchen Command Display** | **Med–High** / Med–High | `AdaptiveUi` (`AdaptiveZoneLogic` hysteresis), `KinectRegion` (`≤2.5–3 m`), beamforming, Speech v11, Depth (0 lux) | **Workspace 6 prototype** (`Phase 2`) → **Workspace 7 / Full-Room + optional LAN kiosk** (`Phase 4`) | Auto-enlarges UI/fonts as you step back; 2-point **Sensor-to-Screen calibration**; far-field beamformed voice (note: >85 dB power tools overwhelm speech → dwell/wave fallback); **Voice-Only Fallback** on direct sunlight/halogen IR washout. *(Note: Active IR disables RGB/FaceTracking.)* |
| **Idea E** | **Spatial Night-Vision Radar & 3D Motion Monitor** | **Med–High** / Medium | Simultaneous Active IR + Depth (`320×240` fallback), `SoundSourceAngle`, Motorized Tilt | **Workspace 7 / Full-Room + MCP/Webhook alerts** (`Phase 4`) | Scoped to **1–4 m indoor single-room / doorway / workbench** zones (**58.5° H × 45.6° V FOV**); pet-immune **3D volumetric tripwires** in 0 lux darkness (notes visible IR dot speckles); top-down radar using audio bearing as **secondary corroboration**; session/away-mode monitor (not life-safety). |
| **Idea F1** | **Physical Rehab & Fitness Form Kinetics** | **Med–High** / Medium | 20-joint 3D coordinates, `BoneOrientations`, joint angles | **Workspace 2 foundation** (`Phase 2`) → **Workspace 7** (`Phase 4`) | **Front / 30°-oblique drills** (avoids 90° side-profile occlusion); controlled reps suited to **30 Hz** ceiling (no fast ballistic sports); flags `JointTrackingState.Inferred` joints in **amber** so noisy foot/ankle frames don't pollute rep/ROM/symmetry metrics. *Non-medical wellness disclaimer required.* |
| **Idea F2** | **Interactive Art & Spatial MIDI / OSC Instrument** | **High** / Low–Med | `DepthImagePixel.PlayerIndex` (up to **6 users**), joint velocities, OSC/UDP | **Workspace 7 + OSC/WebGL** (`Phase 4`) | Uses lightweight **`PlayerIndex` silhouettes** (6 users at full 30 FPS—far faster than 1-user `BackgroundRemoval`) driving reactive WebGL shaders, particle fields, and MIDI/OSC musical parameters. |

> **Spin-Off Flexibility:** Because `KinectCore` and `KinectBridge` are decoupled from the WPF shell, any of Ideas A, B, C, D, E, F1, or F2 can later be packaged as a lightweight standalone app or tray utility without duplicating sensor code.

### 6.2 4-Phase Rollout & Verification Strategy

#### Phase 1 — Core Engine, Cockpit Shell & Hardware Lab (`v0.1`)
- Solution structure (`.NET Framework 4.8.1`, **x64**): `KinectCore` (class library) + `KinectOmniSuite` (WPF app).
- Implement Sensor Lifecycle, Capability Probe, **USB 2.0 Root-Port / Bandwidth Health Check**, Stream/Conflict Arbiter, Debounced Tilt Controller, Audio Reset Recovery, and the 3 Setup Profiles (*Desk / Full-Room / Handheld*).
- Build the Dark-Mode Engineering Cockpit shell + Persistent Hardware Control Deck.
- Implement **Workspace 1 (Streams & Diagnostics Lab)**: RGB, High-Res RGB, Depth (raw/colorized/player), Active IR, coordinate-mapped overlay, split/PiP compare, hover depth ruler, snapshot capture.
- **Verification:** Offline testing via **Kinect Studio `.xed`** recordings + live smoke tests once hardware is plugged in (hot-plug, tilt cooldown, RGB↔IR switch, USB bandwidth check, Xbox/capability guards).

#### Phase 2 — Complete SDK v1.8 Workbench (`v0.5`) — *Delivers Idea B + Foundations for D & F1/F2*
- **Workspace 2:** Body, Face & Kinetics Lab (20-joint skeleton, bone orientations, `Inferred`-joint filtering & joint-angle calculator for **Idea F1**, 3D Candide face mesh, 6-DOF pose, 6 Animation Units).
- **Workspace 4:** Green-Screen & Virtual Studio (`BackgroundRemoval` alpha matte, optional edge-feather cleanup, backdrop options, snapshots).
- **Workspace 5:** Audio Radar & Selectable Multi-Runtime Voice Console (`ISpeechProvider` with **Option 1 `System.Speech`** and **Option 2 `Speech Platform v11` Kinect model** live, plus Option 3 PCM streaming hook).
- **Workspace 6:** Touchless & Adaptive UI Lab (**Idea D** prototype — hysteresis distance zones, 2-point calibration, `KinectRegion` air-grip/push tiles, Voice-Only sunlight fallback).
- **Workspace 3 *(Final Phase 2 Milestone — isolated GPU/VRAM profiling)*:** 3D Fusion Scanner Studio (**Idea B** — Handheld Orbit / *Experimental* Turntable / Head Bust / Room presets, alignment-energy gauge, Camera Pose Finder relocalization, bounding-box crop, `.PLY` colored default + `.OBJ`/`.STL` export).
- **Verification:** Multi-hour stability check for unmanaged memory leaks; verify GTX 1050 Ti Fusion frame rate in isolation; verify Audio automatically recovers after toggling Skeleton tracking.

#### Phase 3 — Universal `KinectBridge`, REST API & MCP Server (`v0.8`) — *Delivers Idea A*
- Tray-capable daemon mode + **Workspace 8 (Bridge & Agent Hub)** with privacy permission switches, Bearer token option, amber `AGENT ACTIVE` badge, and timestamped audit log.
- **Layer 4A (Data Plane):** WebSocket/JSON + binary frame + `16 kHz` PCM server, fused OSC/UDP mocap streamer (`Skeleton` + `Face` + `InteractionStream` hands), and OBS video-out pipeline (**Spout2 / Browser Source**).
- **Layer 4B (Control & Agent Plane):** Local REST/OpenAPI (`/api/v1/...`), MCP Streamable HTTP (`/mcp`), and optional thin `stdio` MCP shim with the tool & resource catalog defined in §4.6.
- Implement **Speech Provider Option 3** (Python `faster-whisper` / Whisper ASR worker consuming live beamformed PCM via dedicated Python 3.11/3.12 venv or `whisper.cpp`).
- Build companion reference clients: **Modern Web / Three.js 3D Dashboard**, **Python / Local AI Agent** sample client, **Blender / 3D Mocap** receiver script.
- **Verification:** End-to-end latency profiling (skeleton → OSC → Blender, PCM → Whisper, matte → OBS), MCP tool/permission-scope security tests (verifying denied scopes cannot capture media or move the tilt motor), `stdio` shim reconnect test across WPF restart, LAN toggle test from a second device, and `.xed` replay regression suite.

#### Phase 4 — Applied Modes & Standalone Experiences (`v1.0.0` — Shipped) — *Delivers Ideas C, D, E, F1 & F2*
- **Workspace 7 (`AppliedModesView`) — Smart Desk Companion (Idea C):** Calibrated 10-joint seated posture + Face pitch alerts, `TooNear` (<40 cm) guard suppressing false Auto-Lock, desk/eye-strain timers, discrete sit↔stand auto-tilt framing (≥3 s hold, ≥20 s cooldown).
- **Workspace 7 — Hands-Free Workshop Command Display (Idea D):** Giant monospace countdown timer + 3 presets (`5m Epoxy Cure`, `10m Shop Timer`, `30m Print Check`), touchless checklist, adaptive distance scaling, and sunlight IR washout Voice-Only fallback.
- **Workspace 7 + MCP `kinect_sentry_control` — Spatial Night-Vision Radar & Sentry (Idea E):** 1–4 m indoor 58.5° FOV top-down radar, 3D volumetric tripwires + pet height filter, audio bearing corroboration (`conf ≥ 0.45 && |Δangle| ≤ 22°`), 5 s cooldown + event log + snapshot hook.
- **Workspace 7 — Rehab / Fitness Form Kinetics (Idea F1):** Non-medical wellness reference disclaimer, drill selector (`SquatDepth`, `ShoulderAbduction`, `ElbowFlexion`, `PostureSymmetry`), rep counter, L/R Peak ROM, symmetry %, strict `Inferred`-joint frame skipping.
- **Workspace 7 + OSC `/kinect/art/note` — Interactive Art & Spatial Instrument (Idea F2):** 6-user `PlayerIndex` silhouettes + centroid particle trail mapped to pentatonic MIDI notes (`48..84`) + velocity (`0..127`) over OSC.
- **MCP Tool #10:** Added `kinect_sentry_control` (`status`, `list_events` → Telemetry scope; `arm`, `disarm` → Hardware Control scope) plus REST `GET/POST /api/v1/sentry`.

#### Phase 5 — Multi-Generation Hardware Support (`v2.0.0` — Planned)
Because **Kinect for Windows SDK v1.8** and **SDK v2.0** both ship `Microsoft.Kinect.dll` with colliding namespaces, Phase 5 isolates each sensor SDK behind a clean hardware-abstraction split so **Layer 4A/4B (`KinectBridge`, REST, MCP, OSC, and all 5 companions) require zero changes**:

| Assembly | Responsibility | Status |
| :--- | :--- | :--- |
| `KinectCore.Abstractions` | Normalized, SDK-free DTOs (`ISensorBackend`, `ColorFrame`, `DepthFrame`, `BodyFrame`, `AudioFrame`, `SensorCapabilities`). | Planned (`v2.0.0`) |
| `KinectBackend.V1` | Existing Kinect for Windows v1 / Xbox 360 v1 backend (SDK v1.8, Toolkit v1.8.0, motorized tilt, Near Mode). | Production logic exists |
| `KinectBackend.V2` | Xbox One Kinect v2 backend (SDK v2.0, USB 3.0 PC Adapter, Intel/Renesas xHCI host controller recommended). | Planned (`v2.0.0` — awaiting USB 3.0 adapter) |
| `KinectBackend.OrbbecAzure` | Azure Kinect DK / Orbbec Femto Bolt backend (modern ToF, cross-gen Body Tracking SDK). | Planned (`v2.0.0+`) |

**Hardware Generation Comparison Matrix:**

| Capability | Kinect v1 (360 / K4W) | Xbox One Kinect v2 *(USB 3.0 Adapter)* | Azure Kinect DK / Orbbec Femto Bolt |
| :--- | :--- | :--- | :--- |
| **Color (RGB)** | `640×480@30` / `1280×960@12` | **`1920×1080@30` (Full HD)** | Up to `4K@30` (MJPEG/NV12) |
| **Depth Tech & Res** | Structured Light (`640×480@30`, `~0.4–4.0 m`) | **Time-of-Flight (`512×424@30`, `0.5–4.5 m`)** | **Time-of-Flight** (NFOV/WFOV modes) |
| **IR + RGB Concurrency** | Mutually exclusive CMOS imager | **Simultaneous RGB + Depth + IR** | **Simultaneous RGB + Depth + IR** |
| **Skeleton / Bodies** | 20 joints · 2 tracked / 6 silhouettes | **25 joints · 6 full bodies + hand states** | **32 joints** (multi-body AI tracker) |
| **Face Tracking** | Candide mesh + 6 AUs | **HD Face (1,347 vertices)** | RGB/depth external pipeline |
| **Motorized Tilt** | **Yes (`-27°..+27°`, ≥1350 ms cooldown)** | No (fixed hinge) | No (fixed mount) |
| **USB Requirement** | USB 2.0 root port | **USB 3.0** (Intel/Renesas controller best) | USB 3.0 / USB-C |

#### Phase 6 — Mobile Sensor Nodes & 3D Gaussian Splatting (`v3.0.0` — Planned)
- **Mobile Phone App / Wireless Sensor Node:** Companion iOS/Android sender leveraging **high-ISO low-light 12–48 MP cameras**, **high-rate IMU/gyroscopes**, and **mobile depth** (iPhone Pro LiDAR / Android ARCore Depth API & ToF) streamed over Wi-Fi / WebRTC directly into `KinectBridge`.
- **3D Gaussian Splatting (3DGS) Capture Mode (Workspace 3 Extension):** Adds posed frame + camera-intrinsic dataset export (`COLMAP` / `transforms.json` for `gsplat`, `Nerfstudio`, `Brush`) alongside Kinect Fusion voxel meshes (`.PLY` / `.OBJ` / `.STL`), combining volumetric CAD precision with photorealistic lighting, fine hair/foliage, and mobile walk-arounds.

---

## 7. Open Decisions & Next Milestones

- [x] **Final App Name:** **Kinect Omni-Suite** (`kirklasalle/Kinect-Omni-Suite`)
- [x] **Repository Setup:** Public GitHub repo, Wiki, Discussions, Releases `v0.1.0` → `v1.3.0`
- [x] **Demo Sim Mode:** 30 Hz synthetic generator running automatically with no camera attached
- [x] **OBS Video Output:** Zero-plugin OBS Browser Source (`/obs/matte`, `/obs/ir`) shipped
- [x] **MCP Transports:** Both Streamable HTTP (`/mcp`) and stateless Python `stdio` shim shipped
- [x] **Hollywood Voice Stack (`v1.1.0`):** Shipped **Local Speed King** (`Parakeet TDT 0.6B v3` + `Kokoro-82M ONNX`) as default, all 4 tiers hot-swappable, local Ollama conversation, 11th MCP tool `kinect_speak`, and Workspace 5 studio controls.
- [x] **Super-Resolution & Mastering Studio (`v1.2.0`):** Workspace 9 scaling Kinect v1 `640×480@30` → 720p/1080p/2K (4:3, 16:9 Smart-Crop, 16:9 Pillarbox) across all frame types using DirectML GPU, DIS Optical-Flow temporal fusion, RCAS, and 12th MCP tool `kinect_upscale_video`.
- [x] **Universal Camera Support & Device Inspector (`v1.3.0`):** Top-bar source selector (Kinect v1, any Windows RGB webcam/virtual/phone-bridge cam, or Demo Sim), `CameraDeviceInspector` (VID/PID, native formats, bandwidth, hardware control ranges, 9-workspace matrix, JSON export), PC mic fallback for Hollywood Voice, REST `/api/v1/devices`, and 13th MCP tool `kinect_inspect_cameras`.
- [ ] **Optional DirectML Monocular AI Depth/Pose Sidecar:** Add Depth Anything V2 Small + MediaPipe/RTMPose ONNX so RGB-only webcams light up `AI-AUGMENTED` Workspaces 2, 4, and 7.
- [ ] **Xbox One Kinect v2 Adapter:** Acquire USB 3.0 PC Adapter to begin live `KinectBackend.V2` validation for Phase 5 (`v2.0.0`).

---

*Prepared from direct audit of [`G:\Kinect`](file:///G:/Kinect), `C:\Program Files\Microsoft SDKs\Kinect`, and local system environment on 2026-12-21. Zero source code generated during this brainstorming and architecture phase.*
