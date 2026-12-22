using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// World-class zero-dependency Camera Device Inspector for Windows x64 (.NET 4.8.1).
    /// Audits ALL connected Kinect sensors, UVC/DirectShow RGB webcams, virtual cameras,
    /// phone-bridge cameras, Demo Sim, and Windows audio capture inputs—returning native
    /// format capabilities, hardware control ranges, USB VID/PID vendor identification,
    /// and a 9-workspace asset utilization matrix.
    /// </summary>
    public static class CameraDeviceInspector
    {
        public const string DemoDeviceId = "demo://synthetic-kinect-v1";

        private static readonly Guid CLSID_SystemDeviceEnum = new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86");
        private static readonly Guid CLSID_VideoInputDeviceCategory = new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
        private static readonly Guid IID_IBaseFilter = new Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770");
        private static readonly Guid IID_IPropertyBag = new Guid("55272A00-42CB-11CE-8135-00AA004BB851");
        private static readonly Guid IID_IAMStreamConfig = new Guid("C6E13340-30AC-11D0-A18C-00A0C9118956");
        private static readonly Guid MEDIATYPE_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid FORMAT_VideoInfo = new Guid("05589F80-C356-11CE-BF01-00AA0055595A");
        private static readonly Guid FORMAT_VideoInfo2 = new Guid("F72A76A0-EB0A-11D0-ACE4-0000C0CC16BA");

        private static readonly Dictionary<string, string> KnownUsbVendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "045E", "Microsoft" },
            { "046D", "Logitech" },
            { "8086", "Intel" },
            { "2BC5", "Orbbec" },
            { "0FD9", "Elgato" },
            { "1532", "Razer" },
            { "054C", "Sony" },
            { "04A9", "Canon" },
            { "04B0", "Nikon" },
            { "0B05", "ASUS" },
            { "0C45", "Sonix / Microdia" },
            { "04F2", "Chicony" },
            { "1BCF", "SunplusIT" },
            { "05A3", "ARC / Generic UVC" },
            { "2E1A", "Insta360" }
        };

        public static CameraSystemAuditReport InspectAll(string activeDeviceId = "")
        {
            var report = new CameraSystemAuditReport
            {
                InspectedAtUtc = DateTime.UtcNow.ToString("o"),
                ActiveDeviceId = activeDeviceId ?? string.Empty
            };

            // 1. Connected Kinect v1 sensors
            try
            {
                foreach (KinectSensor sensor in KinectSensor.KinectSensors)
                {
                    if (sensor.Status != KinectStatus.Connected) continue;
                    report.Devices.Add(BuildKinectProfile(sensor));
                }
            }
            catch { }

            // 2. Windows UVC / DirectShow / Virtual / Phone Bridge video capture devices
            try
            {
                foreach (var cam in EnumerateDirectShowCameras())
                {
                    // Skip Kinect's own secondary WDM camera stub if already represented natively
                    if (cam.FriendlyName != null && cam.FriendlyName.IndexOf("Kinect", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        report.Devices.Any(d => d.Kind == CameraDeviceKind.KinectV1Commercial || d.Kind == CameraDeviceKind.KinectV1Xbox360))
                    {
                        continue;
                    }
                    report.Devices.Add(cam);
                }
            }
            catch { }

            // 3. Always expose Demo Sim (Synthetic Kinect v1)
            report.Devices.Add(BuildSyntheticDemoProfile());

            // 4. Audio input devices (winmm waveIn)
            report.AudioInputs = EnumerateAudioInputs();

            int realCount = report.Devices.Count(d => d.Kind != CameraDeviceKind.SyntheticDemo);
            report.Summary = string.Format("Detected {0} physical/virtual camera(s), {1} audio input(s), plus Demo Sim.",
                realCount, report.AudioInputs.Count);
            return report;
        }

        public static CameraDeviceProfile BuildKinectProfile(KinectSensor sensor)
        {
            SensorCapabilities caps = CapabilityAndEnvironmentProbe.ProbeSensor(sensor);
            bool commercial = caps.SupportsNearMode || caps.SupportsCameraSettings || caps.SupportsInfraredEmitterToggle;
            var profile = new CameraDeviceProfile
            {
                DeviceId = "kinect-v1://" + (sensor.UniqueKinectId ?? "0"),
                FriendlyName = caps.SensorModelName,
                VendorName = "Microsoft",
                UsbVid = "045E",
                UsbPid = commercial ? "02C2" : "02AE",
                BusType = "USB 2.0",
                DevicePath = sensor.DeviceConnectionId ?? string.Empty,
                Kind = commercial ? CameraDeviceKind.KinectV1Commercial : CameraDeviceKind.KinectV1Xbox360,
                IsAvailable = true,
                MaxResolutionLabel = "1280×960",
                MaxFps = 30.0,
                PeakMegapixels = 1.23,
                SupportedFormats = new List<CameraFormatCapability>
                {
                    MakeFormat(640, 480, 30, "RGB32"),
                    MakeFormat(1280, 960, 12, "RGB32"),
                    MakeFormat(640, 480, 30, "IR16"),
                    MakeFormat(640, 480, 30, "DEPTH16"),
                    MakeFormat(320, 240, 30, "DEPTH16")
                },
                HardwareControls = new List<CameraControlCapability>
                {
                    new CameraControlCapability { Name = "Motorized Tilt", Supported = true, Min = -27, Max = 27, Step = 1, DefaultValue = 0, SupportsAuto = false },
                    new CameraControlCapability { Name = "Near Mode (0.4m)", Supported = caps.SupportsNearMode, Min = 0, Max = 1, Step = 1 },
                    new CameraControlCapability { Name = "IR Emitter Toggle", Supported = caps.SupportsInfraredEmitterToggle, Min = 0, Max = 1, Step = 1 },
                    new CameraControlCapability { Name = "Exposure / Gain / WB", Supported = caps.SupportsCameraSettings, Min = 0, Max = 100, Step = 1, SupportsAuto = true }
                },
                Assets = new DeviceAssetMatrix
                {
                    HasRgb = true,
                    HasMetricDepth = true,
                    HasActiveInfrared = true,
                    HasHardwareSkeleton = true,
                    HasMotorizedTilt = true,
                    HasAccelerometer = true,
                    HasBeamformingMicArray = true,
                    SupportsNearMode = caps.SupportsNearMode,
                    SupportsManualCameraControls = caps.SupportsCameraSettings,
                    CanUseAiMonocularDepth = true,
                    CanUseAiRgbPose = true
                }
            };

            profile.WorkspaceMatrix = BuildWorkspaceMatrix(profile.Assets, profile.Kind);
            profile.TopRecommendation = commercial
                ? "Full native stack unlocked: 0.4 m Near Mode, BodyParts3D X-Ray Mirror, Kinect Fusion 3D scans, 4-mic beamforming & Hollywood Voice."
                : "Xbox 360 Kinect detected: full 0.8–4.0 m skeleton, depth, IR, voice & bridge unlocked (Near Mode / Pro Camera disabled).";
            return profile;
        }

        public static CameraDeviceProfile BuildSyntheticDemoProfile()
        {
            var profile = new CameraDeviceProfile
            {
                DeviceId = DemoDeviceId,
                FriendlyName = "Demo Sim (Synthetic Kinect v1)",
                VendorName = "Kinect Omni-Suite",
                BusType = "Virtual",
                Kind = CameraDeviceKind.SyntheticDemo,
                IsAvailable = true,
                MaxResolutionLabel = "640×480",
                MaxFps = 30.0,
                PeakMegapixels = 0.31,
                SupportedFormats = new List<CameraFormatCapability>
                {
                    MakeFormat(640, 480, 30, "BGRA32"),
                    MakeFormat(640, 480, 30, "DEPTH16"),
                    MakeFormat(640, 480, 30, "IR16")
                },
                Assets = new DeviceAssetMatrix
                {
                    HasRgb = true,
                    HasMetricDepth = true,
                    HasActiveInfrared = true,
                    HasHardwareSkeleton = true,
                    HasMotorizedTilt = true,
                    HasAccelerometer = true,
                    HasBeamformingMicArray = true,
                    SupportsNearMode = true,
                    SupportsManualCameraControls = true,
                    CanUseAiMonocularDepth = true,
                    CanUseAiRgbPose = true
                }
            };
            profile.WorkspaceMatrix = BuildWorkspaceMatrix(profile.Assets, profile.Kind);
            profile.TopRecommendation = "Interactive 30 Hz synthetic telemetry — preview all 9 workspaces even with zero physical cameras attached.";
            return profile;
        }

        public static CameraDeviceProfile ClassifyAndEnrichDevice(string friendlyName, string devicePath, int fallbackIndex)
        {
            string vid = string.Empty;
            string pid = string.Empty;
            ParseUsbVidPid(devicePath, out vid, out pid);
            string vendor = ResolveVendorName(vid, friendlyName);
            CameraDeviceKind kind = ClassifyDeviceKind(friendlyName, devicePath);

            var profile = new CameraDeviceProfile
            {
                DeviceId = !string.IsNullOrEmpty(devicePath) ? devicePath : "webcam://" + fallbackIndex,
                FriendlyName = string.IsNullOrWhiteSpace(friendlyName) ? "Camera " + fallbackIndex : friendlyName.Trim(),
                VendorName = vendor,
                UsbVid = vid,
                UsbPid = pid,
                BusType = kind == CameraDeviceKind.VirtualCamera ? "Virtual Driver"
                    : kind == CameraDeviceKind.PhoneCameraBridge ? "USB / Wi-Fi Bridge"
                    : !string.IsNullOrEmpty(vid) ? "USB (UVC)" : "System",
                DevicePath = devicePath ?? string.Empty,
                Kind = kind,
                IsAvailable = true,
                Assets = new DeviceAssetMatrix
                {
                    HasRgb = true,
                    HasMetricDepth = false,
                    HasActiveInfrared = false,
                    HasHardwareSkeleton = false,
                    HasMotorizedTilt = false,
                    HasAccelerometer = false,
                    HasBeamformingMicArray = false,
                    SupportsNearMode = false,
                    SupportsManualCameraControls = false,
                    CanUseAiMonocularDepth = true,
                    CanUseAiRgbPose = true
                }
            };

            profile.WorkspaceMatrix = BuildWorkspaceMatrix(profile.Assets, profile.Kind);
            profile.TopRecommendation = kind == CameraDeviceKind.PhoneCameraBridge
                ? "High-sensitivity phone camera bridge: ideal for Workspace 9 (Super-Res to 2K), Workspace 1 RGB Lab, Bridge/MCP, and future 3DGS capture!"
                : "Standard RGB camera unlocked: live Lab RGB, PC-mic Hollywood Voice, Bridge/MCP, and Workspace 9 720p/1080p/2K Super-Resolution ready.";
            return profile;
        }

        public static void ParseUsbVidPid(string devicePath, out string vid, out string pid)
        {
            vid = string.Empty;
            pid = string.Empty;
            if (string.IsNullOrEmpty(devicePath)) return;
            Match mv = Regex.Match(devicePath, @"vid_([0-9a-fA-F]{4})", RegexOptions.IgnoreCase);
            Match mp = Regex.Match(devicePath, @"pid_([0-9a-fA-F]{4})", RegexOptions.IgnoreCase);
            if (mv.Success) vid = mv.Groups[1].Value.ToUpperInvariant();
            if (mp.Success) pid = mp.Groups[1].Value.ToUpperInvariant();
        }

        public static string ResolveVendorName(string vid, string friendlyName)
        {
            if (!string.IsNullOrEmpty(vid) && KnownUsbVendors.TryGetValue(vid, out string known))
            {
                return known;
            }
            string n = (friendlyName ?? string.Empty).ToLowerInvariant();
            if (n.Contains("obs")) return "OBS Project";
            if (n.Contains("logitech") || n.Contains("brio") || n.Contains("c920") || n.Contains("c922")) return "Logitech";
            if (n.Contains("droidcam")) return "Dev47Apps (DroidCam)";
            if (n.Contains("iriun")) return "Iriun";
            if (n.Contains("camo")) return "Reincubate (Camo)";
            if (n.Contains("elgato")) return "Elgato";
            if (n.Contains("razer")) return "Razer";
            return "Generic / UVC";
        }

        public static CameraDeviceKind ClassifyDeviceKind(string friendlyName, string devicePath)
        {
            string n = ((friendlyName ?? string.Empty) + " " + (devicePath ?? string.Empty)).ToLowerInvariant();
            if (n.Contains("droidcam") || n.Contains("iriun") || n.Contains("camo") || n.Contains("iphone") || n.Contains("pixel") || n.Contains("epoccam"))
            {
                return CameraDeviceKind.PhoneCameraBridge;
            }
            if (n.Contains("virtual") || n.Contains("obs") || n.Contains("ndi") || n.Contains("snap camera") || n.Contains("manycam"))
            {
                return CameraDeviceKind.VirtualCamera;
            }
            return CameraDeviceKind.StandardRgbWebcam;
        }

        public static List<WorkspaceUtilizationEntry> BuildWorkspaceMatrix(DeviceAssetMatrix assets, CameraDeviceKind kind)
        {
            bool hasDepth = assets.HasMetricDepth;
            bool hasSkel = assets.HasHardwareSkeleton;
            bool hasMicArray = assets.HasBeamformingMicArray;

            return new List<WorkspaceUtilizationEntry>
            {
                new WorkspaceUtilizationEntry { WorkspaceIndex = 1, WorkspaceName = "1. Lab (Streams)", Readiness = WorkspaceReadinessLevel.Native, Reason = hasDepth ? "RGB + Depth + Active IR + 3D Ruler" : "Live RGB + Snapshots + Inspector" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 2, WorkspaceName = "2. Body (X-Ray)", Readiness = hasSkel ? WorkspaceReadinessLevel.Native : WorkspaceReadinessLevel.AiAugmented, Reason = hasSkel ? "Hardware 20-joint + FaceTracker" : "RGB AI pose/face ready (no metric Z)" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 3, WorkspaceName = "3. Scan (3D)", Readiness = hasDepth ? WorkspaceReadinessLevel.Native : WorkspaceReadinessLevel.HardwareRequired, Reason = hasDepth ? "Kinect Fusion AMP volumetric mesh" : "Needs depth (future: phone 3DGS)" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 4, WorkspaceName = "4. Matte (Green)", Readiness = hasDepth ? WorkspaceReadinessLevel.Native : WorkspaceReadinessLevel.AiAugmented, Reason = hasDepth ? "Hardware depth-keyed RGBA cutout" : "RGB AI segmentation ready" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 5, WorkspaceName = "5. Audio & Voice", Readiness = WorkspaceReadinessLevel.Native, Reason = hasMicArray ? "4-mic beamforming + Hollywood Voice" : "PC mic + Hollywood Voice (no angle cone)" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 6, WorkspaceName = "6. Touchless UI", Readiness = hasDepth ? WorkspaceReadinessLevel.Native : WorkspaceReadinessLevel.HardwareRequired, Reason = hasDepth ? "Near/Mid/Far depth zones + air-grip" : "Needs metric Z for distance zones" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 7, WorkspaceName = "7. Applied Modes", Readiness = hasDepth ? WorkspaceReadinessLevel.Native : WorkspaceReadinessLevel.AiAugmented, Reason = hasDepth ? "All 5 modes native (C, D, E, F1, F2)" : "Workshop timers & AI Desk/Rehab subset" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 8, WorkspaceName = "8. Bridge & MCP", Readiness = WorkspaceReadinessLevel.Native, Reason = "Full REST, WebSocket, OBS & 13 MCP tools" },
                new WorkspaceUtilizationEntry { WorkspaceIndex = 9, WorkspaceName = "9. Super-Res 2K", Readiness = WorkspaceReadinessLevel.Native, Reason = "Record live RGB → 720p/1080p/2K DirectML" }
            };
        }

        public static void ExportAuditJson(CameraSystemAuditReport report, string filePath)
        {
            if (report == null || string.IsNullOrWhiteSpace(filePath)) return;
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var fs = File.Create(filePath))
            {
                var serializer = new DataContractJsonSerializer(typeof(CameraSystemAuditReport));
                serializer.WriteObject(fs, report);
            }
        }

        public static List<AudioInputDeviceInfo> EnumerateAudioInputs()
        {
            var list = new List<AudioInputDeviceInfo>();
            try
            {
                uint count = waveInGetNumDevs();
                for (uint i = 0; i < count; i++)
                {
                    WAVEINCAPS caps;
                    if (waveInGetDevCapsW(new IntPtr(i), out caps, (uint)Marshal.SizeOf(typeof(WAVEINCAPS))) == 0)
                    {
                        list.Add(new AudioInputDeviceInfo
                        {
                            DeviceIndex = (int)i,
                            Name = caps.szPname ?? ("Microphone " + i),
                            Channels = caps.wChannels
                        });
                    }
                }
            }
            catch { }
            return list;
        }

        public static List<CameraDeviceProfile> EnumerateDirectShowCameras()
        {
            var list = new List<CameraDeviceProfile>();
            object devEnumObj = null;
            IEnumMoniker enumMoniker = null;
            try
            {
                Type enumType = Type.GetTypeFromCLSID(CLSID_SystemDeviceEnum);
                if (enumType == null) return list;
                devEnumObj = Activator.CreateInstance(enumType);
                var devEnum = (ICreateDevEnum)devEnumObj;

                Guid cat = CLSID_VideoInputDeviceCategory;
                int hr = devEnum.CreateClassEnumerator(ref cat, out enumMoniker, 0);
                if (hr != 0 || enumMoniker == null) return list;

                IMoniker[] monikers = new IMoniker[1];
                int idx = 0;
                while (enumMoniker.Next(1, monikers, IntPtr.Zero) == 0 && monikers[0] != null)
                {
                    IMoniker mon = monikers[0];
                    object bagObj = null;
                    object filterObj = null;
                    try
                    {
                        Guid bagGuid = IID_IPropertyBag;
                        mon.BindToStorage(null, null, ref bagGuid, out bagObj);
                        var bag = bagObj as IPropertyBag;
                        string name = ReadBagString(bag, "FriendlyName");
                        if (string.IsNullOrEmpty(name)) name = ReadBagString(bag, "Description");
                        string path = ReadBagString(bag, "DevicePath");

                        var profile = ClassifyAndEnrichDevice(name, path, idx++);

                        // Query native formats and hardware control ranges safely
                        Guid filterGuid = IID_IBaseFilter;
                        try
                        {
                            mon.BindToObject(null, null, ref filterGuid, out filterObj);
                            if (filterObj != null)
                            {
                                QueryFilterControls(filterObj, profile);
                                QueryFilterFormats(filterObj, profile);
                            }
                        }
                        catch { }

                        if (profile.SupportedFormats.Count == 0)
                        {
                            profile.SupportedFormats.Add(MakeFormat(640, 480, 30, "RGB24"));
                        }

                        var best = profile.SupportedFormats.OrderByDescending(f => f.Width * f.Height).ThenByDescending(f => f.MaxFps).First();
                        profile.MaxResolutionLabel = string.Format("{0}×{1}", best.Width, best.Height);
                        profile.MaxFps = profile.SupportedFormats.Max(f => f.MaxFps);
                        profile.PeakMegapixels = Math.Round((best.Width * best.Height) / 1000000.0, 2);
                        profile.Assets.SupportsManualCameraControls = profile.HardwareControls.Any(c => c.Supported);
                        list.Add(profile);
                    }
                    finally
                    {
                        if (filterObj != null && Marshal.IsComObject(filterObj)) Marshal.ReleaseComObject(filterObj);
                        if (bagObj != null && Marshal.IsComObject(bagObj)) Marshal.ReleaseComObject(bagObj);
                        Marshal.ReleaseComObject(mon);
                    }
                }
            }
            catch { }
            finally
            {
                if (enumMoniker != null && Marshal.IsComObject(enumMoniker)) Marshal.ReleaseComObject(enumMoniker);
                if (devEnumObj != null && Marshal.IsComObject(devEnumObj)) Marshal.ReleaseComObject(devEnumObj);
            }
            return list;
        }

        private static void QueryFilterControls(object filterObj, CameraDeviceProfile profile)
        {
            var proc = filterObj as IAMVideoProcAmp;
            if (proc != null)
            {
                ProbeProcControl(proc, 0, "Brightness", profile.HardwareControls);
                ProbeProcControl(proc, 1, "Contrast", profile.HardwareControls);
                ProbeProcControl(proc, 3, "Saturation", profile.HardwareControls);
                ProbeProcControl(proc, 4, "Sharpness", profile.HardwareControls);
                ProbeProcControl(proc, 6, "White Balance", profile.HardwareControls);
                ProbeProcControl(proc, 7, "Backlight Comp", profile.HardwareControls);
                ProbeProcControl(proc, 8, "Gain", profile.HardwareControls);
            }

            var camCtrl = filterObj as IAMCameraControl;
            if (camCtrl != null)
            {
                ProbeCamControl(camCtrl, 0, "Pan", profile.HardwareControls);
                ProbeCamControl(camCtrl, 1, "Tilt", profile.HardwareControls);
                ProbeCamControl(camCtrl, 3, "Zoom", profile.HardwareControls);
                ProbeCamControl(camCtrl, 4, "Exposure", profile.HardwareControls);
                ProbeCamControl(camCtrl, 6, "Focus", profile.HardwareControls);
            }
        }

        private static void ProbeProcControl(IAMVideoProcAmp proc, int prop, string name, List<CameraControlCapability> list)
        {
            int min, max, step, def, flags;
            if (proc.GetRange(prop, out min, out max, out step, out def, out flags) == 0)
            {
                list.Add(new CameraControlCapability { Name = name, Supported = true, Min = min, Max = max, Step = step, DefaultValue = def, SupportsAuto = (flags & 1) != 0 });
            }
        }

        private static void ProbeCamControl(IAMCameraControl cam, int prop, string name, List<CameraControlCapability> list)
        {
            int min, max, step, def, flags;
            if (cam.GetRange(prop, out min, out max, out step, out def, out flags) == 0)
            {
                list.Add(new CameraControlCapability { Name = name, Supported = true, Min = min, Max = max, Step = step, DefaultValue = def, SupportsAuto = (flags & 1) != 0 });
            }
        }

        private static void QueryFilterFormats(object filterObj, CameraDeviceProfile profile)
        {
            var filter = filterObj as IBaseFilter;
            if (filter == null) return;
            IEnumPins enumPins = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (filter.EnumPins(out enumPins) != 0 || enumPins == null) return;
                IPin[] pins = new IPin[1];
                while (enumPins.Next(1, pins, IntPtr.Zero) == 0 && pins[0] != null)
                {
                    IPin pin = pins[0];
                    try
                    {
                        var streamCfg = pin as IAMStreamConfig;
                        if (streamCfg == null) continue;
                        int count, size;
                        if (streamCfg.GetNumberOfCapabilities(out count, out size) != 0 || count <= 0 || size <= 0) continue;

                        IntPtr sccPtr = Marshal.AllocCoTaskMem(size);
                        try
                        {
                            for (int i = 0; i < Math.Min(count, 64); i++)
                            {
                                IntPtr mtPtr;
                                if (streamCfg.GetStreamCaps(i, out mtPtr, sccPtr) != 0 || mtPtr == IntPtr.Zero) continue;
                                try
                                {
                                    var mt = (AMMediaType)Marshal.PtrToStructure(mtPtr, typeof(AMMediaType));
                                    if (mt.majorType != MEDIATYPE_Video || mt.formatPtr == IntPtr.Zero) continue;

                                    int w = 0, h = 0;
                                    long avgTime = 333333;
                                    if (mt.formatType == FORMAT_VideoInfo && mt.formatSize >= Marshal.SizeOf(typeof(VideoInfoHeader)))
                                    {
                                        var vih = (VideoInfoHeader)Marshal.PtrToStructure(mt.formatPtr, typeof(VideoInfoHeader));
                                        w = vih.BmiHeader.Width;
                                        h = Math.Abs(vih.BmiHeader.Height);
                                        if (vih.AvgTimePerFrame > 0) avgTime = vih.AvgTimePerFrame;
                                    }
                                    else if (mt.formatType == FORMAT_VideoInfo2 && mt.formatSize >= Marshal.SizeOf(typeof(VideoInfoHeader2)))
                                    {
                                        var vih2 = (VideoInfoHeader2)Marshal.PtrToStructure(mt.formatPtr, typeof(VideoInfoHeader2));
                                        w = vih2.BmiHeader.Width;
                                        h = Math.Abs(vih2.BmiHeader.Height);
                                        if (vih2.AvgTimePerFrame > 0) avgTime = vih2.AvgTimePerFrame;
                                    }

                                    if (w <= 0 || h <= 0) continue;
                                    double fps = Math.Round(10000000.0 / avgTime, 1);
                                    string fmt = DecodeSubTypeName(mt.subType);
                                    string key = string.Format("{0}x{1}@{2}:{3}", w, h, Math.Round(fps), fmt);
                                    if (seen.Add(key))
                                    {
                                        profile.SupportedFormats.Add(MakeFormat(w, h, fps, fmt));
                                    }
                                }
                                finally
                                {
                                    FreeMediaType(mtPtr);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(sccPtr);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(pin);
                    }
                }
            }
            catch { }
            finally
            {
                if (enumPins != null && Marshal.IsComObject(enumPins)) Marshal.ReleaseComObject(enumPins);
            }
        }

        private static CameraFormatCapability MakeFormat(int w, int h, double fps, string pixelFmt)
        {
            double mp = Math.Round((w * h) / 1000000.0, 2);
            double bitsPerPx = pixelFmt.Contains("MJPG") ? 1.8 : pixelFmt.Contains("NV12") || pixelFmt.Contains("I420") ? 12.0 : pixelFmt.Contains("YUY2") || pixelFmt.Contains("16") ? 16.0 : pixelFmt.Contains("32") ? 32.0 : 24.0;
            double mbps = Math.Round((w * h * bitsPerPx * fps) / 1000000.0, 1);
            int g = Gcd(w, h);
            string ar = (w / g) + ":" + (h / g);
            return new CameraFormatCapability
            {
                Width = w,
                Height = h,
                MaxFps = fps,
                PixelFormat = pixelFmt,
                AspectRatioLabel = ar,
                Megapixels = mp,
                EstimatedBandwidthMbps = mbps
            };
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0) { int t = b; b = a % b; a = t; }
            return Math.Max(1, a);
        }

        private static string DecodeSubTypeName(Guid sub)
        {
            byte[] b = sub.ToByteArray();
            bool isFourCc = b[4] == 0 && b[5] == 0 && b[6] == 0x10 && b[7] == 0x00 && b[8] == 0x80 && b[9] == 0x00;
            if (isFourCc)
            {
                return new string(new[] { (char)b[0], (char)b[1], (char)b[2], (char)b[3] }).Trim('\0');
            }
            string s = sub.ToString("N").ToUpperInvariant();
            if (s.StartsWith("E436EB7D")) return "RGB24";
            if (s.StartsWith("E436EB7E")) return "RGB32";
            return "VIDEO";
        }

        private static string ReadBagString(IPropertyBag bag, string propName)
        {
            if (bag == null) return string.Empty;
            object val = null;
            return bag.Read(propName, out val, null) == 0 && val != null ? val.ToString() : string.Empty;
        }

        private static void FreeMediaType(IntPtr mtPtr)
        {
            var mt = (AMMediaType)Marshal.PtrToStructure(mtPtr, typeof(AMMediaType));
            if (mt.formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mt.formatPtr);
            if (mt.unkPtr != IntPtr.Zero) Marshal.Release(mt.unkPtr);
            Marshal.FreeCoTaskMem(mtPtr);
        }

        // --- WinMM Audio Enumeration ---
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WAVEINCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
        }

        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveInGetDevCapsW(IntPtr uDeviceID, out WAVEINCAPS pwic, uint cbwic);

        // --- DirectShow Minimal COM Interop ---
        [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICreateDevEnum
        {
            [PreserveSig] int CreateClassEnumerator(ref Guid pType, out IEnumMoniker ppEnumMoniker, int dwFlags);
        }

        [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyBag
        {
            [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string pszPropName, out object pVar, object pErrorLog);
            [PreserveSig] int Write([MarshalAs(UnmanagedType.LPWStr)] string pszPropName, ref object pVar);
        }

        [ComImport, Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IBaseFilter
        {
            [PreserveSig] int GetClassID(out Guid pClassID);
            [PreserveSig] int Stop();
            [PreserveSig] int Pause();
            [PreserveSig] int Run(long tStart);
            [PreserveSig] int GetState(int dwMilliSecsTimeout, out int filtState);
            [PreserveSig] int SetSyncSource(IntPtr pClock);
            [PreserveSig] int GetSyncSource(out IntPtr pClock);
            [PreserveSig] int EnumPins(out IEnumPins ppEnum);
            [PreserveSig] int FindPin([MarshalAs(UnmanagedType.LPWStr)] string Id, out IPin ppPin);
            [PreserveSig] int QueryFilterInfo(IntPtr pInfo);
            [PreserveSig] int JoinFilterGraph(IntPtr pGraph, [MarshalAs(UnmanagedType.LPWStr)] string pName);
            [PreserveSig] int QueryVendorInfo([MarshalAs(UnmanagedType.LPWStr)] out string pVendorInfo);
        }

        [ComImport, Guid("56A86892-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumPins
        {
            [PreserveSig] int Next(int cPins, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IPin[] ppPins, IntPtr pcFetched);
            [PreserveSig] int Skip(int cPins);
            [PreserveSig] int Reset();
            [PreserveSig] int Clone(out IEnumPins ppEnum);
        }

        [ComImport, Guid("56A86891-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPin { }

        [ComImport, Guid("C6E13340-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAMStreamConfig
        {
            [PreserveSig] int SetFormat(IntPtr pmt);
            [PreserveSig] int GetFormat(out IntPtr ppmt);
            [PreserveSig] int GetNumberOfCapabilities(out int piCount, out int piSize);
            [PreserveSig] int GetStreamCaps(int iIndex, out IntPtr ppmt, IntPtr pSCC);
        }

        [ComImport, Guid("C6E13360-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAMVideoProcAmp
        {
            [PreserveSig] int GetRange(int Property, out int pMin, out int pMax, out int pSteppingDelta, out int pDefault, out int pCapsFlags);
            [PreserveSig] int Set(int Property, int lValue, int Flags);
            [PreserveSig] int Get(int Property, out int lValue, out int Flags);
        }

        [ComImport, Guid("C6E13370-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAMCameraControl
        {
            [PreserveSig] int GetRange(int Property, out int pMin, out int pMax, out int pSteppingDelta, out int pDefault, out int pCapsFlags);
            [PreserveSig] int Set(int Property, int lValue, int Flags);
            [PreserveSig] int Get(int Property, out int lValue, out int Flags);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AMMediaType
        {
            public Guid majorType;
            public Guid subType;
            [MarshalAs(UnmanagedType.Bool)] public bool fixedSizeSamples;
            [MarshalAs(UnmanagedType.Bool)] public bool temporalCompression;
            public int sampleSize;
            public Guid formatType;
            public IntPtr unkPtr;
            public int formatSize;
            public IntPtr formatPtr;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct VideoInfoHeader
        {
            public Rect SrcRect, TargetRect;
            public int BitRate, BitErrorRate;
            public long AvgTimePerFrame;
            public BitmapInfoHeader BmiHeader;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct VideoInfoHeader2
        {
            public Rect SrcRect, TargetRect;
            public int BitRate, BitErrorRate;
            public long AvgTimePerFrame;
            public int InterlaceFlags, CopyProtectFlags, PictAspectRatioX, PictAspectRatioY, ControlFlags, Reserved2;
            public BitmapInfoHeader BmiHeader;
        }
    }
}
