#!/usr/bin/env python3
"""
Repack BodyParts3D 3.0 GLB (Assets/Anatomy/body_skeleton.glb) into 17 camera-facing
metric articulated segments (all 220 post-cranial bones: neck, ribcage/spine, pelvis,
both clavicles/scapulae, upper arms, forearms, 27-bone hands, thighs, shins, and feet).

Coordinate conversion (proper rigid rotation, det = +1, preserves triangle winding):
  x_m = -x_glb * 0.4   (viewer-left = subject's anatomical RIGHT)
  y_m = +y_glb * 0.4   (+Y up, 1.0 = 1.0 meter)
  z_m = -z_glb * 0.4   (-Z toward camera at Z=0; sternum/ribs/toes face camera, scapulae behind)
"""
import json
import os
import struct

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
GLB_PATH = os.path.join(ROOT, "Assets", "Anatomy", "body_skeleton.glb")
OUT_BIN = os.path.join(ROOT, "Assets", "Anatomy", "body_segments.bin")
OUT_META = os.path.join(ROOT, "Assets", "Anatomy", "body_segments_meta.json")

SCALE = 0.4

SEGMENT_DEFS = [
    ("NeckCervical", lambda n: any(w in n for w in ["atlas-c1", "axis-c2", "cervical", "disc-c", "hyoid"]),
     [0.0, 0.535, 0.035], [0.0, 0.715, 0.015], 0.0038),
    ("TorsoRibcageSpine", lambda n: any(w in n for w in ["thoracic", "lumbar", "disc-t", "disc-l", "sternum", "xiphoid", "rib", "costal"]),
     [0.0, 0.095, 0.035], [0.0, 0.535, 0.015], 0.0068),
    ("PelvisSacrum", lambda n: n in ("sacrum", "right-hip-bone", "left-hip-bone"),
     [0.088, 0.005, 0.031], [-0.088, 0.005, 0.031], 0.0046),
    ("ShoulderRight", lambda n: n in ("right-clavicle", "right-scapula"),
     [0.0, 0.532, -0.010], [0.160, 0.510, 0.038], 0.0042),
    ("ShoulderLeft", lambda n: n in ("left-clavicle", "left-scapula"),
     [0.0, 0.532, -0.010], [-0.160, 0.510, 0.038], 0.0042),
    ("UpperArmRight", lambda n: n == "right-humerus",
     [0.160, 0.510, 0.038], [0.218, 0.232, 0.036], 0.0040),
    ("UpperArmLeft", lambda n: n == "left-humerus",
     [-0.160, 0.510, 0.038], [-0.218, 0.232, 0.036], 0.0040),
    ("ForearmRight", lambda n: n in ("right-radius", "right-ulna"),
     [0.218, 0.232, 0.036], [0.244, 0.000, -0.005], 0.0038),
    ("ForearmLeft", lambda n: n in ("left-radius", "left-ulna"),
     [-0.218, 0.232, 0.036], [-0.244, 0.000, -0.005], 0.0038),
    ("HandRight", lambda n: n.startswith("right-") and any(w in n for w in [
        "scaphoid", "lunate", "triquetral", "pisiform", "trapezium", "trapezoid", "capitate", "hamate",
        "metacarpal", "thumb", "finger"]),
     [0.244, 0.000, -0.005], [0.265, -0.078, -0.026], 0.0034),
    ("HandLeft", lambda n: n.startswith("left-") and any(w in n for w in [
        "scaphoid", "lunate", "triquetral", "pisiform", "trapezium", "trapezoid", "capitate", "hamate",
        "metacarpal", "thumb", "finger"]),
     [-0.244, 0.000, -0.005], [-0.265, -0.078, -0.026], 0.0034),
    ("ThighRight", lambda n: n in ("right-femur", "right-patella"),
     [0.088, 0.005, 0.031], [0.082, -0.405, 0.020], 0.0045),
    ("ThighLeft", lambda n: n in ("left-femur", "left-patella"),
     [-0.088, 0.005, 0.031], [-0.082, -0.405, 0.020], 0.0045),
    ("ShinRight", lambda n: n in ("right-tibia", "right-fibula"),
     [0.082, -0.405, 0.020], [0.076, -0.760, 0.042], 0.0042),
    ("ShinLeft", lambda n: n in ("left-tibia", "left-fibula"),
     [-0.082, -0.405, 0.020], [-0.076, -0.760, 0.042], 0.0042),
    ("FootRight", lambda n: n.startswith("right-") and any(w in n for w in [
        "talus", "calcaneus", "navicular", "cuboid", "cuneiform", "metatarsal", "toe", "sesamoid"]),
     [0.076, -0.765, 0.047], [0.095, -0.810, -0.065], 0.0036),
    ("FootLeft", lambda n: n.startswith("left-") and any(w in n for w in [
        "talus", "calcaneus", "navicular", "cuboid", "cuneiform", "metatarsal", "toe", "sesamoid"]),
     [-0.076, -0.765, 0.047], [-0.095, -0.810, -0.065], 0.0036),
]


def load_glb(path):
    with open(path, "rb") as f:
        magic, ver, length = struct.unpack("<III", f.read(12))
        assert magic == 0x46546C67, "Not a valid GLB file"
        jlen, jtype = struct.unpack("<II", f.read(8))
        gltf = json.loads(f.read(jlen).decode("utf-8"))
        blen, btype = struct.unpack("<II", f.read(8))
        bin_data = f.read(blen)
    return gltf, bin_data


def extract_node_mesh(gltf, bin_data, node):
    prim = gltf["meshes"][node["mesh"]]["primitives"][0]
    pacc = gltf["accessors"][prim["attributes"]["POSITION"]]
    pbv = gltf["bufferViews"][pacc["bufferView"]]
    pstride = pbv.get("byteStride", 12)
    pbase = pbv.get("byteOffset", 0) + pacc.get("byteOffset", 0)
    verts = []
    for i in range(pacc["count"]):
        x, y, z = struct.unpack_from("<3f", bin_data, pbase + i * pstride)
        # Camera-facing metric frame (det = +1, preserves triangle winding)
        verts.append((-x * SCALE, y * SCALE, -z * SCALE))

    iacc = gltf["accessors"][prim["indices"]]
    ibv = gltf["bufferViews"][iacc["bufferView"]]
    ibase = ibv.get("byteOffset", 0) + iacc.get("byteOffset", 0)
    if iacc["componentType"] == 5123:  # uint16
        indices = struct.unpack_from(f"<{iacc['count']}H", bin_data, ibase)
    elif iacc["componentType"] == 5125:  # uint32
        indices = struct.unpack_from(f"<{iacc['count']}I", bin_data, ibase)
    else:
        raise ValueError(f"Unsupported index type: {iacc['componentType']}")
    return verts, list(indices)


def weld_cluster(verts, indices, cell_size):
    """Spatial vertex clustering preserving crisp silhouettes while keeping nv < 65535."""
    cell_map = {}
    remap = [0] * len(verts)
    sums = []
    for i, (x, y, z) in enumerate(verts):
        key = (int(round(x / cell_size)), int(round(y / cell_size)), int(round(z / cell_size)))
        idx = cell_map.get(key)
        if idx is None:
            idx = len(sums)
            cell_map[key] = idx
            sums.append([x, y, z, 1])
        else:
            s = sums[idx]
            s[0] += x
            s[1] += y
            s[2] += z
            s[3] += 1
        remap[i] = idx

    new_verts = [(s[0] / s[3], s[1] / s[3], s[2] / s[3]) for s in sums]
    new_indices = []
    for t in range(0, len(indices), 3):
        a = remap[indices[t]]
        b = remap[indices[t + 1]]
        c = remap[indices[t + 2]]
        if a != b and b != c and a != c:
            new_indices.extend((a, b, c))
    return new_verts, new_indices


def main():
    gltf, bin_data = load_glb(GLB_PATH)
    nodes = gltf["nodes"]
    out_chunks = bytearray()
    meta_segments = []
    total_tris = 0
    total_bones = 0

    for seg_name, pred, anchor_a, anchor_b, weld_step in SEGMENT_DEFS:
        seg_verts = []
        seg_indices = []
        bone_count = 0
        for node in nodes:
            if pred(node["name"]):
                bone_count += 1
                v, idx = extract_node_mesh(gltf, bin_data, node)
                base_v = len(seg_verts)
                seg_verts.extend(v)
                seg_indices.extend(i + base_v for i in idx)

        if weld_step > 0.0:
            step = weld_step
            v_w, i_w = weld_cluster(seg_verts, seg_indices, step)
            while len(v_w) >= 65535:
                step *= 1.25
                v_w, i_w = weld_cluster(seg_verts, seg_indices, step)
            seg_verts, seg_indices = v_w, i_w
        elif len(seg_verts) >= 65535:
            step = 0.001
            while len(seg_verts) >= 65535:
                seg_verts, seg_indices = weld_cluster(seg_verts, seg_indices, step)
                step *= 1.25

        assert len(seg_verts) < 65535, f"{seg_name} exceeded uint16 vertices ({len(seg_verts)})"
        assert len(seg_indices) % 3 == 0

        xs = [p[0] for p in seg_verts]
        ys = [p[1] for p in seg_verts]
        zs = [p[2] for p in seg_verts]
        mn = [min(xs), min(ys), min(zs)]
        mx = [max(xs), max(ys), max(zs)]
        sz = [max(mx[k] - mn[k], 1e-6) for k in range(3)]
        ctr = [mn[k] + sz[k] * 0.5 for k in range(3)]

        # Align to 4 bytes before writing
        while len(out_chunks) % 4 != 0:
            out_chunks.append(0)
        off_v = len(out_chunks)
        for x, y, z in seg_verts:
            qx = max(0, min(65535, int(round((x - mn[0]) / sz[0] * 65535.0))))
            qy = max(0, min(65535, int(round((y - mn[1]) / sz[1] * 65535.0))))
            qz = max(0, min(65535, int(round((z - mn[2]) / sz[2] * 65535.0))))
            out_chunks.extend(struct.pack("<3H", qx, qy, qz))

        while len(out_chunks) % 4 != 0:
            out_chunks.append(0)
        off_i = len(out_chunks)
        out_chunks.extend(struct.pack(f"<{len(seg_indices)}H", *seg_indices))

        tris = len(seg_indices) // 3
        total_tris += tris
        total_bones += bone_count
        meta_segments.append({
            "name": seg_name,
            "layer": "body",
            "boneCount": bone_count,
            "nv": len(seg_verts),
            "ni": len(seg_indices),
            "min": [round(v, 6) for v in mn],
            "size": [round(v, 6) for v in sz],
            "center": [round(v, 6) for v in ctr],
            "anchorA": anchor_a,
            "anchorB": anchor_b,
            "offV": off_v,
            "offI": off_i,
        })
        print(f"  {seg_name:18s} bones={bone_count:2d} nv={len(seg_verts):5d} tris={tris:5d} anchorA={anchor_a} anchorB={anchor_b}")

    with open(OUT_BIN, "wb") as f:
        f.write(out_chunks)
    with open(OUT_META, "w", encoding="utf-8") as f:
        json.dump({
            "source": "BodyParts3D 3.0 via organui/skeleton-3d (CC BY-SA 2.1 JP) — camera-facing metric 17-segment pack",
            "coordinateSystem": "camera-facing meters (x=-x_glb*0.4, y=y_glb*0.4, z=-z_glb*0.4; det=+1)",
            "totalBones": total_bones,
            "totalTriangles": total_tris,
            "segments": meta_segments,
        }, f, indent=2)

    print(f"Wrote {OUT_BIN} ({len(out_chunks):,} bytes), {len(meta_segments)} segments, {total_bones} bones, {total_tris:,} tris.")


if __name__ == "__main__":
    main()
