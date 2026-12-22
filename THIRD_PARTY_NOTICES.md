# Third-Party Notices & Attributions

Kinect Omni-Suite incorporates open-source code patterns and real scientific 3D anatomy datasets from the projects below. These attributions and license terms must be preserved in any redistribution of the software, anatomy assets, or rendered images derived from the BodyParts3D models.

---

## 1. BodyParts3D (Anatomical 3D Models)

- **Credit:** BodyParts3D, © The Database Center for Life Science licensed under **CC Attribution-Share Alike 2.1 Japan**.
- **License:** Creative Commons Attribution-Share Alike 2.1 Japan — https://creativecommons.org/licenses/by-sa/2.1/jp/deed.en
- **Original Publication:** Mitsuhashi et al., *"BodyParts3D: 3D structure database for anatomical concepts"*, Nucleic Acids Research 37 (2009), D782–D785. DOI: https://doi.org/10.1093/nar/gkn613
- **Official Archive:** https://dbarchive.biosciencedbc.jp/en/bodyparts3d/download.html
- **Notice:** The MIT license for Kinect Omni-Suite application code does **not** relicense the BodyParts3D meshes. Modified/adapted anatomy binary packs (`Assets/Anatomy/xray_head_hands.bin`, `Assets/Anatomy/body_segments.bin`, `Assets/Anatomy/body_skeleton.glb`) remain governed by **CC BY-SA 2.1 Japan**. DBCLS does not endorse this project.

## 2. X-Ray Mirror (`Hashem-Al-Ghaili/xray-mirror`)

- **Repository:** https://github.com/Hashem-Al-Ghaili/xray-mirror
- **Author:** Hashem Al-Ghaili
- **License:** MIT License
- **What Is Used:** Extracted quantized head anatomy meshes (cranium, hinged jaw + `jawPivot`, cerebrum, hindbrain, facial muscles, eyes, skin outline/veil), 16 articulated hand bone meshes, 26 anatomical callout label definitions, non-overlapping label-column layout algorithm, and Fresnel X-ray / solid-lit shading concepts.
- **Modifications:** Decoded from embedded HTML base64 into standalone offline assets (`Assets/Anatomy/xray_head_hands.bin`, `Assets/Anatomy/xray_meta.json`) and driven natively by Microsoft Kinect v1.8 `FaceTracker`, `SkeletonStream`, and `InteractionStream`.

## 3. OrganUI Skeleton 3D (`organui/skeleton-3d`)

- **Repository:** https://github.com/organui/skeleton-3d
- **Upstream Data Mirror:** `Kevin-Mattheus-Moerman/BodyParts3D` (BodyParts3D release 3.0 binary STLs under CC BY-SA 2.1 Japan)
- **License:** MIT License for OrganUI code; **CC BY-SA 2.1 Japan** for `skeleton.glb` anatomical data.
- **What Is Used:** `skeleton.glb` and `manifest.json` (`Assets/Anatomy/body_skeleton.glb`, `Assets/Anatomy/body_skeleton_manifest.json`) providing the remaining post-cranial human skeleton (spine, vertebrae, intervertebral discs, ribcage, sternum, clavicles, scapulae, pelvis, sacrum, humeri, radii/ulnae, femurs, patellae, tibiae/fibulae, and full 27-bone feet).
- **Modifications:** Skipped duplicate skull/teeth/mandible/hand bones (supplied by `xray-mirror` with hinged jaw and articulated fingers), grouped the remaining 165 bones into 14 Kinect-articulated rigid segments (`TorsoRibcageSpine`, `PelvisSacrum`, `ShoulderL/R`, `UpperArmL/R`, `ForearmL/R`, `ThighL/R`, `ShinL/R`, `FootL/R`), applied spatial-grid clustering decimation (~42.4k total triangles for smooth real-time WPF 3D rendering), and quantized to `UInt16` (`Assets/Anatomy/body_segments.bin`, `Assets/Anatomy/body_segments_meta.json`).

## 4. Microsoft Kinect for Windows SDK v1.8 & Developer Toolkit v1.8.0

- Referenced directly from the local installation (`KINECTSDK10_DIR` and `KINECT_TOOLKIT_DIR`). Not redistributed in source control.
