# Hardware Pitfalls & Tuning

![Kinect 360 (v1) & Xbox One (v2) Studio Blueprint](https://raw.githubusercontent.com/kirklasalle/Kinect-Omni-Suite/main/docs/assets/banner-option-a-studio-blueprint.jpg)

> *Note: `v0.8.0` targets **Kinect for Windows v1 / Xbox 360 (SDK v1.8)**. **Kinect for Xbox One (v2)** support is planned for the future multi-generation roadmap.*

All 17 verified Kinect SDK v1.8 constraints are documented in `KINECT_MASTER_DESIGN_NOTES.md` §3. Highlights:

- **Skeleton-Toggle Audio Reset Bug:** Toggling `SkeletonStream` resets `AudioStream` — `KinectCore` emits `AudioResetRequired` and auto-rearms.
- **Tilt Motor Rate Limit:** `-27°` to `+27°`, requires running sensor and `>=1,350 ms` between moves — debounced background queue prevents gear spam.
- **RGB vs. Active IR Mutex:** Share one physical CMOS imager; Active IR *can* run simultaneously with `DepthStream` (just not with RGB/`FaceTracker`/`BackgroundRemoval`).
- **40 cm Near-Mode Blind Cliff:** Leaning closer than `400 mm` produces `TooNear` (`0`) — never treat it as "user left".
- **Seated Mode 10-Joint Limit:** No `Spine` or `HipCenter` in Seated Mode.
- **Kinect Fusion Turntable ICP:** Fusion assumes a static scene and moving camera — **Handheld Orbit** is primary. Only **`.PLY`** preserves vertex color out of the box.
- **Sunlight / Halogen Washout:** 830 nm structured IR washes out in bright direct sunlight — Workshop mode falls back to Voice-Only.
- **Front-Facing Skeleton Bias:** Avoid 90° side profiles for fitness reps; filter `JointTrackingState.Inferred` joints (shown in amber).
