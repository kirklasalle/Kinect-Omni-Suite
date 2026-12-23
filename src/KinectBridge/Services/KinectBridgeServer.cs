using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KinectBridge.Models;
using KinectCore.Models;
using KinectCore.Services;

namespace KinectBridge.Services
{
    /// <summary>
    /// Layer 4A (Data Plane: WebSockets, 16 kHz PCM, OBS Browser Source, OSC/UDP) +
    /// Layer 4B (Control &amp; Agent Plane: Local REST/OpenAPI + MCP Streamable HTTP /mcp).
    /// Binds to 127.0.0.1 by default (zero UAC prompt).
    /// </summary>
    public sealed class KinectBridgeServer : IDisposable
    {
        private readonly object syncLock = new object();
        private readonly KinectEngine engine;
        private readonly McpProtocolHandler mcpHandler;
        private readonly OscMocapStreamer oscStreamer = new OscMocapStreamer();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        private readonly List<WebSocket> telemetryClients = new List<WebSocket>();
        private readonly List<WebSocket> pcmClients = new List<WebSocket>();
        private readonly List<BridgeAuditEntry> auditLog = new List<BridgeAuditEntry>();
        private readonly List<SpeechRecognitionEvent> recentSpeech = new List<SpeechRecognitionEvent>();

        private HttpListener listener;
        private CancellationTokenSource cts;
        private Timer broadcastTimer;
        private BridgeConfig config = new BridgeConfig();

        private VideoFrameBuffer latestColorFrame;
        private DepthFrameBuffer latestDepthFrame;
        private MatteFrameData latestMatteFrame;
        private BodyFrameData latestBodyFrame;
        private AudioTelemetryData latestAudioTelemetry;
        private AppliedModesSnapshot latestAppliedModes;

        private long totalRequests;
        private long deniedRequests;
        private DateTime lastAgentActivityUtc = DateTime.MinValue;
        private string statusMessage = "Bridge Offline";
        private readonly string companionsRoot;
        private readonly string exportsDirectory;

        public event EventHandler<BridgeAuditEntry> AuditEntryAdded;
        public event EventHandler<BridgeStatusSnapshot> StatusChanged;

        public KinectBridgeServer(KinectEngine engine, string companionsRoot = null, string exportsDirectory = null)
        {
            this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
            this.companionsRoot = companionsRoot ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "companions");
            this.exportsDirectory = exportsDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Exports");
            this.mcpHandler = new McpProtocolHandler(this);

            this.engine.ColorFrameReady += (s, f) => { lock (this.syncLock) { this.latestColorFrame = f; } };
            this.engine.DepthFrameReady += (s, f) => { lock (this.syncLock) { this.latestDepthFrame = f; } };
            this.engine.BackgroundRemoval.MatteFrameReady += (s, f) => { lock (this.syncLock) { this.latestMatteFrame = f; } };
            this.engine.BodyKinetics.BodyFrameReady += (s, b) =>
            {
                lock (this.syncLock) { this.latestBodyFrame = b; }
                if (this.config.OscEnabled) this.oscStreamer.SendBodyFrame(b);
            };
            this.engine.AudioSpeech.TelemetryUpdated += (s, a) =>
            {
                lock (this.syncLock) { this.latestAudioTelemetry = a; }
                if (this.config.OscEnabled) this.oscStreamer.SendAudioTelemetry(a);
            };
            this.engine.AudioSpeech.SpeechRecognized += (s, e) =>
            {
                lock (this.syncLock)
                {
                    this.recentSpeech.Insert(0, e);
                    if (this.recentSpeech.Count > 25) this.recentSpeech.RemoveAt(this.recentSpeech.Count - 1);
                }
            };
            this.engine.AppliedModes.SnapshotUpdated += (s, snap) =>
            {
                lock (this.syncLock) { this.latestAppliedModes = snap; }
                if (this.config.OscEnabled && snap != null && snap.ActiveMode == AppliedModeKind.InteractiveArt)
                {
                    this.oscStreamer.SendInteractiveArt(snap.Art);
                }
            };
        }

        public KinectEngine Engine => this.engine;

        public BridgeConfig Config
        {
            get { lock (this.syncLock) { return this.config.Clone(); } }
        }

        public bool IsRunning => this.listener != null && this.listener.IsListening;

        public void UpdateConfig(BridgeConfig newConfig)
        {
            if (newConfig == null) return;
            lock (this.syncLock)
            {
                this.config = newConfig.Clone();
            }

            if (newConfig.OscEnabled)
            {
                this.oscStreamer.Configure(newConfig.OscTargetHost, newConfig.OscTargetPort);
            }
            else
            {
                this.oscStreamer.Stop();
            }

            this.EmitStatus();
        }

        public bool Start(BridgeConfig cfg = null)
        {
            if (cfg != null) this.UpdateConfig(cfg);
            if (this.IsRunning) return true;

            BridgeConfig active = this.Config;
            string prefix = active.AllowLanAccess
                ? string.Format("http://+:{0}/", active.Port)
                : string.Format("http://127.0.0.1:{0}/", active.Port);

            try
            {
                this.listener = new HttpListener();
                this.listener.Prefixes.Add(prefix);
                this.listener.Start();
            }
            catch (HttpListenerException)
            {
                if (active.AllowLanAccess)
                {
                    // Fallback gracefully to localhost without UAC elevation.
                    this.listener = new HttpListener();
                    prefix = string.Format("http://127.0.0.1:{0}/", active.Port);
                    this.listener.Prefixes.Add(prefix);
                    this.listener.Start();
                    this.RecordAudit("system", "HTTP", "Bind", true, "LAN bind requires urlacl; fell back to 127.0.0.1");
                }
                else
                {
                    this.statusMessage = "Failed to bind " + prefix;
                    this.EmitStatus();
                    return false;
                }
            }

            this.cts = new CancellationTokenSource();
            this.engine.KeepBodyPipelineActive = true;
            this.engine.KeepMattePipelineActive = true;
            this.statusMessage = "ONLINE — " + prefix;
            this.RecordAudit("system", "HTTP", "Start", true, "Listening on " + prefix);
            DiagnosticTraceLogger.Instance.WriteStateTransition("BRIDGE", "OFFLINE", "ONLINE", prefix);

            Task.Run(() => this.AcceptLoopAsync(this.cts.Token));
            this.broadcastTimer = new Timer(this.OnBroadcastTick, null, 100, 66); // ~15 Hz WS push
            this.EmitStatus();
            return true;
        }

        public void Stop()
        {
            if (this.broadcastTimer != null)
            {
                this.broadcastTimer.Dispose();
                this.broadcastTimer = null;
            }

            if (this.cts != null)
            {
                this.cts.Cancel();
                this.cts.Dispose();
                this.cts = null;
            }

            if (this.listener != null)
            {
                try { this.listener.Stop(); this.listener.Close(); } catch { }
                this.listener = null;
            }

            lock (this.syncLock)
            {
                this.telemetryClients.Clear();
                this.pcmClients.Clear();
            }

            this.engine.KeepBodyPipelineActive = false;
            this.engine.KeepMattePipelineActive = false;
            this.oscStreamer.Stop();
            this.statusMessage = "Bridge Offline";
            DiagnosticTraceLogger.Instance.WriteStateTransition("BRIDGE", "ONLINE", "OFFLINE");
            this.EmitStatus();
        }

        public BridgeStatusSnapshot BuildStatusSnapshot()
        {
            BridgeConfig c = this.Config;
            string host = c.AllowLanAccess ? "localhost" : "127.0.0.1";
            string baseUrl = string.Format("http://{0}:{1}", host, c.Port);
            string wsBase = string.Format("ws://{0}:{1}", host, c.Port);
            int wsCount;
            lock (this.syncLock) { wsCount = this.telemetryClients.Count + this.pcmClients.Count; }

            return new BridgeStatusSnapshot
            {
                IsRunning = this.IsRunning,
                BaseUrl = baseUrl,
                WebSocketTelemetryUrl = wsBase + "/ws/telemetry",
                WebSocketAudioPcmUrl = wsBase + "/ws/audio-pcm",
                McpUrl = baseUrl + "/mcp",
                OpenApiUrl = baseUrl + "/api/v1/openapi.json",
                ObsMatteUrl = baseUrl + "/obs/matte?stream=matte",
                ObsIrUrl = baseUrl + "/obs/ir?stream=ir",
                OscTarget = string.Format("{0}:{1}", c.OscTargetHost, c.OscTargetPort),
                ConnectedWebSocketClients = wsCount,
                TotalRequests = Interlocked.Read(ref this.totalRequests),
                DeniedRequests = Interlocked.Read(ref this.deniedRequests),
                OscPacketsSent = this.oscStreamer.PacketsSent,
                IsAgentActive = (DateTime.UtcNow - this.lastAgentActivityUtc).TotalSeconds < 3.0,
                StatusMessage = this.statusMessage
            };
        }

        public object BuildStatusPayload()
        {
            return new
            {
                telemetry = this.engine.BuildTelemetrySnapshot(),
                capabilities = this.engine.Capabilities,
                bridge = this.BuildStatusSnapshot()
            };
        }

        public object BuildSpatialSummaryPayload()
        {
            TelemetrySnapshot t = this.engine.BuildTelemetrySnapshot();
            BodyFrameData b;
            AudioTelemetryData a;
            AppliedModesSnapshot am;
            lock (this.syncLock)
            {
                b = this.latestBodyFrame;
                a = this.latestAudioTelemetry;
                am = this.latestAppliedModes ?? this.engine.AppliedModes.BuildSnapshot();
            }

            return new
            {
                activeUsers = t.ActiveUsers,
                primaryUserDistanceMeters = t.PrimaryUserDistanceMeters,
                elevationAngle = t.ElevationAngle,
                pitchDegrees = t.PitchDegrees,
                rollDegrees = t.RollDegrees,
                jointAngles = b != null ? b.JointAngles : null,
                face = b != null ? b.Face : null,
                joints = b != null ? b.Joints.Values.Select(j => new { type = j.JointType.ToString(), state = j.TrackingState.ToString(), x = j.X, y = j.Y, z = j.Z }).ToArray() : null,
                audio = a != null ? new { a.BeamAngleDeg, a.SourceAngleDeg, a.SourceConfidence, a.RmsLevel, a.VadActive, runtime = a.ActiveSpeechRuntime.ToString() } : null,
                appliedModes = am != null ? new
                {
                    activeMode = am.ActiveMode.ToString(),
                    desk = new { am.Desk.IsCalibrated, am.Desk.PostureScore, am.Desk.SlouchAlertActive, am.Desk.TooNearLeaningIn, am.Desk.DistanceMeters },
                    sentry = new { am.Sentry.IsArmed, am.Sentry.TotalAlerts, am.Sentry.MinDepthMeters, am.Sentry.MaxDepthMeters, am.Sentry.MinHeightMeters, activeBlobs = am.Sentry.ActiveBlobs.Count },
                    rehab = new { drill = am.Rehab.SelectedDrill.ToString(), am.Rehab.RepCount, am.Rehab.LeftPeakRomDeg, am.Rehab.RightPeakRomDeg, am.Rehab.SymmetryPercent, am.Rehab.InferredFrameSkipped },
                    art = new { am.Art.ActivePlayerCount, am.Art.MotionEnergy, am.Art.MidiNote, am.Art.MidiNoteName, am.Art.MidiVelocity }
                } : null
            };
        }

        public object GetRecentSpeechPayload()
        {
            lock (this.syncLock)
            {
                return this.recentSpeech.Select(s => new { s.Text, s.CommandTag, s.Confidence, engine = s.Engine.ToString(), s.SoundAngleDeg, timestamp = s.Timestamp.ToString("o") }).ToArray();
            }
        }

        public BridgeAuditEntry[] GetRecentAuditEntries()
        {
            lock (this.syncLock) { return this.auditLog.Take(25).ToArray(); }
        }

        public string[] GetExportedMeshesList()
        {
            if (!Directory.Exists(this.exportsDirectory)) return new string[0];
            return Directory.GetFiles(this.exportsDirectory).Select(Path.GetFileName).ToArray();
        }

        public object ExecuteFusionAction(string action, string format)
        {
            string norm = (action ?? string.Empty).ToLowerInvariant();
            switch (norm)
            {
                case "start":
                    this.engine.Fusion.StartScan(this.engine.IsDemoMode, this.engine.Capabilities.SupportsNearMode || this.engine.IsDemoMode);
                    return new { ok = true, action = "start" };
                case "pause":
                    this.engine.Fusion.TogglePause();
                    return new { ok = true, action = "pause" };
                case "reset":
                    this.engine.Fusion.ResetVolume();
                    return new { ok = true, action = "reset" };
                case "export_mesh":
                    FusionExportFormat fmt = format == "obj" ? FusionExportFormat.Obj
                        : format == "stl" ? FusionExportFormat.StlBinary
                        : FusionExportFormat.PlyColored;
                    string path = this.engine.Fusion.ExportMesh(this.exportsDirectory, fmt);
                    return new { ok = true, path = path };
                default:
                    return new { ok = false, error = "Unknown fusion action: " + action };
            }
        }

        public object ExecuteSentryAction(string action)
        {
            string norm = (action ?? "status").ToLowerInvariant();
            switch (norm)
            {
                case "arm":
                    this.engine.AppliedModes.Sentry.IsArmed = true;
                    return new { ok = true, armed = true, status = this.engine.AppliedModes.Sentry.GetState().StatusMessage };
                case "disarm":
                    this.engine.AppliedModes.Sentry.IsArmed = false;
                    return new { ok = true, armed = false, status = this.engine.AppliedModes.Sentry.GetState().StatusMessage };
                case "list_events":
                    var events = this.engine.AppliedModes.Sentry.GetState().RecentEvents
                        .Select(ev => new { timestamp = ev.Timestamp.ToString("o"), ev.Summary, ev.DepthMeters, ev.AngleDeg, ev.AudioCorroborated, ev.SnapshotPath })
                        .ToArray();
                    return new { ok = true, count = events.Length, events = events };
                case "status":
                    var st = this.engine.AppliedModes.Sentry.GetState();
                    return new { ok = true, st.IsArmed, st.MinDepthMeters, st.MaxDepthMeters, st.MinHeightMeters, st.TotalAlerts, activeBlobs = st.ActiveBlobs.Count, st.StatusMessage };
                default:
                    return new { ok = false, error = "Unknown sentry action: " + action };
            }
        }

        public object ExecuteVoiceSpeak(string text, string voiceOverride = null)
        {
            var voice = this.engine.AudioSpeech.VoiceEngine;
            var cfg = voice.Config;
            if (!string.IsNullOrWhiteSpace(voiceOverride))
            {
                cfg.KokoroVoiceId = voiceOverride;
                voice.UpdateConfig(cfg, pushToDaemon: false);
            }
            voice.SpeakAsync(text);
            return new { ok = true, queued = true, tier = cfg.ActiveTier.ToString(), voice = cfg.KokoroVoiceId };
        }

        public object ExecuteUpscaleAction(string action, Dictionary<string, object> args = null)
        {
            string norm = (action ?? "status").ToLowerInvariant();
            if (norm == "cancel")
            {
                var _ = this.engine.SuperRes.CancelCurrentJobAsync();
                return new { ok = true, action = "cancel_requested" };
            }
            if (norm == "start")
            {
                string inputPath = args != null && args.ContainsKey("input_path") ? Convert.ToString(args["input_path"]) : string.Empty;
                string resStr = args != null && args.ContainsKey("resolution") ? Convert.ToString(args["resolution"]).ToLowerInvariant() : "1080p";
                string frameStr = args != null && args.ContainsKey("framing") ? Convert.ToString(args["framing"]).ToLowerInvariant() : "16x9_crop";
                string tierStr = args != null && args.ContainsKey("tier") ? Convert.ToString(args["tier"]).ToLowerInvariant() : "world_class";
                string kindStr = args != null && args.ContainsKey("frame_kind") ? Convert.ToString(args["frame_kind"]) : "RgbVideo";

                var res = resStr.Contains("720") ? UpscaleTargetResolution.Hd720p
                    : (resStr.Contains("2k") || resStr.Contains("1440")) ? UpscaleTargetResolution.Qhd2K1440p
                    : UpscaleTargetResolution.Fhd1080p;
                var framing = frameStr.Contains("4x3") ? UpscaleFramingMode.Preserve4x3
                    : frameStr.Contains("pillar") ? UpscaleFramingMode.Pillarbox16x9
                    : UpscaleFramingMode.SmartCrop16x9;
                var tier = tierStr.Contains("real") ? UpscaleQualityTier.Tier1_RealtimeShaderRcas
                    : tierStr.Contains("fast") ? UpscaleQualityTier.Tier2_FastNeuralDirectMl
                    : UpscaleQualityTier.Tier3_WorldClassTemporalMaster;
                UpscaleFrameKind kind;
                if (!Enum.TryParse(kindStr, true, out kind)) kind = UpscaleFrameKind.RgbVideo;

                var req = new UpscaleJobRequest
                {
                    InputPath = inputPath,
                    TargetResolution = res,
                    FramingMode = framing,
                    FrameKind = kind,
                    QualityTier = tier
                };
                var _ = this.engine.SuperRes.StartJobAsync(req);
                return new { ok = true, queued = true, resolution = res.ToString(), framing = framing.ToString(), tier = tier.ToString() };
            }

            return new
            {
                ok = true,
                daemon = this.engine.SuperRes.GetDaemonStatus(),
                job = this.engine.SuperRes.GetJobStatus(),
                recorder = this.engine.SuperRes.GetRecordingStatus()
            };
        }

        public object ExecuteCameraInspectAction(string action, string deviceId = "")
        {
            string norm = (action ?? "list").ToLowerInvariant();
            if (norm == "select")
            {
                bool ok = this.engine.SelectCameraDevice(deviceId);
                return new { ok = ok, activeDeviceId = this.engine.ActiveDeviceId };
            }
            if (norm == "inspect_active")
            {
                var active = this.engine.ActiveDeviceProfile;
                return new { ok = active != null, device = active };
            }
            var report = this.engine.RefreshCameraDevices();
            return new { ok = true, report = report };
        }

        public string CaptureStreamPngBase64(string stream, out string error)
        {
            byte[] png = this.EncodeStreamPngBytes(stream, out error);
            return png != null ? Convert.ToBase64String(png) : null;
        }

        private byte[] EncodeStreamPngBytes(string stream, out string error, string upscalePreset = null)
        {
            error = null;
            int w = 0, h = 0;
            byte[] bgra = null;
            string s = (stream ?? "rgb").ToLowerInvariant();

            lock (this.syncLock)
            {
                if (s == "depth" && this.latestDepthFrame != null)
                {
                    w = this.latestDepthFrame.Width;
                    h = this.latestDepthFrame.Height;
                    bgra = (byte[])this.latestDepthFrame.Bgra32Pixels.Clone();
                }
                else if (s == "matte" && this.latestMatteFrame != null)
                {
                    w = this.latestMatteFrame.Width;
                    h = this.latestMatteFrame.Height;
                    bgra = (byte[])this.latestMatteFrame.Bgra32Pixels.Clone();
                }
                else if (this.latestColorFrame != null)
                {
                    w = this.latestColorFrame.Width;
                    h = this.latestColorFrame.Height;
                    bgra = (byte[])this.latestColorFrame.Bgra32Pixels.Clone();
                }
            }

            if (bgra == null || w == 0 || h == 0)
            {
                error = "No active frame for stream: " + s;
                return null;
            }

            if (!string.IsNullOrWhiteSpace(upscalePreset))
            {
                string up = upscalePreset.ToLowerInvariant();
                UpscaleTargetResolution res = up.Contains("720") ? UpscaleTargetResolution.Hd720p
                    : (up.Contains("2k") || up.Contains("1440")) ? UpscaleTargetResolution.Qhd2K1440p
                    : UpscaleTargetResolution.Fhd1080p;
                int dstW, dstH;
                UpscaleGeometry.ComputeOutputDimensions(res, UpscaleFramingMode.Preserve4x3, out dstW, out dstH);
                bgra = SuperResolutionService.UpscaleBgra32Realtime(bgra, w, h, dstW, dstH, UpscaleFramingMode.Preserve4x3, 0.35);
                w = dstW;
                h = dstH;
            }

            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream())
            {
                enc.Save(ms);
                return ms.ToArray();
            }
        }

        public void RecordAudit(string caller, string protocol, string action, bool allowed, string detail)
        {
            if (allowed) Interlocked.Increment(ref this.totalRequests);
            else Interlocked.Increment(ref this.deniedRequests);

            if (protocol == "MCP" || protocol == "REST")
            {
                this.lastAgentActivityUtc = DateTime.UtcNow;
            }

            var entry = new BridgeAuditEntry
            {
                Timestamp = DateTime.Now,
                Caller = caller ?? "local",
                Protocol = protocol,
                Action = action,
                Allowed = allowed,
                Detail = detail
            };

            lock (this.syncLock)
            {
                this.auditLog.Insert(0, entry);
                if (this.auditLog.Count > 100) this.auditLog.RemoveAt(this.auditLog.Count - 1);
            }

            this.AuditEntryAdded?.Invoke(this, entry);
            this.EmitStatus();
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && this.listener != null && this.listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await this.listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                var _ = Task.Run(() => this.HandleContextAsync(ctx));
            }
        }

        private async Task HandleContextAsync(HttpListenerContext ctx)
        {
            HttpListenerRequest req = ctx.Request;
            HttpListenerResponse res = ctx.Response;
            string path = (req.Url.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            if (path.Length == 0) path = "/";
            string caller = req.RemoteEndPoint != null ? req.RemoteEndPoint.ToString() : "local";

            res.AddHeader("Access-Control-Allow-Origin", "*");
            res.AddHeader("Access-Control-Allow-Headers", "Authorization, Content-Type");
            res.AddHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");

            if (req.HttpMethod == "OPTIONS")
            {
                res.StatusCode = 204;
                res.Close();
                return;
            }

            try
            {
                // Bearer token gate for API, MCP, and WS when configured.
                if (path.StartsWith("/api/") || path == "/mcp" || path.StartsWith("/ws/"))
                {
                    string expected = this.Config.BearerToken;
                    if (!string.IsNullOrEmpty(expected))
                    {
                        string auth = req.Headers["Authorization"] ?? string.Empty;
                        if (!string.Equals(auth, "Bearer " + expected, StringComparison.Ordinal))
                        {
                            this.RecordAudit(caller, path == "/mcp" ? "MCP" : "REST", path, false, "Invalid/missing Bearer token");
                            await WriteJsonAsync(res, 401, this.json.Serialize(new { error = "Unauthorized" }));
                            return;
                        }
                    }
                }

                // WebSocket upgrades (Layer 4A Data Plane)
                if (req.IsWebSocketRequest && (path == "/ws/telemetry" || path == "/ws/audio-pcm"))
                {
                    var wsCtx = await ctx.AcceptWebSocketAsync(null);
                    WebSocket ws = wsCtx.WebSocket;
                    lock (this.syncLock)
                    {
                        if (path == "/ws/telemetry") this.telemetryClients.Add(ws);
                        else this.pcmClients.Add(ws);
                    }
                    this.RecordAudit(caller, "WS", path, true, "WebSocket connected");
                    this.EmitStatus();
                    await KeepWebSocketAliveAsync(ws);
                    lock (this.syncLock)
                    {
                        this.telemetryClients.Remove(ws);
                        this.pcmClients.Remove(ws);
                    }
                    this.EmitStatus();
                    return;
                }

                // Static companion pages
                if (path == "/" || path == "/index.html")
                {
                    await this.ServeHtmlFileAsync(res, Path.Combine(this.companionsRoot, "web-dashboard", "index.html"), "<h1>Kinect Omni-Suite Web Dashboard</h1><p>Companion file missing.</p>");
                    return;
                }
                if (path == "/obs/matte" || path == "/obs/ir")
                {
                    await this.ServeHtmlFileAsync(res, Path.Combine(this.companionsRoot, "obs-overlay", "matte.html"), "<h1>OBS Overlay</h1>");
                    return;
                }

                // On-demand PNG frame stream (for dashboard & OBS Browser Source; supports ?upscale=720p|1080p|2k)
                if (path == "/stream/frame.png")
                {
                    string stream = req.QueryString["source"] ?? "rgb";
                    string upscale = req.QueryString["upscale"];
                    byte[] png = this.EncodeStreamPngBytes(stream, out string err, upscale);
                    if (png == null)
                    {
                        await WriteJsonAsync(res, 404, this.json.Serialize(new { error = err }));
                        return;
                    }
                    res.ContentType = "image/png";
                    res.StatusCode = 200;
                    res.ContentLength64 = png.Length;
                    await res.OutputStream.WriteAsync(png, 0, png.Length);
                    res.Close();
                    return;
                }

                // MCP Streamable HTTP endpoint (Layer 4B)
                if (path == "/mcp" && req.HttpMethod == "POST")
                {
                    using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
                    {
                        string body = await sr.ReadToEndAsync();
                        string reply = this.mcpHandler.HandleJsonRpc(body, caller);
                        if (string.IsNullOrEmpty(reply))
                        {
                            res.StatusCode = 202;
                            res.Close();
                        }
                        else
                        {
                            await WriteJsonAsync(res, 200, reply);
                        }
                    }
                    return;
                }

                // REST / OpenAPI endpoints (Layer 4B)
                if (path == "/api/v1/openapi.json")
                {
                    await WriteJsonAsync(res, 200, BuildOpenApiJson(this.Config.Port));
                    return;
                }
                if (path == "/api/v1/status")
                {
                    if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    this.RecordAudit(caller, "REST", path, true, "GET status");
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.BuildStatusPayload()));
                    return;
                }
                if (path == "/api/v1/spatial-summary")
                {
                    if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    this.RecordAudit(caller, "REST", path, true, "GET spatial-summary");
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.BuildSpatialSummaryPayload()));
                    return;
                }
                if (path == "/api/v1/measure")
                {
                    if (!this.Config.AllowTelemetryRead) { await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    int x = int.TryParse(req.QueryString["x"], out int tx) ? tx : 320;
                    int y = int.TryParse(req.QueryString["y"], out int ty) ? ty : 240;
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.engine.MeasureDepthPoint(x, y)));
                    return;
                }
                if (path == "/api/v1/capture")
                {
                    if (!this.Config.AllowCameraCaptures) { this.RecordAudit(caller, "REST", path, false, "Camera scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Camera capture scope disabled\"}"); return; }
                    string stream = req.QueryString["stream"] ?? "rgb";
                    byte[] png = this.EncodeStreamPngBytes(stream, out string err);
                    if (png == null) { await WriteJsonAsync(res, 404, this.json.Serialize(new { error = err })); return; }
                    this.RecordAudit(caller, "REST", path, true, "Captured " + stream);
                    res.ContentType = "image/png";
                    res.StatusCode = 200;
                    res.ContentLength64 = png.Length;
                    await res.OutputStream.WriteAsync(png, 0, png.Length);
                    res.Close();
                    return;
                }
                if (path == "/api/v1/speech/recent")
                {
                    if (!this.Config.AllowAudioTranscripts) { this.RecordAudit(caller, "REST", path, false, "Audio scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Audio scope disabled\"}"); return; }
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.GetRecentSpeechPayload()));
                    return;
                }
                if (path == "/api/v1/speech/ingest" && req.HttpMethod == "POST")
                {
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    string text = d != null && d.ContainsKey("text") ? Convert.ToString(d["text"]) : string.Empty;
                    double conf = d != null && d.ContainsKey("confidence") ? Convert.ToDouble(d["confidence"]) : 0.95;
                    string eng = d != null && d.ContainsKey("engine") ? Convert.ToString(d["engine"]) : "Parakeet TDT 0.6B v3";
                    double? angle = d != null && d.ContainsKey("sound_angle_deg") ? (double?)Convert.ToDouble(d["sound_angle_deg"]) : null;
                    var evt = this.engine.AudioSpeech.InjectExternalTranscript(text, conf, eng, angle);
                    this.RecordAudit(caller, "REST", path, true, "Ingested: " + text);
                    await WriteJsonAsync(res, 200, this.json.Serialize(new { ok = evt != null, text = text, engine = eng }));
                    return;
                }
                if (path == "/api/v1/voice/status" && req.HttpMethod == "GET")
                {
                    var vst = this.engine.AudioSpeech.VoiceEngine.GetStatus();
                    await WriteJsonAsync(res, 200, this.json.Serialize(new
                    {
                        activeTier = vst.ActiveTier.ToString(),
                        vst.DaemonConnected,
                        vst.KokoroReady,
                        vst.ParakeetReady,
                        vst.AsrBackendLabel,
                        vst.TtsBackendLabel,
                        vst.LlmBackendLabel,
                        vst.IsSpeaking,
                        vst.LastLatencyMs,
                        vst.LastUtterance,
                        vst.LastReply,
                        vst.UsingFallbackSapi,
                        vst.StatusMessage
                    }));
                    return;
                }
                if (path == "/api/v1/voice/config" && req.HttpMethod == "POST")
                {
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    var vcfg = this.engine.AudioSpeech.VoiceEngine.Config;
                    if (d != null)
                    {
                        if (d.ContainsKey("tier"))
                        {
                            HollywoodVoiceTier t;
                            if (Enum.TryParse(Convert.ToString(d["tier"]), true, out t)) vcfg.ActiveTier = t;
                        }
                        if (d.ContainsKey("voice")) vcfg.KokoroVoiceId = Convert.ToString(d["voice"]);
                        if (d.ContainsKey("speed")) vcfg.SpeechSpeed = Convert.ToDouble(d["speed"]);
                        if (d.ContainsKey("enable_ollama")) vcfg.EnableOllamaChat = Convert.ToBoolean(d["enable_ollama"]);
                        if (d.ContainsKey("ollama_model")) vcfg.OllamaModel = Convert.ToString(d["ollama_model"]);
                    }
                    this.engine.AudioSpeech.VoiceEngine.UpdateConfig(vcfg, pushToDaemon: true);
                    this.RecordAudit(caller, "REST", path, true, "Voice tier -> " + vcfg.ActiveTier);
                    await WriteJsonAsync(res, 200, this.json.Serialize(new { ok = true, tier = vcfg.ActiveTier.ToString(), voice = vcfg.KokoroVoiceId, speed = vcfg.SpeechSpeed }));
                    return;
                }
                if (path == "/api/v1/voice/speak" && req.HttpMethod == "POST")
                {
                    bool isLoopback = req.RemoteEndPoint != null && IPAddress.IsLoopback(req.RemoteEndPoint.Address);
                    if (!isLoopback && !this.Config.AllowAudioTranscripts)
                    {
                        this.RecordAudit(caller, "REST", path, false, "Audio scope OFF");
                        await WriteJsonAsync(res, 403, "{\"error\":\"Audio scope disabled\"}");
                        return;
                    }
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    string text = d != null && d.ContainsKey("text") ? Convert.ToString(d["text"]) : string.Empty;
                    string voice = d != null && d.ContainsKey("voice") ? Convert.ToString(d["voice"]) : null;
                    this.RecordAudit(caller, "REST", path, true, "Speak queued (" + text.Length + " chars)");
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteVoiceSpeak(text, voice)));
                    return;
                }
                if (path == "/api/v1/exports")
                {
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.GetExportedMeshesList()));
                    return;
                }
                if (path == "/api/v1/profile" && req.HttpMethod == "POST")
                {
                    if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    string pStr = d != null && d.ContainsKey("profile") ? Convert.ToString(d["profile"]) : "desk";
                    var p = pStr.ToLowerInvariant().Contains("room") ? PhysicalSetupProfile.FullRoom
                        : pStr.ToLowerInvariant().Contains("scan") ? PhysicalSetupProfile.Handheld3DScan
                        : PhysicalSetupProfile.Desk;
                    this.engine.ApplyProfile(p);
                    this.RecordAudit(caller, "REST", path, true, "Profile -> " + p);
                    await WriteJsonAsync(res, 200, this.json.Serialize(new { ok = true, profile = p.ToString() }));
                    return;
                }
                if (path == "/api/v1/tilt" && req.HttpMethod == "POST")
                {
                    if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    int angle = d != null && d.ContainsKey("angle_deg") ? Convert.ToInt32(d["angle_deg"]) : 0;
                    this.engine.RequestTiltAngle(angle);
                    this.RecordAudit(caller, "REST", path, true, "Tilt -> " + angle);
                    await WriteJsonAsync(res, 200, this.json.Serialize(new { ok = true, requestedAngle = angle }));
                    return;
                }

                if (path == "/api/v1/sentry")
                {
                    if (req.HttpMethod == "GET")
                    {
                        if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                        this.RecordAudit(caller, "REST", path, true, "GET sentry");
                        await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteSentryAction("status")));
                        return;
                    }
                    if (req.HttpMethod == "POST")
                    {
                        if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                        string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                        var d = this.json.Deserialize<Dictionary<string, object>>(body);
                        string act = d != null && d.ContainsKey("action") ? Convert.ToString(d["action"]) : "status";
                        this.RecordAudit(caller, "REST", path, true, "POST sentry -> " + act);
                        await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteSentryAction(act)));
                        return;
                    }
                }

                if (path == "/api/v1/upscale/status" && req.HttpMethod == "GET")
                {
                    if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteUpscaleAction("status")));
                    return;
                }
                if (path == "/api/v1/upscale/start" && req.HttpMethod == "POST")
                {
                    if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    this.RecordAudit(caller, "REST", path, true, "Upscale start");
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteUpscaleAction("start", d)));
                    return;
                }
                if (path == "/api/v1/upscale/cancel" && req.HttpMethod == "POST")
                {
                    if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                    this.RecordAudit(caller, "REST", path, true, "Upscale cancel");
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteUpscaleAction("cancel")));
                    return;
                }
                if (path == "/api/v1/devices" && req.HttpMethod == "GET")
                {
                    if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteCameraInspectAction("list")));
                    return;
                }
                if (path == "/api/v1/logs" && req.HttpMethod == "GET")
                {
                    if (!this.Config.AllowTelemetryRead) { this.RecordAudit(caller, "REST", path, false, "Telemetry scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Permission denied\"}"); return; }
                    await WriteJsonAsync(res, 200, this.json.Serialize(new
                    {
                        logFilePath = DiagnosticTraceLogger.Instance.LatestLogPath,
                        lines = DiagnosticTraceLogger.Instance.GetRecentLines(200)
                    }));
                    return;
                }
                if (path == "/api/v1/devices/select" && req.HttpMethod == "POST")
                {
                    if (!this.Config.AllowHardwareControl) { this.RecordAudit(caller, "REST", path, false, "Hardware scope OFF"); await WriteJsonAsync(res, 403, "{\"error\":\"Hardware control scope disabled\"}"); return; }
                    string body = new StreamReader(req.InputStream, Encoding.UTF8).ReadToEnd();
                    var d = this.json.Deserialize<Dictionary<string, object>>(body);
                    string devId = d != null && d.ContainsKey("device_id") ? Convert.ToString(d["device_id"]) : string.Empty;
                    this.RecordAudit(caller, "REST", path, true, "Select device -> " + devId);
                    await WriteJsonAsync(res, 200, this.json.Serialize(this.ExecuteCameraInspectAction("select", devId)));
                    return;
                }

                await WriteJsonAsync(res, 404, this.json.Serialize(new { error = "Not found", path = path }));
            }
            catch (Exception ex)
            {
                try { await WriteJsonAsync(res, 500, this.json.Serialize(new { error = ex.Message })); } catch { }
            }
        }

        private void OnBroadcastTick(object state)
        {
            List<WebSocket> tClients;
            List<WebSocket> pClients;
            lock (this.syncLock)
            {
                if (this.telemetryClients.Count == 0 && this.pcmClients.Count == 0) return;
                tClients = new List<WebSocket>(this.telemetryClients);
                pClients = new List<WebSocket>(this.pcmClients);
            }

            if (tClients.Count > 0)
            {
                byte[] payload = Encoding.UTF8.GetBytes(this.json.Serialize(this.BuildSpatialSummaryPayload()));
                foreach (var ws in tClients)
                {
                    if (ws.State == WebSocketState.Open)
                    {
                        var _ = ws.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, CancellationToken.None);
                    }
                }
            }

            if (pClients.Count > 0)
            {
                byte[] pcm = new byte[2048];
                int read = this.engine.AudioSpeech.ReadBufferedPcm(pcm, pcm.Length);
                if (read > 0)
                {
                    foreach (var ws in pClients)
                    {
                        if (ws.State == WebSocketState.Open)
                        {
                            var _ = ws.SendAsync(new ArraySegment<byte>(pcm, 0, read), WebSocketMessageType.Binary, true, CancellationToken.None);
                        }
                    }
                }
            }
        }

        private async Task ServeHtmlFileAsync(HttpListenerResponse res, string path, string fallbackHtml)
        {
            string html = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : fallbackHtml;
            byte[] bytes = Encoding.UTF8.GetBytes(html);
            res.ContentType = "text/html; charset=utf-8";
            res.StatusCode = 200;
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            res.Close();
        }

        private static async Task KeepWebSocketAliveAsync(WebSocket ws)
        {
            var buf = new byte[512];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                }
            }
            catch { }
        }

        private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, string jsonText)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(jsonText);
            res.ContentType = "application/json; charset=utf-8";
            res.StatusCode = statusCode;
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            res.Close();
        }

        private static string BuildOpenApiJson(int port)
        {
            return @"{""openapi"":""3.0.3"",""info"":{""title"":""Kinect Omni-Suite REST API"",""version"":""1.3.1""},""servers"":[{""url"":""http://127.0.0.1:" + port + @"""}],""paths"":{""/api/v1/status"":{""get"":{""summary"":""Sensor & bridge status""}},""/api/v1/devices"":{""get"":{""summary"":""Audit all connected Kinect, RGB webcam, virtual & audio devices""}},""/api/v1/devices/select"":{""post"":{""summary"":""Hot-swap active camera source""}},""/api/v1/spatial-summary"":{""get"":{""summary"":""Latest 3D skeleton, face, joint angles, audio bearing & appliedModes""}},""/api/v1/measure"":{""get"":{""summary"":""Measure 3D camera coordinates at depth pixel (x,y)""}},""/api/v1/capture"":{""get"":{""summary"":""Capture PNG frame (rgb|depth|ir|matte)""}},""/api/v1/speech/recent"":{""get"":{""summary"":""Recent speech transcripts""}},""/api/v1/speech/ingest"":{""post"":{""summary"":""Ingest transcript from local Parakeet TDT voice daemon""}},""/api/v1/voice/status"":{""get"":{""summary"":""Hollywood Voice Stack status""}},""/api/v1/voice/config"":{""post"":{""summary"":""Hot-swap Hollywood Voice tier, voice, speed & Ollama""}},""/api/v1/voice/speak"":{""post"":{""summary"":""Synthesize & speak text via active voice tier""}},""/api/v1/upscale/status"":{""get"":{""summary"":""Super-Resolution daemon & job status""}},""/api/v1/upscale/start"":{""post"":{""summary"":""Start 720p/1080p/2K mastering job""}},""/api/v1/upscale/cancel"":{""post"":{""summary"":""Cancel active mastering job""}},""/api/v1/exports"":{""get"":{""summary"":""List saved 3D meshes""}},""/api/v1/profile"":{""post"":{""summary"":""Switch profile (desk|full_room|handheld_scan)""}},""/api/v1/tilt"":{""post"":{""summary"":""Request rate-limited tilt (-27..+27 deg)""}},""/api/v1/sentry"":{""get"":{""summary"":""Spatial sentry status""},""post"":{""summary"":""Arm or disarm spatial sentry""}},""/mcp"":{""post"":{""summary"":""MCP Streamable HTTP JSON-RPC 2.0 endpoint (13 tools)""}}}}";
        }

        private void EmitStatus()
        {
            this.StatusChanged?.Invoke(this, this.BuildStatusSnapshot());
        }

        public void Dispose()
        {
            this.Stop();
            this.oscStreamer.Dispose();
        }
    }
}
