using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using KinectBridge.Models;
using KinectBridge.Services;
using KinectCore.Models;
using KinectCore.Services;
using Microsoft.Kinect;

namespace KinectCore.Tests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Console.WriteLine("=== Kinect Omni-Suite — KinectCore Unit Tests (v1.5.0) ===");
            RunTest("SetupProfilePresets_DeskFullRoomAndScan", TestSetupProfilePresets);
            RunTest("TiltMotorController_ClampingAndCoalescing", TestTiltMotorController);
            RunTest("DepthProcessor_RenderModesAndRuler", TestDepthProcessor);
            RunTest("DepthProcessor_HealthWashoutAndTooNear", TestDepthHealth);
            RunTest("CapabilityProbe_SpeechRuntimes", TestCapabilityProbe);
            RunTest("KinectEngine_DemoSimArbitrationAudioResetAndSnapshot", TestKinectEngineDemo);
            RunTest("AnatomyAssetLoader_FullBodyAndXrayMirror", TestAnatomyAssetLoader);
            RunTest("BodyKinetics_JointAnglesAndRecording", TestBodyKinetics);
            RunTest("BackgroundRemoval_AlphaFeatherAndComposite", TestBackgroundRemoval);
            RunTest("AudioSpeech_Option3DefaultHotSwapAndReArm", TestAudioSpeech);
            RunTest("AdaptiveInteraction_HysteresisAndSunlightFallback", TestAdaptiveInteraction);
            RunTest("KinectFusion_ExportPlyObjStl", TestFusionExport);
            RunTest("OscMocapStreamer_EncodesValidOscPackets", TestOscEncoding);
            RunTest("KinectBridge_RestOpenApiAndStatus", TestBridgeRest);
            RunTest("KinectBridge_McpGuardrailsAndBearerToken", TestBridgeMcpGuardrails);
            RunTest("DeskCompanion_CalibratedPostureAndTooNearGuard", TestDeskCompanion);
            RunTest("WorkshopMode_TimersChecklistAndSunlightFallback", TestWorkshopMode);
            RunTest("SpatialSentry_3DTripwirePetFilterAndAudioCorroboration", TestSpatialSentry);
            RunTest("RehabKinetics_RepCountingRomAndInferredFilter", TestRehabKinetics);
            RunTest("InteractiveArt_MultiUserEnergyAndMcpSentryControl", TestInteractiveArtAndMcpSentry);
            RunTest("HollywoodVoice_TierHotSwapAndConfigDefaults", TestHollywoodVoiceDefaults);
            RunTest("HollywoodVoice_CommandRouterAndConfirmations", TestHollywoodVoiceCommandRouter);
            RunTest("KinectBridge_VoiceEndpointsAndMcpSpeakTool", TestBridgeVoiceAndMcpSpeak);
            RunTest("AudioSpeech_ExternalParakeetTranscriptIngest", TestExternalTranscriptIngest);
            RunTest("SuperRes_GeometryCalculations720p1080p2K", TestSuperResGeometry);
            RunTest("SuperRes_RealtimeRcasUpscalerAndDimensions", TestSuperResRealtimeRcas);
            RunTest("SuperRes_FrameRecorderCapturesPngSequence", TestSuperResRecorder);
            RunTest("KinectBridge_UpscaleEndpointsAndMcpTool12", TestBridgeUpscaleAndMcp12);
            RunTest("CameraInspector_ParsesUsbVidPidVendorsAndClassifiesDevices", TestCameraInspectorClassification);
            RunTest("CameraInspector_BuildsWorkspaceUtilizationMatrixForRgbVsKinect", TestCameraInspectorMatrix);
            RunTest("CameraInspector_AuditReportAndJsonExport", TestCameraInspectorAuditExport);
            RunTest("KinectBridge_DevicesApiAndMcpTool13InspectCameras", TestBridgeDevicesAndMcp13);
            RunTest("DiagnosticTraceLogger_WritesStructuredLogAndExceptions", TestDiagnosticTraceLogger);
            RunTest("DiagnosticTraceLogger_AsyncQueueFlushAndPerfHelpers", TestDiagnosticTracePerfAndHttpHelpers);
            RunTest("HollywoodVoice_LightweightModelPicker", TestHollywoodVoiceLightweightPicker);
            RunTest("KinectBridge_KeepsBodyAndMatteActiveOnWorkspace8", TestBridgeKeepsBodyAndMatteActive);
            RunTest("SafeCoordinateMapper_StereoPinholeFallbackAccuracy", TestSafeCoordinateMapper);

            Console.WriteLine();
            Console.WriteLine("RESULTS: {0} passed, {1} failed", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Assertion failed: " + message);
        }

        private static void TestSetupProfilePresets()
        {
            var desk = SetupProfilePresets.Get(PhysicalSetupProfile.Desk);
            Assert(desk.NearModeEnabled && desk.SeatedModeEnabled && desk.SkeletonEnabled, "Desk must enable Near, Seated, and Skeleton.");

            var room = SetupProfilePresets.Get(PhysicalSetupProfile.FullRoom);
            Assert(!room.NearModeEnabled && !room.SeatedModeEnabled && room.SkeletonEnabled, "FullRoom must use Default depth & Standing skeleton.");

            var scan = SetupProfilePresets.Get(PhysicalSetupProfile.Handheld3DScan);
            Assert(scan.NearModeEnabled && !scan.SkeletonEnabled, "Handheld3DScan must enable NearMode and pause Skeleton for GPU Fusion headroom.");

            var smooth = SetupProfilePresets.GetSmoothingParameters(SkeletonSmoothingPreset.SilkySmooth);
            Assert(smooth.Smoothing > 0.5f, "SilkySmooth smoothing should exceed 0.5.");
        }

        private static void TestTiltMotorController()
        {
            var applied = new List<int>();
            using (var tilt = new TiltMotorController(angle => applied.Add(angle), () => true, null, cooldownMs: 120))
            {
                tilt.ConfigureBounds(-27, 27, 0);
                // Rapidly submit out-of-bounds and coalesced requests.
                tilt.RequestAngle(99);
                Thread.Sleep(250);
                Assert(tilt.CurrentAngle == 27, "Tilt angle must clamp to +27 (got " + tilt.CurrentAngle + ").");

                tilt.RequestAngle(-5);
                tilt.RequestAngle(-40);
                Thread.Sleep(350);
                Assert(tilt.CurrentAngle == -27, "Tilt angle must clamp to -27 and coalesce to latest request (got " + tilt.CurrentAngle + ").");
            }
        }

        private static void TestDepthProcessor()
        {
            int w = 320;
            int h = 240;
            var pixels = new DepthImagePixel[w * h];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new DepthImagePixel { Depth = 1500, PlayerIndex = 0 };
            }
            // Place Player 1 at center pixel (160, 120) at 1200 mm
            pixels[120 * w + 160] = new DepthImagePixel { Depth = 1200, PlayerIndex = 1 };

            var bgra = new byte[w * h * 4];
            DepthProcessor.RenderDepthToBgra32(pixels, w, h, 400, 3000, DepthRenderMode.Colorized, bgra);
            Assert(bgra[(120 * w + 160) * 4 + 3] == 0xFF, "Colorized alpha must be opaque.");

            DepthProcessor.RenderDepthToBgra32(pixels, w, h, 400, 3000, DepthRenderMode.GrayscaleRawMm, bgra);
            Assert(bgra[(120 * w + 160) * 4] > 0, "Grayscale depth pixel should be non-zero.");

            DepthProcessor.RenderDepthToBgra32(pixels, w, h, 400, 3000, DepthRenderMode.PlayerIndex, bgra);
            int pIdx = (120 * w + 160) * 4;
            Assert(bgra[pIdx] > 180 && bgra[pIdx + 1] > 160 && bgra[pIdx + 2] == 0 && bgra[pIdx + 3] == 0xFF,
                "Player 1 should render shaded cyan (got B=" + bgra[pIdx] + ", G=" + bgra[pIdx + 1] + ", R=" + bgra[pIdx + 2] + ").");

            var buffer = new DepthFrameBuffer { Width = w, Height = h, RawPixels = pixels, MinDepthMm = 400, MaxDepthMm = 3000 };
            var reading = DepthProcessor.ComputeDepthRuler(buffer, 160, 120, null, DepthImageFormat.Resolution320x240Fps30);
            Assert(reading != null && reading.DepthMm == 1200 && reading.PlayerIndex == 1, "Ruler must read exact center depth and player index.");
            Assert(Math.Abs(reading.CameraZ - 1.2f) < 0.01f, "Ruler Z should be ~1.2m.");
            Assert(Math.Abs(reading.CameraX) < 0.02f && Math.Abs(reading.CameraY) < 0.02f, "Center pixel X/Y should be ~0m.");
        }

        private static void TestDepthHealth()
        {
            var pixels = new DepthImagePixel[1000];
            // 100% invalid -> washout warning
            var washout = DepthProcessor.AnalyzeDepthHealth(pixels, 400, 3000);
            Assert(washout.IrWashoutWarning, "All-invalid depth frame must trigger IrWashoutWarning.");

            // 50% too near -> TooNearWarning
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new DepthImagePixel { Depth = (short)(i < 500 ? 250 : 1400), PlayerIndex = (short)(i >= 500 ? 1 : 0) };
            }
            var near = DepthProcessor.AnalyzeDepthHealth(pixels, 400, 3000);
            Assert(near.TooNearWarning, "High <400mm ratio must trigger TooNearWarning.");
            Assert(near.ActivePlayerCount == 1 && Math.Abs(near.PrimaryUserDistanceMeters - 1.4) < 0.05, "Should detect 1 user at ~1.4m.");
        }

        private static void TestCapabilityProbe()
        {
            var caps = CapabilityAndEnvironmentProbe.ProbeEnvironment();
            Assert(!string.IsNullOrEmpty(caps.InstalledSpeechSummary), "Speech summary must not be empty.");
            Console.WriteLine("         Speech probe: " + caps.InstalledSpeechSummary);
        }

        private static void TestKinectEngineDemo()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinectOmniSuiteTests_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var engine = new KinectEngine())
                {
                    bool colorSeen = false;
                    bool depthSeen = false;
                    bool audioResetFired = false;

                    engine.ColorFrameReady += (s, f) => { if (f != null) colorSeen = true; };
                    engine.DepthFrameReady += (s, f) => { if (f != null) depthSeen = true; };
                    engine.AudioResetRequired += (s, e) => audioResetFired = true;

                    engine.Start(autoFallbackToDemo: true);
                    engine.SetDemoMode(true); // Deterministic even when a physical Kinect is plugged in
                    Thread.Sleep(260);
                    Assert(colorSeen && depthSeen, "Demo Sim must produce both color and depth frames.");

                    engine.SetSkeletonEnabled(false);
                    Assert(audioResetFired, "Toggling SkeletonEnabled must emit AudioResetRequired (Risk Register #1).");

                    bool sawIr = false;
                    engine.ColorFrameReady += (s, f) => { if (f != null && f.IsInfrared) sawIr = true; };
                    engine.SetColorMode(ColorVisualMode.Infrared640x480Fps30);
                    Thread.Sleep(180);
                    Assert(sawIr, "Switching to Infrared640x480Fps30 must emit IsInfrared frames.");

                    var snap = engine.SaveSnapshot(tempDir);
                    Assert(snap.Succeeded && File.Exists(snap.ColorPath) && File.Exists(snap.DepthPath) && File.Exists(snap.TelemetryPath),
                        "SaveSnapshot must write color PNG, depth PNG, and telemetry JSON.");
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        private static void TestAnatomyAssetLoader()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Anatomy");
            var pack = AnatomyAssetLoader.LoadFromDirectory(dir);
            Assert(pack.IsLoaded, "Anatomy pack must load from " + dir);
            Assert(pack.HeadAndHandMeshes.Count == 23, "Expected 23 xray-mirror meshes, got " + pack.HeadAndHandMeshes.Count);
            Assert(pack.Labels.Count == 26, "Expected 26 anatomical labels, got " + pack.Labels.Count);
            Assert(pack.BodySegmentMeshes.Count == 17, "Expected 17 BodyParts3D body segments (incl. NeckCervical + both Hands), got " + pack.BodySegmentMeshes.Count);
            Assert(pack.BodySegmentMeshes.ContainsKey("NeckCervical"), "Missing NeckCervical segment.");
            Assert(pack.BodySegmentMeshes.ContainsKey("HandLeft") && pack.BodySegmentMeshes.ContainsKey("HandRight"), "Missing 27-bone Hand segments.");
            foreach (var kv in pack.BodySegmentMeshes)
            {
                Assert(kv.Value.AnchorA != null && kv.Value.AnchorB != null, "Segment " + kv.Key + " must define AnchorA and AnchorB.");
            }
            Assert(pack.TotalBodyTriangles > 35000 && pack.TotalBodyTriangles < 120000, "Expected fast welded triangle budget (35k..120k), got " + pack.TotalBodyTriangles);
            Console.WriteLine("         Loaded 23 head/hand + 17 body segments ({0:N0} tris), 26 labels", pack.TotalBodyTriangles);
        }

        private static void TestBodyKinetics()
        {
            double rightAngle = BodyKineticsService.ComputeAngleDegrees(0, 1, 0, 0, 0, 0, 1, 0, 0);
            Assert(Math.Abs(rightAngle - 90.0) < 0.01, "90-degree angle expected, got " + rightAngle);

            string tempDir = Path.Combine(Path.GetTempPath(), "KinectBodyTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var svc = new BodyKineticsService())
                {
                    svc.StartRecording(tempDir);
                    var body = svc.GenerateSyntheticBodyFrame(0.033);
                    svc.StopRecording();
                    Assert(body.HasTrackedSkeleton && body.Joints.Count == 20, "Synthetic body must expose 20 joints.");
                    Assert(body.Face.TrackSuccessful, "Synthetic face must report TrackSuccessful.");
                    Assert(File.Exists(svc.CurrentRecordingPath) && new FileInfo(svc.CurrentRecordingPath).Length > 40, "CSV recording must contain header and row.");
                }
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        private static void TestBackgroundRemoval()
        {
            byte[] buf = new byte[5 * 5 * 4];
            buf[(2 * 5 + 2) * 4 + 3] = 255; // single opaque center pixel
            BackgroundRemovalService.ApplyAlphaFeatherInPlace(buf, 5, 5, 1.0);
            Assert(buf[(2 * 5 + 2) * 4 + 3] < 255 && buf[(2 * 5 + 1) * 4 + 3] > 0, "Feather filter must soften center edge alpha.");

            byte[] comp = new byte[buf.Length];
            BackgroundRemovalService.CompositeBackdrop(buf, 5, 5, GreenScreenBackdrop.ChromaGreen, comp);
            Assert(comp[1] == 255 && comp[0] == 0 && comp[2] == 0, "Transparent pixel must composite to ChromaGreen.");
        }

        private static void TestAudioSpeech()
        {
            using (var svc = new AudioBeamAndSpeechService())
            {
                Assert(svc.ActiveRuntime == SpeechRuntimeOption.LocalAiWhisperPcm, "Default speech runtime must be Option 3 (LocalAiWhisperPcm).");
                var data = svc.PollSyntheticTelemetry(0.05);
                Assert(data.PcmBufferedMs > 0, "Option 3 ring buffer must accumulate synthetic 16 kHz PCM.");
                byte[] outBuf = new byte[1024];
                int read = svc.ReadBufferedPcm(outBuf, outBuf.Length);
                Assert(read == 1024, "Should read 1024 bytes from PCM ring buffer.");

                svc.SelectSpeechRuntime(SpeechRuntimeOption.KinectSpeechV11);
                Assert(svc.ActiveRuntime == SpeechRuntimeOption.KinectSpeechV11, "Hot-swap to Option 2 Kinect v11 must succeed.");
                svc.SelectSpeechRuntime(SpeechRuntimeOption.WindowsSystemSpeech);
                Assert(svc.ActiveRuntime == SpeechRuntimeOption.WindowsSystemSpeech, "Hot-swap to Option 1 System.Speech must succeed.");
                svc.SelectSpeechRuntime(SpeechRuntimeOption.LocalAiWhisperPcm);

                svc.HandleAudioResetRequired();
                Assert(svc.AudioReArmCount == 1, "AudioResetRequired must increment re-arm counter.");
            }
        }

        private static void TestAdaptiveInteraction()
        {
            var z1 = AdaptiveInteractionService.EvaluateZone(AdaptiveZoneState.MidGesture, 0.85);
            Assert(z1 == AdaptiveZoneState.NearTouch, "Distance 0.85m must switch to NearTouch.");
            var stay = AdaptiveInteractionService.EvaluateZone(AdaptiveZoneState.NearTouch, 1.18);
            Assert(stay == AdaptiveZoneState.NearTouch, "Hysteresis must hold NearTouch at 1.18m.");
            var z2 = AdaptiveInteractionService.EvaluateZone(AdaptiveZoneState.NearTouch, 1.40);
            Assert(z2 == AdaptiveZoneState.MidGesture, "Distance 1.40m must transition to MidGesture.");
            var z3 = AdaptiveInteractionService.EvaluateZone(AdaptiveZoneState.MidGesture, 2.75);
            Assert(z3 == AdaptiveZoneState.FarAttract, "Distance 2.75m must switch to FarAttract.");

            using (var svc = new AdaptiveInteractionService())
            {
                var d = svc.PollSynthetic(0.033, irWashout: true);
                Assert(d.VoiceOnlySunlightFallback && !d.HasHandPointer, "IR washout must enable VoiceOnlySunlightFallback.");
            }
        }

        private static void TestFusionExport()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinectFusionTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var svc = new KinectFusionService())
                {
                    string ply = svc.ExportMesh(tempDir, FusionExportFormat.PlyColored);
                    string obj = svc.ExportMesh(tempDir, FusionExportFormat.Obj);
                    string stl = svc.ExportMesh(tempDir, FusionExportFormat.StlBinary);
                    Assert(File.Exists(ply) && File.ReadAllText(ply).Contains("property uchar red"), ".PLY must export vertex color.");
                    Assert(File.Exists(obj) && File.ReadAllText(obj).Contains("v "), ".OBJ must export vertices.");
                    Assert(File.Exists(stl) && new FileInfo(stl).Length >= 84, "Binary .STL must have valid header + triangles.");
                }
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        private static void TestOscEncoding()
        {
            byte[] pkt = OscMocapStreamer.BuildOscMessage("/kinect/face/pose", 12.5f, -4.0f, 1);
            Assert(pkt.Length % 4 == 0, "OSC packet length must be 4-byte aligned.");
            string head = Encoding.ASCII.GetString(pkt, 0, 17);
            Assert(head == "/kinect/face/pose", "OSC address mismatch: " + head);
        }

        private static void TestBridgeRest()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig { Port = 18181, AllowTelemetryRead = true };
                bool started = bridge.Start(cfg);
                Assert(started && bridge.IsRunning, "KinectBridge must start cleanly on 127.0.0.1:18181.");

                using (var wc = new WebClient())
                {
                    string openapi = wc.DownloadString("http://127.0.0.1:18181/api/v1/openapi.json");
                    Assert(openapi.Contains("Kinect Omni-Suite REST API"), "OpenAPI JSON must return API title.");
                    string status = wc.DownloadString("http://127.0.0.1:18181/api/v1/status");
                    Assert(status.Contains("telemetry") && status.Contains("bridge"), "Status JSON must include telemetry and bridge.");
                }
            }
        }

        private static void TestBridgeMcpGuardrails()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig
                {
                    Port = 18182,
                    AllowTelemetryRead = true,
                    AllowCameraCaptures = false,
                    AllowHardwareControl = false,
                    BearerToken = "secret-token"
                };
                Assert(bridge.Start(cfg), "KinectBridge must start on 127.0.0.1:18182.");

                // 1. Missing Bearer token must return 401
                bool got401 = false;
                try
                {
                    PostJson("http://127.0.0.1:18182/mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}", null);
                }
                catch (WebException ex)
                {
                    var resp = ex.Response as HttpWebResponse;
                    got401 = resp != null && resp.StatusCode == HttpStatusCode.Unauthorized;
                }
                Assert(got401, "Missing Bearer token must return 401 Unauthorized.");

                // 2. Golden Rule endpoint helper works with valid token
                string endpoints = PostJson("http://127.0.0.1:18182/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_get_stream_endpoints\",\"arguments\":{}}}",
                    "secret-token");
                Assert(endpoints.Contains("ws://127.0.0.1:18182/ws/telemetry"), "MCP endpoints tool must return Layer 4A WebSocket URL.");

                // 3. Default-OFF Camera Capture & Hardware Control must return PERMISSION_DENIED
                string deniedCam = PostJson("http://127.0.0.1:18182/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_capture_frame\",\"arguments\":{\"stream\":\"rgb\"}}}",
                    "secret-token");
                Assert(deniedCam.Contains("PERMISSION_DENIED"), "Camera capture must be denied when scope is OFF.");

                string deniedTilt = PostJson("http://127.0.0.1:18182/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_set_tilt\",\"arguments\":{\"angle_deg\":10}}}",
                    "secret-token");
                Assert(deniedTilt.Contains("PERMISSION_DENIED"), "Hardware tilt control must be denied when scope is OFF.");
            }
        }

        private static void TestDeskCompanion()
        {
            var desk = new DeskCompanionEngine { AutoLockArmed = true, AutoTiltEnabled = true };
            var upright = new BodyFrameData { HasTrackedSkeleton = true };
            upright.Joints[JointType.Head] = new JointPointData { JointType = JointType.Head, X = 0f, Y = 0.30f, Z = 0.90f };
            upright.Joints[JointType.ShoulderCenter] = new JointPointData { JointType = JointType.ShoulderCenter, X = 0f, Y = 0.05f, Z = 0.90f };

            desk.Calibrate(upright);
            var okState = desk.Tick(upright, tooNearWarning: false, primaryDistanceMeters: 0.90, dtSeconds: 0.5);
            Assert(okState.IsCalibrated && okState.PostureScore > 95.0, "Calibrated upright posture should score >95.");

            // TooNear (<40 cm) must suppress absence timer & auto-lock
            var nearState = desk.Tick(null, tooNearWarning: true, primaryDistanceMeters: 0.32, dtSeconds: 1.0);
            Assert(nearState.TooNearLeaningIn && nearState.AbsenceSeconds == 0.0 && !nearState.AutoLockTriggered,
                "TooNear guard must treat <40 cm as leaning in, never absent.");

            // Slouching posture drops score significantly
            var slouched = new BodyFrameData { HasTrackedSkeleton = true };
            slouched.Joints[JointType.Head] = new JointPointData { JointType = JointType.Head, X = 0f, Y = 0.20f, Z = 0.72f };
            slouched.Joints[JointType.ShoulderCenter] = new JointPointData { JointType = JointType.ShoulderCenter, X = 0f, Y = 0.05f, Z = 0.90f };
            var slouchState = desk.Tick(slouched, tooNearWarning: false, primaryDistanceMeters: 0.72, dtSeconds: 0.5);
            Assert(slouchState.PostureScore < 70.0 && slouchState.SlouchAlertActive, "Slouched pose must lower score and activate alert.");

            // Discrete sit -> stand auto-tilt triggers after 3 s hold
            int? requestedTilt = null;
            desk.DiscreteTiltRequested += a => requestedTilt = a;
            var standing = new BodyFrameData { HasTrackedSkeleton = true };
            standing.Joints[JointType.Head] = new JointPointData { JointType = JointType.Head, X = 0f, Y = 0.65f, Z = 0.90f };
            standing.Joints[JointType.ShoulderCenter] = new JointPointData { JointType = JointType.ShoulderCenter, X = 0f, Y = 0.35f, Z = 0.90f };
            for (int i = 0; i < 4; i++) desk.Tick(standing, false, 0.90, 1.0);
            Assert(requestedTilt.HasValue && requestedTilt.Value > 0, "Sustained standing shift must trigger discrete tilt up.");
        }

        private static void TestWorkshopMode()
        {
            var ws = new WorkshopDisplayEngine();
            ws.SelectPreset("10m Shop Timer", 600);
            ws.StartPauseTimer();
            var s1 = ws.Tick(AdaptiveZoneState.FarAttract, irWashoutWarning: false, dtSeconds: 1.0);
            Assert(s1.RemainingSeconds < 600.0 && s1.UiScaleFactor > 1.4, "Timer must count down and scale up in FarAttract.");

            ws.ToggleChecklistItem("ppe");
            var s2 = ws.Tick(AdaptiveZoneState.NearTouch, irWashoutWarning: true, dtSeconds: 0.5);
            Assert(s2.VoiceOnlyFallback, "IR washout must enable VoiceOnlyFallback.");
            Assert(s2.Checklist.Exists(c => c.Id == "ppe" && c.IsChecked), "Checklist toggle must persist.");
        }

        private static void TestSpatialSentry()
        {
            var sentry = new SpatialSentryEngine { IsArmed = true, MinDepthMeters = 0.8, MaxDepthMeters = 3.5, MinHeightMeters = 0.65 };

            // Low pet (0.35 m height) must be ignored
            var pet = new List<SentryBlob> { new SentryBlob { DepthMeters = 1.8, AngleDeg = 5.0, HeightMeters = 0.35 } };
            var stPet = sentry.EvaluateBlobs(pet, soundAngleDeg: 5.0, soundConfidence: 0.8);
            Assert(stPet.TotalAlerts == 0 && stPet.ActiveBlobs.Count == 0, "Pet height below MinHeightMeters must be filtered out.");

            // Person (1.65 m) with corroborated audio bearing must trigger alert + audio flag
            var person = new List<SentryBlob> { new SentryBlob { DepthMeters = 2.1, AngleDeg = 12.0, HeightMeters = 1.65 } };
            var stHit = sentry.EvaluateBlobs(person, soundAngleDeg: 20.0, soundConfidence: 0.65);
            Assert(stHit.TotalAlerts == 1 && stHit.RecentEvents[0].AudioCorroborated,
                "Person inside 3D tripwire with audio within 22 deg & conf>=0.45 must alert with AudioCorroborated.");
        }

        private static void TestRehabKinetics()
        {
            var rehab = new RehabKineticsEngine { SelectedDrill = RehabDrillKind.ShoulderAbduction };

            // Frame with inferred joints must be skipped completely
            var inferred = new BodyFrameData
            {
                HasTrackedSkeleton = true,
                JointAngles = new JointAngleSnapshot { LeftShoulderDeg = 120, RightShoulderDeg = 120, HasInferredJoints = true }
            };
            var sSkip = rehab.ProcessBodyFrame(inferred);
            Assert(sSkip.InferredFrameSkipped && sSkip.LeftPeakRomDeg == 0 && sSkip.RepCount == 0,
                "Inferred joint frame must be skipped without mutating peak ROM or reps.");

            // Valid abduction peak -> return completes 1 rep and tracks Peak ROM + symmetry
            var peak = new BodyFrameData
            {
                HasTrackedSkeleton = true,
                JointAngles = new JointAngleSnapshot { LeftShoulderDeg = 95, RightShoulderDeg = 90, HasInferredJoints = false }
            };
            var rest = new BodyFrameData
            {
                HasTrackedSkeleton = true,
                JointAngles = new JointAngleSnapshot { LeftShoulderDeg = 15, RightShoulderDeg = 15, HasInferredJoints = false }
            };
            rehab.ProcessBodyFrame(peak);
            var sDone = rehab.ProcessBodyFrame(rest);
            Assert(sDone.RepCount == 1, "Expected 1 completed rep, got " + sDone.RepCount);
            Assert(sDone.LeftPeakRomDeg >= 95.0 && sDone.RightPeakRomDeg >= 90.0, "Peak ROM must record L/R peaks.");
        }

        private static void TestInteractiveArtAndMcpSentry()
        {
            var art = new InteractiveArtEngine();
            var slots = new[] { true, false, true, true, false, true };
            var state = art.UpdateFromMetrics(4, slots, 0.72, 0.30, hasMotion: true);
            Assert(state.ActivePlayerCount == 4 && state.MidiNote >= 48 && state.MidiNote <= 84 && state.MidiVelocity > 0,
                "Interactive art must track 4 players and emit valid pentatonic MIDI note/velocity.");

            byte[] oscArt = OscMocapStreamer.BuildOscMessage("/kinect/art/note", state.MidiNote, state.MidiVelocity, (float)state.MotionEnergy, state.ActivePlayerCount);
            Assert(oscArt.Length % 4 == 0 && Encoding.ASCII.GetString(oscArt, 0, 16) == "/kinect/art/note", "OSC /kinect/art/note must encode cleanly.");

            // Verify 10th MCP tool kinect_sentry_control respects permissions
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig { Port = 18183, AllowTelemetryRead = true, AllowHardwareControl = false };
                Assert(bridge.Start(cfg), "Bridge must start on 18183.");

                string toolsList = PostJson("http://127.0.0.1:18183/mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}", null);
                Assert(toolsList.Contains("kinect_sentry_control"), "tools/list must include 10th tool kinect_sentry_control.");

                string statusOk = PostJson("http://127.0.0.1:18183/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_sentry_control\",\"arguments\":{\"action\":\"status\"}}}", null);
                Assert(statusOk.Contains("IsArmed") && !statusOk.Contains("PERMISSION_DENIED"), "sentry status must be allowed with Telemetry scope.");

                string armDenied = PostJson("http://127.0.0.1:18183/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_sentry_control\",\"arguments\":{\"action\":\"arm\"}}}", null);
                Assert(armDenied.Contains("PERMISSION_DENIED"), "sentry arm must be denied when Hardware Control scope is OFF.");
            }
        }

        private static void TestHollywoodVoiceDefaults()
        {
            using (var voice = new HollywoodVoiceEngine())
            {
                Assert(voice.Config.ActiveTier == HollywoodVoiceTier.LocalSpeedKing, "Default tier must be LocalSpeedKing.");
                Assert(voice.Config.KokoroVoiceId == "af_heart", "Default Kokoro voice must be af_heart.");

                voice.SelectTier(HollywoodVoiceTier.CloudCinema);
                Assert(voice.Config.ActiveTier == HollywoodVoiceTier.CloudCinema, "Hot-swap to CloudCinema must succeed.");
                voice.SelectTier(HollywoodVoiceTier.LocalVoiceCloning);
                Assert(voice.Config.ActiveTier == HollywoodVoiceTier.LocalVoiceCloning, "Hot-swap to LocalVoiceCloning must succeed.");
                voice.SelectTier(HollywoodVoiceTier.GeminiLiveNative);
                Assert(voice.Config.ActiveTier == HollywoodVoiceTier.GeminiLiveNative, "Hot-swap to GeminiLiveNative must succeed.");
                voice.SelectTier(HollywoodVoiceTier.LocalSpeedKing);
                Assert(voice.EngineName.Contains("Kokoro-82M"), "LocalSpeedKing backend name must report Kokoro-82M.");
            }
        }

        private static void TestHollywoodVoiceCommandRouter()
        {
            var m1 = HollywoodVoiceEngine.MatchCockpitCommand("Please arm sentry now.");
            Assert(m1.Matched && m1.CommandKey == "arm sentry" && m1.SpokenConfirmation.Length > 0, "Should match 'arm sentry'.");

            var m2 = HollywoodVoiceEngine.MatchCockpitCommand("Can you switch to infrared mode?");
            Assert(m2.Matched && m2.CommandKey == "infrared mode", "Should match 'infrared mode'.");

            var m3 = HollywoodVoiceEngine.MatchCockpitCommand("What is the weather in Tokyo?");
            Assert(!m3.Matched, "Conversational question must not match a hardcoded Kinect command.");
        }

        private static void TestBridgeVoiceAndMcpSpeak()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig { Port = 18184, AllowTelemetryRead = true, AllowAudioTranscripts = false };
                Assert(bridge.Start(cfg), "Bridge must start on 18184.");

                using (var wc = new WebClient())
                {
                    string vStatus = wc.DownloadString("http://127.0.0.1:18184/api/v1/voice/status");
                    Assert(vStatus.Contains("LocalSpeedKing"), "Voice status must default to LocalSpeedKing.");
                }

                string toolsList = PostJson("http://127.0.0.1:18184/mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}", null);
                Assert(toolsList.Contains("kinect_speak"), "tools/list must include 11th tool kinect_speak.");

                string denied = PostJson("http://127.0.0.1:18184/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_speak\",\"arguments\":{\"text\":\"hello\"}}}", null);
                Assert(denied.Contains("PERMISSION_DENIED"), "kinect_speak must be denied when Audio scope is OFF.");

                string cfgResp = PostJson("http://127.0.0.1:18184/api/v1/voice/config",
                    "{\"tier\":\"LocalVoiceCloning\",\"voice\":\"am_fenrir\",\"speed\":1.1}", null);
                Assert(cfgResp.Contains("LocalVoiceCloning") && cfgResp.Contains("am_fenrir"), "Voice config POST must hot-swap tier and voice.");
            }
        }

        private static void TestExternalTranscriptIngest()
        {
            using (var svc = new AudioBeamAndSpeechService())
            {
                SpeechRecognitionEvent captured = null;
                svc.SpeechRecognized += (s, e) => captured = e;
                var evt = svc.InjectExternalTranscript("take snapshot", 0.97, "Parakeet TDT 0.6B v3", 14.5);
                Assert(evt != null && captured != null, "InjectExternalTranscript must emit SpeechRecognized.");
                Assert(captured.Text == "take snapshot" && Math.Abs(captured.SoundAngleDeg - 14.5) < 0.01, "Transcript payload mismatch.");
            }
        }

        private static void TestSuperResGeometry()
        {
            int w, h;
            UpscaleGeometry.ComputeOutputDimensions(UpscaleTargetResolution.Hd720p, UpscaleFramingMode.Preserve4x3, out w, out h);
            Assert(w == 960 && h == 720, "720p 4:3 expected 960x720.");
            UpscaleGeometry.ComputeOutputDimensions(UpscaleTargetResolution.Fhd1080p, UpscaleFramingMode.SmartCrop16x9, out w, out h);
            Assert(w == 1920 && h == 1080, "1080p 16:9 crop expected 1920x1080.");
            UpscaleGeometry.ComputeOutputDimensions(UpscaleTargetResolution.Qhd2K1440p, UpscaleFramingMode.Pillarbox16x9, out w, out h);
            Assert(w == 2560 && h == 1440, "2K pillarbox expected 2560x1440.");
            UpscaleGeometry.ComputeOutputDimensions(UpscaleTargetResolution.Qhd2K1440p, UpscaleFramingMode.Preserve4x3, out w, out h);
            Assert(w == 1920 && h == 1440, "2K 4:3 expected 1920x1440.");
        }

        private static void TestSuperResRealtimeRcas()
        {
            byte[] src = new byte[64 * 48 * 4];
            for (int i = 0; i < src.Length; i += 4)
            {
                src[i] = 100; src[i + 1] = 140; src[i + 2] = 180; src[i + 3] = 255;
            }
            byte[] up = SuperResolutionService.UpscaleBgra32Realtime(src, 64, 48, 128, 72, UpscaleFramingMode.Pillarbox16x9, 0.35);
            Assert(up.Length == 128 * 72 * 4, "Upscaled buffer size must match 128x72x4.");
            Assert(up[0] == 0 && up[3] == 255, "Pillarbox sidebars must be opaque black.");
            int midIdx = (36 * 128 + 64) * 4;
            Assert(up[midIdx + 2] > 170, "Pillarbox center must contain scaled image pixels.");
        }

        private static void TestSuperResRecorder()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinectRecTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var svc = new SuperResolutionService())
                {
                    string folder = svc.StartRecording(tempDir, UpscaleFrameKind.RgbVideo);
                    byte[] px = new byte[16 * 12 * 4];
                    svc.OnColorFrame(new VideoFrameBuffer { Width = 16, Height = 12, Bgra32Pixels = px });
                    svc.OnColorFrame(new VideoFrameBuffer { Width = 16, Height = 12, Bgra32Pixels = px });
                    var st = svc.StopRecording();
                    Assert(!st.IsRecording && st.FramesCaptured == 2, "Expected 2 recorded PNG frames.");
                    Assert(Directory.GetFiles(folder, "*.png").Length == 2, "PNG sequence folder must contain 2 files.");
                }
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        private static void TestBridgeUpscaleAndMcp12()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig { Port = 18185, AllowTelemetryRead = true, AllowHardwareControl = false };
                Assert(bridge.Start(cfg), "Bridge must start on 18185.");

                using (var wc = new WebClient())
                {
                    string st = wc.DownloadString("http://127.0.0.1:18185/api/v1/upscale/status");
                    Assert(st.Contains("daemon") && st.Contains("job"), "Upscale status must return daemon and job.");
                }

                string toolsList = PostJson("http://127.0.0.1:18185/mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}", null);
                Assert(toolsList.Contains("kinect_upscale_video"), "tools/list must include 12th tool kinect_upscale_video.");

                string denied = PostJson("http://127.0.0.1:18185/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_upscale_video\",\"arguments\":{\"action\":\"start\",\"input_path\":\"x.mp4\"}}}", null);
                Assert(denied.Contains("PERMISSION_DENIED"), "kinect_upscale_video start must require Hardware Control scope.");
            }
        }

        private static void TestCameraInspectorClassification()
        {
            string vid, pid;
            CameraDeviceInspector.ParseUsbVidPid(@"\\?\usb#vid_046d&pid_085c&mi_00#7&1234", out vid, out pid);
            Assert(vid == "046D" && pid == "085C", "VID/PID parsing failed.");
            Assert(CameraDeviceInspector.ResolveVendorName("046D", "HD Pro Webcam C922") == "Logitech", "Vendor lookup must resolve Logitech.");

            var p1 = CameraDeviceInspector.ClassifyAndEnrichDevice("OBS Virtual Camera", "virtual://obs", 0);
            Assert(p1.Kind == CameraDeviceKind.VirtualCamera, "OBS must classify as VirtualCamera.");

            var p2 = CameraDeviceInspector.ClassifyAndEnrichDevice("DroidCam Source 3", "usb://droidcam", 1);
            Assert(p2.Kind == CameraDeviceKind.PhoneCameraBridge, "DroidCam must classify as PhoneCameraBridge.");

            var p3 = CameraDeviceInspector.ClassifyAndEnrichDevice("Logitech BRIO", @"\\?\usb#vid_046d&pid_085e", 2);
            Assert(p3.Kind == CameraDeviceKind.StandardRgbWebcam && p3.VendorName == "Logitech", "BRIO must classify as Logitech RGB webcam.");
        }

        private static void TestCameraInspectorMatrix()
        {
            var rgbMatrix = CameraDeviceInspector.BuildWorkspaceMatrix(
                new DeviceAssetMatrix { HasRgb = true, HasMetricDepth = false, HasHardwareSkeleton = false, HasBeamformingMicArray = false },
                CameraDeviceKind.StandardRgbWebcam);
            Assert(rgbMatrix.Count == 9, "Matrix must cover all 9 workspaces.");
            Assert(rgbMatrix[0].Readiness == WorkspaceReadinessLevel.Native, "WS1 Lab must be Native on RGB webcam.");
            Assert(rgbMatrix[1].Readiness == WorkspaceReadinessLevel.AiAugmented, "WS2 Body must be AiAugmented on RGB webcam.");
            Assert(rgbMatrix[2].Readiness == WorkspaceReadinessLevel.HardwareRequired, "WS3 Scan must be HardwareRequired on RGB webcam.");
            Assert(rgbMatrix[4].Readiness == WorkspaceReadinessLevel.Native, "WS5 Audio must be Native via PC mic fallback.");
            Assert(rgbMatrix[8].Readiness == WorkspaceReadinessLevel.Native, "WS9 Upscale must be Native on RGB webcam.");

            var demo = CameraDeviceInspector.BuildSyntheticDemoProfile();
            Assert(demo.WorkspaceMatrix.TrueForAll(w => w.Readiness == WorkspaceReadinessLevel.Native), "Demo Sim must report Native across all 9 workspaces.");
        }

        private static void TestCameraInspectorAuditExport()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "camera_audit_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var report = CameraDeviceInspector.InspectAll(CameraDeviceInspector.DemoDeviceId);
                Assert(report.Devices.Count >= 1 && !string.IsNullOrEmpty(report.Summary), "Audit report must include at least Demo Sim and summary.");
                CameraDeviceInspector.ExportAuditJson(report, tempFile);
                Assert(File.Exists(tempFile) && File.ReadAllText(tempFile).Contains("WorkspaceMatrix"), "Exported audit JSON must contain WorkspaceMatrix.");
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestBridgeDevicesAndMcp13()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                var cfg = new BridgeConfig { Port = 18186, AllowTelemetryRead = true, AllowHardwareControl = false };
                Assert(bridge.Start(cfg), "Bridge must start on 18186.");

                using (var wc = new WebClient())
                {
                    string devJson = wc.DownloadString("http://127.0.0.1:18186/api/v1/devices");
                    Assert(devJson.Contains("demo://synthetic-kinect-v1"), "/api/v1/devices must include Demo Sim.");
                }

                string toolsList = PostJson("http://127.0.0.1:18186/mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{}}", null);
                Assert(toolsList.Contains("kinect_inspect_cameras"), "tools/list must include 13th tool kinect_inspect_cameras.");

                string denied = PostJson("http://127.0.0.1:18186/mcp",
                    "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"kinect_inspect_cameras\",\"arguments\":{\"action\":\"select\",\"device_id\":\"demo://synthetic-kinect-v1\"}}}", null);
                Assert(denied.Contains("PERMISSION_DENIED"), "kinect_inspect_cameras select must require Hardware Control scope.");
            }
        }

        private static void TestDiagnosticTraceLogger()
        {
            string tempLogs = Path.Combine(Path.GetTempPath(), "KinectTraceTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var logger = new DiagnosticTraceLogger(tempLogs))
                {
                    logger.WriteStartupBanner("v1.4.0-test");
                    logger.Write(EngineLogLevel.Info, "TEST", "Trace entry ok");
                    logger.LogException("TEST", "Simulated failure", new InvalidOperationException("Boom"));
                    logger.Flush(2000);

                    Assert(File.Exists(logger.LatestLogPath), "Latest trace log must be created.");
                    string content = File.ReadAllText(logger.LatestLogPath);
                    Assert(content.Contains("v1.4.0-test") && content.Contains("Trace entry ok") && content.Contains("InvalidOperationException") && content.Contains("Boom"),
                        "Trace log must contain banner, info line, exception type, and message.");
                    Assert(logger.GetRecentLines(10).Length >= 2, "Recent lines buffer must retain written entries.");
                }
            }
            finally
            {
                if (Directory.Exists(tempLogs)) Directory.Delete(tempLogs, recursive: true);
            }
        }

        private static void TestDiagnosticTracePerfAndHttpHelpers()
        {
            string tempLogs = Path.Combine(Path.GetTempPath(), "KinectTracePerf_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var logger = new DiagnosticTraceLogger(tempLogs))
                {
                    logger.WritePerf("PIPELINE", "RGB=30.0fps RAM=250MB");
                    logger.WriteStateTransition("WORKSPACE", "WS1", "WS2", "user");
                    logger.WriteHttpFailure("HTTP", "POST", "http://127.0.0.1:11434/api/chat", 500, "{\"error\":\"out of memory\"}", 412);
                    logger.WriteDaemonOutput("VOICE", true, "loading kokoro onnx");
                    logger.Flush(2000);

                    string content = File.ReadAllText(logger.LatestLogPath);
                    Assert(content.Contains("[PERF") && content.Contains("RGB=30.0fps"), "Perf entry missing.");
                    Assert(content.Contains("[STATE") && content.Contains("WS1 -> WS2"), "State transition entry missing.");
                    Assert(content.Contains("[HTTPERR]") && content.Contains("HTTP 500") && content.Contains("out of memory"), "HTTP error body missing.");
                    Assert(content.Contains("VOICE-ERR") && content.Contains("loading kokoro onnx"), "Daemon output missing.");
                    Assert(logger.DroppedLineCount == 0, "Zero lines should be dropped under normal load.");
                }
            }
            finally
            {
                if (Directory.Exists(tempLogs)) Directory.Delete(tempLogs, recursive: true);
            }
        }

        private static void TestHollywoodVoiceLightweightPicker()
        {
            var models = new List<string> { "llama3.2:3b", "qwen2:0.5b", "gemma3:1b" };
            Assert(HollywoodVoiceEngine.PickBestLightweightModel(models) == "gemma3:1b", "Must prefer gemma3:1b when installed.");
            Assert(HollywoodVoiceEngine.PickBestLightweightModel(new List<string> { "custom:7b" }) == "custom:7b", "Must fallback to first installed model.");
            Assert(HollywoodVoiceEngine.PickBestLightweightModel(new List<string>()) == null, "Empty list must return null.");
        }

        private static void TestBridgeKeepsBodyAndMatteActive()
        {
            using (var engine = new KinectEngine())
            using (var bridge = new KinectBridgeServer(engine))
            {
                engine.SetDemoMode(true);
                engine.SetActiveWorkspace(8);

                int bodyCount = 0;
                int matteCount = 0;
                engine.BodyKinetics.BodyFrameReady += (s, b) => Interlocked.Increment(ref bodyCount);
                engine.BackgroundRemoval.MatteFrameReady += (s, m) => Interlocked.Increment(ref matteCount);

                Assert(bridge.Start(new BridgeConfig { Port = 18187, AllowTelemetryRead = true }), "Bridge must start on 18187.");
                Assert(engine.KeepBodyPipelineActive && engine.KeepMattePipelineActive, "Bridge Start must enable KeepBodyPipelineActive and KeepMattePipelineActive.");

                Thread.Sleep(250);
                Assert(Volatile.Read(ref bodyCount) > 0, "Body frames must continue streaming on WS8 while Bridge is active.");
                Assert(Volatile.Read(ref matteCount) > 0, "Matte frames must continue streaming on WS8 while Bridge is active.");

                bridge.Stop();
                Assert(!engine.KeepBodyPipelineActive && !engine.KeepMattePipelineActive, "Bridge Stop must release KeepBody/KeepMatte flags.");
            }
        }

        private static void TestSafeCoordinateMapper()
        {
            var pt = new SkeletonPoint { X = 0.25f, Y = 0.15f, Z = 1.0f };
            ColorImagePoint cp = SafeCoordinateMapper.MapSkeletonPointFallback(pt, ColorImageFormat.RgbResolution640x480Fps30);
            Assert(cp.X > 440 && cp.X < 490, "Expected stereo-pinhole X near 464, got " + cp.X);
            Assert(cp.Y > 145 && cp.Y < 190, "Expected stereo-pinhole Y near 167, got " + cp.Y);

            var depth = new DepthImagePixel[640 * 480];
            depth[240 * 640 + 320] = new DepthImagePixel { Depth = 1000 };
            var mapped = new ColorImagePoint[640 * 480];
            SafeCoordinateMapper.MapDepthFrameFallback(DepthImageFormat.Resolution640x480Fps30, depth, ColorImageFormat.RgbResolution640x480Fps30, mapped);
            ColorImagePoint centerMapped = mapped[240 * 640 + 320];
            Assert(centerMapped.X > 325 && centerMapped.X < 345, "Expected stereo baseline X shift >325, got " + centerMapped.X);
            Assert(mapped[0].X == int.MinValue, "Invalid depth pixels must map to int.MinValue sentinel.");
        }

        private static string PostJson(string url, string body, string bearerToken)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            if (!string.IsNullOrEmpty(bearerToken))
            {
                req.Headers["Authorization"] = "Bearer " + bearerToken;
            }
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            req.ContentLength = bytes.Length;
            using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            using (var resp = req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }
    }
}
