using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KinectCore.Models;

namespace KinectCore.Services
{
    /// <summary>
    /// Layer 1 backend for Workspace 9 (Mastering &amp; Real-Time Scaler Studio):
    ///   1. Live 30 FPS PNG frame-sequence recorder (RGB, Active IR, Paired RGB+Depth, RGBA Matte)
    ///   2. Built-in zero-dependency real-time Bilinear + AMD RCAS scaler for live Bridge previews
    ///   3. Async HTTP client for the Python DirectML Super-Resolution daemon (127.0.0.1:8183)
    /// </summary>
    public sealed class SuperResolutionService : IDisposable
    {
        private readonly object lockObj = new object();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        private string daemonBaseUrl = "http://127.0.0.1:8183";
        private SuperResolutionDaemonStatus daemonStatus = new SuperResolutionDaemonStatus();
        private UpscaleJobStatus jobStatus = new UpscaleJobStatus();
        private FrameRecordingStatus recordingStatus = new FrameRecordingStatus();
        private CancellationTokenSource pollCts;
        private bool disposed;

        public event EventHandler<SuperResolutionDaemonStatus> DaemonStatusChanged;
        public event EventHandler<UpscaleJobStatus> JobStatusChanged;
        public event EventHandler<FrameRecordingStatus> RecordingStatusChanged;
        public event Action<string> LogMessage;

        public string DaemonBaseUrl
        {
            get { lock (this.lockObj) { return this.daemonBaseUrl; } }
            set { lock (this.lockObj) { this.daemonBaseUrl = string.IsNullOrWhiteSpace(value) ? "http://127.0.0.1:8183" : value.TrimEnd('/'); } }
        }

        public bool IsRecording
        {
            get { lock (this.lockObj) { return this.recordingStatus.IsRecording; } }
        }

        public SuperResolutionDaemonStatus GetDaemonStatus()
        {
            lock (this.lockObj)
            {
                return new SuperResolutionDaemonStatus
                {
                    DaemonConnected = this.daemonStatus.DaemonConnected,
                    DirectMlGpuAvailable = this.daemonStatus.DirectMlGpuAvailable,
                    ActiveProvider = this.daemonStatus.ActiveProvider,
                    AvailableModels = new List<string>(this.daemonStatus.AvailableModels),
                    StatusMessage = this.daemonStatus.StatusMessage
                };
            }
        }

        public UpscaleJobStatus GetJobStatus()
        {
            lock (this.lockObj)
            {
                return new UpscaleJobStatus
                {
                    JobId = this.jobStatus.JobId,
                    State = this.jobStatus.State,
                    ProgressPercent = this.jobStatus.ProgressPercent,
                    CurrentFrame = this.jobStatus.CurrentFrame,
                    TotalFrames = this.jobStatus.TotalFrames,
                    FramesPerSecond = this.jobStatus.FramesPerSecond,
                    EtaSeconds = this.jobStatus.EtaSeconds,
                    OutputPath = this.jobStatus.OutputPath,
                    BackendUsed = this.jobStatus.BackendUsed,
                    Message = this.jobStatus.Message
                };
            }
        }

        public FrameRecordingStatus GetRecordingStatus()
        {
            lock (this.lockObj)
            {
                return new FrameRecordingStatus
                {
                    IsRecording = this.recordingStatus.IsRecording,
                    FramesCaptured = this.recordingStatus.FramesCaptured,
                    OutputFolder = this.recordingStatus.OutputFolder,
                    CaptureKind = this.recordingStatus.CaptureKind,
                    StatusMessage = this.recordingStatus.StatusMessage
                };
            }
        }

        public string StartRecording(string baseRecordingsDir, UpscaleFrameKind captureKind)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string folder = Path.Combine(baseRecordingsDir, "Capture_" + stamp);
            Directory.CreateDirectory(folder);

            lock (this.lockObj)
            {
                this.recordingStatus = new FrameRecordingStatus
                {
                    IsRecording = true,
                    FramesCaptured = 0,
                    OutputFolder = folder,
                    CaptureKind = captureKind,
                    StatusMessage = "Recording " + captureKind + " → " + Path.GetFileName(folder)
                };
            }
            this.LogMessage?.Invoke("Frame recorder started: " + folder);
            this.EmitRecording();
            return folder;
        }

        public FrameRecordingStatus StopRecording()
        {
            FrameRecordingStatus snap;
            lock (this.lockObj)
            {
                this.recordingStatus.IsRecording = false;
                this.recordingStatus.StatusMessage = string.Format("Saved {0} frames to {1}", this.recordingStatus.FramesCaptured, Path.GetFileName(this.recordingStatus.OutputFolder));
                snap = this.GetRecordingStatus();
            }
            this.LogMessage?.Invoke(snap.StatusMessage);
            this.EmitRecording();
            return snap;
        }

        public void OnColorFrame(VideoFrameBuffer frame)
        {
            if (frame == null || frame.Bgra32Pixels == null) return;
            string folder;
            int idx;
            lock (this.lockObj)
            {
                if (!this.recordingStatus.IsRecording) return;
                if (this.recordingStatus.CaptureKind != UpscaleFrameKind.RgbVideo &&
                    this.recordingStatus.CaptureKind != UpscaleFrameKind.PngSequence &&
                    this.recordingStatus.CaptureKind != UpscaleFrameKind.ActiveIr &&
                    this.recordingStatus.CaptureKind != UpscaleFrameKind.PairedRgbDepth)
                {
                    return;
                }
                folder = this.recordingStatus.OutputFolder;
                idx = this.recordingStatus.FramesCaptured++;
            }

            try
            {
                string file = Path.Combine(folder, string.Format("frame_{0:000000}.png", idx));
                SaveBgra32Png(frame.Bgra32Pixels, frame.Width, frame.Height, file);
                if (idx % 10 == 0) this.EmitRecording();
            }
            catch { }
        }

        public void OnDepthFrame(DepthFrameBuffer frame)
        {
            if (frame == null || frame.Bgra32Pixels == null) return;
            string folder;
            int idx;
            bool standalone;
            lock (this.lockObj)
            {
                if (!this.recordingStatus.IsRecording) return;
                standalone = this.recordingStatus.CaptureKind == UpscaleFrameKind.DepthEdgePreserving;
                if (!standalone && this.recordingStatus.CaptureKind != UpscaleFrameKind.PairedRgbDepth) return;
                folder = this.recordingStatus.OutputFolder;
                idx = standalone ? this.recordingStatus.FramesCaptured++ : Math.Max(0, this.recordingStatus.FramesCaptured - 1);
            }

            try
            {
                string file = standalone
                    ? Path.Combine(folder, string.Format("frame_{0:000000}.png", idx))
                    : Path.Combine(folder, string.Format("frame_{0:000000}_depth.png", idx));
                SaveBgra32Png(frame.Bgra32Pixels, frame.Width, frame.Height, file);
                if (standalone && idx % 10 == 0) this.EmitRecording();
            }
            catch { }
        }

        public void OnMatteFrame(MatteFrameData frame)
        {
            if (frame == null || frame.Bgra32Pixels == null) return;
            string folder;
            int idx;
            lock (this.lockObj)
            {
                if (!this.recordingStatus.IsRecording || this.recordingStatus.CaptureKind != UpscaleFrameKind.RgbaGreenScreenMatte) return;
                folder = this.recordingStatus.OutputFolder;
                idx = this.recordingStatus.FramesCaptured++;
            }

            try
            {
                string file = Path.Combine(folder, string.Format("frame_{0:000000}.png", idx));
                SaveBgra32Png(frame.Bgra32Pixels, frame.Width, frame.Height, file);
                if (idx % 10 == 0) this.EmitRecording();
            }
            catch { }
        }

        /// <summary>
        /// Zero-dependency real-time BGRA32 upscaler (Bilinear + AMD-style RCAS sharpening)
        /// for live Bridge /stream/frame.png?upscale=720p|1080p|2k previews.
        /// </summary>
        public static byte[] UpscaleBgra32Realtime(
            byte[] srcBgra,
            int srcW,
            int srcH,
            int dstW,
            int dstH,
            UpscaleFramingMode framing,
            double rcasSharpness = 0.35)
        {
            if (srcBgra == null || srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0) return srcBgra;

            // Compute source crop rectangle or letterbox region
            double srcAspect = srcW / (double)srcH;
            double dstAspect = dstW / (double)dstH;
            double cropX = 0, cropY = 0, cropW = srcW, cropH = srcH;
            int outOffsetX = 0, outOffsetY = 0, outDrawW = dstW, outDrawH = dstH;

            if (framing == UpscaleFramingMode.SmartCrop16x9 && dstAspect > srcAspect)
            {
                cropH = srcW / dstAspect;
                cropY = (srcH - cropH) * 0.5;
            }
            else if (framing == UpscaleFramingMode.Pillarbox16x9 && dstAspect > srcAspect)
            {
                outDrawW = (int)Math.Round(dstH * srcAspect);
                outOffsetX = (dstW - outDrawW) / 2;
            }

            byte[] dst = new byte[dstW * dstH * 4];
            if (framing == UpscaleFramingMode.Pillarbox16x9)
            {
                for (int i = 3; i < dst.Length; i += 4) dst[i] = 255;
            }

            double scaleX = cropW / Math.Max(1, outDrawW);
            double scaleY = cropH / Math.Max(1, outDrawH);

            for (int y = 0; y < outDrawH; y++)
            {
                double sy = Math.Max(0, Math.Min(srcH - 1.001, cropY + y * scaleY));
                int y0 = (int)sy;
                int y1 = Math.Min(srcH - 1, y0 + 1);
                double fy = sy - y0;
                int dstRow = (y + outOffsetY) * dstW;

                for (int x = 0; x < outDrawW; x++)
                {
                    double sx = Math.Max(0, Math.Min(srcW - 1.001, cropX + x * scaleX));
                    int x0 = (int)sx;
                    int x1 = Math.Min(srcW - 1, x0 + 1);
                    double fx = sx - x0;

                    int i00 = (y0 * srcW + x0) * 4;
                    int i10 = (y0 * srcW + x1) * 4;
                    int i01 = (y1 * srcW + x0) * 4;
                    int i11 = (y1 * srcW + x1) * 4;

                    double w00 = (1 - fx) * (1 - fy);
                    double w10 = fx * (1 - fy);
                    double w01 = (1 - fx) * fy;
                    double w11 = fx * fy;

                    int di = (dstRow + x + outOffsetX) * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        double val = srcBgra[i00 + c] * w00 + srcBgra[i10 + c] * w10 + srcBgra[i01 + c] * w01 + srcBgra[i11 + c] * w11;
                        dst[di + c] = (byte)Math.Max(0, Math.Min(255, val));
                    }
                }
            }

            if (rcasSharpness > 0.01)
            {
                double k = Math.Max(0.0, Math.Min(1.0, rcasSharpness)) * 0.45;
                byte[] copy = (byte[])dst.Clone();
                for (int y = 1; y < dstH - 1; y++)
                {
                    int row = y * dstW;
                    for (int x = 1; x < dstW - 1; x++)
                    {
                        int i = (row + x) * 4;
                        int n = ((y - 1) * dstW + x) * 4;
                        int s = ((y + 1) * dstW + x) * 4;
                        int l = (row + x - 1) * 4;
                        int r = (row + x + 1) * 4;
                        for (int c = 0; c < 3; c++)
                        {
                            double avg = (copy[n + c] + copy[s + c] + copy[l + c] + copy[r + c]) * 0.25;
                            double sharp = copy[i + c] + (copy[i + c] - avg) * k;
                            dst[i + c] = (byte)Math.Max(0, Math.Min(255, sharp));
                        }
                    }
                }
            }

            return dst;
        }

        public async Task<bool> CheckDaemonHealthAsync()
        {
            string url = this.DaemonBaseUrl + "/health";
            try
            {
                string body = await Task.Run(() =>
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 2500;
                    using (var resp = req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                });

                var d = this.json.Deserialize<Dictionary<string, object>>(body);
                bool ok = d != null && d.ContainsKey("ok") && Convert.ToBoolean(d["ok"]);
                bool dml = d != null && d.ContainsKey("directml_available") && Convert.ToBoolean(d["directml_available"]);
                string prov = d != null && d.ContainsKey("active_provider") ? Convert.ToString(d["active_provider"]) : "CPU";
                var models = new List<string>();
                if (d != null && d.ContainsKey("models") && d["models"] is System.Collections.ArrayList arr)
                {
                    foreach (object m in arr) models.Add(Convert.ToString(m));
                }

                lock (this.lockObj)
                {
                    this.daemonStatus = new SuperResolutionDaemonStatus
                    {
                        DaemonConnected = ok,
                        DirectMlGpuAvailable = dml,
                        ActiveProvider = prov,
                        AvailableModels = models,
                        StatusMessage = ok
                            ? string.Format("ONLINE · {0} · {1} model(s)", prov, models.Count)
                            : "Daemon unhealthy"
                    };
                }
                this.EmitDaemon();
                return ok;
            }
            catch
            {
                lock (this.lockObj)
                {
                    this.daemonStatus = new SuperResolutionDaemonStatus
                    {
                        DaemonConnected = false,
                        DirectMlGpuAvailable = false,
                        ActiveProvider = "offline",
                        AvailableModels = new List<string>(),
                        StatusMessage = "Daemon offline (127.0.0.1:8183) — click LAUNCH DAEMON."
                    };
                }
                this.EmitDaemon();
                return false;
            }
        }

        public async Task<UpscaleJobStatus> StartJobAsync(UpscaleJobRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.InputPath))
            {
                var err = new UpscaleJobStatus { State = "Failed", Message = "Input path is required." };
                this.SetJobStatus(err);
                return err;
            }

            int outW, outH;
            UpscaleGeometry.ComputeOutputDimensions(request.TargetResolution, request.FramingMode, out outW, out outH);

            var payload = new Dictionary<string, object>
            {
                { "input_path", request.InputPath },
                { "output_path", request.OutputPath ?? string.Empty },
                { "target_resolution", request.TargetResolution.ToString() },
                { "framing_mode", request.FramingMode.ToString() },
                { "frame_kind", request.FrameKind.ToString() },
                { "quality_tier", request.QualityTier.ToString() },
                { "model_name", request.ModelName ?? string.Empty },
                { "enable_temporal", request.EnableTemporalOpticalFlow },
                { "temporal_blend", request.TemporalBlendStrength },
                { "rcas_sharpness", request.RcasSharpness },
                { "tile_size", request.TileSize },
                { "target_fps", request.TargetFps },
                { "output_width", outW },
                { "output_height", outH }
            };

            try
            {
                string resp = await this.PostJsonAsync(this.DaemonBaseUrl + "/v1/jobs", this.json.Serialize(payload), 10000);
                var d = this.json.Deserialize<Dictionary<string, object>>(resp);
                var status = ParseJobStatus(d);
                this.SetJobStatus(status);
                this.StartPolling(status.JobId);
                return status;
            }
            catch (Exception ex)
            {
                var err = new UpscaleJobStatus { State = "Failed", Message = "Daemon unreachable: " + ex.Message };
                this.SetJobStatus(err);
                return err;
            }
        }

        public async Task<bool> CancelCurrentJobAsync()
        {
            string jobId;
            lock (this.lockObj) { jobId = this.jobStatus.JobId; }
            if (string.IsNullOrEmpty(jobId)) return false;
            try
            {
                await this.PostJsonAsync(this.DaemonBaseUrl + "/v1/jobs/" + jobId + "/cancel", "{}", 5000);
                return true;
            }
            catch { return false; }
        }

        private void StartPolling(string jobId)
        {
            this.StopPolling();
            if (string.IsNullOrEmpty(jobId)) return;
            this.pollCts = new CancellationTokenSource();
            var token = this.pollCts.Token;

            Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(500, token).ConfigureAwait(false);
                    try
                    {
                        string url = this.DaemonBaseUrl + "/v1/jobs/" + jobId;
                        string body = await Task.Run(() =>
                        {
                            var req = (HttpWebRequest)WebRequest.Create(url);
                            req.Timeout = 3000;
                            using (var resp = req.GetResponse())
                            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            {
                                return sr.ReadToEnd();
                            }
                        });
                        var d = this.json.Deserialize<Dictionary<string, object>>(body);
                        var st = ParseJobStatus(d);
                        this.SetJobStatus(st);
                        if (st.State == "Completed" || st.State == "Failed" || st.State == "Cancelled")
                        {
                            break;
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            }, token);
        }

        private void StopPolling()
        {
            if (this.pollCts != null)
            {
                this.pollCts.Cancel();
                this.pollCts.Dispose();
                this.pollCts = null;
            }
        }

        private void SetJobStatus(UpscaleJobStatus st)
        {
            lock (this.lockObj) { this.jobStatus = st; }
            this.JobStatusChanged?.Invoke(this, st);
        }

        private void EmitDaemon()
        {
            this.DaemonStatusChanged?.Invoke(this, this.GetDaemonStatus());
        }

        private void EmitRecording()
        {
            this.RecordingStatusChanged?.Invoke(this, this.GetRecordingStatus());
        }

        private static UpscaleJobStatus ParseJobStatus(Dictionary<string, object> d)
        {
            if (d == null) return new UpscaleJobStatus { State = "Failed", Message = "Invalid daemon response." };
            return new UpscaleJobStatus
            {
                JobId = d.ContainsKey("job_id") ? Convert.ToString(d["job_id"]) : string.Empty,
                State = d.ContainsKey("state") ? Convert.ToString(d["state"]) : "Unknown",
                ProgressPercent = d.ContainsKey("progress_percent") ? Convert.ToDouble(d["progress_percent"]) : 0,
                CurrentFrame = d.ContainsKey("current_frame") ? Convert.ToInt32(d["current_frame"]) : 0,
                TotalFrames = d.ContainsKey("total_frames") ? Convert.ToInt32(d["total_frames"]) : 0,
                FramesPerSecond = d.ContainsKey("fps") ? Convert.ToDouble(d["fps"]) : 0,
                EtaSeconds = d.ContainsKey("eta_seconds") ? Convert.ToDouble(d["eta_seconds"]) : 0,
                OutputPath = d.ContainsKey("output_path") ? Convert.ToString(d["output_path"]) : string.Empty,
                BackendUsed = d.ContainsKey("backend_used") ? Convert.ToString(d["backend_used"]) : string.Empty,
                Message = d.ContainsKey("message") ? Convert.ToString(d["message"]) : string.Empty
            };
        }

        private async Task<string> PostJsonAsync(string url, string jsonBody, int timeoutMs)
        {
            return await Task.Run(() =>
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = timeoutMs;
                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (var resp = req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            });
        }

        private static void SaveBgra32Png(byte[] bgra, int w, int h, string filePath)
        {
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(filePath)) enc.Save(fs);
        }

        public void Dispose()
        {
            if (this.disposed) return;
            this.disposed = true;
            this.StopPolling();
        }
    }
}
