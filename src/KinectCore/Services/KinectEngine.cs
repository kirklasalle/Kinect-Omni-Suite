using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Layer 1 headless Kinect engine owning sensor lifecycle, hot-plugging, stream arbitration,
    /// capability probing, audio-reset recovery, debounced tilt motor control, Demo Sim mode,
    /// and snapshot capture. Never references WPF UI controls.
    /// </summary>
    public sealed class KinectEngine : IDisposable
    {
        private readonly object stateLock = new object();
        private readonly object hardwareSwitchGate = new object();
        private readonly SyntheticSensorSource syntheticSource;
        private readonly TiltMotorController tiltController;
        private readonly BodyKineticsService bodyKineticsService = new BodyKineticsService();
        private readonly BackgroundRemovalService backgroundRemovalService = new BackgroundRemovalService();
        private readonly AudioBeamAndSpeechService audioSpeechService = new AudioBeamAndSpeechService();
        private readonly AdaptiveInteractionService adaptiveInteractionService = new AdaptiveInteractionService();
        private readonly KinectFusionService fusionService = new KinectFusionService();
        private readonly AppliedModesService appliedModesService = new AppliedModesService();
        private readonly SuperResolutionService superResolutionService = new SuperResolutionService();
        private readonly DirectShowWebcamSource webcamSource = new DirectShowWebcamSource();
        private CameraSystemAuditReport latestDeviceAudit = new CameraSystemAuditReport();
        private string activeDeviceId = string.Empty;
        private CameraDeviceProfile activeDeviceProfile;
        private bool isWebcamMode;
        private bool firstColorLogged;
        private bool firstDepthLogged;
        private bool firstSkeletonLogged;
        private readonly FpsCounter colorFpsCounter = new FpsCounter();
        private readonly FpsCounter depthFpsCounter = new FpsCounter();
        private readonly FpsCounter skeletonFpsCounter = new FpsCounter();
        private int activeWorkspaceIndex = 1;
        private bool keepBodyPipelineActive;
        private bool keepMattePipelineActive;
        private long lastPipelineHeartbeatTicks;
        private Skeleton[] sharedSkeletons;
        private BodyFrameData latestBodyFrame;
        private AudioTelemetryData latestAudioTelemetry;
        private AdaptiveZoneState latestAdaptiveZone = AdaptiveZoneState.MidGesture;

        private KinectSensor liveSensor;
        private bool isDemoMode;
        private bool disposed;
        private bool started;

        private SensorConnectionState connectionState = SensorConnectionState.Disconnected;
        private PhysicalSetupProfile activeProfile = PhysicalSetupProfile.Desk;
        private ColorVisualMode colorMode = ColorVisualMode.Rgb640x480Fps30;
        private DepthResolutionMode depthResolution = DepthResolutionMode.Res640x480Fps30;
        private DepthRenderMode depthRenderMode = DepthRenderMode.Colorized;
        private SkeletonSmoothingPreset smoothingPreset = SkeletonSmoothingPreset.Balanced;

        private bool nearModeEnabled = true;
        private bool seatedModeEnabled = true;
        private bool skeletonEnabled = true;
        private bool irEmitterOff;
        private bool tacticalCyanIrTint = true;

        private SensorCapabilities capabilities = new SensorCapabilities();
        private CameraSettingsState cameraSettings = new CameraSettingsState();

        // Pre-allocated frame buffers (live hardware path)
        private byte[] liveColorRaw;
        private byte[] liveColorBgra;
        private byte[] liveOverlayBgra;
        private DepthImagePixel[] liveDepthRaw;
        private byte[] liveDepthBgra;
        private ColorImagePoint[] liveMappedColorPoints;
        private byte[] demoOverlayBgra;

        // Latest frames for hover ruler & snapshot capture
        private VideoFrameBuffer latestColorFrame;
        private DepthFrameBuffer latestDepthFrame;

        // Health & accelerometer
        private bool irWashoutWarning;
        private bool tooNearWarning;
        private int activeUsers;
        private double primaryUserDistanceMeters;
        private float accelX;
        private float accelY = -1.0f;
        private float accelZ;
        private double pitchDegrees;
        private double rollDegrees;
        private int demoElevationAngle = -10;
        private string statusMessage = "Initializing KinectCore...";
        private Timer accelTimer;

        public event EventHandler<VideoFrameBuffer> ColorFrameReady;
        public event EventHandler<DepthFrameBuffer> DepthFrameReady;
        public event EventHandler<TelemetrySnapshot> TelemetryUpdated;
        public event EventHandler<EngineLogEntry> LogEmitted;
        public event EventHandler<SensorCapabilities> CapabilitiesChanged;
        public event EventHandler<CameraSystemAuditReport> DeviceAuditUpdated;

        /// <summary>
        /// Fired whenever SkeletonStream enabled state toggles on a running sensor (SDK v1.x resets AudioStream).
        /// Phase 2 Audio/Speech pipelines subscribe to auto-rearm seamlessly.
        /// </summary>
        public event EventHandler AudioResetRequired;

        public KinectEngine()
        {
            this.capabilities = CapabilityAndEnvironmentProbe.ProbeEnvironment();
            this.syntheticSource = new SyntheticSensorSource();
            this.syntheticSource.FrameGenerated += this.OnSyntheticFrameGenerated;

            this.tiltController = new TiltMotorController(
                this.ApplyHardwareTiltAngle,
                this.CanMoveTiltMotor,
                msg => this.Log(EngineLogLevel.Warning, "TILT", msg));
            this.tiltController.StateChanged += (s, e) => this.EmitTelemetry();

            this.bodyKineticsService.LogMessage += msg => this.Log(EngineLogLevel.Info, "BODY", msg);
            this.bodyKineticsService.BodyFrameReady += (s, b) => { lock (this.stateLock) { this.latestBodyFrame = b; } };
            this.audioSpeechService.LogMessage += msg => this.Log(EngineLogLevel.Info, "AUDIO", msg);
            this.audioSpeechService.TelemetryUpdated += (s, a) => { lock (this.stateLock) { this.latestAudioTelemetry = a; } };
            this.adaptiveInteractionService.TelemetryUpdated += (s, z) => { lock (this.stateLock) { this.latestAdaptiveZone = z.Zone; } };
            this.fusionService.LogMessage += msg => this.Log(EngineLogLevel.Info, "FUSION", msg);
            this.superResolutionService.LogMessage += msg => this.Log(EngineLogLevel.Info, "UPSCALE", msg);
            this.backgroundRemovalService.MatteFrameReady += (s, m) => this.superResolutionService.OnMatteFrame(m);
            this.appliedModesService.Desk.DiscreteTiltRequested += angle => this.tiltController.RequestAngle(angle);
            this.webcamSource.FrameReady += this.OnWebcamFrameReady;
            this.appliedModesService.Sentry.SnapshotCallback = () =>
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Snapshots", "Sentry");
                SnapshotResult res = this.SaveSnapshot(dir);
                return res.Succeeded ? res.ColorPath ?? res.DepthPath : null;
            };
            this.AudioResetRequired += (s, e) => this.audioSpeechService.HandleAudioResetRequired();
        }

        public BodyKineticsService BodyKinetics => this.bodyKineticsService;
        public BackgroundRemovalService BackgroundRemoval => this.backgroundRemovalService;
        public AudioBeamAndSpeechService AudioSpeech => this.audioSpeechService;
        public HollywoodVoiceEngine Voice => this.audioSpeechService.VoiceEngine;
        public AdaptiveInteractionService AdaptiveInteraction => this.adaptiveInteractionService;
        public KinectFusionService Fusion => this.fusionService;
        public AppliedModesService AppliedModes => this.appliedModesService;
        public SuperResolutionService SuperRes => this.superResolutionService;
        public CameraSystemAuditReport LatestDeviceAudit { get { lock (this.stateLock) { return this.latestDeviceAudit; } } }
        public string ActiveDeviceId { get { lock (this.stateLock) { return this.activeDeviceId; } } }
        public CameraDeviceProfile ActiveDeviceProfile { get { lock (this.stateLock) { return this.activeDeviceProfile; } } }
        public bool IsWebcamMode { get { lock (this.stateLock) { return this.isWebcamMode; } } }
        public int ActiveWorkspaceIndex { get { lock (this.stateLock) { return this.activeWorkspaceIndex; } } }
        public bool KeepBodyPipelineActive
        {
            get { lock (this.stateLock) { return this.keepBodyPipelineActive; } }
            set { lock (this.stateLock) { this.keepBodyPipelineActive = value; } }
        }
        public bool KeepMattePipelineActive
        {
            get { lock (this.stateLock) { return this.keepMattePipelineActive; } }
            set
            {
                lock (this.stateLock) { this.keepMattePipelineActive = value; }
                this.RefreshLiveWorkspaceAttachments();
            }
        }

        public Task<CameraSystemAuditReport> RefreshCameraDevicesAsync()
        {
            return Task.Run(() => this.RefreshCameraDevices());
        }

        public Task SetDemoModeAsync(bool enableDemo)
        {
            return Task.Run(() => this.SetDemoMode(enableDemo));
        }

        public Task<bool> SelectCameraDeviceAsync(string deviceId)
        {
            return Task.Run(() => this.SelectCameraDevice(deviceId));
        }

        public Task ApplyProfileAsync(PhysicalSetupProfile profile)
        {
            return Task.Run(() => this.ApplyProfile(profile));
        }

        public CameraSystemAuditReport RefreshCameraDevices()
        {
            var sw = Stopwatch.StartNew();
            CameraSystemAuditReport report = CameraDeviceInspector.InspectAll(this.ActiveDeviceId);
            lock (this.stateLock)
            {
                this.latestDeviceAudit = report;
                if (!string.IsNullOrEmpty(this.activeDeviceId))
                {
                    this.activeDeviceProfile = report.Devices.Find(d => string.Equals(d.DeviceId, this.activeDeviceId, StringComparison.OrdinalIgnoreCase));
                }
            }
            sw.Stop();
            DiagnosticTraceLogger.Instance.WritePerf("CAMERA", string.Format("InspectAll completed in {0} ms ({1} device(s))", sw.ElapsedMilliseconds, report.Devices.Count));
            this.Log(EngineLogLevel.Info, "CAMERA", report.Summary);
            this.DeviceAuditUpdated?.Invoke(this, report);
            return report;
        }

        public bool SelectCameraDevice(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId)) return false;

            lock (this.hardwareSwitchGate)
            {
                var sw = Stopwatch.StartNew();
                if (string.Equals(deviceId, CameraDeviceInspector.DemoDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    this.webcamSource.Stop();
                    this.audioSpeechService.DetachStandardMicrophone();
                    lock (this.stateLock) { this.isWebcamMode = false; this.activeDeviceId = CameraDeviceInspector.DemoDeviceId; }
                    this.SetDemoModeCore(true);
                    this.RefreshCameraDevices();
                    sw.Stop();
                    DiagnosticTraceLogger.Instance.WritePerf("SENSOR", string.Format("SelectCameraDevice(DEMO) completed in {0} ms", sw.ElapsedMilliseconds));
                    return true;
                }

                if (deviceId.StartsWith("kinect-v1://", StringComparison.OrdinalIgnoreCase))
                {
                    this.webcamSource.Stop();
                    this.audioSpeechService.DetachStandardMicrophone();
                    this.syntheticSource.Stop();
                    lock (this.stateLock) { this.isWebcamMode = false; this.isDemoMode = false; }
                    bool ok = this.TryAttachConnectedLiveSensor();
                    if (ok)
                    {
                        lock (this.stateLock) { this.activeDeviceId = deviceId; }
                    }
                    this.RefreshCameraDevices();
                    sw.Stop();
                    DiagnosticTraceLogger.Instance.WritePerf("SENSOR", string.Format("SelectCameraDevice(KINECT, ok={0}) completed in {1} ms", ok, sw.ElapsedMilliseconds));
                    return ok;
                }

                // Standard RGB Webcam / Virtual Camera / Phone Bridge via DirectShow
                this.DetachLiveSensor();
                this.syntheticSource.Stop();
                string err;
                if (!this.webcamSource.Start(deviceId, out err))
                {
                    this.Log(EngineLogLevel.Warning, "WEBCAM", "Could not start camera: " + err);
                    return false;
                }

                this.audioSpeechService.AttachStandardMicrophone(0);
                CameraSystemAuditReport audit = CameraDeviceInspector.InspectAll(deviceId);
                CameraDeviceProfile profile = audit.Devices.Find(d => string.Equals(d.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase));
                string modelName = profile != null ? profile.FriendlyName : "Standard RGB Camera";

                lock (this.stateLock)
                {
                    this.isDemoMode = false;
                    this.isWebcamMode = true;
                    this.activeDeviceId = deviceId;
                    this.activeDeviceProfile = profile;
                    this.latestDeviceAudit = audit;
                    this.capabilities = CapabilityAndEnvironmentProbe.ProbeEnvironment();
                    this.capabilities.SensorModelName = modelName;
                    this.capabilities.SupportsNearMode = false;
                    this.capabilities.SupportsInfraredEmitterToggle = false;
                    this.capabilities.SupportsCameraSettings = profile != null && profile.Assets.SupportsManualCameraControls;
                }

                this.CapabilitiesChanged?.Invoke(this, this.Capabilities);
                this.SetConnectionState(SensorConnectionState.Connected, "RGB Camera: " + modelName + " (No Hardware Depth)");
                this.DeviceAuditUpdated?.Invoke(this, audit);
                this.Log(EngineLogLevel.Info, "WEBCAM", "Switched to universal RGB camera: " + modelName);
                sw.Stop();
                DiagnosticTraceLogger.Instance.WritePerf("SENSOR", string.Format("SelectCameraDevice(WEBCAM '{0}') completed in {1} ms", modelName, sw.ElapsedMilliseconds));
                return true;
            }
        }

        private void OnWebcamFrameReady(object sender, VideoFrameBuffer frame)
        {
            if (frame == null) return;
            this.colorFpsCounter.Tick();
            lock (this.stateLock) { this.latestColorFrame = frame; }
            this.superResolutionService.OnColorFrame(frame);
            this.ColorFrameReady?.Invoke(this, frame);
        }

        public void SetActiveWorkspace(int workspaceIndex)
        {
            int prev;
            lock (this.stateLock)
            {
                prev = this.activeWorkspaceIndex;
                this.activeWorkspaceIndex = workspaceIndex;
            }
            if (prev != workspaceIndex)
            {
                DiagnosticTraceLogger.Instance.WriteStateTransition("WORKSPACE", "WS" + prev, "WS" + workspaceIndex);
            }
            this.RefreshLiveWorkspaceAttachments();
        }

        private void RefreshLiveWorkspaceAttachments()
        {
            int ws;
            bool needMatte;
            lock (this.stateLock)
            {
                ws = this.activeWorkspaceIndex;
                needMatte = this.keepMattePipelineActive;
            }

            var sensor = this.liveSensor;
            if (sensor != null && sensor.IsRunning)
            {
                if (ws == 4 || needMatte)
                {
                    this.backgroundRemovalService.Attach(sensor);
                }
                else
                {
                    this.backgroundRemovalService.Detach();
                }

                if (ws == 6)
                {
                    this.adaptiveInteractionService.Attach(sensor);
                }
                else
                {
                    this.adaptiveInteractionService.Detach();
                }
            }
        }

        public SensorCapabilities Capabilities
        {
            get { lock (this.stateLock) { return this.capabilities.Clone(); } }
        }

        public CameraSettingsState CameraSettings
        {
            get { lock (this.stateLock) { return this.cameraSettings.Clone(); } }
        }

        public bool IsDemoMode
        {
            get { lock (this.stateLock) { return this.isDemoMode; } }
        }

        public SensorConnectionState ConnectionState
        {
            get { lock (this.stateLock) { return this.connectionState; } }
        }

        public PhysicalSetupProfile ActiveProfile
        {
            get { lock (this.stateLock) { return this.activeProfile; } }
        }

        public ColorVisualMode ColorMode
        {
            get { lock (this.stateLock) { return this.colorMode; } }
        }

        public DepthResolutionMode DepthResolution
        {
            get { lock (this.stateLock) { return this.depthResolution; } }
        }

        public DepthRenderMode DepthRenderMode
        {
            get { lock (this.stateLock) { return this.depthRenderMode; } }
        }

        public bool TacticalCyanIrTint
        {
            get { lock (this.stateLock) { return this.tacticalCyanIrTint; } }
            set
            {
                lock (this.stateLock)
                {
                    this.tacticalCyanIrTint = value;
                    this.syntheticSource.TacticalCyanIrTint = value;
                }
            }
        }

        public void Start(bool autoFallbackToDemo = true)
        {
            // Ensure first touch of KinectSensor.KinectSensors occurs on an MTA thread so SDK v1.8
            // INuiCoordinateMapper binds to MTA (preventing 0x80004002 E_NOINTERFACE on frame callbacks).
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                Task.Run(() => this.Start(autoFallbackToDemo)).Wait();
                return;
            }

            lock (this.stateLock)
            {
                if (this.started || this.disposed) return;
                this.started = true;
            }

            this.Log(EngineLogLevel.Info, "CORE", "KinectCore v1.5.0 started (Apt=" + Thread.CurrentThread.GetApartmentState() + "). Speech runtimes: " + this.capabilities.InstalledSpeechSummary);

            try
            {
                int count = KinectSensor.KinectSensors.Count;
                this.Log(EngineLogLevel.Info, "USB", string.Format("MTA Sensor Inventory: {0} Kinect(s) detected.", count));
                for (int i = 0; i < count; i++)
                {
                    var s = KinectSensor.KinectSensors[i];
                    this.Log(EngineLogLevel.Info, "USB", string.Format("  [{0}] Status={1} | Id='{2}' | Conn='{3}'", i, s.Status, s.UniqueKinectId, s.DeviceConnectionId));
                }
            }
            catch (Exception ex)
            {
                this.Log(EngineLogLevel.Warning, "USB", "Kinect enumeration warning: " + ex.Message);
            }

            try
            {
                KinectSensor.KinectSensors.StatusChanged += this.OnKinectStatusChanged;
            }
            catch (Exception ex)
            {
                this.Log(EngineLogLevel.Warning, "USB", "Could not subscribe to Kinect status events: " + ex.Message);
            }

            this.accelTimer = new Timer(this.OnTelemetryPollTick, null, 250, 200);

            if (this.TryAttachConnectedLiveSensor())
            {
                var k = this.liveSensor;
                lock (this.stateLock) { this.activeDeviceId = "kinect-v1://" + (k != null && k.UniqueKinectId != null ? k.UniqueKinectId : "0"); }
                this.RefreshCameraDevices();
            }
            else
            {
                var report = this.RefreshCameraDevices();
                var webcam = report.Devices.Find(d => d.Kind == CameraDeviceKind.StandardRgbWebcam || d.Kind == CameraDeviceKind.PhoneCameraBridge || d.Kind == CameraDeviceKind.VirtualCamera);
                if (webcam != null && this.SelectCameraDevice(webcam.DeviceId))
                {
                    this.Log(EngineLogLevel.Info, "WEBCAM", "No Kinect connected — auto-attached RGB camera: " + webcam.FriendlyName);
                }
                else if (autoFallbackToDemo)
                {
                    this.Log(EngineLogLevel.Warning, "SENSOR", "No physical Kinect or webcam connected. Entering Demo Sim Mode automatically.");
                    lock (this.stateLock) { this.activeDeviceId = CameraDeviceInspector.DemoDeviceId; }
                    this.SetDemoMode(true);
                    this.RefreshCameraDevices();
                }
                else
                {
                    this.SetConnectionState(SensorConnectionState.Disconnected, "No camera detected. Connect Kinect/webcam or enable Demo Sim.");
                }
            }
        }

        public void SetDemoMode(bool enableDemo)
        {
            lock (this.hardwareSwitchGate)
            {
                this.SetDemoModeCore(enableDemo);
            }
        }

        private void SetDemoModeCore(bool enableDemo)
        {
            var sw = Stopwatch.StartNew();
            lock (this.stateLock)
            {
                if (this.disposed) return;
                if (this.isDemoMode == enableDemo && (enableDemo ? this.connectionState == SensorConnectionState.DemoSynthetic : true))
                {
                    return;
                }

                this.isDemoMode = enableDemo;
            }

            if (enableDemo)
            {
                this.webcamSource.Stop();
                this.DetachLiveSensor();
                this.colorFpsCounter.Reset();
                this.depthFpsCounter.Reset();
                this.skeletonFpsCounter.Reset();

                lock (this.stateLock)
                {
                    this.isWebcamMode = false;
                    this.activeDeviceId = CameraDeviceInspector.DemoDeviceId;
                    this.capabilities.SensorModelName = "Demo Sim (Synthetic Kinect v1)";
                    this.capabilities.SupportsNearMode = true;
                    this.capabilities.SupportsInfraredEmitterToggle = true;
                    this.capabilities.SupportsCameraSettings = true;
                    this.capabilities.MinElevationAngle = -27;
                    this.capabilities.MaxElevationAngle = 27;

                    this.syntheticSource.ColorMode = this.colorMode;
                    this.syntheticSource.DepthResolution = this.depthResolution;
                    this.syntheticSource.DepthRenderMode = this.depthRenderMode == DepthRenderMode.CoordinateMappedOverlay
                        ? DepthRenderMode.Colorized
                        : this.depthRenderMode;
                    this.syntheticSource.NearModeEnabled = this.nearModeEnabled;
                    this.syntheticSource.IrEmitterOff = this.irEmitterOff;
                    this.syntheticSource.TacticalCyanIrTint = this.tacticalCyanIrTint;
                    this.syntheticSource.ElevationAngle = this.demoElevationAngle;
                }

                this.tiltController.ConfigureBounds(-27, 27, this.demoElevationAngle);
                this.syntheticSource.Start();
                this.CapabilitiesChanged?.Invoke(this, this.Capabilities);
                this.SetConnectionState(SensorConnectionState.DemoSynthetic, "Demo Sim active — synthetic 30 Hz streams");
                this.Log(EngineLogLevel.Info, "SIM", "Synthetic 30 Hz Demo Sim started.");
            }
            else
            {
                this.syntheticSource.Stop();
                this.colorFpsCounter.Reset();
                this.depthFpsCounter.Reset();
                this.skeletonFpsCounter.Reset();

                if (!this.TryAttachConnectedLiveSensor())
                {
                    lock (this.stateLock) { this.activeDeviceId = string.Empty; }
                    this.capabilities = CapabilityAndEnvironmentProbe.ProbeEnvironment();
                    this.CapabilitiesChanged?.Invoke(this, this.Capabilities);
                    this.SetConnectionState(SensorConnectionState.Disconnected, "No live Kinect detected. Connect sensor or re-enable Demo Sim.");
                    this.Log(EngineLogLevel.Warning, "SENSOR", "Demo Sim stopped; no live Kinect sensor found.");
                }
                else
                {
                    var k = this.liveSensor;
                    lock (this.stateLock)
                    {
                        this.activeDeviceId = "kinect-v1://" + (k != null && k.UniqueKinectId != null ? k.UniqueKinectId : "0");
                    }
                }
            }
            sw.Stop();
            DiagnosticTraceLogger.Instance.WritePerf("SENSOR", string.Format("SetDemoMode({0}) completed in {1} ms", enableDemo, sw.ElapsedMilliseconds));
        }

        public void ApplyProfile(PhysicalSetupProfile profile)
        {
            lock (this.hardwareSwitchGate)
            {
                var sw = Stopwatch.StartNew();
                ProfileConfiguration cfg = SetupProfilePresets.Get(profile);
                bool skeletonChanged;
                bool supportsNear;
                int targetTilt;

                lock (this.stateLock)
                {
                    supportsNear = this.capabilities.SupportsNearMode || this.isDemoMode;
                    skeletonChanged = this.skeletonEnabled != cfg.SkeletonEnabled;
                    this.activeProfile = profile;
                    this.nearModeEnabled = cfg.NearModeEnabled && supportsNear;
                    this.seatedModeEnabled = cfg.SeatedModeEnabled;
                    this.skeletonEnabled = cfg.SkeletonEnabled;
                    this.colorMode = cfg.ColorMode;
                    this.depthResolution = cfg.DepthResolution;
                    this.depthRenderMode = DepthRenderMode.Colorized;
                    this.smoothingPreset = cfg.SmoothingPreset;

                    // On Xbox 360 Kinect (no Near Mode), Desk sits >=0.85m back; Tilt 0° keeps head/shoulders framed!
                    targetTilt = (!supportsNear && profile == PhysicalSetupProfile.Desk) ? 0 : cfg.RecommendedTiltAngle;

                    this.syntheticSource.NearModeEnabled = this.nearModeEnabled;
                    this.syntheticSource.ColorMode = cfg.ColorMode;
                    this.syntheticSource.DepthResolution = cfg.DepthResolution;
                }

                this.ApplyLiveStreamConfiguration(skeletonChanged);
                this.tiltController.RequestAngle(targetTilt);
                sw.Stop();
                DiagnosticTraceLogger.Instance.WritePerf("PROFILE", string.Format("ApplyProfile({0}) completed in {1} ms (Near={2}, Tilt={3}°)", profile, sw.ElapsedMilliseconds, this.nearModeEnabled, targetTilt));
                this.Log(EngineLogLevel.Info, "PROFILE", string.Format("Switched to {0}: {1}", cfg.DisplayName, cfg.Summary));
                this.EmitTelemetry();
            }
        }

        public void SetColorMode(ColorVisualMode mode)
        {
            lock (this.stateLock)
            {
                if (this.colorMode == mode) return;
                this.colorMode = mode;
                this.syntheticSource.ColorMode = mode;
            }

            this.ApplyLiveColorStream();
            string note = mode == ColorVisualMode.Infrared640x480Fps30
                ? "Active IR engaged (RGB paused — mutually exclusive imager; emitter speckles visible when IR ON)"
                : "Color mode set to " + mode;
            this.Log(mode == ColorVisualMode.Infrared640x480Fps30 ? EngineLogLevel.Warning : EngineLogLevel.Info, "STREAM", note);
            this.EmitTelemetry();
        }

        public void SetDepthResolution(DepthResolutionMode resolution)
        {
            lock (this.stateLock)
            {
                if (this.depthResolution == resolution) return;
                this.depthResolution = resolution;
                this.syntheticSource.DepthResolution = resolution;
            }

            this.ApplyLiveDepthStream();
            this.Log(EngineLogLevel.Info, "STREAM", "Depth resolution set to " + resolution);
            this.EmitTelemetry();
        }

        public void SetDepthRenderMode(DepthRenderMode mode)
        {
            lock (this.stateLock)
            {
                this.depthRenderMode = mode;
                this.syntheticSource.DepthRenderMode = mode == DepthRenderMode.CoordinateMappedOverlay
                    ? DepthRenderMode.Colorized
                    : mode;
            }

            this.Log(EngineLogLevel.Info, "VIEW", "Depth render mode: " + mode);
            this.EmitTelemetry();
        }

        public void SetNearMode(bool enabled)
        {
            lock (this.stateLock)
            {
                if (this.nearModeEnabled == enabled) return;
                this.nearModeEnabled = enabled;
                this.syntheticSource.NearModeEnabled = enabled;
            }

            var sensor = this.liveSensor;
            if (sensor != null && sensor.IsRunning && sensor.DepthStream.IsEnabled)
            {
                try
                {
                    sensor.DepthStream.Range = enabled ? DepthRange.Near : DepthRange.Default;
                }
                catch (InvalidOperationException)
                {
                    lock (this.stateLock)
                    {
                        this.nearModeEnabled = false;
                        this.capabilities.SupportsNearMode = false;
                    }
                    this.Log(EngineLogLevel.Warning, "CAP", "Near Mode not supported by this sensor (Xbox 360 Kinect).");
                    this.CapabilitiesChanged?.Invoke(this, this.Capabilities);
                }
            }

            this.EmitTelemetry();
        }

        public void SetSeatedMode(bool enabled)
        {
            lock (this.stateLock)
            {
                this.seatedModeEnabled = enabled;
            }

            this.ApplyLiveSkeletonStream(forceAudioResetCheck: false);
            this.Log(EngineLogLevel.Info, "SKELETON", enabled ? "Seated Mode ON (10 upper joints; no Spine/Hip)." : "Standing Mode ON (20 joints).");
            this.EmitTelemetry();
        }

        public void SetSkeletonEnabled(bool enabled)
        {
            bool changed;
            lock (this.stateLock)
            {
                changed = this.skeletonEnabled != enabled;
                this.skeletonEnabled = enabled;
            }

            this.ApplyLiveSkeletonStream(forceAudioResetCheck: changed);
            this.EmitTelemetry();
        }

        public void SetIrEmitterOff(bool off)
        {
            lock (this.stateLock)
            {
                this.irEmitterOff = off;
                this.syntheticSource.IrEmitterOff = off;
            }

            var sensor = this.liveSensor;
            if (sensor != null && sensor.IsRunning)
            {
                try
                {
                    sensor.ForceInfraredEmitterOff = off;
                }
                catch (InvalidOperationException)
                {
                    lock (this.stateLock)
                    {
                        this.irEmitterOff = false;
                        this.capabilities.SupportsInfraredEmitterToggle = false;
                    }
                    this.Log(EngineLogLevel.Warning, "CAP", "IR emitter toggle not supported by this sensor.");
                    this.CapabilitiesChanged?.Invoke(this, this.Capabilities);
                }
            }

            this.Log(off ? EngineLogLevel.Warning : EngineLogLevel.Info, "IR", off ? "IR Emitter forced OFF (Depth disabled until restored)." : "IR Emitter restored ON.");
            this.EmitTelemetry();
        }

        public void SetSmoothingPreset(SkeletonSmoothingPreset preset)
        {
            lock (this.stateLock)
            {
                this.smoothingPreset = preset;
            }

            this.ApplyLiveSkeletonStream(forceAudioResetCheck: false);
            this.Log(EngineLogLevel.Info, "SKELETON", "Smoothing preset: " + preset);
        }

        public void RequestTiltAngle(int angleDegrees)
        {
            this.tiltController.RequestAngle(angleDegrees);
        }

        public void ApplyCameraSettings(CameraSettingsState settings)
        {
            if (settings == null) return;

            lock (this.stateLock)
            {
                this.cameraSettings = settings.Clone();
            }

            var sensor = this.liveSensor;
            if (sensor == null || !sensor.IsRunning) return;

            try
            {
                ColorCameraSettings cs = sensor.ColorStream.CameraSettings;
                if (cs == null) return;

                cs.AutoExposure = settings.AutoExposure;
                if (!settings.AutoExposure)
                {
                    cs.ExposureTime = Math.Max(cs.MinExposureTime, Math.Min(cs.MaxExposureTime, settings.ExposureTime));
                    cs.Gain = Math.Max(cs.MinGain, Math.Min(cs.MaxGain, settings.Gain));
                }

                cs.AutoWhiteBalance = settings.AutoWhiteBalance;
                if (!settings.AutoWhiteBalance)
                {
                    cs.WhiteBalance = Math.Max(cs.MinWhiteBalance, Math.Min(cs.MaxWhiteBalance, settings.WhiteBalance));
                }

                cs.BacklightCompensationMode = (BacklightCompensationMode)settings.BacklightCompensationMode;
                cs.PowerLineFrequency = (PowerLineFrequency)settings.PowerLineFrequency;
                cs.Brightness = Math.Max(cs.MinBrightness, Math.Min(cs.MaxBrightness, settings.Brightness));
                cs.Contrast = Math.Max(cs.MinContrast, Math.Min(cs.MaxContrast, settings.Contrast));
                cs.Saturation = Math.Max(cs.MinSaturation, Math.Min(cs.MaxSaturation, settings.Saturation));
                cs.Sharpness = Math.Max(cs.MinSharpness, Math.Min(cs.MaxSharpness, settings.Sharpness));
                cs.Gamma = Math.Max(cs.MinGamma, Math.Min(cs.MaxGamma, settings.Gamma));
            }
            catch (Exception ex)
            {
                this.Log(EngineLogLevel.Warning, "CAMERA", "Could not apply camera setting: " + ex.Message);
            }
        }

        public DepthRulerReading MeasureDepthPoint(int x, int y)
        {
            DepthFrameBuffer snapshot;
            KinectSensor sensor;
            DepthImageFormat format;

            lock (this.stateLock)
            {
                snapshot = this.latestDepthFrame;
                sensor = this.liveSensor;
                format = this.depthResolution == DepthResolutionMode.Res320x240Fps30
                    ? DepthImageFormat.Resolution320x240Fps30
                    : DepthImageFormat.Resolution640x480Fps30;
            }

            return DepthProcessor.ComputeDepthRuler(snapshot, x, y, sensor, format);
        }

        public SnapshotResult SaveSnapshot(string outputDirectory)
        {
            var result = new SnapshotResult();
            try
            {
                Directory.CreateDirectory(outputDirectory);
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");

                VideoFrameBuffer colorCopy;
                DepthFrameBuffer depthCopy;
                lock (this.stateLock)
                {
                    colorCopy = CloneVideoFrame(this.latestColorFrame);
                    depthCopy = CloneDepthFrame(this.latestDepthFrame);
                }

                if (colorCopy != null && colorCopy.Bgra32Pixels != null)
                {
                    string colorFile = Path.Combine(outputDirectory, string.Format("kinect_{0}_{1}.png", stamp, colorCopy.IsInfrared ? "ir" : "rgb"));
                    SaveBgra32Png(colorCopy.Bgra32Pixels, colorCopy.Width, colorCopy.Height, colorFile);
                    result.ColorPath = colorFile;
                }

                if (depthCopy != null && depthCopy.Bgra32Pixels != null)
                {
                    string depthFile = Path.Combine(outputDirectory, string.Format("kinect_{0}_depth.png", stamp));
                    SaveBgra32Png(depthCopy.Bgra32Pixels, depthCopy.Width, depthCopy.Height, depthFile);
                    result.DepthPath = depthFile;
                }

                string jsonFile = Path.Combine(outputDirectory, string.Format("kinect_{0}_telemetry.json", stamp));
                TelemetrySnapshot telemetry = this.BuildTelemetrySnapshot();
                using (var fs = File.Create(jsonFile))
                {
                    var serializer = new DataContractJsonSerializer(typeof(TelemetrySnapshot));
                    serializer.WriteObject(fs, telemetry);
                }
                result.TelemetryPath = jsonFile;

                result.Succeeded = true;
                result.Message = "Snapshot saved: " + stamp;
                this.Log(EngineLogLevel.Info, "CAPTURE", result.Message);
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.Message = "Snapshot failed: " + ex.Message;
                this.Log(EngineLogLevel.Fault, "CAPTURE", result.Message);
            }

            return result;
        }

        public TelemetrySnapshot BuildTelemetrySnapshot()
        {
            lock (this.stateLock)
            {
                double memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
                double colorFps = this.colorFpsCounter.CurrentFps;
                double depthFps = this.depthFpsCounter.CurrentFps;
                double skelFps = this.skeletonFpsCounter.CurrentFps;
                bool streaming = this.isDemoMode || (this.liveSensor != null && this.liveSensor.IsRunning);

                string usbMsg;
                UsbHealthLevel usbLevel = CapabilityAndEnvironmentProbe.EvaluateUsbHealth(
                    this.isDemoMode, streaming, this.colorMode, this.depthResolution, colorFps, depthFps, out usbMsg);
                this.capabilities.UsbHealthLevel = usbLevel;
                this.capabilities.UsbHealthMessage = usbMsg;

                return new TelemetrySnapshot
                {
                    ConnectionState = this.connectionState,
                    ActiveProfile = this.activeProfile,
                    ColorMode = this.colorMode,
                    DepthResolution = this.depthResolution,
                    DepthRenderMode = this.depthRenderMode,
                    ColorFps = colorFps,
                    DepthFps = depthFps,
                    SkeletonFps = skelFps,
                    ActiveUsers = this.activeUsers,
                    PrimaryUserDistanceMeters = this.primaryUserDistanceMeters,
                    ElevationAngle = this.tiltController.CurrentAngle,
                    TargetElevationAngle = this.tiltController.TargetAngle,
                    IsTiltCoolingDown = this.tiltController.IsCoolingDown,
                    TiltCooldownRemainingMs = this.tiltController.CooldownRemainingMs,
                    AccelX = this.accelX,
                    AccelY = this.accelY,
                    AccelZ = this.accelZ,
                    PitchDegrees = this.pitchDegrees,
                    RollDegrees = this.rollDegrees,
                    NearModeEnabled = this.nearModeEnabled,
                    SeatedModeEnabled = this.seatedModeEnabled,
                    SkeletonEnabled = this.skeletonEnabled,
                    IrEmitterOff = this.irEmitterOff,
                    IrWashoutWarning = this.irWashoutWarning,
                    TooNearWarning = this.tooNearWarning,
                    UsbHealthLevel = usbLevel,
                    UsbHealthMessage = usbMsg,
                    MemoryMb = memMb,
                    StatusMessage = this.statusMessage
                };
            }
        }

        private bool TryAttachConnectedLiveSensor()
        {
            KinectSensor candidate = null;
            try
            {
                foreach (KinectSensor sensor in KinectSensor.KinectSensors)
                {
                    if (sensor.Status == KinectStatus.Connected)
                    {
                        candidate = sensor;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                this.Log(EngineLogLevel.Warning, "SENSOR", "Kinect enumeration error: " + ex.Message);
                return false;
            }

            if (candidate == null)
            {
                return false;
            }

            return this.AttachLiveSensor(candidate);
        }

        private bool AttachLiveSensor(KinectSensor sensor)
        {
            this.DetachLiveSensor();
            this.syntheticSource.Stop();

            lock (this.stateLock)
            {
                this.isDemoMode = false;
                this.liveSensor = sensor;
            }

            this.SetConnectionState(SensorConnectionState.Initializing, "Starting Kinect sensor...");

            try
            {
                this.firstColorLogged = false;
                this.firstDepthLogged = false;
                this.firstSkeletonLogged = false;
                this.Log(EngineLogLevel.Info, "SENSOR", string.Format("Attaching Kinect UniqueId='{0}' ConnId='{1}' Status={2}", sensor.UniqueKinectId, sensor.DeviceConnectionId, sensor.Status));

                // Configure streams BEFORE Start(), forcing DepthRange.Default while stopped!
                // SDK v1.8 caches DepthRange.Near on Xbox 360 (PID_02AE) and throws on sensor.Start().
                this.ApplyLiveStreamConfiguration(forceAudioResetCheck: false);
                sensor.ColorFrameReady += this.OnLiveColorFrameReady;
                sensor.DepthFrameReady += this.OnLiveDepthFrameReady;
                sensor.SkeletonFrameReady += this.OnLiveSkeletonFrameReady;
                sensor.AllFramesReady += this.OnLiveAllFramesReady;

                try
                {
                    sensor.Start();
                }
                catch (InvalidOperationException startEx)
                {
                    this.Log(EngineLogLevel.Warning, "SENSOR", "sensor.Start() rejected initial config (" + startEx.Message + ") — retrying with DepthRange.Default & NearRange=false.");
                    try { sensor.DepthStream.Range = DepthRange.Default; } catch { }
                    try { sensor.SkeletonStream.EnableTrackingInNearRange = false; } catch { }
                    lock (this.stateLock) { this.nearModeEnabled = false; }
                    sensor.Start();
                }

                // Now that sensor.IsRunning == true, safely probe/apply requested Near Mode.
                bool wantNear;
                lock (this.stateLock) { wantNear = this.nearModeEnabled; }
                if (wantNear && sensor.DepthStream.IsEnabled)
                {
                    try
                    {
                        sensor.DepthStream.Range = DepthRange.Near;
                        this.Log(EngineLogLevel.Info, "CAP", "Near Mode (0.4–3.0 m) engaged on commercial K4W v1.");
                    }
                    catch (InvalidOperationException)
                    {
                        lock (this.stateLock)
                        {
                            this.nearModeEnabled = false;
                            this.capabilities.SupportsNearMode = false;
                        }
                        try { sensor.DepthStream.Range = DepthRange.Default; } catch { }
                        try { sensor.SkeletonStream.EnableTrackingInNearRange = false; } catch { }
                        this.Log(EngineLogLevel.Warning, "CAP", "Near Mode not supported on Kinect for Xbox 360 — running live in Default Range (0.8–4.0 m).");
                    }
                }

                // Prime CoordinateMapper on this MTA thread right after Start()
                SafeCoordinateMapper.ResetFallbackFlag();
                SafeCoordinateMapper.PrimeOnCurrentThread(sensor);

                this.audioSpeechService.Attach(sensor);
                this.RefreshLiveWorkspaceAttachments();

                SensorCapabilities probed = CapabilityAndEnvironmentProbe.ProbeSensor(sensor);
                int currentTilt = 0;
                try { currentTilt = sensor.ElevationAngle; } catch { }

                lock (this.stateLock)
                {
                    this.capabilities = probed;
                    if (!probed.SupportsNearMode) this.nearModeEnabled = false;
                }

                this.tiltController.ConfigureBounds(probed.MinElevationAngle, probed.MaxElevationAngle, currentTilt);
                this.ReadLiveCameraSettings(sensor);
                this.CapabilitiesChanged?.Invoke(this, probed.Clone());
                this.SetConnectionState(SensorConnectionState.Connected, "Live: " + probed.SensorModelName);
                this.Log(EngineLogLevel.Info, "SENSOR", string.Format("LIVE CONNECTED: {0} | Id='{1}' | Tilt={2}° | Near={3} | IR-Toggle={4} | ProCam={5}",
                    probed.SensorModelName, probed.UniqueKinectId, currentTilt, probed.SupportsNearMode, probed.SupportsInfraredEmitterToggle, probed.SupportsCameraSettings));
                return true;
            }
            catch (IOException ex)
            {
                this.DetachLiveSensor();
                this.SetConnectionState(SensorConnectionState.AppConflict, "Sensor is in use by another app (IOException).");
                DiagnosticTraceLogger.Instance.LogException("SENSOR", "App conflict attaching Kinect", ex);
                this.Log(EngineLogLevel.Fault, "SENSOR", "App conflict: " + ex.Message);
                return false;
            }
            catch (Exception ex)
            {
                this.DetachLiveSensor();
                this.SetConnectionState(SensorConnectionState.Error, "Sensor start failed: " + ex.Message);
                DiagnosticTraceLogger.Instance.LogException("SENSOR", "Failed to start Kinect", ex);
                this.Log(EngineLogLevel.Fault, "SENSOR", "Failed to start Kinect: " + ex.Message);
                return false;
            }
        }

        private void DetachLiveSensor()
        {
            KinectSensor sensor;
            lock (this.stateLock)
            {
                sensor = this.liveSensor;
                this.liveSensor = null;
            }

            if (sensor == null) return;

            this.audioSpeechService.Detach();
            this.backgroundRemovalService.Detach();
            this.adaptiveInteractionService.Detach();
            this.bodyKineticsService.ResetFaceTrackers();

            try
            {
                sensor.ColorFrameReady -= this.OnLiveColorFrameReady;
                sensor.DepthFrameReady -= this.OnLiveDepthFrameReady;
                sensor.SkeletonFrameReady -= this.OnLiveSkeletonFrameReady;
                sensor.AllFramesReady -= this.OnLiveAllFramesReady;
                if (sensor.IsRunning)
                {
                    sensor.Stop();
                }
            }
            catch (Exception ex)
            {
                this.Log(EngineLogLevel.Warning, "SENSOR", "Error detaching sensor: " + ex.Message);
            }
        }

        private void ApplyLiveStreamConfiguration(bool forceAudioResetCheck)
        {
            this.ApplyLiveColorStream();
            this.ApplyLiveDepthStream();
            this.ApplyLiveSkeletonStream(forceAudioResetCheck);
        }

        private void ApplyLiveColorStream()
        {
            var sensor = this.liveSensor;
            if (sensor == null) return;

            ColorVisualMode mode;
            lock (this.stateLock) { mode = this.colorMode; }

            try
            {
                if (mode == ColorVisualMode.Off)
                {
                    if (sensor.ColorStream.IsEnabled) sensor.ColorStream.Disable();
                    return;
                }

                ColorImageFormat fmt;
                switch (mode)
                {
                    case ColorVisualMode.Rgb1280x960Fps12:
                        fmt = ColorImageFormat.RgbResolution1280x960Fps12;
                        break;
                    case ColorVisualMode.Infrared640x480Fps30:
                        fmt = ColorImageFormat.InfraredResolution640x480Fps30;
                        break;
                    default:
                        fmt = ColorImageFormat.RgbResolution640x480Fps30;
                        break;
                }

                sensor.ColorStream.Enable(fmt);
            }
            catch (InvalidOperationException ex)
            {
                this.Log(EngineLogLevel.Warning, "STREAM", "Color stream switch skipped: " + ex.Message);
            }
        }

        private void ApplyLiveDepthStream()
        {
            var sensor = this.liveSensor;
            if (sensor == null) return;

            DepthResolutionMode res;
            bool near;
            lock (this.stateLock)
            {
                res = this.depthResolution;
                near = this.nearModeEnabled;
            }

            try
            {
                DepthImageFormat fmt = res == DepthResolutionMode.Res320x240Fps30
                    ? DepthImageFormat.Resolution320x240Fps30
                    : DepthImageFormat.Resolution640x480Fps30;
                sensor.DepthStream.Enable(fmt);

                if (sensor.IsRunning)
                {
                    try
                    {
                        sensor.DepthStream.Range = near ? DepthRange.Near : DepthRange.Default;
                    }
                    catch (InvalidOperationException)
                    {
                        lock (this.stateLock)
                        {
                            this.nearModeEnabled = false;
                            this.capabilities.SupportsNearMode = false;
                        }
                        this.Log(EngineLogLevel.Warning, "CAP", "Near Mode not supported on this sensor — using Default Range.");
                    }
                }
                else
                {
                    // Never set DepthRange.Near before sensor.Start() — crashes Xbox 360 (PID_02AE).
                    sensor.DepthStream.Range = DepthRange.Default;
                }
            }
            catch (InvalidOperationException ex)
            {
                this.Log(EngineLogLevel.Warning, "STREAM", "Depth stream switch skipped: " + ex.Message);
            }
        }

        private void ApplyLiveSkeletonStream(bool forceAudioResetCheck)
        {
            var sensor = this.liveSensor;
            bool enabled;
            bool seated;
            SkeletonSmoothingPreset preset;

            lock (this.stateLock)
            {
                enabled = this.skeletonEnabled;
                seated = this.seatedModeEnabled;
                preset = this.smoothingPreset;
            }

            bool raiseAudioReset = forceAudioResetCheck;

            if (sensor != null)
            {
                try
                {
                    bool wasEnabled = sensor.SkeletonStream.IsEnabled;
                    if (wasEnabled != enabled)
                    {
                        raiseAudioReset = true;
                    }

                    if (enabled)
                    {
                        sensor.SkeletonStream.Enable(SetupProfilePresets.GetSmoothingParameters(preset));
                        sensor.SkeletonStream.TrackingMode = seated
                            ? SkeletonTrackingMode.Seated
                            : SkeletonTrackingMode.Default;
                        if (sensor.IsRunning && this.capabilities.SupportsNearMode)
                        {
                            sensor.SkeletonStream.EnableTrackingInNearRange = true;
                        }
                        else if (!sensor.IsRunning)
                        {
                            sensor.SkeletonStream.EnableTrackingInNearRange = false;
                        }
                    }
                    else if (wasEnabled)
                    {
                        sensor.SkeletonStream.Disable();
                    }
                }
                catch (InvalidOperationException ex)
                {
                    this.Log(EngineLogLevel.Warning, "SKELETON", "Skeleton stream switch skipped: " + ex.Message);
                }
            }

            // Risk Register #1 mitigation: always notify Audio/Speech pipelines to re-arm.
            if (raiseAudioReset)
            {
                this.Log(EngineLogLevel.Warning, "AUDIO", "Skeleton state changed — firing AudioResetRequired recovery signal.");
                this.AudioResetRequired?.Invoke(this, EventArgs.Empty);
            }
        }

        private void ReadLiveCameraSettings(KinectSensor sensor)
        {
            try
            {
                ColorCameraSettings cs = sensor.ColorStream.CameraSettings;
                if (cs == null) return;

                lock (this.stateLock)
                {
                    this.cameraSettings = new CameraSettingsState
                    {
                        AutoExposure = cs.AutoExposure,
                        ExposureTime = cs.ExposureTime,
                        MinExposureTime = cs.MinExposureTime,
                        MaxExposureTime = cs.MaxExposureTime,
                        Gain = cs.Gain,
                        MinGain = cs.MinGain,
                        MaxGain = cs.MaxGain,
                        AutoWhiteBalance = cs.AutoWhiteBalance,
                        WhiteBalance = cs.WhiteBalance,
                        MinWhiteBalance = cs.MinWhiteBalance,
                        MaxWhiteBalance = cs.MaxWhiteBalance,
                        BacklightCompensationMode = (int)cs.BacklightCompensationMode,
                        PowerLineFrequency = (int)cs.PowerLineFrequency,
                        Brightness = cs.Brightness,
                        MinBrightness = cs.MinBrightness,
                        MaxBrightness = cs.MaxBrightness,
                        Contrast = cs.Contrast,
                        MinContrast = cs.MinContrast,
                        MaxContrast = cs.MaxContrast,
                        Saturation = cs.Saturation,
                        MinSaturation = cs.MinSaturation,
                        MaxSaturation = cs.MaxSaturation,
                        Sharpness = cs.Sharpness,
                        MinSharpness = cs.MinSharpness,
                        MaxSharpness = cs.MaxSharpness,
                        Gamma = cs.Gamma,
                        MinGamma = cs.MinGamma,
                        MaxGamma = cs.MaxGamma
                    };
                }
            }
            catch (InvalidOperationException)
            {
                // Unsupported on Xbox 360 Kinect.
            }
        }

        private void OnKinectStatusChanged(object sender, StatusChangedEventArgs e)
        {
            this.Log(EngineLogLevel.Info, "HOTPLUG", string.Format("Sensor status changed: {0} ({1})", e.Status, e.Sensor?.UniqueKinectId));

            if (e.Status == KinectStatus.Connected && (this.liveSensor == null || this.isDemoMode))
            {
                this.AttachLiveSensor(e.Sensor);
            }
            else if (e.Sensor == this.liveSensor && e.Status != KinectStatus.Connected)
            {
                this.DetachLiveSensor();
                this.SetConnectionState(SensorConnectionState.Disconnected, "Kinect disconnected (" + e.Status + ").");
            }
        }

        private void OnLiveColorFrameReady(object sender, ColorImageFrameReadyEventArgs e)
        {
            using (ColorImageFrame frame = e.OpenColorImageFrame())
            {
                if (frame == null) return;

                int w = frame.Width;
                int h = frame.Height;
                bool isIr = frame.Format == ColorImageFormat.InfraredResolution640x480Fps30;

                if (this.liveColorRaw == null || this.liveColorRaw.Length != frame.PixelDataLength)
                {
                    this.liveColorRaw = new byte[frame.PixelDataLength];
                }
                if (this.liveColorBgra == null || this.liveColorBgra.Length != w * h * 4)
                {
                    this.liveColorBgra = new byte[w * h * 4];
                }

                frame.CopyPixelDataTo(this.liveColorRaw);

                bool cyanTint;
                DepthRenderMode renderMode;
                lock (this.stateLock)
                {
                    cyanTint = this.tacticalCyanIrTint;
                    renderMode = this.depthRenderMode;
                }

                if (isIr)
                {
                    DepthProcessor.ConvertInfraredToBgra32(this.liveColorRaw, w, h, this.liveColorBgra, cyanTint);
                }
                else
                {
                    Buffer.BlockCopy(this.liveColorRaw, 0, this.liveColorBgra, 0, Math.Min(this.liveColorRaw.Length, this.liveColorBgra.Length));
                    // Force opaque alpha channel for WPF Bgra32 rendering.
                    for (int i = 3; i < this.liveColorBgra.Length; i += 4)
                    {
                        this.liveColorBgra[i] = 0xFF;
                    }
                }

                byte[] outputBytes = this.liveColorBgra;
                if (!isIr && renderMode == DepthRenderMode.CoordinateMappedOverlay && this.liveDepthRaw != null && this.liveSensor != null)
                {
                    if (this.liveOverlayBgra == null || this.liveOverlayBgra.Length != w * h * 4)
                    {
                        this.liveOverlayBgra = new byte[w * h * 4];
                    }

                    DepthFrameBuffer latestDepth = this.latestDepthFrame;
                    if (latestDepth != null)
                    {
                        try
                        {
                            if (this.liveMappedColorPoints == null || this.liveMappedColorPoints.Length != latestDepth.RawPixels.Length)
                            {
                                this.liveMappedColorPoints = new ColorImagePoint[latestDepth.RawPixels.Length];
                            }

                            DepthImageFormat dFmt = latestDepth.Width == 320
                                ? DepthImageFormat.Resolution320x240Fps30
                                : DepthImageFormat.Resolution640x480Fps30;

                            SafeCoordinateMapper.MapDepthFrameToColorFrame(
                                this.liveSensor, dFmt, latestDepth.RawPixels, frame.Format, this.liveMappedColorPoints);

                            DepthProcessor.RenderCoordinateOverlay(
                                this.liveColorBgra, w, h,
                                latestDepth.RawPixels, latestDepth.Width, latestDepth.Height,
                                this.liveMappedColorPoints,
                                latestDepth.MinDepthMm, latestDepth.MaxDepthMm,
                                this.liveOverlayBgra);
                            outputBytes = this.liveOverlayBgra;
                        }
                        catch
                        {
                            outputBytes = this.liveColorBgra;
                        }
                    }
                }

                this.colorFpsCounter.Tick();
                if (!this.firstColorLogged)
                {
                    this.firstColorLogged = true;
                    this.Log(EngineLogLevel.Info, "STREAM", string.Format("FIRST COLOR FRAME received ({0}x{1}, IR={2})", w, h, isIr));
                }

                var videoFrame = new VideoFrameBuffer
                {
                    Width = w,
                    Height = h,
                    Bgra32Pixels = outputBytes,
                    TimestampMs = frame.Timestamp,
                    IsInfrared = isIr,
                    FrameNumber = frame.FrameNumber
                };

                lock (this.stateLock) { this.latestColorFrame = videoFrame; }
                this.superResolutionService.OnColorFrame(videoFrame);
                this.ColorFrameReady?.Invoke(this, videoFrame);
            }
        }

        private void OnLiveDepthFrameReady(object sender, DepthImageFrameReadyEventArgs e)
        {
            using (DepthImageFrame frame = e.OpenDepthImageFrame())
            {
                if (frame == null) return;

                int w = frame.Width;
                int h = frame.Height;
                int count = w * h;

                if (this.liveDepthRaw == null || this.liveDepthRaw.Length != count)
                {
                    this.liveDepthRaw = new DepthImagePixel[count];
                    this.liveDepthBgra = new byte[count * 4];
                }

                frame.CopyDepthImagePixelDataTo(this.liveDepthRaw);

                DepthRenderMode renderMode;
                int ws;
                bool keepDepthForBridge;
                lock (this.stateLock)
                {
                    renderMode = this.depthRenderMode;
                    ws = this.activeWorkspaceIndex;
                    keepDepthForBridge = this.keepBodyPipelineActive || this.keepMattePipelineActive;
                }

                int minMm = frame.MinDepth;
                int maxMm = frame.MaxDepth;
                DepthHealthMetrics health = DepthProcessor.AnalyzeDepthHealth(this.liveDepthRaw, minMm, maxMm);
                if (ws == 1 || keepDepthForBridge || this.superResolutionService.IsRecording)
                {
                    DepthProcessor.RenderDepthToBgra32(
                        this.liveDepthRaw, w, h, minMm, maxMm,
                        renderMode == DepthRenderMode.CoordinateMappedOverlay ? DepthRenderMode.Colorized : renderMode,
                        this.liveDepthBgra);
                }

                this.depthFpsCounter.Tick();
                if (!this.firstDepthLogged)
                {
                    this.firstDepthLogged = true;
                    this.Log(EngineLogLevel.Info, "STREAM", string.Format("FIRST DEPTH FRAME received ({0}x{1}, {2}-{3} mm)", w, h, minMm, maxMm));
                }

                var depthFrame = new DepthFrameBuffer
                {
                    Width = w,
                    Height = h,
                    RawPixels = this.liveDepthRaw,
                    Bgra32Pixels = this.liveDepthBgra,
                    MinDepthMm = minMm,
                    MaxDepthMm = maxMm,
                    TimestampMs = frame.Timestamp,
                    FrameNumber = frame.FrameNumber,
                    TooNearRatio = health.TooNearRatio,
                    InvalidRatio = health.InvalidRatio,
                    ActivePlayerCount = health.ActivePlayerCount,
                    PrimaryUserDistanceMeters = health.PrimaryUserDistanceMeters
                };

                lock (this.stateLock)
                {
                    this.latestDepthFrame = depthFrame;
                    this.irWashoutWarning = health.IrWashoutWarning;
                    this.tooNearWarning = health.TooNearWarning;
                    this.activeUsers = health.ActivePlayerCount;
                    this.primaryUserDistanceMeters = health.PrimaryUserDistanceMeters;
                }

                this.superResolutionService.OnDepthFrame(depthFrame);
                this.DepthFrameReady?.Invoke(this, depthFrame);
            }
        }

        private void OnLiveSkeletonFrameReady(object sender, SkeletonFrameReadyEventArgs e)
        {
            using (SkeletonFrame frame = e.OpenSkeletonFrame())
            {
                if (frame != null)
                {
                    this.skeletonFpsCounter.Tick();
                    if (!this.firstSkeletonLogged)
                    {
                        this.firstSkeletonLogged = true;
                        this.Log(EngineLogLevel.Info, "STREAM", "FIRST SKELETON FRAME received.");
                    }
                }
            }
        }

        private void OnLiveAllFramesReady(object sender, AllFramesReadyEventArgs e)
        {
            var sensor = this.liveSensor;
            if (sensor == null || !sensor.IsRunning) return;

            int ws;
            bool washout;
            double dist;
            bool keepBody;
            bool keepMatte;
            Vector4 acc;
            lock (this.stateLock)
            {
                ws = this.activeWorkspaceIndex;
                washout = this.irWashoutWarning;
                dist = this.primaryUserDistanceMeters;
                keepBody = this.keepBodyPipelineActive;
                keepMatte = this.keepMattePipelineActive;
                acc = new Vector4 { X = this.accelX, Y = this.accelY, Z = this.accelZ };
            }

            bool sentryArmed = this.appliedModesService.Sentry.IsArmed;
            if (ws != 2 && ws != 3 && ws != 4 && ws != 6 && ws != 7 && !sentryArmed && !keepBody && !keepMatte) return;

            using (ColorImageFrame cFrame = e.OpenColorImageFrame())
            using (DepthImageFrame dFrame = e.OpenDepthImageFrame())
            using (SkeletonFrame sFrame = e.OpenSkeletonFrame())
            {
                if ((ws == 2 || keepBody) && sFrame != null)
                {
                    this.bodyKineticsService.ProcessLiveFrames(sensor, cFrame, dFrame, sFrame, runFaceTracking: (ws == 2 || keepBody));
                }

                if ((ws == 4 || keepMatte) && (dFrame != null || cFrame != null || sFrame != null))
                {
                    this.backgroundRemovalService.ProcessLive(sensor, dFrame, cFrame, sFrame);
                }

                if (ws == 3 && dFrame != null)
                {
                    this.fusionService.ProcessLiveDepth(dFrame);
                }
                else if (ws == 6 && dFrame != null)
                {
                    if (sFrame != null)
                    {
                        if (this.sharedSkeletons == null || this.sharedSkeletons.Length != sFrame.SkeletonArrayLength)
                        {
                            this.sharedSkeletons = new Skeleton[sFrame.SkeletonArrayLength];
                        }
                        sFrame.CopySkeletonDataTo(this.sharedSkeletons);
                    }
                    this.adaptiveInteractionService.ProcessLive(dFrame, this.sharedSkeletons, acc, dist, washout);
                }
                else if (ws == 7 || sentryArmed)
                {
                    if (ws == 7 && !keepBody && sFrame != null &&
                        (this.appliedModesService.ActiveMode == AppliedModeKind.DeskCompanion ||
                         this.appliedModesService.ActiveMode == AppliedModeKind.RehabKinetics))
                    {
                        this.bodyKineticsService.ProcessLiveFrames(sensor, cFrame, dFrame, sFrame, runFaceTracking: false);
                    }

                    DepthFrameBuffer latestDepth;
                    BodyFrameData bodyData;
                    AudioTelemetryData audioData;
                    AdaptiveZoneState zone;
                    bool tooNear;
                    lock (this.stateLock)
                    {
                        latestDepth = this.latestDepthFrame;
                        bodyData = this.latestBodyFrame;
                        audioData = this.latestAudioTelemetry;
                        zone = this.latestAdaptiveZone;
                        tooNear = this.tooNearWarning;
                    }
                    this.appliedModesService.Tick(latestDepth, bodyData, audioData, zone, tooNear, washout, dist, 0.033);
                }
            }
        }

        private void OnSyntheticFrameGenerated(VideoFrameBuffer colorFrame, DepthFrameBuffer depthFrame)
        {
            if (depthFrame != null)
            {
                this.depthFpsCounter.Tick();
                if (!this.firstDepthLogged)
                {
                    this.firstDepthLogged = true;
                    this.Log(EngineLogLevel.Info, "STREAM", string.Format("FIRST DEPTH FRAME [SIM] ({0}x{1}, {2}-{3} mm)", depthFrame.Width, depthFrame.Height, depthFrame.MinDepthMm, depthFrame.MaxDepthMm));
                }
                lock (this.stateLock)
                {
                    this.latestDepthFrame = depthFrame;
                    this.irWashoutWarning = depthFrame.InvalidRatio > 0.85;
                    this.tooNearWarning = depthFrame.TooNearRatio > 0.12;
                    this.activeUsers = depthFrame.ActivePlayerCount;
                    this.primaryUserDistanceMeters = depthFrame.PrimaryUserDistanceMeters;
                }
                this.superResolutionService.OnDepthFrame(depthFrame);
                this.DepthFrameReady?.Invoke(this, depthFrame);
            }

            if (colorFrame != null)
            {
                DepthRenderMode mode;
                lock (this.stateLock) { mode = this.depthRenderMode; }

                if (!colorFrame.IsInfrared && mode == DepthRenderMode.CoordinateMappedOverlay && depthFrame != null)
                {
                    if (this.demoOverlayBgra == null || this.demoOverlayBgra.Length != colorFrame.Bgra32Pixels.Length)
                    {
                        this.demoOverlayBgra = new byte[colorFrame.Bgra32Pixels.Length];
                    }
                    DepthProcessor.RenderCoordinateOverlay(
                        colorFrame.Bgra32Pixels, colorFrame.Width, colorFrame.Height,
                        depthFrame.RawPixels, depthFrame.Width, depthFrame.Height,
                        null, depthFrame.MinDepthMm, depthFrame.MaxDepthMm, this.demoOverlayBgra);
                    colorFrame.Bgra32Pixels = this.demoOverlayBgra;
                }

                this.colorFpsCounter.Tick();
                if (!this.firstColorLogged)
                {
                    this.firstColorLogged = true;
                    this.Log(EngineLogLevel.Info, "STREAM", string.Format("FIRST COLOR FRAME [SIM] ({0}x{1}, IR={2})", colorFrame.Width, colorFrame.Height, colorFrame.IsInfrared));
                }
                if (this.skeletonEnabled)
                {
                    this.skeletonFpsCounter.Tick();
                }

                lock (this.stateLock) { this.latestColorFrame = colorFrame; }
                this.ColorFrameReady?.Invoke(this, colorFrame);
            }

            int ws;
            bool washout;
            bool keepBody;
            bool keepMatte;
            lock (this.stateLock)
            {
                ws = this.activeWorkspaceIndex;
                washout = this.irWashoutWarning;
                keepBody = this.keepBodyPipelineActive;
                keepMatte = this.keepMattePipelineActive;
            }

            if (ws == 2 || keepBody)
            {
                this.bodyKineticsService.GenerateSyntheticBodyFrame(0.033);
            }
            if (ws == 4 || keepMatte)
            {
                this.backgroundRemovalService.ProcessSynthetic(colorFrame, depthFrame);
            }
            if (ws == 3)
            {
                this.fusionService.PollSyntheticPreview(0.033);
            }
            else if (ws == 5)
            {
                this.audioSpeechService.PollSyntheticTelemetry(0.033);
            }
            else if (ws == 6)
            {
                this.adaptiveInteractionService.PollSynthetic(0.033, washout);
            }
            else if (ws == 7 || this.appliedModesService.Sentry.IsArmed)
            {
                if (ws == 7 && !keepBody)
                {
                    AppliedModeKind mode = this.appliedModesService.ActiveMode;
                    if (mode == AppliedModeKind.DeskCompanion || mode == AppliedModeKind.RehabKinetics)
                    {
                        this.bodyKineticsService.GenerateSyntheticBodyFrame(0.033);
                    }
                    if (mode == AppliedModeKind.SpatialSentry)
                    {
                        this.audioSpeechService.PollSyntheticTelemetry(0.033);
                    }
                }

                BodyFrameData bodyData;
                AudioTelemetryData audioData;
                AdaptiveZoneState zone;
                bool tooNear;
                double dist;
                lock (this.stateLock)
                {
                    bodyData = this.latestBodyFrame;
                    audioData = this.latestAudioTelemetry;
                    zone = this.latestAdaptiveZone;
                    tooNear = this.tooNearWarning;
                    dist = this.primaryUserDistanceMeters;
                }
                this.appliedModesService.Tick(depthFrame, bodyData, audioData, zone, tooNear, washout, dist, 0.033);
            }
        }

        private void OnTelemetryPollTick(object state)
        {
            if (this.disposed) return;

            var sensor = this.liveSensor;
            if (sensor != null && sensor.IsRunning)
            {
                try
                {
                    Vector4 acc = sensor.AccelerometerGetCurrentReading();
                    lock (this.stateLock)
                    {
                        this.accelX = acc.X;
                        this.accelY = acc.Y;
                        this.accelZ = acc.Z;
                        this.pitchDegrees = Math.Atan2(acc.Z, -acc.Y) * (180.0 / Math.PI);
                        this.rollDegrees = Math.Atan2(acc.X, -acc.Y) * (180.0 / Math.PI);
                    }
                }
                catch
                {
                    // Ignore transient accelerometer read errors.
                }
            }
            else if (this.isDemoMode)
            {
                double radPitch = this.tiltController.CurrentAngle * Math.PI / 180.0;
                double t = Environment.TickCount * 0.001;
                double roll = Math.Sin(t * 0.6) * 2.5;
                double radRoll = roll * Math.PI / 180.0;

                lock (this.stateLock)
                {
                    this.accelX = (float)Math.Sin(radRoll);
                    this.accelY = (float)(-Math.Cos(radPitch) * Math.Cos(radRoll));
                    this.accelZ = (float)Math.Sin(radPitch);
                    this.pitchDegrees = this.tiltController.CurrentAngle;
                    this.rollDegrees = roll;
                }
            }

            this.EmitTelemetry();

            // Emit compact pipeline performance heartbeat every 10 seconds
            long nowTicks = Stopwatch.GetTimestamp();
            long lastBeat = Interlocked.Read(ref this.lastPipelineHeartbeatTicks);
            if (lastBeat == 0 || (nowTicks - lastBeat) / (double)Stopwatch.Frequency >= 10.0)
            {
                Interlocked.Exchange(ref this.lastPipelineHeartbeatTicks, nowTicks);
                TelemetrySnapshot snap = this.BuildTelemetrySnapshot();
                FusionTelemetryData fus = this.fusionService.Telemetry;
                DiagnosticTraceLogger.Instance.WritePerf("PIPELINE",
                    string.Format("WS={0} Mode={1} State={2} RGB={3:0.0}fps Depth={4:0.0}fps Skel={5:0.0}fps Users={6} Dist={7:0.00}m RAM={8:0}MB Bridge={9} FusionFrames={10}",
                        this.ActiveWorkspaceIndex,
                        this.isDemoMode ? "DEMO" : (this.isWebcamMode ? "WEBCAM" : "KINECT"),
                        snap.ConnectionState,
                        snap.ColorFps,
                        snap.DepthFps,
                        snap.SkeletonFps,
                        snap.ActiveUsers,
                        snap.PrimaryUserDistanceMeters,
                        snap.MemoryMb,
                        this.keepBodyPipelineActive ? "ON" : "OFF",
                        fus != null ? fus.FramesIntegrated : 0));
            }
        }

        private void ApplyHardwareTiltAngle(int angle)
        {
            var sensor = this.liveSensor;
            if (sensor != null && sensor.IsRunning)
            {
                sensor.ElevationAngle = angle;
                this.Log(EngineLogLevel.Info, "TILT", string.Format("Motor tilted to {0}° (cooldown 1350ms active).", angle));
            }
            else if (this.isDemoMode)
            {
                lock (this.stateLock)
                {
                    this.demoElevationAngle = angle;
                    this.syntheticSource.ElevationAngle = angle;
                }
                this.Log(EngineLogLevel.Info, "TILT", string.Format("[SIM] Motor tilted to {0}° (cooldown 1350ms active).", angle));
            }
        }

        private bool CanMoveTiltMotor()
        {
            if (this.isDemoMode) return true;
            var sensor = this.liveSensor;
            return sensor != null && sensor.IsRunning;
        }

        private void SetConnectionState(SensorConnectionState state, string message)
        {
            lock (this.stateLock)
            {
                this.connectionState = state;
                this.statusMessage = message;
            }
            this.EmitTelemetry();
        }

        private void EmitTelemetry()
        {
            this.TelemetryUpdated?.Invoke(this, this.BuildTelemetrySnapshot());
        }

        private void Log(EngineLogLevel level, string category, string message)
        {
            DiagnosticTraceLogger.Instance.Write(level, category, message);
            this.LogEmitted?.Invoke(this, new EngineLogEntry
            {
                Timestamp = DateTime.Now,
                Level = level,
                Category = category,
                Message = message
            });
        }

        private static VideoFrameBuffer CloneVideoFrame(VideoFrameBuffer src)
        {
            if (src == null || src.Bgra32Pixels == null) return null;
            byte[] copy = new byte[src.Bgra32Pixels.Length];
            Buffer.BlockCopy(src.Bgra32Pixels, 0, copy, 0, copy.Length);
            return new VideoFrameBuffer
            {
                Width = src.Width,
                Height = src.Height,
                Bgra32Pixels = copy,
                TimestampMs = src.TimestampMs,
                IsInfrared = src.IsInfrared,
                FrameNumber = src.FrameNumber
            };
        }

        private static DepthFrameBuffer CloneDepthFrame(DepthFrameBuffer src)
        {
            if (src == null || src.Bgra32Pixels == null) return null;
            byte[] bgraCopy = new byte[src.Bgra32Pixels.Length];
            Buffer.BlockCopy(src.Bgra32Pixels, 0, bgraCopy, 0, bgraCopy.Length);
            return new DepthFrameBuffer
            {
                Width = src.Width,
                Height = src.Height,
                Bgra32Pixels = bgraCopy,
                MinDepthMm = src.MinDepthMm,
                MaxDepthMm = src.MaxDepthMm,
                TimestampMs = src.TimestampMs,
                FrameNumber = src.FrameNumber,
                TooNearRatio = src.TooNearRatio,
                InvalidRatio = src.InvalidRatio,
                ActivePlayerCount = src.ActivePlayerCount,
                PrimaryUserDistanceMeters = src.PrimaryUserDistanceMeters
            };
        }

        private static void SaveBgra32Png(byte[] bgra32, int width, int height, string filePath)
        {
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra32, width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(filePath))
            {
                encoder.Save(fs);
            }
        }

        public void Dispose()
        {
            lock (this.stateLock)
            {
                if (this.disposed) return;
                this.disposed = true;
            }

            try
            {
                KinectSensor.KinectSensors.StatusChanged -= this.OnKinectStatusChanged;
            }
            catch { }

            if (this.accelTimer != null)
            {
                this.accelTimer.Dispose();
                this.accelTimer = null;
            }

            this.tiltController.Dispose();
            this.syntheticSource.Dispose();
            this.bodyKineticsService.Dispose();
            this.backgroundRemovalService.Dispose();
            this.audioSpeechService.Dispose();
            this.adaptiveInteractionService.Dispose();
            this.fusionService.Dispose();
            this.superResolutionService.Dispose();
            this.webcamSource.Dispose();
            this.DetachLiveSensor();
        }

        private sealed class FpsCounter
        {
            private readonly object lockObj = new object();
            private long windowStartTicks;
            private int frames;
            private double currentFps;

            public double CurrentFps
            {
                get { lock (this.lockObj) { return this.currentFps; } }
            }

            public void Tick()
            {
                long now = Stopwatch.GetTimestamp();
                lock (this.lockObj)
                {
                    if (this.windowStartTicks == 0)
                    {
                        this.windowStartTicks = now;
                        this.frames = 1;
                        return;
                    }

                    this.frames++;
                    double elapsed = (now - this.windowStartTicks) / (double)Stopwatch.Frequency;
                    if (elapsed >= 0.5)
                    {
                        this.currentFps = this.frames / elapsed;
                        this.windowStartTicks = now;
                        this.frames = 0;
                    }
                }
            }

            public void Reset()
            {
                lock (this.lockObj)
                {
                    this.windowStartTicks = 0;
                    this.frames = 0;
                    this.currentFps = 0;
                }
            }
        }
    }
}
