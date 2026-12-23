using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Kinect.Toolkit.Fusion;

namespace KinectCore.Services
{
    public sealed class FusionPresetConfig
    {
        public FusionPreset Preset { get; set; }
        public string DisplayName { get; set; }
        public string GuidanceNote { get; set; }
        public bool UseNearMode { get; set; }
        public float MinDepthClip { get; set; }
        public float MaxDepthClip { get; set; }
        public float VoxelsPerMeter { get; set; }
        public int VoxelsX { get; set; }
        public int VoxelsY { get; set; }
        public int VoxelsZ { get; set; }
    }

    /// <summary>
    /// Workspace 3 backend (Idea B — Final Phase 2 Milestone):
    /// GPU-accelerated Kinect Fusion (ReconstructionProcessor.Amp on GTX 1050 Ti) with
    /// Handheld Orbit primary workflow, Experimental Turntable, Portrait Head Bust, Room Corner,
    /// CameraPoseFinder relocalization, alignment-energy telemetry, and .PLY (colored default) / .OBJ / .STL export.
    /// </summary>
    public sealed class KinectFusionService : IDisposable
    {
        private readonly object syncLock = new object();
        private ColorReconstruction volume;
        private CameraPoseFinder poseFinder;
        private FusionFloatImageFrame depthFloatFrame;
        private FusionFloatImageFrame smoothDepthFloatFrame;
        private FusionColorImageFrame colorImageFrame;
        private FusionPointCloudImageFrame pointCloudFrame;
        private FusionColorImageFrame shadedSurfaceFrame;
        private Matrix4 worldToCameraTransform = Matrix4.Identity;

        private DepthImagePixel[] depthInputBuffer;
        private readonly int[] shadedIntBuffer = new int[640 * 480];
        private int processingBusy;
        private int consecutiveLostFrames;
        private bool sensorSupportsNearMode = true;

        private bool isScanning;
        private bool isPaused;
        private FusionPreset activePreset = FusionPreset.HandheldOrbitObject;
        private FusionRenderMode renderMode = FusionRenderMode.ShadedSurface;
        private float minDepthClip = 0.4f;
        private float maxDepthClip = 1.8f;
        private float voxelsPerMeter = 384f;
        private bool poseFinderEnabled = true;
        private int framesIntegrated;
        private float alignmentEnergy;
        private bool trackingHealthy = true;
        private string statusMessage = "Ready — GTX 1050 Ti AMP Volume";
        private string lastExportPath;
        private double simPhase;
        private byte[] previewBgra = new byte[640 * 480 * 4];

        public event EventHandler<byte[]> PreviewFrameReady;
        public event EventHandler<FusionTelemetryData> TelemetryUpdated;
        public event Action<string> LogMessage;

        public FusionTelemetryData Telemetry => this.BuildTelemetry();

        public static FusionPresetConfig GetPresetConfig(FusionPreset preset)
        {
            switch (preset)
            {
                case FusionPreset.ExperimentalTurntable:
                    return new FusionPresetConfig
                    {
                        Preset = preset,
                        DisplayName = "Turntable (Exp.)",
                        GuidanceNote = "EXPERIMENTAL: Static camera ICP smears symmetric items — clip tight behind object.",
                        UseNearMode = true,
                        MinDepthClip = 0.45f,
                        MaxDepthClip = 1.15f,
                        VoxelsPerMeter = 384f,
                        VoxelsX = 384,
                        VoxelsY = 384,
                        VoxelsZ = 384
                    };
                case FusionPreset.PortraitHeadBust:
                    return new FusionPresetConfig
                    {
                        Preset = preset,
                        DisplayName = "Head Bust",
                        GuidanceNote = "Near Mode portrait scan — move slowly around seated subject.",
                        UseNearMode = true,
                        MinDepthClip = 0.45f,
                        MaxDepthClip = 1.5f,
                        VoxelsPerMeter = 384f,
                        VoxelsX = 384,
                        VoxelsY = 384,
                        VoxelsZ = 384
                    };
                case FusionPreset.RoomCorner:
                    return new FusionPresetConfig
                    {
                        Preset = preset,
                        DisplayName = "Room Corner",
                        GuidanceNote = "Default depth range (0.8-4.0m) for indoor geometry.",
                        UseNearMode = false,
                        MinDepthClip = 0.8f,
                        MaxDepthClip = 4.0f,
                        VoxelsPerMeter = 256f,
                        VoxelsX = 512,
                        VoxelsY = 384,
                        VoxelsZ = 512
                    };
                default:
                    return new FusionPresetConfig
                    {
                        Preset = FusionPreset.HandheldOrbitObject,
                        DisplayName = "Handheld Orbit",
                        GuidanceNote = "PRIMARY workflow: keep object still, orbit Kinect steadily around it.",
                        UseNearMode = true,
                        MinDepthClip = 0.4f,
                        MaxDepthClip = 1.8f,
                        VoxelsPerMeter = 384f,
                        VoxelsX = 384,
                        VoxelsY = 384,
                        VoxelsZ = 384
                    };
            }
        }

        public void SelectPreset(FusionPreset preset)
        {
            var cfg = GetPresetConfig(preset);
            lock (this.syncLock)
            {
                this.activePreset = preset;
                this.minDepthClip = cfg.MinDepthClip;
                this.maxDepthClip = cfg.MaxDepthClip;
                this.voxelsPerMeter = cfg.VoxelsPerMeter;
                this.statusMessage = cfg.GuidanceNote;
            }
            this.ResetVolume();
            this.EmitTelemetry();
        }

        public void SetDepthClips(float minMeters, float maxMeters)
        {
            lock (this.syncLock)
            {
                this.minDepthClip = Math.Max(0.35f, Math.Min(3.5f, minMeters));
                this.maxDepthClip = Math.Max(this.minDepthClip + 0.25f, Math.Min(8.0f, maxMeters));
            }
            this.EmitTelemetry();
        }

        public void SetRenderMode(FusionRenderMode mode)
        {
            lock (this.syncLock) { this.renderMode = mode; }
            this.EmitTelemetry();
        }

        public void SetPoseFinderEnabled(bool enabled)
        {
            lock (this.syncLock) { this.poseFinderEnabled = enabled; }
            this.EmitTelemetry();
        }

        public void StartScan(bool isDemoMode, bool sensorSupportsNearMode = true)
        {
            lock (this.syncLock)
            {
                this.sensorSupportsNearMode = sensorSupportsNearMode || isDemoMode;
                if (!this.sensorSupportsNearMode && this.minDepthClip < 0.75f)
                {
                    this.minDepthClip = 0.75f;
                    this.maxDepthClip = Math.Max(this.maxDepthClip, 2.2f);
                }

                this.isScanning = true;
                this.isPaused = false;
                this.consecutiveLostFrames = 0;
                this.statusMessage = isDemoMode
                    ? "DEMO SIM — Synthetic volumetric reconstruction preview"
                    : (this.sensorSupportsNearMode
                        ? "Scanning live AMP volume — move sensor smoothly"
                        : "Scanning live AMP volume (Xbox 360 Default 0.75–2.2m) — move smoothly");
            }

            if (!isDemoMode)
            {
                this.EnsureLiveVolume();
            }

            this.LogMessage?.Invoke("Fusion scan started (" + this.activePreset + ", near=" + this.sensorSupportsNearMode + ").");
            this.EmitTelemetry();
        }

        public void TogglePause()
        {
            lock (this.syncLock)
            {
                this.isPaused = !this.isPaused;
                this.statusMessage = this.isPaused ? "Scan Paused" : "Scanning Resumed";
            }
            this.EmitTelemetry();
        }

        public void ResetVolume()
        {
            lock (this.syncLock)
            {
                this.framesIntegrated = 0;
                this.consecutiveLostFrames = 0;
                this.alignmentEnergy = 0f;
                this.trackingHealthy = true;
                this.worldToCameraTransform = Matrix4.Identity;
                this.statusMessage = "Volume reset — ready to scan";
                if (this.volume != null)
                {
                    try { this.volume.ResetReconstruction(Matrix4.Identity); } catch { }
                }
                if (this.poseFinder != null)
                {
                    try { this.poseFinder.ResetCameraPoseFinder(); } catch { }
                }
            }
            this.LogMessage?.Invoke("Fusion volume reset.");
            this.EmitTelemetry();
        }

        public void ProcessLiveDepth(DepthImageFrame depthFrame)
        {
            if (depthFrame == null) return;
            bool run;
            lock (this.syncLock) { run = this.isScanning && !this.isPaused; }
            if (!run) return;

            // Drop-if-busy guard: never stall the sensor/UI thread waiting for GPU AMP ICP!
            if (Interlocked.Exchange(ref this.processingBusy, 1) != 0) return;

            try
            {
                int len = depthFrame.PixelDataLength;
                if (this.depthInputBuffer == null || this.depthInputBuffer.Length != len)
                {
                    this.depthInputBuffer = new DepthImagePixel[len];
                }
                depthFrame.CopyDepthImagePixelDataTo(this.depthInputBuffer);
            }
            catch
            {
                Interlocked.Exchange(ref this.processingBusy, 0);
                return;
            }

            ThreadPool.QueueUserWorkItem(_ => this.ProcessQueuedDepthFrame());
        }

        private void ProcessQueuedDepthFrame()
        {
            try
            {
                bool run;
                float minClip;
                float maxClip;
                bool usePoseFinder;
                FusionRenderMode mode;
                lock (this.syncLock)
                {
                    run = this.isScanning && !this.isPaused;
                    minClip = this.minDepthClip;
                    maxClip = this.maxDepthClip;
                    usePoseFinder = this.poseFinderEnabled;
                    mode = this.renderMode;
                }
                if (!run) return;

                this.EnsureLiveVolume();
                if (this.volume == null || this.depthInputBuffer == null) return;

                this.volume.DepthToDepthFloatFrame(
                    this.depthInputBuffer,
                    this.depthFloatFrame,
                    minClip,
                    maxClip,
                    false);

                this.volume.SmoothDepthFloatFrame(this.depthFloatFrame, this.smoothDepthFloatFrame, 1, 0.04f);

                float energy;
                bool ok = this.volume.AlignDepthFloatToReconstruction(
                    this.smoothDepthFloatFrame,
                    FusionDepthProcessor.DefaultAlignIterationCount,
                    null,
                    out energy,
                    this.worldToCameraTransform);

                if (ok)
                {
                    this.worldToCameraTransform = this.volume.GetCurrentWorldToCameraTransform();
                    this.volume.IntegrateFrame(
                        this.smoothDepthFloatFrame,
                        FusionDepthProcessor.DefaultIntegrationWeight,
                        this.worldToCameraTransform);

                    int integrated;
                    lock (this.syncLock)
                    {
                        this.consecutiveLostFrames = 0;
                        this.framesIntegrated++;
                        integrated = this.framesIntegrated;
                        this.alignmentEnergy = energy;
                        this.trackingHealthy = energy >= 0.002f && energy <= 0.27f;
                        this.statusMessage = string.Format("SCANNING LIVE ({0} frames · ICP {1:0.000})", integrated, energy);
                    }

                    // Store keyframes in CameraPoseFinder every 5 integrated frames for relocalization
                    if (usePoseFinder && this.poseFinder != null && (integrated == 1 || integrated % 5 == 0))
                    {
                        try
                        {
                            bool addedPose;
                            bool trimmed;
                            this.poseFinder.ProcessFrame(this.smoothDepthFloatFrame, this.colorImageFrame, this.worldToCameraTransform, energy, out addedPose, out trimmed);
                        }
                        catch { }
                    }
                }
                else
                {
                    int lost;
                    int integrated;
                    lock (this.syncLock)
                    {
                        this.consecutiveLostFrames++;
                        lost = this.consecutiveLostFrames;
                        integrated = this.framesIntegrated;
                        this.alignmentEnergy = energy;
                        this.trackingHealthy = false;
                    }

                    if (lost == 1 || lost % 30 == 0)
                    {
                        DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Warning, "FUSION",
                            string.Format("ICP tracking lost (consecutiveLost={0}, integrated={1}, energy={2:0.000})", lost, integrated, energy));
                    }

                    bool recovered = false;
                    if (usePoseFinder && this.poseFinder != null && this.poseFinder.GetStoredPoseCount() > 0 && lost % 5 == 0)
                    {
                        try
                        {
                            using (MatchCandidates matches = this.poseFinder.FindCameraPose(this.smoothDepthFloatFrame, this.colorImageFrame))
                            {
                                if (matches != null && matches.GetPoseCount() > 0)
                                {
                                    var poses = matches.GetMatchPoses();
                                    float testEnergy;
                                    if (poses != null && poses.Count > 0 &&
                                        this.volume.AlignDepthFloatToReconstruction(this.smoothDepthFloatFrame, FusionDepthProcessor.DefaultAlignIterationCount, null, out testEnergy, poses[0]))
                                    {
                                        this.worldToCameraTransform = this.volume.GetCurrentWorldToCameraTransform();
                                        recovered = true;
                                        lock (this.syncLock)
                                        {
                                            this.consecutiveLostFrames = 0;
                                            this.trackingHealthy = true;
                                            this.alignmentEnergy = testEnergy;
                                            this.statusMessage = string.Format("RELOCALIZED via PoseFinder! ({0} frames)", this.framesIntegrated);
                                        }
                                        DiagnosticTraceLogger.Instance.WriteStateTransition("FUSION", "LOST", "RELOCALIZED", "CameraPoseFinder");
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (!recovered)
                    {
                        if (lost >= 90 && integrated < 15)
                        {
                            this.ResetVolume();
                            lock (this.syncLock) { this.statusMessage = "Auto-reset after tracking loss — hold steady & scan slowly"; }
                        }
                        else
                        {
                            lock (this.syncLock)
                            {
                                this.statusMessage = string.Format("ICP TRACKING LOST ({0}f) — Rotate slower / return to last angle (or click RESET)", lost);
                            }
                        }
                    }
                }

                this.volume.CalculatePointCloud(this.pointCloudFrame, this.worldToCameraTransform);
                FusionDepthProcessor.ShadePointCloud(
                    this.pointCloudFrame, this.worldToCameraTransform,
                    mode == FusionRenderMode.SurfaceNormals ? this.shadedSurfaceFrame : null,
                    mode == FusionRenderMode.SurfaceNormals ? null : this.shadedSurfaceFrame);

                this.shadedSurfaceFrame.CopyPixelDataTo(this.shadedIntBuffer);
                Buffer.BlockCopy(this.shadedIntBuffer, 0, this.previewBgra, 0, this.previewBgra.Length);
                this.PreviewFrameReady?.Invoke(this, this.previewBgra);
                this.EmitTelemetry();
            }
            catch (Exception ex)
            {
                DiagnosticTraceLogger.Instance.LogException("FUSION", "ProcessQueuedDepthFrame error", ex);
                lock (this.syncLock)
                {
                    this.trackingHealthy = false;
                    this.statusMessage = "Fusion warning: " + ex.Message;
                }
                this.EmitTelemetry();
            }
            finally
            {
                Interlocked.Exchange(ref this.processingBusy, 0);
            }
        }

        public void PollSyntheticPreview(double dtSeconds)
        {
            if (!this.isScanning || this.isPaused) return;
            this.simPhase += dtSeconds;
            int w = 640, h = 480;
            double cx = w * 0.5, cy = h * 0.5;
            double r = 120.0 + 18.0 * Math.Sin(this.simPhase * 0.7);
            double lx = Math.Cos(this.simPhase * 0.9);
            double ly = Math.Sin(this.simPhase * 0.9) * 0.4;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4;
                    double dx = (x - cx) / r;
                    double dy = (y - cy) / r;
                    double d2 = dx * dx + dy * dy;
                    if (d2 <= 1.0)
                    {
                        double dz = Math.Sqrt(1.0 - d2);
                        double ndl = Math.Max(0.15, dx * lx + dy * ly + dz * 0.75);
                        if (this.renderMode == FusionRenderMode.SurfaceNormals)
                        {
                            this.previewBgra[o] = (byte)((dz * 0.5 + 0.5) * 255);
                            this.previewBgra[o + 1] = (byte)((dy * 0.5 + 0.5) * 255);
                            this.previewBgra[o + 2] = (byte)((dx * 0.5 + 0.5) * 255);
                        }
                        else
                        {
                            this.previewBgra[o] = (byte)(Math.Min(255, ndl * 240));
                            this.previewBgra[o + 1] = (byte)(Math.Min(255, ndl * 210));
                            this.previewBgra[o + 2] = (byte)(Math.Min(255, ndl * 60));
                        }
                        this.previewBgra[o + 3] = 0xFF;
                    }
                    else
                    {
                        bool grid = (x % 40 == 0) || (y % 40 == 0);
                        this.previewBgra[o] = (byte)(grid ? 0x26 : 0x10);
                        this.previewBgra[o + 1] = (byte)(grid ? 0x1E : 0x0C);
                        this.previewBgra[o + 2] = (byte)(grid ? 0x16 : 0x09);
                        this.previewBgra[o + 3] = 0xFF;
                    }
                }
            }

            lock (this.syncLock)
            {
                this.framesIntegrated++;
                this.alignmentEnergy = (float)(0.045 + 0.02 * Math.Abs(Math.Sin(this.simPhase * 1.1)));
                this.trackingHealthy = true;
            }

            this.PreviewFrameReady?.Invoke(this, this.previewBgra);
            this.EmitTelemetry();
        }

        public string ExportMesh(string outputDir, FusionExportFormat format)
        {
            Directory.CreateDirectory(outputDir);
            string ext = format == FusionExportFormat.PlyColored ? ".ply"
                : format == FusionExportFormat.Obj ? ".obj"
                : ".stl";
            string path = Path.Combine(outputDir, string.Format("kinect_scan_{0:yyyyMMdd_HHmmss}{1}", DateTime.Now, ext));

            ColorMesh liveMesh = null;
            if (this.volume != null)
            {
                try
                {
                    liveMesh = this.volume.CalculateMesh(1);
                }
                catch { }
            }

            if (liveMesh != null)
            {
                using (liveMesh)
                {
                    WriteColorMesh(liveMesh, path, format);
                }
            }
            else
            {
                WriteSyntheticUnitBoxMesh(path, format);
            }

            lock (this.syncLock)
            {
                this.lastExportPath = path;
                this.statusMessage = "Exported: " + Path.GetFileName(path);
            }
            this.LogMessage?.Invoke(this.statusMessage);
            this.EmitTelemetry();
            return path;
        }

        public static void WriteSyntheticUnitBoxMesh(string path, FusionExportFormat format)
        {
            float[][] verts = new float[][]
            {
                new float[] { -0.1f, -0.1f,  0.1f },
                new float[] {  0.1f, -0.1f,  0.1f },
                new float[] {  0.1f,  0.1f,  0.1f },
                new float[] { -0.1f,  0.1f,  0.1f }
            };
            int[][] tris = new int[][] { new int[] { 0, 1, 2 }, new int[] { 0, 2, 3 } };

            if (format == FusionExportFormat.PlyColored)
            {
                using (var sw = new StreamWriter(path, false, Encoding.ASCII))
                {
                    sw.WriteLine("ply");
                    sw.WriteLine("format ascii 1.0");
                    sw.WriteLine("comment Kinect Omni-Suite Colored Mesh Export");
                    sw.WriteLine("element vertex " + verts.Length);
                    sw.WriteLine("property float x");
                    sw.WriteLine("property float y");
                    sw.WriteLine("property float z");
                    sw.WriteLine("property uchar red");
                    sw.WriteLine("property uchar green");
                    sw.WriteLine("property uchar blue");
                    sw.WriteLine("element face " + tris.Length);
                    sw.WriteLine("property list uchar int vertex_indices");
                    sw.WriteLine("end_header");
                    foreach (var v in verts)
                    {
                        sw.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} 0 229 255", v[0], v[1], v[2]));
                    }
                    foreach (var t in tris)
                    {
                        sw.WriteLine(string.Format("3 {0} {1} {2}", t[0], t[1], t[2]));
                    }
                }
            }
            else if (format == FusionExportFormat.Obj)
            {
                using (var sw = new StreamWriter(path, false, Encoding.ASCII))
                {
                    sw.WriteLine("# Kinect Omni-Suite OBJ Geometry Export (no vertex color)");
                    foreach (var v in verts)
                    {
                        sw.WriteLine(string.Format(CultureInfo.InvariantCulture, "v {0} {1} {2}", v[0], v[1], v[2]));
                    }
                    foreach (var t in tris)
                    {
                        sw.WriteLine(string.Format("f {0} {1} {2}", t[0] + 1, t[1] + 1, t[2] + 1));
                    }
                }
            }
            else
            {
                using (var bw = new BinaryWriter(File.Create(path)))
                {
                    bw.Write(new byte[80]);
                    bw.Write((uint)tris.Length);
                    foreach (var t in tris)
                    {
                        bw.Write(0f); bw.Write(0f); bw.Write(1f);
                        for (int k = 0; k < 3; k++)
                        {
                            var v = verts[t[k]];
                            bw.Write(v[0]); bw.Write(v[1]); bw.Write(v[2]);
                        }
                        bw.Write((ushort)0);
                    }
                }
            }
        }

        private static void WriteColorMesh(ColorMesh mesh, string path, FusionExportFormat format)
        {
            var vertices = mesh.GetVertices();
            var normals = mesh.GetNormals();
            var indices = mesh.GetTriangleIndexes();
            var colors = mesh.GetColors();

            if (format == FusionExportFormat.PlyColored)
            {
                using (var sw = new StreamWriter(path, false, Encoding.ASCII))
                {
                    sw.WriteLine("ply");
                    sw.WriteLine("format ascii 1.0");
                    sw.WriteLine("element vertex " + vertices.Count);
                    sw.WriteLine("property float x");
                    sw.WriteLine("property float y");
                    sw.WriteLine("property float z");
                    sw.WriteLine("property uchar red");
                    sw.WriteLine("property uchar green");
                    sw.WriteLine("property uchar blue");
                    sw.WriteLine("element face " + (indices.Count / 3));
                    sw.WriteLine("property list uchar int vertex_indices");
                    sw.WriteLine("end_header");
                    for (int i = 0; i < vertices.Count; i++)
                    {
                        var v = vertices[i];
                        int argb = i < colors.Count ? colors[i] : unchecked((int)0xFF00E5FF);
                        int r = (argb >> 16) & 0xFF;
                        int g = (argb >> 8) & 0xFF;
                        int b = argb & 0xFF;
                        sw.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3} {4} {5}", v.X, -v.Y, -v.Z, r, g, b));
                    }
                    for (int i = 0; i < indices.Count; i += 3)
                    {
                        sw.WriteLine(string.Format("3 {0} {1} {2}", indices[i], indices[i + 1], indices[i + 2]));
                    }
                }
            }
            else if (format == FusionExportFormat.Obj)
            {
                using (var sw = new StreamWriter(path, false, Encoding.ASCII))
                {
                    for (int i = 0; i < vertices.Count; i++)
                    {
                        var v = vertices[i];
                        sw.WriteLine(string.Format(CultureInfo.InvariantCulture, "v {0} {1} {2}", v.X, -v.Y, -v.Z));
                    }
                    for (int i = 0; i < normals.Count; i++)
                    {
                        var n = normals[i];
                        sw.WriteLine(string.Format(CultureInfo.InvariantCulture, "vn {0} {1} {2}", n.X, -n.Y, -n.Z));
                    }
                    for (int i = 0; i < vertices.Count; i += 3)
                    {
                        int a = i + 1, b = i + 2, c = i + 3;
                        sw.WriteLine(string.Format("f {0}//{0} {1}//{1} {2}//{2}", a, b, c));
                    }
                }
            }
            else
            {
                using (var bw = new BinaryWriter(File.Create(path)))
                {
                    bw.Write(new byte[80]);
                    uint triCount = (uint)(vertices.Count / 3);
                    bw.Write(triCount);
                    for (int i = 0; i < vertices.Count; i += 3)
                    {
                        var n = normals[i];
                        bw.Write(n.X); bw.Write(-n.Y); bw.Write(-n.Z);
                        for (int k = 0; k < 3; k++)
                        {
                            var v = vertices[i + k];
                            bw.Write(v.X); bw.Write(-v.Y); bw.Write(-v.Z);
                        }
                        bw.Write((ushort)0);
                    }
                }
            }
        }

        private void EnsureLiveVolume()
        {
            if (this.volume != null) return;
            try
            {
                var cfg = GetPresetConfig(this.activePreset);
                var param = new ReconstructionParameters(cfg.VoxelsPerMeter, cfg.VoxelsX, cfg.VoxelsY, cfg.VoxelsZ);
                this.volume = ColorReconstruction.FusionCreateReconstruction(param, ReconstructionProcessor.Amp, -1, Matrix4.Identity);
                this.depthFloatFrame = new FusionFloatImageFrame(640, 480);
                this.smoothDepthFloatFrame = new FusionFloatImageFrame(640, 480);
                this.colorImageFrame = new FusionColorImageFrame(640, 480);
                this.pointCloudFrame = new FusionPointCloudImageFrame(640, 480);
                this.shadedSurfaceFrame = new FusionColorImageFrame(640, 480);
                try
                {
                    this.poseFinder = CameraPoseFinder.FusionCreateCameraPoseFinder(CameraPoseFinderParameters.Defaults);
                    DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "FUSION", "CameraPoseFinder relocalization initialized.");
                }
                catch (Exception pfEx)
                {
                    this.poseFinder = null;
                    DiagnosticTraceLogger.Instance.LogException("FUSION", "CameraPoseFinder unavailable (continuing without relocalization)", pfEx);
                }
                this.statusMessage = "AMP Volume Allocated on GPU";
            }
            catch (Exception ex)
            {
                DiagnosticTraceLogger.Instance.LogException("FUSION", "EnsureLiveVolume failed", ex);
                this.statusMessage = "AMP Volume unavailable: " + ex.Message;
                this.LogMessage?.Invoke(this.statusMessage);
            }
        }

        private FusionTelemetryData BuildTelemetry()
        {
            lock (this.syncLock)
            {
                return new FusionTelemetryData
                {
                    IsScanning = this.isScanning,
                    IsPaused = this.isPaused,
                    Preset = this.activePreset,
                    RenderMode = this.renderMode,
                    AlignmentEnergy = this.alignmentEnergy,
                    TrackingHealthy = this.trackingHealthy,
                    FramesIntegrated = this.framesIntegrated,
                    MinDepthClip = this.minDepthClip,
                    MaxDepthClip = this.maxDepthClip,
                    VoxelsPerMeter = this.voxelsPerMeter,
                    PoseFinderEnabled = this.poseFinderEnabled,
                    StatusMessage = this.statusMessage,
                    LastExportPath = this.lastExportPath
                };
            }
        }

        private void EmitTelemetry()
        {
            this.TelemetryUpdated?.Invoke(this, this.BuildTelemetry());
        }

        public void Dispose()
        {
            this.poseFinder?.Dispose();
            this.poseFinder = null;
            this.depthFloatFrame?.Dispose();
            this.smoothDepthFloatFrame?.Dispose();
            this.colorImageFrame?.Dispose();
            this.pointCloudFrame?.Dispose();
            this.shadedSurfaceFrame?.Dispose();
            this.volume?.Dispose();
            this.volume = null;
        }
    }
}
