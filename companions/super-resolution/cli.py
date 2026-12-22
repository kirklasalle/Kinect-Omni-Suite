"""
Kinect Omni-Suite — Super-Resolution & Mastering CLI (v1.2.0)
Usage:
  python cli.py --input capture.mp4 --res 1080p --framing 16x9_crop --tier tier3
"""
import argparse
import json
from upscale_engine import process_upscale_job


def main():
    parser = argparse.ArgumentParser(description="Scale Kinect v1 640x480 video/frames to 720p, 1080p, or 2K.")
    parser.add_argument("--input", required=True, help="Video file (.mp4/.avi/.mkv), PNG image, or PNG sequence folder")
    parser.add_argument("--output", default="", help="Output path (.mp4, .png, or folder for RGBA sequence)")
    parser.add_argument("--res", default="Fhd1080p", help="Hd720p | Fhd1080p | Qhd2K1440p")
    parser.add_argument("--framing", default="SmartCrop16x9", help="Preserve4x3 | SmartCrop16x9 | Pillarbox16x9")
    parser.add_argument("--kind", default="RgbVideo", help="RgbVideo | PngSequence | ActiveIr | DepthEdgePreserving | RgbaGreenScreenMatte | PairedRgbDepth")
    parser.add_argument("--tier", default="Tier3_WorldClassTemporalMaster", help="Tier1_RealtimeShaderRcas | Tier2_FastNeuralDirectMl | Tier3_WorldClassTemporalMaster")
    parser.add_argument("--model", default="", help="Specific .onnx filename inside models/")
    parser.add_argument("--no-temporal", action="store_true", help="Disable DIS Optical-Flow temporal fusion")
    parser.add_argument("--temporal-blend", type=float, default=0.35)
    parser.add_argument("--sharpness", type=float, default=0.35)
    parser.add_argument("--tile-size", type=int, default=384)
    parser.add_argument("--fps", type=int, default=30)
    args = parser.parse_args()

    res = process_upscale_job(
        input_path=args.input,
        output_path=args.output,
        target_resolution=args.res,
        framing_mode=args.framing,
        frame_kind=args.kind,
        quality_tier=args.tier,
        model_name=args.model,
        enable_temporal=not args.no_temporal,
        temporal_blend=args.temporal_blend,
        rcas_sharpness=args.sharpness,
        tile_size=args.tile_size,
        target_fps=args.fps,
        progress_cb=lambda c, t, f, b: print(f"[{c}/{t}] {f:.2f} fps | {b}", end="\r"),
    )
    print("\n" + json.dumps(res, indent=2))


if __name__ == "__main__":
    main()
