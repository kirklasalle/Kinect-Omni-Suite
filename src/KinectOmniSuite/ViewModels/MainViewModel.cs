using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KinectBridge.Models;
using KinectBridge.Services;
using KinectCore.Models;
using KinectCore.Services;

namespace KinectOmniSuite.ViewModels
{
    public enum ViewportLayoutMode
    {
        SplitCompare,
        SingleColor,
        SingleDepth,
        PipOverlay
    }

    public sealed class WorkspaceDescriptor
    {
        public int Index { get; set; }
        public string ShortTitle { get; set; }
        public string FullTitle { get; set; }
        public string PhaseBadge { get; set; }
        public string Description { get; set; }
        public string PlannedCapabilities { get; set; }
    }

    public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly KinectEngine engine;
        private readonly KinectBridgeServer bridgeServer;
        private readonly Dispatcher uiDispatcher;
        private readonly string snapshotDirectory;
        private readonly BridgeConfig bridgeConfig = new BridgeConfig();

        private bool isBridgeRunning;
        private bool isAgentActive;
        private string bridgeEndpointsText = "Start Bridge to expose Web / OBS / REST / MCP / WebSocket / PCM endpoints.";
        private string bridgeMetricsText = "WS Clients: 0  |  Requests: 0  |  Denied: 0";
        private long bridgeOscPackets;

        private int colorRenderPending;
        private int depthRenderPending;
        private int telemetryPending;
        private int bodyRenderPending;
        private int matteRenderPending;
        private int fusionRenderPending;
        private int interactionRenderPending;
        private readonly byte[] blankFrameBuffer = new byte[640 * 480 * 4];

        private WriteableBitmap colorBitmap;
        private WriteableBitmap depthBitmap;
        private WriteableBitmap matteBitmap;
        private WriteableBitmap fusionBitmap;

        private string matteStatusText = "Standby — Open Workspace 4 to start matting";
        private GreenScreenBackdrop selectedBackdrop = GreenScreenBackdrop.ChromaGreen;
        private double edgeFeatherStrength = 0.35;

        private SpeechRuntimeOption selectedSpeechRuntime = SpeechRuntimeOption.LocalAiWhisperPcm;
        private string audioRuntimeStatus = "Option 3 DEFAULT · 16 kHz PCM Ring-Buffer Ready";
        private int pcmBufferedMs;
        private int audioReArmCount;
        private bool echoCancellationEnabled = true;
        private bool noiseSuppressionEnabled = true;

        private double calibrationOffsetX;
        private double calibrationOffsetY;

        private FusionRenderMode selectedFusionRenderMode = FusionRenderMode.ShadedSurface;
        private FusionPreset selectedFusionPreset = FusionPreset.HandheldOrbitObject;
        private bool fusionIsScanning;
        private bool fusionIsPaused;
        private bool fusionPoseFinderEnabled = true;
        private float fusionAlignmentEnergy;
        private int fusionFramesIntegrated;
        private float fusionMinClip = 0.4f;
        private float fusionMaxClip = 1.8f;
        private string fusionStatusText = "Ready — AMP Volume";
        private bool isMatteActive;
        private double matteMaxDepthMeters = 2.2;
        private long lastAudioDispatchTicks;
        private readonly string recordingsDirectory;
        private readonly string exportsDirectory;

        // Global Live Operation, Elapsed-Timer & Timeout Indicator Pill (v1.5.0)
        private string operationStateLevel = "Ready"; // Ready | Working | Success | Warning | Fault
        private string operationStateText = "● READY";
        private string activeOperationLabel = string.Empty;
        private DateTime activeOperationStartUtc;
        private Timer operationTickTimer;
        private int operationSeq;
        private bool isAiBusy;
        private string voiceAskAiButtonText = "ASK COCKPIT AI";

        public event EventHandler<BodyFrameData> BodyFrameUpdated;
        public event EventHandler<AudioTelemetryData> AudioTelemetryUpdated;
        public event EventHandler<InteractionTelemetryData> InteractionTelemetryUpdated;

        private int selectedWorkspaceIndex = 1;
        private ViewportLayoutMode viewportLayout = ViewportLayoutMode.SplitCompare;
        private PhysicalSetupProfile activeProfile = PhysicalSetupProfile.Desk;
        private ColorVisualMode colorMode = ColorVisualMode.Rgb640x480Fps30;
        private DepthResolutionMode depthResolution = DepthResolutionMode.Res640x480Fps30;
        private DepthRenderMode depthRenderMode = DepthRenderMode.Colorized;
        private SkeletonSmoothingPreset smoothingPreset = SkeletonSmoothingPreset.Balanced;

        private bool isDemoMode;
        private bool nearModeEnabled = true;
        private bool seatedModeEnabled = true;
        private bool skeletonEnabled = true;
        private bool irEmitterOff;
        private bool tacticalCyanIrTint = true;
        private bool isDeckExpanded = true;

        private int tiltSliderValue = -10;
        private int currentTiltAngle = -10;
        private bool isTiltCoolingDown;
        private int tiltCooldownRemainingMs;
        private double pitchDegrees;
        private double rollDegrees;

        private double colorFps;
        private double depthFps;
        private double skeletonFps;
        private int activeUsers;
        private double primaryUserDistanceMeters;
        private double memoryMb;
        private bool irWashoutWarning;
        private bool tooNearWarning;

        private SensorConnectionState connectionState = SensorConnectionState.Initializing;
        private string statusMessage = "Initializing...";
        private string sensorModelName = "Probing...";
        private string speechSummary = "Probing...";
        private string usbHealthMessage = "USB check pending";
        private UsbHealthLevel usbHealthLevel = UsbHealthLevel.Healthy;
        private bool supportsNearMode = true;
        private bool supportsIrToggle = true;
        private bool supportsCameraSettings = true;

        private string rulerPixelText = "-- , --";
        private string rulerDepthText = "--- mm";
        private string rulerCoordText = "X: --  Y: --  Z: -- m";
        private string rulerPlayerText = "NONE";
        private string rulerStatusText = "HOVER DEPTH VIEW";
        private string latestLogText = "[READY] Kinect Omni-Suite v1.5.0 initialized.";
        private bool audioResetFlash;

        // Universal Camera Selector & World-Class Device Inspector (v1.3)
        private string selectedCameraDeviceId = string.Empty;
        private bool suppressCameraSwitch;
        private bool isInspectorExpanded;
        private string deviceAuditSummary = "Scanning...";
        private string activeDeviceIdentityText = "Probing...";
        private string activeDeviceRecommendation = "Run Inspector to view optimal workflows for the active camera.";

        // Super-Resolution & Mastering Studio (v1.2)
        private SuperResolutionDaemonStatus upscaleDaemonStatus = new SuperResolutionDaemonStatus();
        private UpscaleJobStatus upscaleJobStatus = new UpscaleJobStatus();
        private FrameRecordingStatus recorderStatus = new FrameRecordingStatus();
        private string upscaleInputPath = string.Empty;
        private UpscaleTargetResolution selectedUpscaleResolution = UpscaleTargetResolution.Fhd1080p;
        private UpscaleFramingMode selectedUpscaleFraming = UpscaleFramingMode.SmartCrop16x9;
        private UpscaleFrameKind selectedUpscaleFrameKind = UpscaleFrameKind.RgbVideo;
        private UpscaleQualityTier selectedUpscaleTier = UpscaleQualityTier.Tier3_WorldClassTemporalMaster;
        private string selectedUpscaleModel = "RealESRGANx4_fp16.onnx";
        private bool upscaleTemporalEnabled = true;
        private double upscaleTemporalBlend = 0.35;
        private double upscaleRcasSharpness = 0.35;
        private int selectedUpscaleTileSize = 384;
        private System.Diagnostics.Process upscaleDaemonProcess;

        // Hollywood Voice Stack (v1.1)
        private HollywoodVoiceStatus voiceStatus = new HollywoodVoiceStatus();
        private string voiceTestPrompt = "Systems online. Kinect Omni-Suite ready for spatial telemetry.";
        private System.Diagnostics.Process voiceDaemonProcess;

        // Phase 4 Applied Modes (Workspace 7)
        private AppliedModeKind selectedAppliedMode = AppliedModeKind.DeskCompanion;
        private BodyFrameData latestBodyFrame;
        private DeskCompanionState deskState = new DeskCompanionState();
        private WorkshopState workshopState = new WorkshopState();
        private SpatialSentryState sentryState = new SpatialSentryState();
        private RehabKineticsState rehabState = new RehabKineticsState();
        private InteractiveArtState artState = new InteractiveArtState();
        public event EventHandler<AppliedModesSnapshot> AppliedModesUpdated;

        // Pro camera settings
        private bool camAutoExposure = true;
        private double camExposureTime = 33.3;
        private double camGain = 1.0;
        private bool camAutoWhiteBalance = true;
        private int camWhiteBalance = 5000;
        private double camBrightness = 0.215;
        private double camContrast = 1.0;
        private double camSaturation = 1.0;
        private double camSharpness = 0.5;
        private double camGamma = 2.2;
        private int camPowerLineFreq = 2;

        public event PropertyChangedEventHandler PropertyChanged;

        public MainViewModel()
        {
            this.uiDispatcher = Application.Current.Dispatcher;
            this.snapshotDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Snapshots");
            this.recordingsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Recordings");
            this.exportsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Exports");
            this.EventLogs = new ObservableCollection<string>();
            this.SpeechTranscripts = new ObservableCollection<string>();
            this.BridgeAuditLogs = new ObservableCollection<string>();
            this.SentryEvents = new ObservableCollection<string>();
            this.WorkshopChecklist = new ObservableCollection<WorkshopChecklistItem>();
            this.AvailableCameraDevices = new ObservableCollection<CameraDeviceProfile>();
            this.ActiveDeviceFormats = new ObservableCollection<string>();
            this.ActiveDeviceControls = new ObservableCollection<string>();
            this.ActiveDeviceWorkspaceMatrix = new ObservableCollection<WorkspaceUtilizationEntry>();
            this.Workspaces = BuildWorkspaceCatalog();

            this.engine = new KinectEngine();
            this.bridgeServer = new KinectBridgeServer(this.engine);
            this.bridgeServer.AuditEntryAdded += this.OnBridgeAuditAdded;
            this.bridgeServer.StatusChanged += this.OnBridgeStatusChanged;
            this.engine.ColorFrameReady += this.OnEngineColorFrameReady;
            this.engine.DepthFrameReady += this.OnEngineDepthFrameReady;
            this.engine.TelemetryUpdated += this.OnEngineTelemetryUpdated;
            this.engine.CapabilitiesChanged += this.OnEngineCapabilitiesChanged;
            this.engine.DeviceAuditUpdated += (s, r) => this.uiDispatcher.BeginInvoke((Action)(() => this.ApplyDeviceAudit(r)));
            this.engine.LogEmitted += this.OnEngineLogEmitted;
            this.engine.BodyKinetics.BodyFrameReady += this.OnBodyFrameReady;
            this.engine.BackgroundRemoval.MatteFrameReady += this.OnMatteFrameReady;
            this.engine.AudioSpeech.TelemetryUpdated += this.OnAudioTelemetryUpdated;
            this.engine.AudioSpeech.SpeechRecognized += this.OnSpeechRecognized;
            this.engine.AudioSpeech.VoiceEngine.StatusChanged += this.OnVoiceStatusChanged;
            this.engine.AudioSpeech.VoiceEngine.CockpitCommandMatched += (s, m) =>
                this.uiDispatcher.BeginInvoke((Action)(() => this.ExecuteVoiceCommandKey(m.CommandKey)));
            this.engine.SuperRes.DaemonStatusChanged += (s, d) => this.uiDispatcher.BeginInvoke((Action)(() => this.ApplyUpscaleDaemonStatus(d)));
            this.engine.SuperRes.JobStatusChanged += (s, j) => this.uiDispatcher.BeginInvoke((Action)(() => this.ApplyUpscaleJobStatus(j)));
            this.engine.SuperRes.RecordingStatusChanged += (s, r) => this.uiDispatcher.BeginInvoke((Action)(() => this.ApplyRecorderStatus(r)));
            this.engine.AdaptiveInteraction.TelemetryUpdated += this.OnInteractionTelemetryUpdated;
            this.engine.Fusion.PreviewFrameReady += this.OnFusionPreviewReady;
            this.engine.Fusion.TelemetryUpdated += this.OnFusionTelemetryUpdated;
            this.engine.AppliedModes.SnapshotUpdated += this.OnAppliedModesSnapshotUpdated;
            this.engine.AudioResetRequired += (s, e) =>
            {
                this.uiDispatcher.BeginInvoke((Action)(() =>
                {
                    this.AudioResetFlash = true;
                    this.OnPropertyChanged(nameof(this.AudioResetFlash));
                }));
            };

            // Initialize pre-allocated default bitmaps so WPF binds cleanly before frame 1.
            this.colorBitmap = new WriteableBitmap(640, 480, 96, 96, PixelFormats.Bgra32, null);
            this.depthBitmap = new WriteableBitmap(640, 480, 96, 96, PixelFormats.Bgra32, null);
            this.matteBitmap = new WriteableBitmap(640, 480, 96, 96, PixelFormats.Bgra32, null);
            this.fusionBitmap = new WriteableBitmap(640, 480, 96, 96, PixelFormats.Bgra32, null);

            this.ApplyProfileCommand = new RelayCommand(p => this.SetProfile((PhysicalSetupProfile)p));
            this.SelectWorkspaceCommand = new RelayCommand(p => this.SelectedWorkspaceIndex = Convert.ToInt32(p));
            this.SetLayoutCommand = new RelayCommand(p => this.ViewportLayout = (ViewportLayoutMode)p);
            this.SetTiltPresetCommand = new RelayCommand(p => this.TiltSliderValue = Convert.ToInt32(p));
            this.CaptureSnapshotCommand = new RelayCommand(this.CaptureSnapshot);
            this.ToggleDeckCommand = new RelayCommand(() => this.IsDeckExpanded = !this.IsDeckExpanded);
            this.OpenLogsCommand = new RelayCommand(() =>
            {
                try
                {
                    string logFile = DiagnosticTraceLogger.Instance.LatestLogPath;
                    if (File.Exists(logFile)) System.Diagnostics.Process.Start("notepad.exe", logFile);
                    else if (Directory.Exists(DiagnosticTraceLogger.Instance.LogsDirectory)) System.Diagnostics.Process.Start("explorer.exe", DiagnosticTraceLogger.Instance.LogsDirectory);
                }
                catch (Exception ex) { this.LatestLogText = "[LOG] Could not open log file: " + ex.Message; }
            });
            this.ToggleInspectorCommand = new RelayCommand(() => this.IsInspectorExpanded = !this.IsInspectorExpanded);
            this.RefreshCameraDevicesCommand = new RelayCommand(() =>
            {
                this.StatusMessage = "Refreshing camera devices...";
                var _ = this.engine.RefreshCameraDevicesAsync();
            });
            this.ExportDeviceAuditCommand = new RelayCommand(() =>
            {
                try
                {
                    string file = Path.Combine(this.snapshotDirectory, string.Format("camera_audit_{0:yyyyMMdd_HHmmss}.json", DateTime.Now));
                    CameraDeviceInspector.ExportAuditJson(this.engine.LatestDeviceAudit, file);
                    this.LatestLogText = "[CAMERA] Exported audit JSON: " + file;
                }
                catch (Exception ex) { this.LatestLogText = "[CAMERA] Audit export failed: " + ex.Message; }
            });
            this.ApplyCameraSettingsCommand = new RelayCommand(this.PushCameraSettings);

            this.ToggleBodyRecordingCommand = new RelayCommand(() =>
            {
                if (this.engine.BodyKinetics.IsRecording) this.engine.BodyKinetics.StopRecording();
                else this.engine.BodyKinetics.StartRecording(this.recordingsDirectory);
            });
            this.SaveCutoutCommand = new RelayCommand(() =>
            {
                var _ = this.RunOperationAsync("Saving cutout PNG", () =>
                {
                    string path = this.engine.BackgroundRemoval.SaveCutoutPng(this.snapshotDirectory);
                    return string.IsNullOrEmpty(path) ? "No matte frame yet" : "Saved " + Path.GetFileName(path);
                });
            });
            this.SelectSpeechRuntimeCommand = new RelayCommand(p =>
            {
                var opt = (SpeechRuntimeOption)p;
                this.selectedSpeechRuntime = opt;
                this.OnPropertyChanged(nameof(this.IsSpeechOption1));
                this.OnPropertyChanged(nameof(this.IsSpeechOption2));
                this.OnPropertyChanged(nameof(this.IsSpeechOption3));
                var _ = this.RunOperationAsync("Switching speech runtime", () =>
                {
                    this.engine.AudioSpeech.SelectSpeechRuntime(opt);
                    return "Speech: " + opt;
                });
            });
            this.SelectFusionPresetCommand = new RelayCommand(p =>
            {
                var preset = (FusionPreset)p;
                this.selectedFusionPreset = preset;
                this.NotifyFusionPresetStates();
                var _ = this.RunOperationAsync("Applying scan preset", () =>
                {
                    this.engine.Fusion.SelectPreset(preset);
                    return "Preset: " + preset;
                });
            });
            this.StartFusionCommand = new RelayCommand(() =>
            {
                this.SetProfile(PhysicalSetupProfile.Handheld3DScan);
                var _ = this.RunOperationAsync("Starting 3D Fusion scan", () =>
                {
                    this.engine.Fusion.StartScan(this.engine.IsDemoMode, this.supportsNearMode || this.engine.IsDemoMode);
                    return "3D Fusion scanning";
                });
            });
            this.PauseFusionCommand = new RelayCommand(() => this.engine.Fusion.TogglePause());
            this.ResetFusionCommand = new RelayCommand(() =>
            {
                var _ = this.RunOperationAsync("Resetting 3D volume", () =>
                {
                    this.engine.Fusion.ResetVolume();
                    return "Fusion volume reset";
                });
            });
            this.ExportFusionCommand = new RelayCommand(p =>
            {
                var fmt = (FusionExportFormat)p;
                var _ = this.RunOperationAsync("Exporting " + fmt + " mesh", () =>
                {
                    string file = this.engine.Fusion.ExportMesh(this.exportsDirectory, fmt);
                    return "Exported " + Path.GetFileName(file);
                });
            });
            this.ToggleBridgeCommand = new RelayCommand(() =>
            {
                var _ = this.RunOperationAsync(this.bridgeServer.IsRunning ? "Stopping Bridge" : "Starting Bridge", () =>
                {
                    this.ToggleBridge();
                    return this.bridgeServer.IsRunning ? "Bridge ONLINE" : "Bridge OFFLINE";
                });
            });
            this.OpenDashboardCommand = new RelayCommand(() =>
            {
                if (!this.isBridgeRunning) this.ToggleBridge();
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://127.0.0.1:" + this.bridgeConfig.Port + "/") { UseShellExecute = true }); } catch { }
            });

            this.SelectAppliedModeCommand = new RelayCommand(p =>
            {
                var mode = (AppliedModeKind)p;
                this.selectedAppliedMode = mode;
                this.engine.AppliedModes.ActiveMode = mode;
                this.OnPropertyChanged(nameof(this.IsDeskMode));
                this.OnPropertyChanged(nameof(this.IsWorkshopMode));
                this.OnPropertyChanged(nameof(this.IsSentryMode));
                this.OnPropertyChanged(nameof(this.IsRehabMode));
                this.OnPropertyChanged(nameof(this.IsArtMode));
            });
            this.DeskCalibrateCommand = new RelayCommand(() =>
            {
                if (this.latestBodyFrame != null) this.engine.AppliedModes.Desk.Calibrate(this.latestBodyFrame);
            });
            this.DeskResetSessionCommand = new RelayCommand(() => this.engine.AppliedModes.Desk.ResetSession());
            this.WorkshopPresetCommand = new RelayCommand(p =>
            {
                string key = Convert.ToString(p);
                if (key == "shop") this.engine.AppliedModes.Workshop.SelectPreset("10m Shop Timer", 600);
                else if (key == "print") this.engine.AppliedModes.Workshop.SelectPreset("30m Print Check", 1800);
                else this.engine.AppliedModes.Workshop.SelectPreset("5m Epoxy Cure", 300);
                this.RefreshWorkshopChecklist(this.engine.AppliedModes.Workshop.GetState());
            });
            this.WorkshopStartPauseCommand = new RelayCommand(() => this.engine.AppliedModes.Workshop.StartPauseTimer());
            this.WorkshopResetCommand = new RelayCommand(() => this.engine.AppliedModes.Workshop.ResetTimer());
            this.WorkshopToggleCheckCommand = new RelayCommand(p =>
            {
                this.engine.AppliedModes.Workshop.ToggleChecklistItem(Convert.ToString(p));
                this.RefreshWorkshopChecklist(this.engine.AppliedModes.Workshop.GetState());
            });
            this.SentryToggleArmCommand = new RelayCommand(() =>
            {
                this.engine.AppliedModes.Sentry.IsArmed = !this.engine.AppliedModes.Sentry.IsArmed;
                this.sentryState = this.engine.AppliedModes.Sentry.GetState();
                this.OnPropertyChanged(nameof(this.SentryArmButtonText));
                this.OnPropertyChanged(nameof(this.SentryIsArmed));
                this.OnPropertyChanged(nameof(this.SentryStatusText));
            });
            this.SentryClearEventsCommand = new RelayCommand(() =>
            {
                this.engine.AppliedModes.Sentry.ClearEvents();
                this.SentryEvents.Clear();
            });
            this.RehabResetCommand = new RelayCommand(() => this.engine.AppliedModes.Rehab.ResetSession());
            this.RefreshWorkshopChecklist(this.engine.AppliedModes.Workshop.GetState());

            this.LaunchVoiceDaemonCommand = new RelayCommand(this.LaunchVoiceDaemon);
            this.CheckVoiceHealthCommand = new RelayCommand(() =>
            {
                var _ = this.RunAsyncTask("Checking Voice Daemon", () => this.engine.Voice.CheckDaemonHealthAsync(),
                    ok => ok ? "Voice Daemon ONLINE" : "Voice Daemon OFFLINE", 8000);
            });
            this.RefreshOllamaModelsCommand = new RelayCommand(() =>
            {
                var _ = this.RunAsyncTask("Refreshing Ollama models", () => this.RefreshOllamaModelsAsync(), 8000);
            });
            this.VoiceSpeakTestCommand = new RelayCommand(() =>
            {
                string txt = this.voiceTestPrompt;
                var _ = this.RunAsyncTask("Synthesizing speech", () => this.engine.Voice.SynthesizeOrDispatchAsync(txt),
                    r => r.Succeeded ? ("Spoke via " + r.EngineUsed + " (" + r.LatencyMs + " ms)") : ("Speech error: " + r.ErrorMessage), 20000);
            });
            this.VoiceAskAiCommand = new RelayCommand(() =>
            {
                if (this.isAiBusy) return;
                string prompt = this.voiceTestPrompt;
                string ctx = string.Format("Profile={0}, Users={1}, Dist={2:0.00}m, Tilt={3}deg, SentryArmed={4}",
                    this.activeProfile, this.activeUsers, this.primaryUserDistanceMeters, this.currentTiltAngle, this.sentryState.IsArmed);
                var _ = this.AskAiTrackedAsync(prompt, ctx);
            });

            this.LaunchUpscaleDaemonCommand = new RelayCommand(this.LaunchUpscaleDaemon);
            this.CheckUpscaleHealthCommand = new RelayCommand(() => { var _ = this.engine.SuperRes.CheckDaemonHealthAsync(); });
            this.ToggleFrameRecordingCommand = new RelayCommand(() =>
            {
                if (this.engine.SuperRes.IsRecording)
                {
                    var st = this.engine.SuperRes.StopRecording();
                    if (!string.IsNullOrEmpty(st.OutputFolder)) this.UpscaleInputPath = st.OutputFolder;
                }
                else
                {
                    this.engine.SuperRes.StartRecording(this.recordingsDirectory, this.selectedUpscaleFrameKind);
                }
            });
            this.UseLatestRecordingCommand = new RelayCommand(() =>
            {
                var rs = this.engine.SuperRes.GetRecordingStatus();
                if (!string.IsNullOrEmpty(rs.OutputFolder)) this.UpscaleInputPath = rs.OutputFolder;
            });
            this.StartUpscaleJobCommand = new RelayCommand(() =>
            {
                var req = new UpscaleJobRequest
                {
                    InputPath = this.upscaleInputPath,
                    TargetResolution = this.selectedUpscaleResolution,
                    FramingMode = this.selectedUpscaleFraming,
                    FrameKind = this.selectedUpscaleFrameKind,
                    QualityTier = this.selectedUpscaleTier,
                    ModelName = this.selectedUpscaleModel,
                    EnableTemporalOpticalFlow = this.upscaleTemporalEnabled,
                    TemporalBlendStrength = this.upscaleTemporalBlend,
                    RcasSharpness = this.upscaleRcasSharpness,
                    TileSize = this.selectedUpscaleTileSize
                };
                var _ = this.engine.SuperRes.StartJobAsync(req);
            });
            this.CancelUpscaleJobCommand = new RelayCommand(() => { var _ = this.engine.SuperRes.CancelCurrentJobAsync(); });
            this.OpenUpscaleOutputCommand = new RelayCommand(() =>
            {
                string p = this.upscaleJobStatus.OutputPath;
                string dir = !string.IsNullOrEmpty(p) ? (Directory.Exists(p) ? p : Path.GetDirectoryName(p)) : this.recordingsDirectory;
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", dir); } catch { }
                }
            });
            this.UpscaleAvailableModels = new ObservableCollection<string> { "RealESRGANx4_fp16.onnx", "realesr-general-x4v3.onnx" };
            this.InstalledOllamaModels = new ObservableCollection<string> { "gemma3:1b", "llama3.2:3b", "qwen2:0.5b" };

            this.ApplyCapabilities(this.engine.Capabilities);
            this.StatusMessage = "Connecting to sensor in background...";
            var _initEngine = this.InitializeEngineAsync();

            // Discover local Ollama models in background so Workspace 5 dropdown is populated instantly
            var _initOllama = this.RefreshOllamaModelsAsync();
        }

        private async System.Threading.Tasks.Task InitializeEngineAsync()
        {
            await System.Threading.Tasks.Task.Run(() => this.engine.Start(autoFallbackToDemo: true));
            var _op = this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.ApplyCapabilities(this.engine.Capabilities);
                this.ApplyDeviceAudit(this.engine.LatestDeviceAudit);
                this.isDemoMode = this.engine.IsDemoMode;
                if (!this.supportsNearMode && !this.isDemoMode && this.activeProfile == PhysicalSetupProfile.Desk)
                {
                    this.tiltSliderValue = 0;
                    this.OnPropertyChanged(nameof(this.TiltSliderValue));
                }
                this.OnPropertyChanged(nameof(this.IsDemoMode));
                this.OnPropertyChanged(nameof(this.SourceBadgeText));
            }));
        }

        public ObservableCollection<string> EventLogs { get; }
        public ObservableCollection<string> SpeechTranscripts { get; }
        public ObservableCollection<string> BridgeAuditLogs { get; }
        public ObservableCollection<string> SentryEvents { get; }
        public ObservableCollection<WorkshopChecklistItem> WorkshopChecklist { get; }
        public ObservableCollection<CameraDeviceProfile> AvailableCameraDevices { get; }
        public ObservableCollection<string> ActiveDeviceFormats { get; }
        public ObservableCollection<string> ActiveDeviceControls { get; }
        public ObservableCollection<WorkspaceUtilizationEntry> ActiveDeviceWorkspaceMatrix { get; }
        public ObservableCollection<WorkspaceDescriptor> Workspaces { get; }

        public Array RehabDrills { get; } = Enum.GetValues(typeof(RehabDrillKind));
        public Array HollywoodVoiceTiers { get; } = Enum.GetValues(typeof(HollywoodVoiceTier));
        public Array CloudVoiceProviders { get; } = Enum.GetValues(typeof(CloudVoiceProvider));
        public string[] KokoroVoicePresets { get; } = HollywoodVoiceEngine.KokoroVoicePresets;
        public Array UpscaleResolutions { get; } = Enum.GetValues(typeof(UpscaleTargetResolution));
        public Array UpscaleFramings { get; } = Enum.GetValues(typeof(UpscaleFramingMode));
        public Array UpscaleFrameKinds { get; } = Enum.GetValues(typeof(UpscaleFrameKind));
        public Array UpscaleQualityTiers { get; } = Enum.GetValues(typeof(UpscaleQualityTier));
        public int[] UpscaleTileSizes { get; } = { 256, 384, 512 };
        public ObservableCollection<string> UpscaleAvailableModels { get; }
        public ObservableCollection<string> InstalledOllamaModels { get; }

        public Array ColorModes { get; } = Enum.GetValues(typeof(ColorVisualMode));
        public Array DepthResolutions { get; } = Enum.GetValues(typeof(DepthResolutionMode));
        public Array DepthRenderModes { get; } = Enum.GetValues(typeof(DepthRenderMode));
        public Array SmoothingPresets { get; } = Enum.GetValues(typeof(SkeletonSmoothingPreset));
        public Array GreenScreenBackdrops { get; } = Enum.GetValues(typeof(GreenScreenBackdrop));
        public Array FusionRenderModes { get; } = Enum.GetValues(typeof(FusionRenderMode));

        public ICommand ApplyProfileCommand { get; }
        public ICommand SelectWorkspaceCommand { get; }
        public ICommand SetLayoutCommand { get; }
        public ICommand SetTiltPresetCommand { get; }
        public ICommand CaptureSnapshotCommand { get; }
        public ICommand ToggleDeckCommand { get; }
        public ICommand OpenLogsCommand { get; }
        public ICommand ToggleInspectorCommand { get; }
        public ICommand RefreshCameraDevicesCommand { get; }
        public ICommand ExportDeviceAuditCommand { get; }

        // Universal Camera Selector & Inspector Properties (v1.3)
        public string SelectedCameraDeviceId
        {
            get { return this.selectedCameraDeviceId; }
            set
            {
                if (!this.suppressCameraSwitch && !string.IsNullOrEmpty(value) && !string.Equals(this.selectedCameraDeviceId, value, StringComparison.OrdinalIgnoreCase))
                {
                    this.selectedCameraDeviceId = value;
                    bool targetDemo = string.Equals(value, CameraDeviceInspector.DemoDeviceId, StringComparison.OrdinalIgnoreCase);
                    this.isDemoMode = targetDemo;
                    this.OnPropertyChanged();
                    this.OnPropertyChanged(nameof(this.IsDemoMode));
                    this.OnPropertyChanged(nameof(this.SourceBadgeText));
                    this.ClearTransientBitmaps(targetDemo ? "Starting Demo Sim..." : "Switching camera device...");
                    this.StatusMessage = "Switching camera device...";
                    var _ = this.SwitchCameraDeviceAsync(value);
                }
            }
        }
        public bool IsInspectorExpanded { get { return this.isInspectorExpanded; } set { this.isInspectorExpanded = value; this.OnPropertyChanged(); } }
        public string DeviceAuditSummary { get { return this.deviceAuditSummary; } private set { this.deviceAuditSummary = value; this.OnPropertyChanged(); } }
        public string ActiveDeviceIdentityText { get { return this.activeDeviceIdentityText; } private set { this.activeDeviceIdentityText = value; this.OnPropertyChanged(); } }
        public string ActiveDeviceRecommendation { get { return this.activeDeviceRecommendation; } private set { this.activeDeviceRecommendation = value; this.OnPropertyChanged(); } }
        public ICommand ApplyCameraSettingsCommand { get; }
        public ICommand ToggleBodyRecordingCommand { get; }
        public ICommand SaveCutoutCommand { get; }
        public ICommand SelectSpeechRuntimeCommand { get; }
        public ICommand SelectFusionPresetCommand { get; }
        public ICommand StartFusionCommand { get; }
        public ICommand PauseFusionCommand { get; }
        public ICommand ResetFusionCommand { get; }
        public ICommand ExportFusionCommand { get; }
        public ICommand ToggleBridgeCommand { get; }
        public ICommand OpenDashboardCommand { get; }
        public ICommand SelectAppliedModeCommand { get; }
        public ICommand DeskCalibrateCommand { get; }
        public ICommand DeskResetSessionCommand { get; }
        public ICommand WorkshopPresetCommand { get; }
        public ICommand WorkshopStartPauseCommand { get; }
        public ICommand WorkshopResetCommand { get; }
        public ICommand WorkshopToggleCheckCommand { get; }
        public ICommand SentryToggleArmCommand { get; }
        public ICommand SentryClearEventsCommand { get; }
        public ICommand RehabResetCommand { get; }
        public ICommand LaunchVoiceDaemonCommand { get; }
        public ICommand CheckVoiceHealthCommand { get; }
        public ICommand RefreshOllamaModelsCommand { get; }
        public ICommand VoiceSpeakTestCommand { get; }
        public ICommand VoiceAskAiCommand { get; }
        public ICommand LaunchUpscaleDaemonCommand { get; }
        public ICommand CheckUpscaleHealthCommand { get; }
        public ICommand ToggleFrameRecordingCommand { get; }
        public ICommand UseLatestRecordingCommand { get; }
        public ICommand StartUpscaleJobCommand { get; }
        public ICommand CancelUpscaleJobCommand { get; }
        public ICommand OpenUpscaleOutputCommand { get; }

        // Super-Resolution & Mastering Studio Properties (v1.2)
        public bool UpscaleDaemonConnected => this.upscaleDaemonStatus.DaemonConnected;
        public string UpscaleDaemonBadge => this.upscaleDaemonStatus.DaemonConnected ? ("GPU: " + this.upscaleDaemonStatus.ActiveProvider) : "SCALER DAEMON: STANDBY";
        public string RecorderStatusText => this.recorderStatus.StatusMessage;
        public string RecorderToggleText => this.recorderStatus.IsRecording ? "STOP RECORDING" : "RECORD FRAMES";
        public string UpscaleInputPath { get { return this.upscaleInputPath; } set { this.upscaleInputPath = value; this.OnPropertyChanged(); } }
        public UpscaleTargetResolution SelectedUpscaleResolution { get { return this.selectedUpscaleResolution; } set { this.selectedUpscaleResolution = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.UpscaleOutputDimensionsLabel)); } }
        public UpscaleFramingMode SelectedUpscaleFraming { get { return this.selectedUpscaleFraming; } set { this.selectedUpscaleFraming = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.UpscaleOutputDimensionsLabel)); } }
        public UpscaleFrameKind SelectedUpscaleFrameKind { get { return this.selectedUpscaleFrameKind; } set { this.selectedUpscaleFrameKind = value; this.OnPropertyChanged(); } }
        public UpscaleQualityTier SelectedUpscaleTier { get { return this.selectedUpscaleTier; } set { this.selectedUpscaleTier = value; this.OnPropertyChanged(); } }
        public string SelectedUpscaleModel { get { return this.selectedUpscaleModel; } set { this.selectedUpscaleModel = value; this.OnPropertyChanged(); } }
        public bool UpscaleTemporalEnabled { get { return this.upscaleTemporalEnabled; } set { this.upscaleTemporalEnabled = value; this.OnPropertyChanged(); } }
        public double UpscaleTemporalBlend { get { return this.upscaleTemporalBlend; } set { this.upscaleTemporalBlend = value; this.OnPropertyChanged(); } }
        public double UpscaleRcasSharpness { get { return this.upscaleRcasSharpness; } set { this.upscaleRcasSharpness = value; this.OnPropertyChanged(); } }
        public int SelectedUpscaleTileSize { get { return this.selectedUpscaleTileSize; } set { this.selectedUpscaleTileSize = value; this.OnPropertyChanged(); } }
        public string UpscaleOutputDimensionsLabel => UpscaleGeometry.FormatDimensions(this.selectedUpscaleResolution, this.selectedUpscaleFraming);
        public string UpscaleJobStateBadge => this.upscaleJobStatus.State.ToUpperInvariant();
        public double UpscaleJobProgress => this.upscaleJobStatus.ProgressPercent;
        public string UpscaleJobMessage => this.upscaleJobStatus.Message;
        public string UpscaleJobFramesLabel => string.Format("{0} / {1}", this.upscaleJobStatus.CurrentFrame, this.upscaleJobStatus.TotalFrames);
        public string UpscaleJobFpsLabel => string.Format("{0:0.00} fps", this.upscaleJobStatus.FramesPerSecond);
        public string UpscaleJobEtaLabel => string.Format("{0:0.0} s", this.upscaleJobStatus.EtaSeconds);
        public string UpscaleBackendLabel => string.IsNullOrEmpty(this.upscaleJobStatus.BackendUsed) ? "Backend: awaiting job" : "Backend: " + this.upscaleJobStatus.BackendUsed;
        public string UpscaleOutputPathLabel => string.IsNullOrEmpty(this.upscaleJobStatus.OutputPath) ? string.Empty : "Output: " + this.upscaleJobStatus.OutputPath;

        // Hollywood Voice Stack Properties (v1.1)
        public bool VoiceDaemonConnected => this.voiceStatus.DaemonConnected;
        public string VoiceDaemonBadge => this.voiceStatus.DaemonConnected ? "DAEMON: ONLINE" : "DAEMON: STANDBY";
        public string VoiceLatencyLabel => this.voiceStatus.LastLatencyMs > 0 ? string.Format("LATENCY: {0} ms", this.voiceStatus.LastLatencyMs) : "LATENCY: -- ms";
        public string VoiceStatusText => this.voiceStatus.StatusMessage;
        public string VoiceLastReplyText => string.IsNullOrEmpty(this.voiceStatus.LastReply) ? string.Empty : "AI: " + this.voiceStatus.LastReply;
        public string VoiceTestPrompt { get { return this.voiceTestPrompt; } set { this.voiceTestPrompt = value; this.OnPropertyChanged(); } }
        public HollywoodVoiceTier SelectedVoiceTier { get { return this.engine.Voice.Config.ActiveTier; } set { this.engine.Voice.SelectTier(value); this.OnPropertyChanged(); } }
        public string SelectedKokoroVoice { get { return this.engine.Voice.Config.KokoroVoiceId; } set { var c = this.engine.Voice.Config; c.KokoroVoiceId = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public double VoiceSpeed { get { return this.engine.Voice.Config.SpeechSpeed; } set { var c = this.engine.Voice.Config; c.SpeechSpeed = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public bool VoiceSpokenConfirmations { get { return this.engine.Voice.Config.SpokenConfirmationsEnabled; } set { var c = this.engine.Voice.Config; c.SpokenConfirmationsEnabled = value; this.engine.Voice.UpdateConfig(c, false); this.OnPropertyChanged(); } }
        public bool VoiceOllamaEnabled { get { return this.engine.Voice.Config.EnableOllamaChat; } set { var c = this.engine.Voice.Config; c.EnableOllamaChat = value; this.engine.Voice.UpdateConfig(c, false); this.OnPropertyChanged(); } }
        public bool VoiceOllamaCpuMode { get { return this.engine.Voice.Config.OllamaCpuMode; } set { var c = this.engine.Voice.Config; c.OllamaCpuMode = value; this.engine.Voice.UpdateConfig(c, false); this.OnPropertyChanged(); } }
        public string VoiceOllamaModel { get { return this.engine.Voice.Config.OllamaModel; } set { var c = this.engine.Voice.Config; c.OllamaModel = value; this.engine.Voice.UpdateConfig(c, false); this.OnPropertyChanged(); } }
        public CloudVoiceProvider SelectedCloudProvider { get { return this.engine.Voice.Config.CloudProvider; } set { var c = this.engine.Voice.Config; c.CloudProvider = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public string VoiceChatterboxUrl { get { return this.engine.Voice.Config.ChatterboxEndpoint; } set { var c = this.engine.Voice.Config; c.ChatterboxEndpoint = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public string VoiceElevenLabsKey { get { return this.engine.Voice.Config.ElevenLabsApiKey; } set { var c = this.engine.Voice.Config; c.ElevenLabsApiKey = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public string VoiceCartesiaKey { get { return this.engine.Voice.Config.CartesiaApiKey; } set { var c = this.engine.Voice.Config; c.CartesiaApiKey = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }
        public string VoiceGeminiKey { get { return this.engine.Voice.Config.GeminiApiKey; } set { var c = this.engine.Voice.Config; c.GeminiApiKey = value; this.engine.Voice.UpdateConfig(c); this.OnPropertyChanged(); } }

        // Phase 4 Applied Modes Properties
        public bool IsDeskMode => this.selectedAppliedMode == AppliedModeKind.DeskCompanion;
        public bool IsWorkshopMode => this.selectedAppliedMode == AppliedModeKind.WorkshopDisplay;
        public bool IsSentryMode => this.selectedAppliedMode == AppliedModeKind.SpatialSentry;
        public bool IsRehabMode => this.selectedAppliedMode == AppliedModeKind.RehabKinetics;
        public bool IsArtMode => this.selectedAppliedMode == AppliedModeKind.InteractiveArt;

        public double DeskPostureScore => this.deskState.PostureScore;
        public bool DeskTooNearActive => this.deskState.TooNearLeaningIn;
        public string DeskStatusText => this.deskState.StatusMessage;
        public string DeskDistanceText => string.Format("{0:0.00} m", this.deskState.DistanceMeters);
        public string DeskEyeStrainText => string.Format("{0:0.0} min", this.deskState.EyeStrainMinutes);
        public string DeskAbsenceText => string.Format("{0:0} s", this.deskState.AbsenceSeconds);
        public string DeskSessionText => string.Format("Active Session: {0:00}:{1:00}", (int)(this.deskState.SessionSeconds / 60), (int)(this.deskState.SessionSeconds % 60));
        public bool DeskAutoTiltEnabled { get { return this.engine.AppliedModes.Desk.AutoTiltEnabled; } set { this.engine.AppliedModes.Desk.AutoTiltEnabled = value; this.OnPropertyChanged(); } }
        public bool DeskAutoLockArmed { get { return this.engine.AppliedModes.Desk.AutoLockArmed; } set { this.engine.AppliedModes.Desk.AutoLockArmed = value; this.OnPropertyChanged(); } }

        public string WorkshopTimerName => this.workshopState.ActiveTimerName;
        public string WorkshopTimerDisplay => string.Format("{0:00}:{1:00}", (int)(this.workshopState.RemainingSeconds / 60), (int)(this.workshopState.RemainingSeconds % 60));
        public double WorkshopTimerPercent => this.workshopState.TotalSeconds > 0 ? Math.Max(0, Math.Min(100, (this.workshopState.RemainingSeconds / this.workshopState.TotalSeconds) * 100.0)) : 0;
        public string WorkshopZoneLabel => string.Format("ZONE: {0} ({1:0.00}×)", this.workshopState.AdaptiveZone, this.workshopState.UiScaleFactor);
        public bool WorkshopVoiceFallback => this.workshopState.VoiceOnlyFallback;
        public string WorkshopStatusText => this.workshopState.StatusMessage;

        public SpatialSentryState LatestSentryState => this.sentryState;
        public string SentryArmButtonText => this.sentryState.IsArmed ? "DISARM SENTRY" : "ARM SENTRY (1–4 m)";
        public string SentryStatusText => this.sentryState.StatusMessage;
        public double SentryMinDepth { get { return this.engine.AppliedModes.Sentry.MinDepthMeters; } set { this.engine.AppliedModes.Sentry.MinDepthMeters = value; this.OnPropertyChanged(); } }
        public double SentryMaxDepth { get { return this.engine.AppliedModes.Sentry.MaxDepthMeters; } set { this.engine.AppliedModes.Sentry.MaxDepthMeters = value; this.OnPropertyChanged(); } }
        public double SentryMinHeight { get { return this.engine.AppliedModes.Sentry.MinHeightMeters; } set { this.engine.AppliedModes.Sentry.MinHeightMeters = value; this.OnPropertyChanged(); } }

        public RehabDrillKind SelectedRehabDrill { get { return this.engine.AppliedModes.Rehab.SelectedDrill; } set { this.engine.AppliedModes.Rehab.SelectedDrill = value; this.OnPropertyChanged(); } }
        public int RehabRepCount => this.rehabState.RepCount;
        public double RehabLeftPeakRom => this.rehabState.LeftPeakRomDeg;
        public double RehabRightPeakRom => this.rehabState.RightPeakRomDeg;
        public double RehabSymmetryPercent => this.rehabState.SymmetryPercent;
        public bool RehabInferredSkipped => this.rehabState.InferredFrameSkipped;
        public string RehabPhaseLabel => this.rehabState.PhaseLabel;
        public string RehabLeftRomLabel => string.Format("LEFT CURRENT: {0:0}°  |  PEAK ROM: {1:0}°", this.rehabState.LeftCurrentDeg, this.rehabState.LeftPeakRomDeg);
        public string RehabRightRomLabel => string.Format("RIGHT CURRENT: {0:0}°  |  PEAK ROM: {1:0}°", this.rehabState.RightCurrentDeg, this.rehabState.RightPeakRomDeg);
        public string RehabStatusText => this.rehabState.StatusMessage;

        public InteractiveArtState LatestArtState => this.artState;
        public string ArtMidiNoteName => this.artState.MidiNoteName;
        public string ArtMidiDetail => string.Format("MIDI {0}  ·  VEL {1}", this.artState.MidiNote, this.artState.MidiVelocity);
        public string ArtPlayersLabel => string.Format("Active Players (PlayerIndex): {0} / 6", this.artState.ActivePlayerCount);
        public double ArtMotionEnergy => this.artState.MotionEnergy;
        public string ArtStatusText => this.artState.StatusMessage;

        public bool IsBridgeRunning { get { return this.isBridgeRunning; } private set { this.isBridgeRunning = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.BridgeStatusBadge)); this.OnPropertyChanged(nameof(this.BridgeTopPillText)); this.OnPropertyChanged(nameof(this.BridgeToggleButtonText)); } }
        public bool IsAgentActive { get { return this.isAgentActive; } private set { this.isAgentActive = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.AgentTopPillText)); } }
        public string BridgeStatusBadge => this.isBridgeRunning ? "ONLINE" : "OFFLINE";
        public string BridgeTopPillText => this.isBridgeRunning ? "Bridge: ON" : "Bridge: OFF";
        public string BridgeToggleButtonText => this.isBridgeRunning ? "STOP BRIDGE" : "START BRIDGE";
        public string AgentTopPillText => this.isAgentActive ? "Agent: ACTIVE" : "Agent: IDLE";
        public string BridgeEndpointsText { get { return this.bridgeEndpointsText; } private set { this.bridgeEndpointsText = value; this.OnPropertyChanged(); } }
        public string BridgeMetricsText { get { return this.bridgeMetricsText; } private set { this.bridgeMetricsText = value; this.OnPropertyChanged(); } }
        public string BridgeOscPacketsLabel => string.Format("OSC Packets Sent: {0:N0}", this.bridgeOscPackets);

        public int BridgePort { get { return this.bridgeConfig.Port; } set { this.bridgeConfig.Port = Math.Max(1024, Math.Min(65535, value)); this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeAllowLan { get { return this.bridgeConfig.AllowLanAccess; } set { this.bridgeConfig.AllowLanAccess = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public string BridgeBearerToken { get { return this.bridgeConfig.BearerToken; } set { this.bridgeConfig.BearerToken = value ?? string.Empty; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeAllowTelemetry { get { return this.bridgeConfig.AllowTelemetryRead; } set { this.bridgeConfig.AllowTelemetryRead = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeAllowCamera { get { return this.bridgeConfig.AllowCameraCaptures; } set { this.bridgeConfig.AllowCameraCaptures = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeAllowAudio { get { return this.bridgeConfig.AllowAudioTranscripts; } set { this.bridgeConfig.AllowAudioTranscripts = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeAllowHardware { get { return this.bridgeConfig.AllowHardwareControl; } set { this.bridgeConfig.AllowHardwareControl = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public bool BridgeOscEnabled { get { return this.bridgeConfig.OscEnabled; } set { this.bridgeConfig.OscEnabled = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public string BridgeOscHost { get { return this.bridgeConfig.OscTargetHost; } set { this.bridgeConfig.OscTargetHost = value; this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }
        public int BridgeOscPort { get { return this.bridgeConfig.OscTargetPort; } set { this.bridgeConfig.OscTargetPort = Math.Max(1, Math.Min(65535, value)); this.bridgeServer.UpdateConfig(this.bridgeConfig); this.OnPropertyChanged(); } }

        public void ToggleBridge()
        {
            if (this.bridgeServer.IsRunning)
            {
                this.bridgeServer.Stop();
            }
            else
            {
                this.bridgeServer.Start(this.bridgeConfig);
            }
        }

        public WriteableBitmap ColorBitmap
        {
            get { return this.colorBitmap; }
            private set { this.colorBitmap = value; this.OnPropertyChanged(); }
        }

        public WriteableBitmap DepthBitmap
        {
            get { return this.depthBitmap; }
            private set { this.depthBitmap = value; this.OnPropertyChanged(); }
        }

        public WriteableBitmap MatteBitmap
        {
            get { return this.matteBitmap; }
            private set { this.matteBitmap = value; this.OnPropertyChanged(); }
        }

        public WriteableBitmap FusionBitmap
        {
            get { return this.fusionBitmap; }
            private set { this.fusionBitmap = value; this.OnPropertyChanged(); }
        }

        public string MatteStatusText { get { return this.matteStatusText; } private set { this.matteStatusText = value; this.OnPropertyChanged(); } }
        public bool IsMatteActive { get { return this.isMatteActive; } private set { if (this.isMatteActive != value) { this.isMatteActive = value; this.OnPropertyChanged(); } } }
        public double MatteMaxDepthMeters
        {
            get { return this.matteMaxDepthMeters; }
            set
            {
                this.matteMaxDepthMeters = Math.Max(0.9, Math.Min(4.0, value));
                this.engine.BackgroundRemoval.FallbackMaxDepthMm = (int)Math.Round(this.matteMaxDepthMeters * 1000.0);
                this.OnPropertyChanged();
            }
        }
        public GreenScreenBackdrop SelectedBackdrop
        {
            get { return this.selectedBackdrop; }
            set { this.selectedBackdrop = value; this.engine.BackgroundRemoval.Backdrop = value; this.OnPropertyChanged(); }
        }
        public double EdgeFeatherStrength
        {
            get { return this.edgeFeatherStrength; }
            set { this.edgeFeatherStrength = value; this.engine.BackgroundRemoval.EdgeFeatherStrength = value; this.OnPropertyChanged(); }
        }

        // Global Operation / Timeout Status Pill Properties (v1.5.0)
        public string OperationStateLevel { get { return this.operationStateLevel; } private set { this.operationStateLevel = value; this.OnPropertyChanged(); } }
        public string OperationStateText { get { return this.operationStateText; } private set { this.operationStateText = value; this.OnPropertyChanged(); } }
        public bool IsAiBusy { get { return this.isAiBusy; } private set { this.isAiBusy = value; this.OnPropertyChanged(); } }
        public string VoiceAskAiButtonText { get { return this.voiceAskAiButtonText; } private set { this.voiceAskAiButtonText = value; this.OnPropertyChanged(); } }

        // Semantic Workspace State Properties (v1.5.0)
        public bool IsFusionPresetOrbit => this.selectedFusionPreset == FusionPreset.HandheldOrbitObject;
        public bool IsFusionPresetTurntable => this.selectedFusionPreset == FusionPreset.ExperimentalTurntable;
        public bool IsFusionPresetBust => this.selectedFusionPreset == FusionPreset.PortraitHeadBust;
        public bool IsFusionPresetRoom => this.selectedFusionPreset == FusionPreset.RoomCorner;
        public bool IsFusionScanning => this.fusionIsScanning && !this.fusionIsPaused;
        public bool IsFusionPaused => this.fusionIsScanning && this.fusionIsPaused;
        public string FusionScanStateBadge => !this.fusionIsScanning ? "STOPPED" : (this.fusionIsPaused ? "PAUSED" : "SCANNING");
        public bool DeskIsCalibrated => this.deskState != null && this.deskState.IsCalibrated;
        public string DeskCalibratedBadge => this.DeskIsCalibrated ? "● CALIBRATED" : "⚠ UNCALIBRATED";
        public bool WorkshopIsRunning => this.workshopState != null && this.workshopState.IsTimerRunning;
        public bool SentryIsArmed => this.sentryState != null && this.sentryState.IsArmed;
        public bool IsRecorderActive => this.recorderStatus != null && this.recorderStatus.IsRecording;
        public bool ActiveUsersPositive => this.activeUsers > 0;
        public string UpscaleJobLevel
        {
            get
            {
                string st = (this.upscaleJobStatus.State ?? "idle").ToLowerInvariant();
                if (st.Contains("run") || st.Contains("start") || st.Contains("process")) return "Working";
                if (st.Contains("complete") || st.Contains("done")) return "Success";
                if (st.Contains("fail") || st.Contains("error") || st.Contains("cancel")) return "Fault";
                return "Idle";
            }
        }

        private void NotifyFusionPresetStates()
        {
            this.OnPropertyChanged(nameof(this.IsFusionPresetOrbit));
            this.OnPropertyChanged(nameof(this.IsFusionPresetTurntable));
            this.OnPropertyChanged(nameof(this.IsFusionPresetBust));
            this.OnPropertyChanged(nameof(this.IsFusionPresetRoom));
        }

        private void BeginOperation(string label, out int seq)
        {
            seq = Interlocked.Increment(ref this.operationSeq);
            this.activeOperationLabel = label;
            this.activeOperationStartUtc = DateTime.UtcNow;
            this.OperationStateLevel = "Working";
            this.OperationStateText = "● " + label + "... (0.0s)";
            if (this.operationTickTimer == null)
            {
                this.operationTickTimer = new Timer(this.OnOperationTick, null, 200, 200);
            }
        }

        private void OnOperationTick(object state)
        {
            if (this.operationStateLevel != "Working") return;
            double secs = (DateTime.UtcNow - this.activeOperationStartUtc).TotalSeconds;
            string text = string.Format("● {0}... ({1:0.0}s)", this.activeOperationLabel, secs);
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                if (this.operationStateLevel == "Working")
                {
                    this.OperationStateText = text;
                }
            }));
        }

        private void EndOperation(int seq, string level, string message)
        {
            if (seq != Volatile.Read(ref this.operationSeq)) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                if (seq != Volatile.Read(ref this.operationSeq)) return;
                this.OperationStateLevel = level;
                this.OperationStateText = message;
            }));
            if (level == "Success")
            {
                System.Threading.Tasks.Task.Delay(3200).ContinueWith(_ =>
                {
                    if (seq == Volatile.Read(ref this.operationSeq))
                    {
                        this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
                        {
                            if (seq == Volatile.Read(ref this.operationSeq))
                            {
                                this.OperationStateLevel = "Ready";
                                this.OperationStateText = "● READY";
                            }
                        }));
                    }
                });
            }
        }

        private async System.Threading.Tasks.Task RunOperationAsync(string label, Func<string> work, int timeoutMs = 15000)
        {
            int seq;
            this.BeginOperation(label, out seq);
            try
            {
                var task = System.Threading.Tasks.Task.Run(work);
                var winner = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(timeoutMs));
                if (winner != task)
                {
                    DiagnosticTraceLogger.Instance.WritePerf("TIMEOUT", label + " exceeded " + timeoutMs + " ms");
                    this.EndOperation(seq, "Fault", "✖ TIMEOUT: " + label + " (>" + (timeoutMs / 1000) + "s)");
                    return;
                }
                string doneMsg = await task;
                this.EndOperation(seq, "Success", "✓ " + (string.IsNullOrEmpty(doneMsg) ? label + " done" : doneMsg));
            }
            catch (Exception ex)
            {
                DiagnosticTraceLogger.Instance.LogException("OP", label, ex);
                this.EndOperation(seq, "Fault", "✖ " + label + ": " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task RunAsyncTask(string label, Func<System.Threading.Tasks.Task> work, int timeoutMs = 15000)
        {
            int seq;
            this.BeginOperation(label, out seq);
            try
            {
                var task = work();
                var winner = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(timeoutMs));
                if (winner != task)
                {
                    this.EndOperation(seq, "Fault", "✖ TIMEOUT: " + label);
                    return;
                }
                await task;
                this.EndOperation(seq, "Success", "✓ " + label + " done");
            }
            catch (Exception ex)
            {
                this.EndOperation(seq, "Fault", "✖ " + label + ": " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task RunAsyncTask<T>(string label, Func<System.Threading.Tasks.Task<T>> work, Func<T, string> summary, int timeoutMs = 15000)
        {
            int seq;
            this.BeginOperation(label, out seq);
            try
            {
                var task = work();
                var winner = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(timeoutMs));
                if (winner != task)
                {
                    this.EndOperation(seq, "Fault", "✖ TIMEOUT: " + label);
                    return;
                }
                T res = await task;
                this.EndOperation(seq, "Success", "✓ " + (summary != null ? summary(res) : label + " done"));
            }
            catch (Exception ex)
            {
                this.EndOperation(seq, "Fault", "✖ " + label + ": " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task AskAiTrackedAsync(string prompt, string ctx)
        {
            this.IsAiBusy = true;
            this.VoiceAskAiButtonText = "THINKING...";
            int seq;
            this.BeginOperation("Asking Ollama AI", out seq);
            try
            {
                var task = this.engine.Voice.ProcessUtteranceAsync(prompt, () => ctx);
                var winner = await System.Threading.Tasks.Task.WhenAny(task, System.Threading.Tasks.Task.Delay(35000));
                if (winner != task)
                {
                    this.EndOperation(seq, "Fault", "✖ Ollama AI timed out (>35s)");
                    return;
                }
                string reply = await task;
                bool isErr = reply != null && reply.StartsWith("Ollama error", StringComparison.OrdinalIgnoreCase);
                this.EndOperation(seq, isErr ? "Fault" : "Success", isErr ? ("✖ " + reply) : "✓ AI replied");
            }
            catch (Exception ex)
            {
                this.EndOperation(seq, "Fault", "✖ AI error: " + ex.Message);
            }
            finally
            {
                this.IsAiBusy = false;
                this.VoiceAskAiButtonText = "ASK COCKPIT AI";
            }
        }

        public bool IsSpeechOption1 => this.selectedSpeechRuntime == SpeechRuntimeOption.WindowsSystemSpeech;
        public bool IsSpeechOption2 => this.selectedSpeechRuntime == SpeechRuntimeOption.KinectSpeechV11;
        public bool IsSpeechOption3 => this.selectedSpeechRuntime == SpeechRuntimeOption.LocalAiWhisperPcm;
        public string AudioRuntimeStatus { get { return this.audioRuntimeStatus; } private set { this.audioRuntimeStatus = value; this.OnPropertyChanged(); } }
        public int PcmBufferedMs { get { return this.pcmBufferedMs; } private set { this.pcmBufferedMs = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.PcmBufferLabel)); } }
        public string PcmBufferLabel => string.Format("16 kHz PCM Ring Buffer: {0:0.0} / 10.0 s", this.pcmBufferedMs / 1000.0);
        public string AudioReArmLabel => string.Format("Audio Auto-ReArm Recovery Count: {0}", this.audioReArmCount);
        public string EchoCancellationLabel => this.echoCancellationEnabled ? "AEC ON" : "AEC OFF";
        public bool EchoCancellationEnabled
        {
            get { return this.echoCancellationEnabled; }
            set
            {
                this.echoCancellationEnabled = value;
                this.OnPropertyChanged();
                var _ = this.RunOperationAsync("Updating AEC", () => { this.engine.AudioSpeech.EchoCancellationEnabled = value; return value ? "AEC ON" : "AEC OFF"; });
            }
        }
        public bool NoiseSuppressionEnabled
        {
            get { return this.noiseSuppressionEnabled; }
            set
            {
                this.noiseSuppressionEnabled = value;
                this.OnPropertyChanged();
                var _ = this.RunOperationAsync("Updating Noise Suppression", () => { this.engine.AudioSpeech.NoiseSuppressionEnabled = value; return value ? "Noise Suppression ON" : "Noise Suppression OFF"; });
            }
        }

        public double CalibrationOffsetX
        {
            get { return this.calibrationOffsetX; }
            set { this.calibrationOffsetX = value; this.engine.AdaptiveInteraction.CalibrationOffsetX = value; this.OnPropertyChanged(); }
        }
        public double CalibrationOffsetY
        {
            get { return this.calibrationOffsetY; }
            set { this.calibrationOffsetY = value; this.engine.AdaptiveInteraction.CalibrationOffsetY = value; this.OnPropertyChanged(); }
        }

        public FusionRenderMode SelectedFusionRenderMode
        {
            get { return this.selectedFusionRenderMode; }
            set { this.selectedFusionRenderMode = value; this.engine.Fusion.SetRenderMode(value); this.OnPropertyChanged(); }
        }
        public bool FusionPoseFinderEnabled
        {
            get { return this.fusionPoseFinderEnabled; }
            set { this.fusionPoseFinderEnabled = value; this.engine.Fusion.SetPoseFinderEnabled(value); this.OnPropertyChanged(); }
        }
        public float FusionAlignmentEnergy { get { return this.fusionAlignmentEnergy; } private set { this.fusionAlignmentEnergy = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.FusionEnergyText)); } }
        public string FusionEnergyText => string.Format("ICP ENERGY: {0:0.000}", this.fusionAlignmentEnergy);
        public int FusionFramesIntegrated { get { return this.fusionFramesIntegrated; } private set { this.fusionFramesIntegrated = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.FusionFramesLabel)); } }
        public string FusionFramesLabel => string.Format("INTEGRATED: {0} FRAMES", this.fusionFramesIntegrated);
        public float FusionMinClip
        {
            get { return this.fusionMinClip; }
            set { this.fusionMinClip = value; this.engine.Fusion.SetDepthClips(this.fusionMinClip, this.fusionMaxClip); this.OnPropertyChanged(); }
        }
        public float FusionMaxClip
        {
            get { return this.fusionMaxClip; }
            set { this.fusionMaxClip = value; this.engine.Fusion.SetDepthClips(this.fusionMinClip, this.fusionMaxClip); this.OnPropertyChanged(); }
        }
        public string FusionStatusText { get { return this.fusionStatusText; } private set { this.fusionStatusText = value; this.OnPropertyChanged(); } }

        public int SelectedWorkspaceIndex
        {
            get { return this.selectedWorkspaceIndex; }
            set
            {
                if (this.selectedWorkspaceIndex != value)
                {
                    this.selectedWorkspaceIndex = value;
                    int wsTarget = value;
                    var _ = System.Threading.Tasks.Task.Run(() => this.engine.SetActiveWorkspace(wsTarget));
                    this.OnPropertyChanged();
                    this.OnPropertyChanged(nameof(this.IsStreamsWorkspace));
                    this.OnPropertyChanged(nameof(this.SelectedWorkspace));
                }
            }
        }

        public bool IsStreamsWorkspace => this.selectedWorkspaceIndex == 1;

        public WorkspaceDescriptor SelectedWorkspace
        {
            get
            {
                foreach (var ws in this.Workspaces)
                {
                    if (ws.Index == this.selectedWorkspaceIndex) return ws;
                }
                return this.Workspaces[0];
            }
        }

        public ViewportLayoutMode ViewportLayout
        {
            get { return this.viewportLayout; }
            set
            {
                if (this.viewportLayout != value)
                {
                    this.viewportLayout = value;
                    this.OnPropertyChanged();
                    this.OnPropertyChanged(nameof(this.IsSplitLayout));
                    this.OnPropertyChanged(nameof(this.IsSingleColorLayout));
                    this.OnPropertyChanged(nameof(this.IsSingleDepthLayout));
                    this.OnPropertyChanged(nameof(this.IsPipLayout));
                }
            }
        }

        public bool IsSplitLayout => this.viewportLayout == ViewportLayoutMode.SplitCompare;
        public bool IsSingleColorLayout => this.viewportLayout == ViewportLayoutMode.SingleColor;
        public bool IsSingleDepthLayout => this.viewportLayout == ViewportLayoutMode.SingleDepth;
        public bool IsPipLayout => this.viewportLayout == ViewportLayoutMode.PipOverlay;

        public PhysicalSetupProfile ActiveProfile
        {
            get { return this.activeProfile; }
            set { if (this.activeProfile != value) { this.SetProfile(value); } }
        }

        public bool IsDeskProfile => this.activeProfile == PhysicalSetupProfile.Desk;
        public bool IsFullRoomProfile => this.activeProfile == PhysicalSetupProfile.FullRoom;
        public bool IsScanProfile => this.activeProfile == PhysicalSetupProfile.Handheld3DScan;

        public bool IsDemoMode
        {
            get { return this.isDemoMode; }
            set
            {
                if (this.isDemoMode != value)
                {
                    this.isDemoMode = value;
                    this.OnPropertyChanged();
                    this.OnPropertyChanged(nameof(this.SourceBadgeText));
                    this.ClearTransientBitmaps(value ? "Starting Demo Sim..." : "Switching to Live Sensor...");
                    this.StatusMessage = value ? "Starting Demo Sim..." : "Switching to Live Sensor...";
                    var _ = this.SwitchDemoModeAsync(value);
                }
            }
        }

        private async System.Threading.Tasks.Task SwitchDemoModeAsync(bool enableDemo)
        {
            await this.engine.SetDemoModeAsync(enableDemo);
            await this.engine.RefreshCameraDevicesAsync();
            var _op1 = this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.suppressCameraSwitch = true;
                try
                {
                    this.isDemoMode = this.engine.IsDemoMode;
                    this.selectedCameraDeviceId = this.engine.ActiveDeviceId;
                    this.OnPropertyChanged(nameof(this.IsDemoMode));
                    this.OnPropertyChanged(nameof(this.SourceBadgeText));
                    this.OnPropertyChanged(nameof(this.SelectedCameraDeviceId));
                }
                finally { this.suppressCameraSwitch = false; }
            }));
        }

        private async System.Threading.Tasks.Task SwitchCameraDeviceAsync(string deviceId)
        {
            await this.engine.SelectCameraDeviceAsync(deviceId);
            var _op2 = this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.suppressCameraSwitch = true;
                try
                {
                    this.isDemoMode = this.engine.IsDemoMode;
                    this.selectedCameraDeviceId = this.engine.ActiveDeviceId;
                    this.OnPropertyChanged(nameof(this.IsDemoMode));
                    this.OnPropertyChanged(nameof(this.SourceBadgeText));
                    this.OnPropertyChanged(nameof(this.SelectedCameraDeviceId));
                }
                finally { this.suppressCameraSwitch = false; }
            }));
        }

        private void ClearTransientBitmaps(string matteMessage)
        {
            try
            {
                if (this.matteBitmap != null && this.matteBitmap.PixelWidth == 640 && this.matteBitmap.PixelHeight == 480)
                {
                    this.matteBitmap.WritePixels(new Int32Rect(0, 0, 640, 480), this.blankFrameBuffer, 640 * 4, 0);
                }
                if (this.fusionBitmap != null && this.fusionBitmap.PixelWidth == 640 && this.fusionBitmap.PixelHeight == 480)
                {
                    this.fusionBitmap.WritePixels(new Int32Rect(0, 0, 640, 480), this.blankFrameBuffer, 640 * 4, 0);
                }
            }
            catch { }
            this.MatteStatusText = matteMessage;
            this.IsMatteActive = false;
            this.latestBodyFrame = null;
        }

        private async System.Threading.Tasks.Task RefreshOllamaModelsAsync()
        {
            var discovered = await this.engine.Voice.DiscoverOllamaModelsAsync();
            if (discovered == null || discovered.Count == 0) return;
            var _op3 = this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                string current = this.VoiceOllamaModel;
                this.InstalledOllamaModels.Clear();
                foreach (var m in discovered) this.InstalledOllamaModels.Add(m);
                if (!string.IsNullOrEmpty(current) && !discovered.Contains(current))
                {
                    this.VoiceOllamaModel = discovered.Contains("gemma3:1b") ? "gemma3:1b" : discovered[0];
                }
            }));
        }

        public string SourceBadgeText => this.isDemoMode ? "DEMO SIM" : "LIVE USB";

        public ColorVisualMode ColorMode
        {
            get { return this.colorMode; }
            set
            {
                if (this.colorMode != value)
                {
                    this.colorMode = value;
                    this.OnPropertyChanged();
                    this.OnPropertyChanged(nameof(this.IsInfraredMode));
                    var _ = this.RunOperationAsync("Switching color mode", () => { this.engine.SetColorMode(value); return "Color: " + value; });
                }
            }
        }

        public bool IsInfraredMode => this.colorMode == ColorVisualMode.Infrared640x480Fps30;

        public DepthResolutionMode DepthResolution
        {
            get { return this.depthResolution; }
            set
            {
                if (this.depthResolution != value)
                {
                    this.depthResolution = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Switching depth resolution", () => { this.engine.SetDepthResolution(value); return "Depth: " + value; });
                }
            }
        }

        public DepthRenderMode DepthRenderMode
        {
            get { return this.depthRenderMode; }
            set
            {
                if (this.depthRenderMode != value)
                {
                    this.depthRenderMode = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Switching depth shader", () => { this.engine.SetDepthRenderMode(value); return "Render: " + value; });
                }
            }
        }

        public SkeletonSmoothingPreset SmoothingPreset
        {
            get { return this.smoothingPreset; }
            set
            {
                if (this.smoothingPreset != value)
                {
                    this.smoothingPreset = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Updating smoothing", () => { this.engine.SetSmoothingPreset(value); return "Smoothing: " + value; });
                }
            }
        }

        public bool NearModeEnabled
        {
            get { return this.nearModeEnabled; }
            set
            {
                if (this.nearModeEnabled != value)
                {
                    this.nearModeEnabled = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Setting Near Mode", () => { this.engine.SetNearMode(value); return value ? "Near Mode ON" : "Near Mode OFF"; });
                }
            }
        }

        public bool SeatedModeEnabled
        {
            get { return this.seatedModeEnabled; }
            set
            {
                if (this.seatedModeEnabled != value)
                {
                    this.seatedModeEnabled = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Setting tracking mode", () => { this.engine.SetSeatedMode(value); return value ? "Seated 10-Joint ON" : "Standing 20-Joint ON"; });
                }
            }
        }

        public bool SkeletonEnabled
        {
            get { return this.skeletonEnabled; }
            set
            {
                if (this.skeletonEnabled != value)
                {
                    this.skeletonEnabled = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Toggling Skeleton stream", () => { this.engine.SetSkeletonEnabled(value); return value ? "Skeleton ON" : "Skeleton OFF"; });
                }
            }
        }

        public bool IrEmitterOff
        {
            get { return this.irEmitterOff; }
            set
            {
                if (this.irEmitterOff != value)
                {
                    this.irEmitterOff = value;
                    this.OnPropertyChanged();
                    var _ = this.RunOperationAsync("Toggling IR emitter", () => { this.engine.SetIrEmitterOff(value); return value ? "IR Emitter OFF" : "IR Emitter ON"; });
                }
            }
        }

        public bool TacticalCyanIrTint
        {
            get { return this.tacticalCyanIrTint; }
            set
            {
                if (this.tacticalCyanIrTint != value)
                {
                    this.tacticalCyanIrTint = value;
                    this.engine.TacticalCyanIrTint = value;
                    this.OnPropertyChanged();
                }
            }
        }

        public bool IsDeckExpanded
        {
            get { return this.isDeckExpanded; }
            set { if (this.isDeckExpanded != value) { this.isDeckExpanded = value; this.OnPropertyChanged(); } }
        }

        public int TiltSliderValue
        {
            get { return this.tiltSliderValue; }
            set
            {
                if (this.tiltSliderValue != value)
                {
                    this.tiltSliderValue = value;
                    this.engine.RequestTiltAngle(value);
                    this.OnPropertyChanged();
                }
            }
        }

        public int CurrentTiltAngle { get { return this.currentTiltAngle; } private set { this.currentTiltAngle = value; this.OnPropertyChanged(); } }
        public bool IsTiltCoolingDown { get { return this.isTiltCoolingDown; } private set { this.isTiltCoolingDown = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.TiltCooldownLabel)); } }
        public int TiltCooldownRemainingMs { get { return this.tiltCooldownRemainingMs; } private set { this.tiltCooldownRemainingMs = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.TiltCooldownLabel)); } }
        public string TiltCooldownLabel => this.isTiltCoolingDown ? string.Format("COOLDOWN {0:0.0}s", this.tiltCooldownRemainingMs / 1000.0) : "MOTOR READY";

        public double PitchDegrees { get { return this.pitchDegrees; } private set { this.pitchDegrees = value; this.OnPropertyChanged(); } }
        public double RollDegrees { get { return this.rollDegrees; } private set { this.rollDegrees = value; this.OnPropertyChanged(); } }

        public double ColorFps { get { return this.colorFps; } private set { this.colorFps = value; this.OnPropertyChanged(); } }
        public double DepthFps { get { return this.depthFps; } private set { this.depthFps = value; this.OnPropertyChanged(); } }
        public double SkeletonFps { get { return this.skeletonFps; } private set { this.skeletonFps = value; this.OnPropertyChanged(); } }
        public int ActiveUsers { get { return this.activeUsers; } private set { this.activeUsers = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.ActiveUsersPositive)); } }
        public double PrimaryUserDistanceMeters { get { return this.primaryUserDistanceMeters; } private set { this.primaryUserDistanceMeters = value; this.OnPropertyChanged(); } }
        public double MemoryMb { get { return this.memoryMb; } private set { this.memoryMb = value; this.OnPropertyChanged(); } }
        public bool IrWashoutWarning { get { return this.irWashoutWarning; } private set { this.irWashoutWarning = value; this.OnPropertyChanged(); } }
        public bool TooNearWarning { get { return this.tooNearWarning; } private set { this.tooNearWarning = value; this.OnPropertyChanged(); } }
        public bool AudioResetFlash { get { return this.audioResetFlash; } private set { this.audioResetFlash = value; this.OnPropertyChanged(); } }

        public SensorConnectionState ConnectionState { get { return this.connectionState; } private set { this.connectionState = value; this.OnPropertyChanged(); this.OnPropertyChanged(nameof(this.ConnectionBadgeText)); } }
        public string ConnectionBadgeText => this.connectionState.ToString().ToUpperInvariant();
        public string StatusMessage { get { return this.statusMessage; } private set { this.statusMessage = value; this.OnPropertyChanged(); } }
        public string SensorModelName { get { return this.sensorModelName; } private set { this.sensorModelName = value; this.OnPropertyChanged(); } }
        public string SpeechSummary { get { return this.speechSummary; } private set { this.speechSummary = value; this.OnPropertyChanged(); } }
        public string UsbHealthMessage { get { return this.usbHealthMessage; } private set { this.usbHealthMessage = value; this.OnPropertyChanged(); } }
        public UsbHealthLevel UsbHealthLevel { get { return this.usbHealthLevel; } private set { this.usbHealthLevel = value; this.OnPropertyChanged(); } }

        public bool SupportsNearMode { get { return this.supportsNearMode; } private set { this.supportsNearMode = value; this.OnPropertyChanged(); } }
        public bool SupportsIrToggle { get { return this.supportsIrToggle; } private set { this.supportsIrToggle = value; this.OnPropertyChanged(); } }
        public bool SupportsCameraSettings { get { return this.supportsCameraSettings; } private set { this.supportsCameraSettings = value; this.OnPropertyChanged(); } }

        public string RulerPixelText { get { return this.rulerPixelText; } private set { this.rulerPixelText = value; this.OnPropertyChanged(); } }
        public string RulerDepthText { get { return this.rulerDepthText; } private set { this.rulerDepthText = value; this.OnPropertyChanged(); } }
        public string RulerCoordText { get { return this.rulerCoordText; } private set { this.rulerCoordText = value; this.OnPropertyChanged(); } }
        public string RulerPlayerText { get { return this.rulerPlayerText; } private set { this.rulerPlayerText = value; this.OnPropertyChanged(); } }
        public string RulerStatusText { get { return this.rulerStatusText; } private set { this.rulerStatusText = value; this.OnPropertyChanged(); } }
        public string LatestLogText { get { return this.latestLogText; } private set { this.latestLogText = value; this.OnPropertyChanged(); } }

        // Pro Camera Settings
        public bool CamAutoExposure { get { return this.camAutoExposure; } set { this.camAutoExposure = value; this.OnPropertyChanged(); this.PushCameraSettings(); } }
        public double CamExposureTime { get { return this.camExposureTime; } set { this.camExposureTime = value; this.OnPropertyChanged(); } }
        public double CamGain { get { return this.camGain; } set { this.camGain = value; this.OnPropertyChanged(); } }
        public bool CamAutoWhiteBalance { get { return this.camAutoWhiteBalance; } set { this.camAutoWhiteBalance = value; this.OnPropertyChanged(); this.PushCameraSettings(); } }
        public int CamWhiteBalance { get { return this.camWhiteBalance; } set { this.camWhiteBalance = value; this.OnPropertyChanged(); } }
        public double CamBrightness { get { return this.camBrightness; } set { this.camBrightness = value; this.OnPropertyChanged(); } }
        public double CamContrast { get { return this.camContrast; } set { this.camContrast = value; this.OnPropertyChanged(); } }
        public double CamSaturation { get { return this.camSaturation; } set { this.camSaturation = value; this.OnPropertyChanged(); } }
        public double CamSharpness { get { return this.camSharpness; } set { this.camSharpness = value; this.OnPropertyChanged(); } }
        public double CamGamma { get { return this.camGamma; } set { this.camGamma = value; this.OnPropertyChanged(); } }
        public int CamPowerLineFreq { get { return this.camPowerLineFreq; } set { this.camPowerLineFreq = value; this.OnPropertyChanged(); this.PushCameraSettings(); } }

        public void UpdateDepthRuler(double normalizedX, double normalizedY)
        {
            if (this.depthBitmap == null) return;
            int px = (int)Math.Round(Math.Max(0, Math.Min(1, normalizedX)) * (this.depthBitmap.PixelWidth - 1));
            int py = (int)Math.Round(Math.Max(0, Math.Min(1, normalizedY)) * (this.depthBitmap.PixelHeight - 1));

            DepthRulerReading reading = this.engine.MeasureDepthPoint(px, py);
            if (reading == null) return;

            this.RulerPixelText = string.Format("{0,3}, {1,3}", reading.PixelX, reading.PixelY);
            this.RulerDepthText = reading.IsKnownDepth ? string.Format("{0} mm", reading.DepthMm) : "--- mm";
            this.RulerCoordText = reading.IsKnownDepth
                ? string.Format("X:{0:+0.00;-0.00;0.00}  Y:{1:+0.00;-0.00;0.00}  Z:{2:0.00} m", reading.CameraX, reading.CameraY, reading.CameraZ)
                : "X: --  Y: --  Z: -- m";
            this.RulerPlayerText = reading.PlayerIndex > 0 ? "USER " + reading.PlayerIndex : "NONE";
            this.RulerStatusText = reading.StatusText;
        }

        private void SetProfile(PhysicalSetupProfile profile)
        {
            this.activeProfile = profile;
            var cfg = SetupProfilePresets.Get(profile);
            bool allowNear = this.supportsNearMode || this.isDemoMode;
            this.nearModeEnabled = cfg.NearModeEnabled && allowNear;
            this.seatedModeEnabled = cfg.SeatedModeEnabled;
            this.skeletonEnabled = cfg.SkeletonEnabled;
            this.colorMode = cfg.ColorMode;
            this.depthResolution = cfg.DepthResolution;
            this.smoothingPreset = cfg.SmoothingPreset;
            this.tiltSliderValue = (!allowNear && profile == PhysicalSetupProfile.Desk) ? 0 : cfg.RecommendedTiltAngle;

            this.OnPropertyChanged(nameof(this.ActiveProfile));
            this.OnPropertyChanged(nameof(this.IsDeskProfile));
            this.OnPropertyChanged(nameof(this.IsFullRoomProfile));
            this.OnPropertyChanged(nameof(this.IsScanProfile));
            this.OnPropertyChanged(nameof(this.NearModeEnabled));
            this.OnPropertyChanged(nameof(this.SeatedModeEnabled));
            this.OnPropertyChanged(nameof(this.SkeletonEnabled));
            this.OnPropertyChanged(nameof(this.ColorMode));
            this.OnPropertyChanged(nameof(this.DepthResolution));
            this.OnPropertyChanged(nameof(this.SmoothingPreset));
            this.OnPropertyChanged(nameof(this.TiltSliderValue));
            this.OnPropertyChanged(nameof(this.IsInfraredMode));

            var _ = this.engine.ApplyProfileAsync(profile);
        }

        private void PushCameraSettings()
        {
            this.engine.ApplyCameraSettings(new CameraSettingsState
            {
                AutoExposure = this.camAutoExposure,
                ExposureTime = this.camExposureTime,
                Gain = this.camGain,
                AutoWhiteBalance = this.camAutoWhiteBalance,
                WhiteBalance = this.camWhiteBalance,
                Brightness = this.camBrightness,
                Contrast = this.camContrast,
                Saturation = this.camSaturation,
                Sharpness = this.camSharpness,
                Gamma = this.camGamma,
                PowerLineFrequency = this.camPowerLineFreq
            });
        }

        private void CaptureSnapshot()
        {
            var _ = this.RunOperationAsync("Capturing snapshot", () =>
            {
                var res = this.engine.SaveSnapshot(this.snapshotDirectory);
                return res.Message;
            });
        }

        private void OnEngineColorFrameReady(object sender, VideoFrameBuffer frame)
        {
            if (frame == null || frame.Bgra32Pixels == null) return;
            // Skip invisible WritePixels uploads when ColorBitmap isn't displayed!
            int ws = this.selectedWorkspaceIndex;
            if (ws != 1 && ws != 2) return;
            if (Interlocked.Exchange(ref this.colorRenderPending, 1) != 0) return;

            int w = frame.Width;
            int h = frame.Height;
            byte[] src = frame.Bgra32Pixels;

            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    if (this.colorBitmap == null || this.colorBitmap.PixelWidth != w || this.colorBitmap.PixelHeight != h)
                    {
                        this.ColorBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                    }

                    this.colorBitmap.WritePixels(new Int32Rect(0, 0, w, h), src, w * 4, 0);
                }
                finally
                {
                    Interlocked.Exchange(ref this.colorRenderPending, 0);
                }
            }));
        }

        private void OnEngineDepthFrameReady(object sender, DepthFrameBuffer frame)
        {
            if (frame == null || frame.Bgra32Pixels == null) return;
            // Skip invisible WritePixels uploads when DepthBitmap isn't displayed!
            if (this.selectedWorkspaceIndex != 1 || this.viewportLayout == ViewportLayoutMode.SingleColor) return;
            if (Interlocked.Exchange(ref this.depthRenderPending, 1) != 0) return;

            int w = frame.Width;
            int h = frame.Height;
            byte[] src = frame.Bgra32Pixels;

            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    if (this.depthBitmap == null || this.depthBitmap.PixelWidth != w || this.depthBitmap.PixelHeight != h)
                    {
                        this.DepthBitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
                    }

                    this.depthBitmap.WritePixels(new Int32Rect(0, 0, w, h), src, w * 4, 0);
                }
                finally
                {
                    Interlocked.Exchange(ref this.depthRenderPending, 0);
                }
            }));
        }

        private void OnEngineTelemetryUpdated(object sender, TelemetrySnapshot snap)
        {
            if (Interlocked.Exchange(ref this.telemetryPending, 1) != 0) return;

            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    this.ConnectionState = snap.ConnectionState;
                    this.StatusMessage = snap.StatusMessage;
                    this.ColorFps = snap.ColorFps;
                    this.DepthFps = snap.DepthFps;
                    this.SkeletonFps = snap.SkeletonFps;
                    this.ActiveUsers = snap.ActiveUsers;
                    this.PrimaryUserDistanceMeters = snap.PrimaryUserDistanceMeters;
                    this.CurrentTiltAngle = snap.ElevationAngle;
                    this.IsTiltCoolingDown = snap.IsTiltCoolingDown;
                    this.TiltCooldownRemainingMs = snap.TiltCooldownRemainingMs;
                    this.PitchDegrees = snap.PitchDegrees;
                    this.RollDegrees = snap.RollDegrees;
                    this.IrWashoutWarning = snap.IrWashoutWarning;
                    this.TooNearWarning = snap.TooNearWarning;
                    this.UsbHealthLevel = snap.UsbHealthLevel;
                    this.UsbHealthMessage = snap.UsbHealthMessage;
                    this.MemoryMb = snap.MemoryMb;
                }
                finally
                {
                    Interlocked.Exchange(ref this.telemetryPending, 0);
                }
            }));
        }

        private void OnEngineCapabilitiesChanged(object sender, SensorCapabilities caps)
        {
            this.uiDispatcher.BeginInvoke((Action)(() => this.ApplyCapabilities(caps)));
        }

        private void ApplyDeviceAudit(CameraSystemAuditReport report)
        {
            if (report == null) return;
            this.suppressCameraSwitch = true;
            try
            {
                this.DeviceAuditSummary = report.Summary;
                this.AvailableCameraDevices.Clear();
                // Clear SelectedValue briefly before repopulating so WPF ComboBox always re-selects DisplayMemberPath!
                this.selectedCameraDeviceId = null;
                this.OnPropertyChanged(nameof(this.SelectedCameraDeviceId));
                foreach (var d in report.Devices) this.AvailableCameraDevices.Add(d);

                CameraDeviceProfile active = report.Devices.Find(d => string.Equals(d.DeviceId, report.ActiveDeviceId, StringComparison.OrdinalIgnoreCase))
                    ?? (report.Devices.Count > 0 ? report.Devices[0] : null);
                this.selectedCameraDeviceId = active != null ? active.DeviceId : report.ActiveDeviceId;
                this.OnPropertyChanged(nameof(this.SelectedCameraDeviceId));
                if (active != null)
                {
                    string vidPid = !string.IsNullOrEmpty(active.UsbVid) ? string.Format(" [{0}:{1}]", active.UsbVid, active.UsbPid) : string.Empty;
                    this.ActiveDeviceIdentityText = string.Format("{0} · {1}{2} · {3} @ {4:0}fps",
                        active.FriendlyName, active.VendorName, vidPid, active.MaxResolutionLabel, active.MaxFps);
                    this.ActiveDeviceRecommendation = "TIP: " + active.TopRecommendation;

                    this.ActiveDeviceFormats.Clear();
                    foreach (var f in active.SupportedFormats) this.ActiveDeviceFormats.Add(f.DisplaySummary);

                    this.ActiveDeviceControls.Clear();
                    foreach (var c in active.HardwareControls) this.ActiveDeviceControls.Add(c.DisplaySummary);

                    this.ActiveDeviceWorkspaceMatrix.Clear();
                    foreach (var w in active.WorkspaceMatrix) this.ActiveDeviceWorkspaceMatrix.Add(w);
                }
            }
            finally
            {
                this.suppressCameraSwitch = false;
            }
        }

        private void ApplyCapabilities(SensorCapabilities caps)
        {
            if (caps == null) return;
            this.SensorModelName = caps.SensorModelName;
            this.SpeechSummary = caps.InstalledSpeechSummary;
            this.SupportsNearMode = caps.SupportsNearMode;
            this.SupportsIrToggle = caps.SupportsInfraredEmitterToggle;
            this.SupportsCameraSettings = caps.SupportsCameraSettings;
            if (!caps.SupportsNearMode && this.nearModeEnabled)
            {
                this.nearModeEnabled = false;
                this.OnPropertyChanged(nameof(this.NearModeEnabled));
            }
            if (!caps.SupportsInfraredEmitterToggle && this.irEmitterOff)
            {
                this.irEmitterOff = false;
                this.OnPropertyChanged(nameof(this.IrEmitterOff));
            }
        }

        private void OnEngineLogEmitted(object sender, EngineLogEntry entry)
        {
            if (entry == null) return;
            string line = entry.ToString();
            this.uiDispatcher.BeginInvoke((Action)(() =>
            {
                this.LatestLogText = line;
                this.EventLogs.Insert(0, line);
                while (this.EventLogs.Count > 250)
                {
                    this.EventLogs.RemoveAt(this.EventLogs.Count - 1);
                }
            }));
        }

        private void OnBodyFrameReady(object sender, BodyFrameData body)
        {
            this.latestBodyFrame = body;
            if (Interlocked.Exchange(ref this.bodyRenderPending, 1) != 0) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    this.BodyFrameUpdated?.Invoke(this, body);
                }
                finally
                {
                    Interlocked.Exchange(ref this.bodyRenderPending, 0);
                }
            }));
        }

        private void OnMatteFrameReady(object sender, MatteFrameData matte)
        {
            if (matte == null || matte.Bgra32Pixels == null) return;
            if (Interlocked.Exchange(ref this.matteRenderPending, 1) != 0) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    if (this.matteBitmap == null || this.matteBitmap.PixelWidth != matte.Width || this.matteBitmap.PixelHeight != matte.Height)
                    {
                        this.MatteBitmap = new WriteableBitmap(matte.Width, matte.Height, 96, 96, PixelFormats.Bgra32, null);
                    }
                    this.matteBitmap.WritePixels(new Int32Rect(0, 0, matte.Width, matte.Height), matte.Bgra32Pixels, matte.Width * 4, 0);
                    this.MatteStatusText = matte.StatusMessage;
                    this.IsMatteActive = matte.IsActive;
                }
                finally
                {
                    Interlocked.Exchange(ref this.matteRenderPending, 0);
                }
            }));
        }

        private void OnAudioTelemetryUpdated(object sender, AudioTelemetryData data)
        {
            if (this.selectedWorkspaceIndex != 5) return;
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            long prev = Interlocked.Read(ref this.lastAudioDispatchTicks);
            if ((nowTicks - prev) / (double)System.Diagnostics.Stopwatch.Frequency < 0.065) return;
            Interlocked.Exchange(ref this.lastAudioDispatchTicks, nowTicks);

            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.AudioRuntimeStatus = data.ActiveRuntimeStatus;
                this.PcmBufferedMs = data.PcmBufferedMs;
                if (this.audioReArmCount != data.AudioReArmCount)
                {
                    this.audioReArmCount = data.AudioReArmCount;
                    this.OnPropertyChanged(nameof(this.AudioReArmLabel));
                }
                this.AudioTelemetryUpdated?.Invoke(this, data);
            }));
        }

        private void OnSpeechRecognized(object sender, SpeechRecognitionEvent evt)
        {
            if (evt == null) return;
            this.uiDispatcher.BeginInvoke((Action)(() =>
            {
                string line = string.Format("[{0:HH:mm:ss}] ({1:0%}) \"{2}\" @ {3:+0;-0;0}°", evt.Timestamp, evt.Confidence, evt.Text, evt.SoundAngleDeg);
                this.SpeechTranscripts.Insert(0, line);
                while (this.SpeechTranscripts.Count > 30) this.SpeechTranscripts.RemoveAt(this.SpeechTranscripts.Count - 1);

                string ctx = string.Format("Profile={0}, Users={1}, Dist={2:0.00}m, Tilt={3}deg, SentryArmed={4}",
                    this.activeProfile, this.activeUsers, this.primaryUserDistanceMeters, this.currentTiltAngle, this.sentryState.IsArmed);
                var _ = this.engine.Voice.ProcessUtteranceAsync(evt.Text, () => ctx);
            }));
        }

        private void ApplyUpscaleDaemonStatus(SuperResolutionDaemonStatus st)
        {
            this.upscaleDaemonStatus = st;
            this.OnPropertyChanged(nameof(this.UpscaleDaemonConnected));
            this.OnPropertyChanged(nameof(this.UpscaleDaemonBadge));
            if (st.AvailableModels != null && st.AvailableModels.Count > 0)
            {
                this.UpscaleAvailableModels.Clear();
                foreach (var m in st.AvailableModels) this.UpscaleAvailableModels.Add(m);
                if (!this.UpscaleAvailableModels.Contains(this.selectedUpscaleModel))
                {
                    this.SelectedUpscaleModel = this.UpscaleAvailableModels[0];
                }
            }
        }

        private void ApplyUpscaleJobStatus(UpscaleJobStatus j)
        {
            this.upscaleJobStatus = j;
            this.OnPropertyChanged(nameof(this.UpscaleJobStateBadge));
            this.OnPropertyChanged(nameof(this.UpscaleJobLevel));
            this.OnPropertyChanged(nameof(this.UpscaleJobProgress));
            this.OnPropertyChanged(nameof(this.UpscaleJobMessage));
            this.OnPropertyChanged(nameof(this.UpscaleJobFramesLabel));
            this.OnPropertyChanged(nameof(this.UpscaleJobFpsLabel));
            this.OnPropertyChanged(nameof(this.UpscaleJobEtaLabel));
            this.OnPropertyChanged(nameof(this.UpscaleBackendLabel));
            this.OnPropertyChanged(nameof(this.UpscaleOutputPathLabel));
        }

        private void ApplyRecorderStatus(FrameRecordingStatus r)
        {
            this.recorderStatus = r;
            this.OnPropertyChanged(nameof(this.IsRecorderActive));
            this.OnPropertyChanged(nameof(this.RecorderStatusText));
            this.OnPropertyChanged(nameof(this.RecorderToggleText));
        }

        private void LaunchUpscaleDaemon()
        {
            try
            {
                if (this.upscaleDaemonProcess != null && !this.upscaleDaemonProcess.HasExited)
                {
                    var _ = this.engine.SuperRes.CheckDaemonHealthAsync();
                    return;
                }
                string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
                string dir = Path.Combine(repoRoot, "companions", "super-resolution");
                if (!Directory.Exists(dir)) dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "companions", "super-resolution");
                string script = Path.Combine(dir, "upscale_daemon.py");
                string venvPy = Path.Combine(dir, ".venv", "Scripts", "python.exe");
                string exe = File.Exists(venvPy) ? venvPy : "py";
                string args = File.Exists(venvPy) ? "\"" + script + "\"" : "-3.12 \"" + script + "\"";

                var proc = new System.Diagnostics.Process
                {
                    StartInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args,
                        WorkingDirectory = dir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8,
                        StandardErrorEncoding = System.Text.Encoding.UTF8
                    }
                };
                proc.OutputDataReceived += (s, ev) => DiagnosticTraceLogger.Instance.WriteDaemonOutput("UPSCALE", false, ev.Data);
                proc.ErrorDataReceived += (s, ev) => DiagnosticTraceLogger.Instance.WriteDaemonOutput("UPSCALE", true, ev.Data);
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                this.upscaleDaemonProcess = proc;

                this.LatestLogText = "[UPSCALE] Launching DirectML Super-Resolution Daemon...";
                System.Threading.Tasks.Task.Run(async () =>
                {
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        await System.Threading.Tasks.Task.Delay(1500);
                        if (await this.engine.SuperRes.CheckDaemonHealthAsync()) break;
                    }
                });
            }
            catch (Exception ex)
            {
                this.LatestLogText = "[UPSCALE] Daemon launch error: " + ex.Message;
            }
        }

        private void OnVoiceStatusChanged(object sender, HollywoodVoiceStatus st)
        {
            if (st == null) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.voiceStatus = st;
                this.OnPropertyChanged(nameof(this.VoiceDaemonConnected));
                this.OnPropertyChanged(nameof(this.VoiceDaemonBadge));
                this.OnPropertyChanged(nameof(this.VoiceLatencyLabel));
                this.OnPropertyChanged(nameof(this.VoiceStatusText));
                this.OnPropertyChanged(nameof(this.VoiceLastReplyText));
            }));
        }

        private void ExecuteVoiceCommandKey(string key)
        {
            switch ((key ?? string.Empty).ToLowerInvariant())
            {
                case "tilt up": this.TiltSliderValue = Math.Min(27, this.CurrentTiltAngle + 5); break;
                case "tilt down": this.TiltSliderValue = Math.Max(-27, this.CurrentTiltAngle - 5); break;
                case "level": this.TiltSliderValue = 0; break;
                case "infrared mode": this.ColorMode = ColorVisualMode.Infrared640x480Fps30; break;
                case "color mode": this.ColorMode = ColorVisualMode.Rgb640x480Fps30; break;
                case "desk profile": this.SetProfile(PhysicalSetupProfile.Desk); break;
                case "room profile": this.SetProfile(PhysicalSetupProfile.FullRoom); break;
                case "scan profile": this.SetProfile(PhysicalSetupProfile.Handheld3DScan); break;
                case "x-ray skull": this.SelectedWorkspaceIndex = 2; break;
                case "take snapshot": this.CaptureSnapshot(); break;
                case "arm sentry":
                    this.engine.AppliedModes.Sentry.IsArmed = true;
                    this.SelectedWorkspaceIndex = 7;
                    break;
                case "disarm sentry":
                    this.engine.AppliedModes.Sentry.IsArmed = false;
                    break;
                case "start timer":
                case "pause timer":
                    this.engine.AppliedModes.Workshop.StartPauseTimer();
                    break;
                case "reset timer":
                    this.engine.AppliedModes.Workshop.ResetTimer();
                    break;
                case "calibrate posture":
                    if (this.latestBodyFrame != null) this.engine.AppliedModes.Desk.Calibrate(this.latestBodyFrame);
                    break;
                case "start scan":
                    this.SetProfile(PhysicalSetupProfile.Handheld3DScan);
                    this.engine.Fusion.StartScan(this.engine.IsDemoMode);
                    break;
                case "pause scan":
                    this.engine.Fusion.TogglePause();
                    break;
                case "export mesh":
                    this.engine.Fusion.ExportMesh(this.exportsDirectory, FusionExportFormat.PlyColored);
                    break;
            }
        }

        private void LaunchVoiceDaemon()
        {
            try
            {
                if (this.voiceDaemonProcess != null && !this.voiceDaemonProcess.HasExited)
                {
                    var _ = this.engine.Voice.CheckDaemonHealthAsync();
                    return;
                }

                string repoRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
                string daemonDir = Path.Combine(repoRoot, "companions", "hollywood-voice");
                if (!Directory.Exists(daemonDir))
                {
                    daemonDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "companions", "hollywood-voice");
                }
                string scriptPath = Path.Combine(daemonDir, "voice_daemon.py");
                string venvPy = Path.Combine(daemonDir, ".venv", "Scripts", "python.exe");
                string pyExe = File.Exists(venvPy) ? venvPy : "py";
                string args = File.Exists(venvPy) ? "\"" + scriptPath + "\"" : "-3.12 \"" + scriptPath + "\"";

                var proc = new System.Diagnostics.Process
                {
                    StartInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = pyExe,
                        Arguments = args,
                        WorkingDirectory = daemonDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = System.Text.Encoding.UTF8,
                        StandardErrorEncoding = System.Text.Encoding.UTF8
                    }
                };
                proc.OutputDataReceived += (s, ev) => DiagnosticTraceLogger.Instance.WriteDaemonOutput("VOICE", false, ev.Data);
                proc.ErrorDataReceived += (s, ev) => DiagnosticTraceLogger.Instance.WriteDaemonOutput("VOICE", true, ev.Data);
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                this.voiceDaemonProcess = proc;

                this.voiceStatus.StatusMessage = "DAEMON: STARTING (loading ONNX models ~6s)...";
                this.OnPropertyChanged(nameof(this.VoiceStatusText));
                this.LatestLogText = "[VOICE] Launching Hollywood Voice Daemon (Parakeet + Kokoro-82M)...";
                System.Threading.Tasks.Task.Run(async () =>
                {
                    for (int attempt = 0; attempt < 10; attempt++)
                    {
                        await System.Threading.Tasks.Task.Delay(1500);
                        if (await this.engine.Voice.CheckDaemonHealthAsync()) break;
                    }
                });
            }
            catch (Exception ex)
            {
                this.LatestLogText = "[VOICE] Daemon launch error: " + ex.Message;
            }
        }

        private void OnInteractionTelemetryUpdated(object sender, InteractionTelemetryData data)
        {
            if (Interlocked.Exchange(ref this.interactionRenderPending, 1) != 0) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    this.InteractionTelemetryUpdated?.Invoke(this, data);
                }
                finally
                {
                    Interlocked.Exchange(ref this.interactionRenderPending, 0);
                }
            }));
        }

        private void OnFusionPreviewReady(object sender, byte[] bgra32)
        {
            if (bgra32 == null) return;
            if (Interlocked.Exchange(ref this.fusionRenderPending, 1) != 0) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                try
                {
                    this.fusionBitmap.WritePixels(new Int32Rect(0, 0, 640, 480), bgra32, 640 * 4, 0);
                }
                finally
                {
                    Interlocked.Exchange(ref this.fusionRenderPending, 0);
                }
            }));
        }

        private void OnFusionTelemetryUpdated(object sender, FusionTelemetryData data)
        {
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.fusionIsScanning = data.IsScanning;
                this.fusionIsPaused = data.IsPaused;
                this.FusionAlignmentEnergy = data.AlignmentEnergy;
                this.FusionFramesIntegrated = data.FramesIntegrated;
                this.FusionStatusText = data.StatusMessage;
                this.OnPropertyChanged(nameof(this.IsFusionScanning));
                this.OnPropertyChanged(nameof(this.IsFusionPaused));
                this.OnPropertyChanged(nameof(this.FusionScanStateBadge));
            }));
        }

        private void OnAppliedModesSnapshotUpdated(object sender, AppliedModesSnapshot snap)
        {
            if (snap == null) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.deskState = snap.Desk;
                this.workshopState = snap.Workshop;
                this.sentryState = snap.Sentry;
                this.rehabState = snap.Rehab;
                this.artState = snap.Art;

                this.OnPropertyChanged(nameof(this.DeskPostureScore));
                this.OnPropertyChanged(nameof(this.DeskTooNearActive));
                this.OnPropertyChanged(nameof(this.DeskIsCalibrated));
                this.OnPropertyChanged(nameof(this.DeskCalibratedBadge));
                this.OnPropertyChanged(nameof(this.DeskStatusText));
                this.OnPropertyChanged(nameof(this.DeskDistanceText));
                this.OnPropertyChanged(nameof(this.DeskEyeStrainText));
                this.OnPropertyChanged(nameof(this.DeskAbsenceText));
                this.OnPropertyChanged(nameof(this.DeskSessionText));

                this.OnPropertyChanged(nameof(this.WorkshopTimerName));
                this.OnPropertyChanged(nameof(this.WorkshopIsRunning));
                this.OnPropertyChanged(nameof(this.WorkshopTimerDisplay));
                this.OnPropertyChanged(nameof(this.WorkshopTimerPercent));
                this.OnPropertyChanged(nameof(this.WorkshopZoneLabel));
                this.OnPropertyChanged(nameof(this.WorkshopVoiceFallback));
                this.OnPropertyChanged(nameof(this.WorkshopStatusText));

                this.OnPropertyChanged(nameof(this.SentryArmButtonText));
                this.OnPropertyChanged(nameof(this.SentryIsArmed));
                this.OnPropertyChanged(nameof(this.SentryStatusText));
                if (snap.Sentry.RecentEvents != null && snap.Sentry.RecentEvents.Count != this.SentryEvents.Count)
                {
                    this.SentryEvents.Clear();
                    foreach (var ev in snap.Sentry.RecentEvents) this.SentryEvents.Add(ev.ToString());
                }

                this.OnPropertyChanged(nameof(this.RehabRepCount));
                this.OnPropertyChanged(nameof(this.RehabLeftPeakRom));
                this.OnPropertyChanged(nameof(this.RehabRightPeakRom));
                this.OnPropertyChanged(nameof(this.RehabSymmetryPercent));
                this.OnPropertyChanged(nameof(this.RehabInferredSkipped));
                this.OnPropertyChanged(nameof(this.RehabPhaseLabel));
                this.OnPropertyChanged(nameof(this.RehabLeftRomLabel));
                this.OnPropertyChanged(nameof(this.RehabRightRomLabel));
                this.OnPropertyChanged(nameof(this.RehabStatusText));

                this.OnPropertyChanged(nameof(this.ArtMidiNoteName));
                this.OnPropertyChanged(nameof(this.ArtMidiDetail));
                this.OnPropertyChanged(nameof(this.ArtPlayersLabel));
                this.OnPropertyChanged(nameof(this.ArtMotionEnergy));
                this.OnPropertyChanged(nameof(this.ArtStatusText));

                this.AppliedModesUpdated?.Invoke(this, snap);
            }));
        }

        private void RefreshWorkshopChecklist(WorkshopState state)
        {
            this.WorkshopChecklist.Clear();
            if (state != null && state.Checklist != null)
            {
                foreach (var item in state.Checklist) this.WorkshopChecklist.Add(item);
            }
        }

        private void OnBridgeAuditAdded(object sender, BridgeAuditEntry entry)
        {
            if (entry == null) return;
            string line = entry.ToString();
            this.uiDispatcher.BeginInvoke((Action)(() =>
            {
                this.BridgeAuditLogs.Insert(0, line);
                while (this.BridgeAuditLogs.Count > 60) this.BridgeAuditLogs.RemoveAt(this.BridgeAuditLogs.Count - 1);
            }));
        }

        private void OnBridgeStatusChanged(object sender, BridgeStatusSnapshot snap)
        {
            if (snap == null) return;
            this.uiDispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
            {
                this.IsBridgeRunning = snap.IsRunning;
                this.IsAgentActive = snap.IsAgentActive;
                this.bridgeOscPackets = snap.OscPacketsSent;
                this.OnPropertyChanged(nameof(this.BridgeOscPacketsLabel));
                this.BridgeMetricsText = string.Format("WS Clients: {0}  |  Requests: {1}  |  Denied: {2}", snap.ConnectedWebSocketClients, snap.TotalRequests, snap.DeniedRequests);
                this.BridgeEndpointsText = snap.IsRunning
                    ? string.Format(
                        "Web Dashboard:   {0}/\nOBS Matte:       {1}\nOBS Active IR:   {2}\nREST OpenAPI:    {3}\nMCP HTTP:        {4}\nWS Telemetry:    {5}\nWS 16kHz PCM:    {6}",
                        snap.BaseUrl, snap.ObsMatteUrl, snap.ObsIrUrl, snap.OpenApiUrl, snap.McpUrl, snap.WebSocketTelemetryUrl, snap.WebSocketAudioPcmUrl)
                    : "Start Bridge to expose Web / OBS / REST / MCP / WebSocket / PCM endpoints.";
            }));
        }

        private static ObservableCollection<WorkspaceDescriptor> BuildWorkspaceCatalog()
        {
            return new ObservableCollection<WorkspaceDescriptor>
            {
                new WorkspaceDescriptor
                {
                    Index = 1,
                    ShortTitle = "1. Lab",
                    FullTitle = "Streams & Diagnostics Lab",
                    PhaseBadge = "PHASE 1 · ACTIVE",
                    Description = "RGB / High-Res RGB / Active IR / Depth / Coordinate Mapping / Hover 3D Depth Ruler / Snapshot Capture.",
                    PlannedCapabilities = "Active now."
                },
                new WorkspaceDescriptor
                {
                    Index = 2,
                    ShortTitle = "2. Body",
                    FullTitle = "Body, Face & Kinetics Lab",
                    PhaseBadge = "PHASE 2 · PLANNED",
                    Description = "20-joint Standing / 10-joint Seated skeleton overlay, bone orientations, Inferred-joint amber filtering, joint-angle calculator (Idea F1 foundation), 3D Candide face mesh, 6-DOF head pose, and 6 Animation Unit telemetry meters.",
                    PlannedCapabilities = "Microsoft.Kinect.Skeleton · Microsoft.Kinect.Toolkit.FaceTracking · JSON/CSV Recorder"
                },
                new WorkspaceDescriptor
                {
                    Index = 3,
                    ShortTitle = "3. Scan",
                    FullTitle = "3D Fusion Scanner Studio (Idea B)",
                    PhaseBadge = "PHASE 2 (FINAL) · PLANNED",
                    Description = "GPU-accelerated Kinect Fusion (GTX 1050 Ti AMP) with Handheld Orbit small-object workflow (plus Experimental Turntable), Portrait Head Bust (throttled Face-Tracking auto-box), and Room Corner presets. Includes alignment-energy gauge, Camera Pose Finder relocalization, and .PLY (colored default) / .OBJ / .STL export.",
                    PlannedCapabilities = "Microsoft.Kinect.Toolkit.Fusion · CameraPoseFinder · Isolated GPU/VRAM Profiling"
                },
                new WorkspaceDescriptor
                {
                    Index = 4,
                    ShortTitle = "4. Matte",
                    FullTitle = "Green-Screen & Virtual Studio",
                    PhaseBadge = "PHASE 2 · PLANNED",
                    Description = "Depth-keyed RGBA foreground cutout (1 tracked user) with optional alpha-feather edge cleanup for Seated/Near mode, solid chroma/blur/custom backdrop selector, and one-click OBS Bridge output.",
                    PlannedCapabilities = "Microsoft.Kinect.Toolkit.BackgroundRemoval · Morphological Edge Smoothing"
                },
                new WorkspaceDescriptor
                {
                    Index = 5,
                    ShortTitle = "5. Audio",
                    FullTitle = "Audio Radar & Multi-Runtime Voice Console",
                    PhaseBadge = "PHASE 2/3 · PLANNED",
                    Description = "4-mic linear array polar beamforming radar (-50° to +50°), waveform/RMS oscilloscope, AEC/noise suppression, and hot-swappable ISpeechProvider selector across all 3 runtimes: Windows System.Speech, Microsoft Speech Platform v11 (Kinect model — detected installed!), and Phase 3 Local Python Whisper PCM Bridge.",
                    PlannedCapabilities = "System.Speech · Microsoft.Speech v11 (SR_MS_en-US_Kinect_11.0) · 16 kHz PCM Stream"
                },
                new WorkspaceDescriptor
                {
                    Index = 6,
                    ShortTitle = "6. Touch",
                    FullTitle = "Touchless & Adaptive UI Lab (Idea D Prototype)",
                    PhaseBadge = "PHASE 2 · PLANNED",
                    Description = "Hysteresis-smoothed AdaptiveUi distance zones (Far / Medium / Touch), 2-point Sensor-to-Screen calibration wizard, customizable air-grip & push command tiles (<=2.5-3m optimal), and Voice-Only sunlight IR washout fallback.",
                    PlannedCapabilities = "Microsoft.Kinect.Toolkit.Controls · InteractionStream · AdaptiveZoneLogic"
                },
                new WorkspaceDescriptor
                {
                    Index = 7,
                    ShortTitle = "7. Apps",
                    FullTitle = "Applied Modes (Ideas C, D, E, F1 & F2)",
                    PhaseBadge = "PHASE 4 · ACTIVE",
                    Description = "All 5 live mini-apps: Smart Desk Companion (10-joint posture, TooNear guard, discrete sit/stand tilt), Hands-Free Workshop Display, Night-Vision Spatial Sentry (1-4 m Active IR + 3D tripwires + audio corroboration), Rehab/Fitness Kinetics (non-medical wellness), and 6-user PlayerIndex Interactive Art & MIDI/OSC Instrument.",
                    PlannedCapabilities = "Active now."
                },
                new WorkspaceDescriptor
                {
                    Index = 8,
                    ShortTitle = "8. Bridge",
                    FullTitle = "Universal KinectBridge & Agent Hub (Idea A)",
                    PhaseBadge = "PHASE 3 · PLANNED",
                    Description = "Tray-capable dual-plane hub: Layer 4A Data Plane (WebSocket JSON/binary/16 kHz PCM, fused OSC/UDP Blender mocap, OBS Spout2/Browser Source) + Layer 4B Control & Agent Plane (Local REST /api/v1, MCP Streamable HTTP /mcp + stdio shim, 4 privacy switches, Bearer token, amber AGENT ACTIVE badge & audit log).",
                    PlannedCapabilities = "WebSockets · OSC/UDP · Spout2/OBS · REST/OpenAPI · MCP Server"
                }
            };
        }

        private void OnPropertyChanged([CallerMemberName] string name = null)
        {
            this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public void Dispose()
        {
            try { this.operationTickTimer?.Dispose(); } catch { }
            try
            {
                if (this.voiceDaemonProcess != null && !this.voiceDaemonProcess.HasExited)
                {
                    this.voiceDaemonProcess.Kill();
                }
                if (this.upscaleDaemonProcess != null && !this.upscaleDaemonProcess.HasExited)
                {
                    this.upscaleDaemonProcess.Kill();
                }
            }
            catch { }
            this.bridgeServer.Dispose();
            this.engine.Dispose();
        }
    }
}
