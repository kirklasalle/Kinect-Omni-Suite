using System;
using System.Speech.Recognition;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Win32;

namespace KinectCore.Services
{
    /// <summary>
    /// Probes installed speech runtimes, Kinect hardware capabilities (graceful Xbox 360 degradation),
    /// and USB 2.0 bandwidth health.
    /// </summary>
    public static class CapabilityAndEnvironmentProbe
    {
        private const string SpeechV11RegistryBase = @"SOFTWARE\Microsoft\Speech Server\v11.0\Recognizers\Tokens";

        public static SensorCapabilities ProbeEnvironment()
        {
            var caps = new SensorCapabilities();
            ProbeSpeechRuntimes(caps);
            return caps;
        }

        public static SensorCapabilities ProbeSensor(KinectSensor sensor)
        {
            var caps = ProbeEnvironment();
            if (sensor == null)
            {
                caps.SensorModelName = "No Live Sensor";
                return caps;
            }

            caps.UniqueKinectId = sensor.UniqueKinectId ?? string.Empty;
            caps.DeviceConnectionId = sensor.DeviceConnectionId ?? string.Empty;
            caps.MinElevationAngle = sensor.MinElevationAngle;
            caps.MaxElevationAngle = sensor.MaxElevationAngle;

            // Check UniqueKinectId for Xbox 360 camera PID (PID_02AE) which does NOT support Near Mode.
            bool looksLikeXbox360 = caps.UniqueKinectId.IndexOf("PID_02AE", StringComparison.OrdinalIgnoreCase) >= 0;

            // Probe Near Mode support (commercial Kinect for Windows v1 only).
            try
            {
                if (looksLikeXbox360)
                {
                    caps.SupportsNearMode = false;
                }
                else if (sensor.IsRunning && sensor.DepthStream.IsEnabled)
                {
                    DepthRange original = sensor.DepthStream.Range;
                    caps.SupportsNearMode = original == DepthRange.Near;
                    if (!caps.SupportsNearMode)
                    {
                        sensor.DepthStream.Range = DepthRange.Near;
                        caps.SupportsNearMode = true;
                        sensor.DepthStream.Range = original;
                    }
                }
                else
                {
                    // Commercial K4W v1: verified once sensor is running.
                    caps.SupportsNearMode = !looksLikeXbox360;
                }
            }
            catch (InvalidOperationException)
            {
                caps.SupportsNearMode = false;
            }

            // Probe IR emitter toggle support (Xbox 360 PID_02AE rejects ForceInfraredEmitterOff).
            try
            {
                if (looksLikeXbox360)
                {
                    caps.SupportsInfraredEmitterToggle = false;
                }
                else if (sensor.IsRunning)
                {
                    bool current = sensor.ForceInfraredEmitterOff;
                    sensor.ForceInfraredEmitterOff = current;
                    caps.SupportsInfraredEmitterToggle = true;
                }
                else
                {
                    caps.SupportsInfraredEmitterToggle = !looksLikeXbox360;
                }
            }
            catch (InvalidOperationException)
            {
                caps.SupportsInfraredEmitterToggle = false;
            }

            // Probe ColorCameraSettings support (commercial K4W v1 only).
            try
            {
                var settings = sensor.ColorStream.CameraSettings;
                if (settings != null && sensor.IsRunning && !looksLikeXbox360)
                {
                    var _ = settings.Brightness;
                    caps.SupportsCameraSettings = true;
                }
                else
                {
                    caps.SupportsCameraSettings = false;
                }
            }
            catch (InvalidOperationException)
            {
                caps.SupportsCameraSettings = false;
            }

            caps.SensorModelName = (!looksLikeXbox360 && (caps.SupportsNearMode || caps.SupportsCameraSettings))
                ? "Kinect for Windows v1 (Commercial)"
                : "Kinect for Xbox 360 (v1)";

            return caps;
        }

        public static void ProbeSpeechRuntimes(SensorCapabilities caps)
        {
            if (caps == null) return;

            // 1. Windows Built-in System.Speech
            try
            {
                var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
                foreach (var r in recognizers)
                {
                    caps.HasWindowsSystemSpeech = true;
                    caps.WindowsSpeechRecognizerName = string.Format("{0} ({1})", r.Id, r.Culture.Name);
                    if (r.Culture.Name.Equals("en-US", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
            }
            catch
            {
                caps.HasWindowsSystemSpeech = false;
                caps.WindowsSpeechRecognizerName = "Unavailable";
            }

            // 2. Microsoft Speech Platform v11 + Kinect English Acoustic Model
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var tokensKey = baseKey.OpenSubKey(SpeechV11RegistryBase))
                {
                    if (tokensKey != null)
                    {
                        foreach (string name in tokensKey.GetSubKeyNames())
                        {
                            if (name.IndexOf("Kinect", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                caps.HasKinectSpeechV11 = true;
                                caps.KinectSpeechV11RecognizerName = name;
                                break;
                            }
                        }
                    }
                }
            }
            catch
            {
                caps.HasKinectSpeechV11 = false;
            }

            if (caps.HasWindowsSystemSpeech && caps.HasKinectSpeechV11)
            {
                caps.InstalledSpeechSummary = "System.Speech + Speech v11 (Kinect)";
            }
            else if (caps.HasKinectSpeechV11)
            {
                caps.InstalledSpeechSummary = "Speech v11 (Kinect)";
            }
            else if (caps.HasWindowsSystemSpeech)
            {
                caps.InstalledSpeechSummary = "System.Speech Only";
            }
            else
            {
                caps.InstalledSpeechSummary = "None Detected";
            }
        }

        public static UsbHealthLevel EvaluateUsbHealth(
            bool isDemoMode,
            bool isStreaming,
            ColorVisualMode colorMode,
            DepthResolutionMode depthMode,
            double colorFps,
            double depthFps,
            out string message)
        {
            if (isDemoMode)
            {
                message = "DEMO SIM — Synthetic 30 Hz generator active";
                return UsbHealthLevel.Healthy;
            }

            if (!isStreaming)
            {
                message = "Standby — Waiting for sensor";
                return UsbHealthLevel.Healthy;
            }

            bool heavyDualStream =
                (colorMode == ColorVisualMode.Rgb640x480Fps30 || colorMode == ColorVisualMode.Infrared640x480Fps30) &&
                depthMode == DepthResolutionMode.Res640x480Fps30;

            if (heavyDualStream && (depthFps > 0.5 && depthFps < 18.0))
            {
                message = "USB 2.0 contention detected — switch Depth to 320x240 or use root port";
                return UsbHealthLevel.Degraded;
            }

            if (heavyDualStream && (depthFps >= 18.0 && depthFps < 25.0))
            {
                message = "High USB 2.0 load (dual 640x480) — monitor frame drops";
                return UsbHealthLevel.Advisory;
            }

            message = heavyDualStream
                ? "OK — Dual 640x480 healthy on USB 2.0"
                : "OK — Low/moderate USB 2.0 load";
            return UsbHealthLevel.Healthy;
        }
    }
}
