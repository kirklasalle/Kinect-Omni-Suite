# Anatomy & X-Ray Mirror (Offline BodyParts3D Pack)

![BodyParts3D X-Ray Mirror Split Registration Study](https://raw.githubusercontent.com/kirklasalle/Kinect-Omni-Suite/main/docs/assets/guide-xray-anatomy-pipeline.jpg)

Workspace 2 ships a **100% offline scientific human skeleton**—zero CDN or browser runtime required inside WPF:

- **Head & Hands (`Assets/Anatomy/xray_head_hands.bin`, `xray_meta.json`):** 23 meshes (`cranium`, hinged `jaw` + `jawPivot`, `cerebrum`, `hindbrain`, `muscles`, `eyes`, `skin`, and 16 hand bone meshes) + 26 callout labels extracted from [`Hashem-Al-Ghaili/xray-mirror`](https://github.com/Hashem-Al-Ghaili/xray-mirror) (MIT).
- **Full Post-Cranial Body (`Assets/Anatomy/body_segments.bin`, `body_segments_meta.json`):** 165 bones (0 unmapped!) from [`organui/skeleton-3d`](https://github.com/organui/skeleton-3d) (`BodyParts3D 3.0`) packed into **14 Kinect-articulated segments** (`42,380` triangles, `~359 KB`):
  - `TorsoRibcageSpine`, `PelvisSacrum`, `ShoulderLeft/Right`, `UpperArmLeft/Right`, `ForearmLeft/Right`, `ThighLeft/Right`, `ShinLeft/Right`, `FootLeft/Right`.

## Attribution & License
> BodyParts3D, © The Database Center for Life Science licensed under **CC Attribution-Share Alike 2.1 Japan** (`https://creativecommons.org/licenses/by-sa/2.1/jp/deed.en`).

The MIT license for Kinect Omni-Suite application code does **not** relicense the BodyParts3D anatomy meshes. Preserve attribution when redistributing the models or derived images.
