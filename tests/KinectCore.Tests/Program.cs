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
            Console.WriteLine("=== Kinect Omni-Suite — KinectCore Unit Tests (Phase 1 v0.1) ===");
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
            Assert(pack.BodySegmentMeshes.Count == 14, "Expected 14 BodyParts3D body segments, got " + pack.BodySegmentMeshes.Count);
            Assert(pack.TotalBodyTriangles > 30000, "Expected >30k body triangles, got " + pack.TotalBodyTriangles);
            Console.WriteLine("         Loaded 23 head/hand + 14 body segments ({0:N0} tris), 26 labels", pack.TotalBodyTriangles);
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
