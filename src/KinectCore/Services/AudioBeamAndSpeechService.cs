using System;
using System.IO;
using System.Threading;
using KinectCore.Models;
using Microsoft.Kinect;
using Microsoft.Speech.AudioFormat;

namespace KinectCore.Services
{
    /// <summary>
    /// Unified contract for all 3 selectable speech recognition runtimes.
    /// </summary>
    public interface ISpeechProvider : IDisposable
    {
        SpeechRuntimeOption RuntimeOption { get; }
        string StatusText { get; }
        bool IsRunning { get; }
        void Start(Stream audioStream);
        void Stop();
    }

    /// <summary>
    /// Extension point for future Hollywood-grade neural voice synthesis / conversational response system.
    /// </summary>
    public interface IVoiceResponseEngine
    {
        string EngineName { get; }
        bool IsConfigured { get; }
        void SpeakAsync(string text);
    }

    /// <summary>
    /// Workspace 5 backend: 4-Mic linear array beamforming radar, waveform/RMS scope,
    /// AEC/noise suppression, automatic recovery on AudioResetRequired (Risk Register #1),
    /// and 3 hot-swappable ISpeechProvider runtimes (DEFAULT = Option 3 LocalAiWhisperPcm).
    /// </summary>
    public sealed class AudioBeamAndSpeechService : IDisposable
    {
        public const int SampleRate = 16000;
        public const int BytesPerSample = 2;
        public const int RingBufferSeconds = 10;
        public const int RingBufferCapacity = SampleRate * BytesPerSample * RingBufferSeconds;

        private static readonly string[] CockpitCommands = new string[]
        {
            "tilt up", "tilt down", "level",
            "infrared mode", "color mode",
            "desk profile", "room profile", "scan profile",
            "x-ray skull", "take snapshot"
        };

        private readonly object syncLock = new object();
        private readonly byte[] pcmRingBuffer = new byte[RingBufferCapacity];
        private readonly HollywoodVoiceEngine voiceEngine = new HollywoodVoiceEngine();
        private int ringWritePos;
        private int ringValidBytes;

        private KinectSensor sensor;
        private Stream audioStream;
        private Thread readThread;
        private volatile bool reading;
        private bool disposed;

        // Standard Windows PC Microphone fallback (winmm waveIn 16 kHz / 16-bit / Mono)
        private IntPtr waveInHandle = IntPtr.Zero;
        private System.Runtime.InteropServices.GCHandle[] waveHdrHandles;
        private System.Runtime.InteropServices.GCHandle[] waveBufHandles;
        private WaveInDelegate waveCallback;
        private volatile bool pcMicRunning;

        private ISpeechProvider activeProvider;
        private SpeechRuntimeOption activeRuntime = SpeechRuntimeOption.LocalAiWhisperPcm;
        private double simPhase;

        private double beamAngleDeg;
        private double sourceAngleDeg;
        private double sourceConfidence;
        private double rmsLevel;
        private bool vadActive;
        private int audioReArmCount;
        private bool echoCancellationEnabled = true;
        private bool noiseSuppressionEnabled = true;
        private double confidenceThreshold = 0.45;
        private float[] latestWaveform = new float[128];
        private string activeRuntimeStatus = "PCM Ring-Buffer Ready (Default — Awaiting Hollywood / Whisper Bridge)";

        public event EventHandler<AudioTelemetryData> TelemetryUpdated;
        public event EventHandler<SpeechRecognitionEvent> SpeechRecognized;
        public event Action<string> LogMessage;

        public SpeechRuntimeOption ActiveRuntime
        {
            get { lock (this.syncLock) { return this.activeRuntime; } }
        }

        public HollywoodVoiceEngine VoiceEngine => this.voiceEngine;

        /// <summary>
        /// Accepts transcripts pushed from the local Python Hollywood Voice Daemon (e.g. Parakeet TDT 0.6B v3)
        /// and emits SpeechRecognized for unified UI logging, command routing, and Ollama conversation.
        /// </summary>
        public SpeechRecognitionEvent InjectExternalTranscript(string text, double confidence = 0.95, string engineLabel = "Parakeet TDT 0.6B v3", double? soundAngleDeg = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var evt = new SpeechRecognitionEvent
            {
                Text = text.Trim(),
                CommandTag = string.IsNullOrWhiteSpace(engineLabel) ? "HOLLYWOOD_ASR" : engineLabel.ToUpperInvariant().Replace(' ', '_'),
                Confidence = Math.Max(0.0, Math.Min(1.0, confidence)),
                Engine = SpeechRuntimeOption.LocalAiWhisperPcm,
                SoundAngleDeg = soundAngleDeg.HasValue ? soundAngleDeg.Value : this.sourceAngleDeg,
                Timestamp = DateTime.Now
            };
            this.LogMessage?.Invoke(string.Format("[{0}] \"{1}\" ({2:0%})", engineLabel, evt.Text, evt.Confidence));
            this.SpeechRecognized?.Invoke(this, evt);
            return evt;
        }

        public double ConfidenceThreshold
        {
            get { lock (this.syncLock) { return this.confidenceThreshold; } }
            set { lock (this.syncLock) { this.confidenceThreshold = Math.Max(0.1, Math.Min(0.95, value)); } }
        }

        public bool EchoCancellationEnabled
        {
            get { lock (this.syncLock) { return this.echoCancellationEnabled; } }
            set
            {
                lock (this.syncLock) { this.echoCancellationEnabled = value; }
                this.ApplyAudioSourceOptions();
            }
        }

        public bool NoiseSuppressionEnabled
        {
            get { lock (this.syncLock) { return this.noiseSuppressionEnabled; } }
            set
            {
                lock (this.syncLock) { this.noiseSuppressionEnabled = value; }
                this.ApplyAudioSourceOptions();
            }
        }

        public int AudioReArmCount
        {
            get { lock (this.syncLock) { return this.audioReArmCount; } }
        }

        public void Attach(KinectSensor liveSensor)
        {
            this.StopCapture();
            lock (this.syncLock)
            {
                this.sensor = liveSensor;
            }

            if (liveSensor != null && liveSensor.IsRunning)
            {
                this.StartLiveCapture();
            }
        }

        public void Detach()
        {
            this.StopCapture();
            this.DetachStandardMicrophone();
            lock (this.syncLock)
            {
                this.sensor = null;
            }
        }

        /// <summary>
        /// Attaches any standard Windows PC microphone (16 kHz / 16-bit / Mono) so Workspace 5
        /// and the Hollywood Voice Stack work seamlessly with ordinary RGB webcams.
        /// </summary>
        public bool AttachStandardMicrophone(int deviceIndex = 0)
        {
            this.DetachStandardMicrophone();
            try
            {
                if (waveInGetNumDevs() == 0) return false;
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1, // PCM
                    nChannels = 1,
                    nSamplesPerSec = SampleRate,
                    wBitsPerSample = 16,
                    nBlockAlign = 2,
                    nAvgBytesPerSec = SampleRate * 2,
                    cbSize = 0
                };
                this.waveCallback = this.OnWaveInCallback;
                uint hr = waveInOpen(out this.waveInHandle, (uint)deviceIndex, ref fmt, this.waveCallback, IntPtr.Zero, 0x00030000); // CALLBACK_FUNCTION
                if (hr != 0 || this.waveInHandle == IntPtr.Zero) return false;

                const int bufCount = 4;
                const int bufSize = 1600; // 50 ms
                this.waveHdrHandles = new System.Runtime.InteropServices.GCHandle[bufCount];
                this.waveBufHandles = new System.Runtime.InteropServices.GCHandle[bufCount];
                int hdrSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WAVEHDR));

                for (int i = 0; i < bufCount; i++)
                {
                    byte[] pcm = new byte[bufSize];
                    var bh = System.Runtime.InteropServices.GCHandle.Alloc(pcm, System.Runtime.InteropServices.GCHandleType.Pinned);
                    var hdr = new WAVEHDR { lpData = bh.AddrOfPinnedObject(), dwBufferLength = (uint)bufSize };
                    var hh = System.Runtime.InteropServices.GCHandle.Alloc(hdr, System.Runtime.InteropServices.GCHandleType.Pinned);
                    this.waveBufHandles[i] = bh;
                    this.waveHdrHandles[i] = hh;
                    waveInPrepareHeader(this.waveInHandle, hh.AddrOfPinnedObject(), (uint)hdrSize);
                    waveInAddBuffer(this.waveInHandle, hh.AddrOfPinnedObject(), (uint)hdrSize);
                }

                this.pcMicRunning = true;
                waveInStart(this.waveInHandle);
                lock (this.syncLock)
                {
                    this.activeRuntimeStatus = "Standard PC Mic active (16 kHz PCM → Hollywood Voice)";
                }
                this.LogMessage?.Invoke("Standard Windows PC microphone attached (no directional angle cone).");
                return true;
            }
            catch (Exception ex)
            {
                this.LogMessage?.Invoke("PC mic attach failed: " + ex.Message);
                this.DetachStandardMicrophone();
                return false;
            }
        }

        public void DetachStandardMicrophone()
        {
            this.pcMicRunning = false;
            IntPtr h = this.waveInHandle;
            this.waveInHandle = IntPtr.Zero;
            if (h != IntPtr.Zero)
            {
                try { waveInStop(h); waveInReset(h); } catch { }
                if (this.waveHdrHandles != null)
                {
                    int hdrSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WAVEHDR));
                    foreach (var hh in this.waveHdrHandles)
                    {
                        if (hh.IsAllocated)
                        {
                            try { waveInUnprepareHeader(h, hh.AddrOfPinnedObject(), (uint)hdrSize); } catch { }
                            hh.Free();
                        }
                    }
                    this.waveHdrHandles = null;
                }
                if (this.waveBufHandles != null)
                {
                    foreach (var bh in this.waveBufHandles) { if (bh.IsAllocated) bh.Free(); }
                    this.waveBufHandles = null;
                }
                try { waveInClose(h); } catch { }
            }
        }

        private void OnWaveInCallback(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
        {
            if (uMsg != 0x3C0 || !this.pcMicRunning || this.waveInHandle == IntPtr.Zero) return; // WIM_DATA
            try
            {
                var hdr = (WAVEHDR)System.Runtime.InteropServices.Marshal.PtrToStructure(dwParam1, typeof(WAVEHDR));
                int bytes = (int)hdr.dwBytesRecorded;
                if (bytes > 0)
                {
                    byte[] pcm = new byte[bytes];
                    System.Runtime.InteropServices.Marshal.Copy(hdr.lpData, pcm, 0, bytes);
                    this.AppendPcmToRingBuffer(pcm, bytes);

                    int samples = bytes / 2;
                    double sumSq = 0;
                    var wf = new float[128];
                    int stride = Math.Max(1, samples / wf.Length);
                    for (int i = 0; i < samples; i++)
                    {
                        short v = BitConverter.ToInt16(pcm, i * 2);
                        double norm = v / 32768.0;
                        sumSq += norm * norm;
                        int wi = i / stride;
                        if (wi < wf.Length) wf[wi] = (float)norm;
                    }
                    double rms = Math.Sqrt(sumSq / Math.Max(1, samples));
                    lock (this.syncLock)
                    {
                        this.beamAngleDeg = 0;
                        this.sourceAngleDeg = 0;
                        this.sourceConfidence = 0;
                        this.rmsLevel = Math.Min(1.0, rms * 3.5);
                        this.vadActive = this.rmsLevel > 0.14;
                        this.latestWaveform = wf;
                    }
                    this.TelemetryUpdated?.Invoke(this, this.BuildTelemetry());
                }
                if (this.pcMicRunning && this.waveInHandle != IntPtr.Zero)
                {
                    waveInAddBuffer(this.waveInHandle, dwParam1, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(WAVEHDR)));
                }
            }
            catch { }
        }

        private delegate void WaveInDelegate(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr phwi, uint uDeviceID, ref WAVEFORMATEX pwfx, WaveInDelegate dwCallback, IntPtr dwInstance, uint fdwOpen);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr hwi);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInStop(IntPtr hwi);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr hwi);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr hwi);

        public void SelectSpeechRuntime(SpeechRuntimeOption option)
        {
            lock (this.syncLock)
            {
                this.activeRuntime = option;
            }

            this.RestartSpeechProvider();
            this.LogMessage?.Invoke("Speech runtime switched to: " + option);
        }

        /// <summary>
        /// Handles SDK v1.x AudioStream reset bug whenever SkeletonStream toggles (Risk Register #1).
        /// </summary>
        public void HandleAudioResetRequired()
        {
            lock (this.syncLock)
            {
                this.audioReArmCount++;
            }

            this.LogMessage?.Invoke("AudioResetRequired received — transparently re-arming mic array & speech runtime.");

            KinectSensor s;
            lock (this.syncLock) { s = this.sensor; }
            if (s != null && s.IsRunning)
            {
                this.StopCapture();
                this.StartLiveCapture();
            }
            else
            {
                this.RestartSpeechProvider();
            }
        }

        public int ReadBufferedPcm(byte[] destination, int maxBytes)
        {
            if (destination == null || maxBytes <= 0) return 0;
            lock (this.syncLock)
            {
                int toRead = Math.Min(Math.Min(maxBytes, destination.Length), this.ringValidBytes);
                if (toRead == 0) return 0;

                int start = (this.ringWritePos - this.ringValidBytes + RingBufferCapacity) % RingBufferCapacity;
                int firstChunk = Math.Min(toRead, RingBufferCapacity - start);
                Buffer.BlockCopy(this.pcmRingBuffer, start, destination, 0, firstChunk);
                if (toRead > firstChunk)
                {
                    Buffer.BlockCopy(this.pcmRingBuffer, 0, destination, firstChunk, toRead - firstChunk);
                }

                this.ringValidBytes -= toRead;
                return toRead;
            }
        }

        public AudioTelemetryData PollSyntheticTelemetry(double dtSeconds)
        {
            this.simPhase += dtSeconds;
            double t = this.simPhase;
            double angle = Math.Sin(t * 0.55) * 38.0;
            double conf = 0.45 + 0.45 * Math.Abs(Math.Sin(t * 0.4));
            double rms = 0.08 + 0.30 * Math.Max(0.0, Math.Sin(t * 1.1));
            bool vad = rms > 0.22;

            var wf = new float[128];
            byte[] simPcm = new byte[1024];
            for (int i = 0; i < wf.Length; i++)
            {
                wf[i] = (float)(Math.Sin(t * 16.0 + i * 0.28) * rms);
            }
            for (int i = 0; i < 512; i++)
            {
                short s = (short)(Math.Sin(t * 20.0 + i * 0.14) * rms * 22000.0);
                simPcm[i * 2] = (byte)(s & 0xFF);
                simPcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            this.AppendPcmToRingBuffer(simPcm, simPcm.Length);

            lock (this.syncLock)
            {
                this.beamAngleDeg = angle * 0.92;
                this.sourceAngleDeg = angle;
                this.sourceConfidence = conf;
                this.rmsLevel = rms;
                this.vadActive = vad;
                this.latestWaveform = wf;
            }

            var data = this.BuildTelemetry();
            this.TelemetryUpdated?.Invoke(this, data);
            return data;
        }

        public AudioTelemetryData BuildTelemetry()
        {
            lock (this.syncLock)
            {
                int bufferedMs = (int)(this.ringValidBytes * 1000L / (SampleRate * BytesPerSample));
                return new AudioTelemetryData
                {
                    BeamAngleDeg = this.beamAngleDeg,
                    SourceAngleDeg = this.sourceAngleDeg,
                    SourceConfidence = this.sourceConfidence,
                    RmsLevel = this.rmsLevel,
                    WaveformSamples = (float[])this.latestWaveform.Clone(),
                    PcmBufferedMs = bufferedMs,
                    VadActive = this.vadActive,
                    ActiveSpeechRuntime = this.activeRuntime,
                    ActiveRuntimeStatus = this.activeRuntimeStatus,
                    AudioReArmCount = this.audioReArmCount,
                    EchoCancellationEnabled = this.echoCancellationEnabled,
                    NoiseSuppressionEnabled = this.noiseSuppressionEnabled,
                    VoiceResponseHookStatus = this.voiceEngine.GetStatus().StatusMessage
                };
            }
        }

        private void StartLiveCapture()
        {
            try
            {
                KinectSensor s = this.sensor;
                if (s == null || !s.IsRunning) return;

                this.ApplyAudioSourceOptions();
                this.audioStream = s.AudioSource.Start();
                this.reading = true;
                this.readThread = new Thread(this.ReadAudioLoop) { IsBackground = true, Name = "KinectAudioCapture" };
                this.readThread.Start();
                this.RestartSpeechProvider();
                this.LogMessage?.Invoke("Live 4-mic array capture started (16 kHz / 16-bit / Mono).");
            }
            catch (Exception ex)
            {
                this.activeRuntimeStatus = "Audio start error: " + ex.Message;
                this.LogMessage?.Invoke(this.activeRuntimeStatus);
            }
        }

        private void ApplyAudioSourceOptions()
        {
            KinectSensor s;
            bool aec;
            bool ns;
            lock (this.syncLock)
            {
                s = this.sensor;
                aec = this.echoCancellationEnabled;
                ns = this.noiseSuppressionEnabled;
            }
            if (s == null) return;

            try
            {
                s.AudioSource.EchoCancellationMode = aec
                    ? EchoCancellationMode.CancellationOnly
                    : EchoCancellationMode.None;
                s.AudioSource.NoiseSuppression = ns;
                s.AudioSource.AutomaticGainControlEnabled = false;
                s.AudioSource.BeamAngleMode = BeamAngleMode.Automatic;
            }
            catch { }
        }

        private void ReadAudioLoop()
        {
            byte[] buf = new byte[1600]; // 50 ms at 16 kHz 16-bit mono
            while (this.reading)
            {
                Stream st = this.audioStream;
                KinectSensor s = this.sensor;
                if (st == null || s == null || !s.IsRunning) break;

                int read = 0;
                try
                {
                    read = st.Read(buf, 0, buf.Length);
                }
                catch
                {
                    break;
                }

                if (read <= 0) continue;

                this.AppendPcmToRingBuffer(buf, read);

                int sampleCount = read / 2;
                double sumSq = 0;
                var wf = new float[128];
                int stride = Math.Max(1, sampleCount / wf.Length);
                for (int i = 0; i < sampleCount; i++)
                {
                    short val = BitConverter.ToInt16(buf, i * 2);
                    double norm = val / 32768.0;
                    sumSq += norm * norm;
                    int wi = i / stride;
                    if (wi < wf.Length) wf[wi] = (float)norm;
                }

                double rms = Math.Sqrt(sumSq / Math.Max(1, sampleCount));
                double beam = 0, src = 0, conf = 0;
                try
                {
                    beam = s.AudioSource.BeamAngle;
                    src = s.AudioSource.SoundSourceAngle;
                    conf = s.AudioSource.SoundSourceAngleConfidence;
                }
                catch { }

                lock (this.syncLock)
                {
                    this.beamAngleDeg = beam;
                    this.sourceAngleDeg = src;
                    this.sourceConfidence = conf;
                    this.rmsLevel = Math.Min(1.0, rms * 3.5);
                    this.vadActive = this.rmsLevel > 0.14;
                    this.latestWaveform = wf;
                }

                this.TelemetryUpdated?.Invoke(this, this.BuildTelemetry());
            }
        }

        private void AppendPcmToRingBuffer(byte[] data, int count)
        {
            if (count <= 0) return;
            lock (this.syncLock)
            {
                int first = Math.Min(count, RingBufferCapacity - this.ringWritePos);
                Buffer.BlockCopy(data, 0, this.pcmRingBuffer, this.ringWritePos, first);
                if (count > first)
                {
                    Buffer.BlockCopy(data, first, this.pcmRingBuffer, 0, count - first);
                }
                this.ringWritePos = (this.ringWritePos + count) % RingBufferCapacity;
                this.ringValidBytes = Math.Min(RingBufferCapacity, this.ringValidBytes + count);
            }
        }

        private void RestartSpeechProvider()
        {
            if (this.activeProvider != null)
            {
                try { this.activeProvider.Dispose(); } catch { }
                this.activeProvider = null;
            }

            SpeechRuntimeOption opt;
            KinectSensor s;
            lock (this.syncLock)
            {
                opt = this.activeRuntime;
                s = this.sensor;
            }

            try
            {
                switch (opt)
                {
                    case SpeechRuntimeOption.KinectSpeechV11:
                        this.activeProvider = new KinectV11SpeechProvider(this.OnProviderRecognized);
                        break;
                    case SpeechRuntimeOption.WindowsSystemSpeech:
                        this.activeProvider = new WindowsSystemSpeechProvider(this.OnProviderRecognized);
                        break;
                    default:
                        this.activeProvider = new LocalAiPcmRingProvider();
                        break;
                }

                Stream speechStream = (s != null && s.IsRunning && opt != SpeechRuntimeOption.LocalAiWhisperPcm)
                    ? s.AudioSource.Start()
                    : null;

                this.activeProvider.Start(speechStream);
                lock (this.syncLock)
                {
                    this.activeRuntimeStatus = this.activeProvider.StatusText;
                }
            }
            catch (Exception ex)
            {
                lock (this.syncLock)
                {
                    this.activeRuntimeStatus = "Speech provider error: " + ex.Message;
                }
                this.LogMessage?.Invoke(this.activeRuntimeStatus);
            }
        }

        private void OnProviderRecognized(string text, double confidence, SpeechRuntimeOption engine)
        {
            if (confidence < this.ConfidenceThreshold) return;
            var evt = new SpeechRecognitionEvent
            {
                Text = text,
                CommandTag = text.ToUpperInvariant().Replace(' ', '_'),
                Confidence = confidence,
                Engine = engine,
                SoundAngleDeg = this.sourceAngleDeg,
                Timestamp = DateTime.Now
            };
            this.SpeechRecognized?.Invoke(this, evt);
        }

        private void StopCapture()
        {
            this.reading = false;
            if (this.activeProvider != null)
            {
                try { this.activeProvider.Dispose(); } catch { }
                this.activeProvider = null;
            }

            if (this.readThread != null)
            {
                this.readThread.Join(300);
                this.readThread = null;
            }

            try
            {
                this.sensor?.AudioSource?.Stop();
            }
            catch { }
            this.audioStream = null;
        }

        public void Dispose()
        {
            if (this.disposed) return;
            this.disposed = true;
            this.StopCapture();
            this.DetachStandardMicrophone();
            this.voiceEngine.Dispose();
        }

        private sealed class LocalAiPcmRingProvider : ISpeechProvider
        {
            public SpeechRuntimeOption RuntimeOption => SpeechRuntimeOption.LocalAiWhisperPcm;
            public string StatusText => "Option 3 DEFAULT · 16 kHz PCM Ring-Buffer Active (Whisper / Hollywood Voice Ready)";
            public bool IsRunning { get; private set; }
            public void Start(Stream audioStream) { this.IsRunning = true; }
            public void Stop() { this.IsRunning = false; }
            public void Dispose() { this.Stop(); }
        }

        private sealed class KinectV11SpeechProvider : ISpeechProvider
        {
            private readonly Action<string, double, SpeechRuntimeOption> callback;
            private Microsoft.Speech.Recognition.SpeechRecognitionEngine engine;

            public KinectV11SpeechProvider(Action<string, double, SpeechRuntimeOption> callback)
            {
                this.callback = callback;
            }

            public SpeechRuntimeOption RuntimeOption => SpeechRuntimeOption.KinectSpeechV11;
            public string StatusText { get; private set; } = "Option 2 · Speech Platform v11 Ready";
            public bool IsRunning { get; private set; }

            public void Start(Stream audioStream)
            {
                Microsoft.Speech.Recognition.RecognizerInfo kinectRi = null;
                foreach (var ri in Microsoft.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers())
                {
                    string val;
                    ri.AdditionalInfo.TryGetValue("Kinect", out val);
                    if ("True".Equals(val, StringComparison.OrdinalIgnoreCase) && "en-US".Equals(ri.Culture.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        kinectRi = ri;
                        break;
                    }
                }

                if (kinectRi == null)
                {
                    this.StatusText = "Option 2 · SR_MS_en-US_Kinect_11.0 not found";
                    return;
                }

                this.engine = new Microsoft.Speech.Recognition.SpeechRecognitionEngine(kinectRi.Id);
                var choices = new Microsoft.Speech.Recognition.Choices(CockpitCommands);
                var gb = new Microsoft.Speech.Recognition.GrammarBuilder { Culture = kinectRi.Culture };
                gb.Append(choices);
                this.engine.LoadGrammar(new Microsoft.Speech.Recognition.Grammar(gb));
                this.engine.SpeechRecognized += (s, e) => this.callback(e.Result.Text, e.Result.Confidence, this.RuntimeOption);

                if (audioStream != null)
                {
                    this.engine.SetInputToAudioStream(audioStream, new SpeechAudioFormatInfo(EncodingFormat.Pcm, 16000, 16, 1, 32000, 2, null));
                    this.engine.RecognizeAsync(Microsoft.Speech.Recognition.RecognizeMode.Multiple);
                    this.IsRunning = true;
                    this.StatusText = "Option 2 LIVE · Kinect v11 Acoustic Model Listening";
                }
                else
                {
                    this.StatusText = "Option 2 STANDBY · Connect live Kinect mic to listen";
                }
            }

            public void Stop()
            {
                this.IsRunning = false;
                if (this.engine != null)
                {
                    try { this.engine.RecognizeAsyncCancel(); this.engine.Dispose(); } catch { }
                    this.engine = null;
                }
            }

            public void Dispose() { this.Stop(); }
        }

        private sealed class WindowsSystemSpeechProvider : ISpeechProvider
        {
            private readonly Action<string, double, SpeechRuntimeOption> callback;
            private System.Speech.Recognition.SpeechRecognitionEngine engine;

            public WindowsSystemSpeechProvider(Action<string, double, SpeechRuntimeOption> callback)
            {
                this.callback = callback;
            }

            public SpeechRuntimeOption RuntimeOption => SpeechRuntimeOption.WindowsSystemSpeech;
            public string StatusText { get; private set; } = "Option 1 · Windows System.Speech Ready";
            public bool IsRunning { get; private set; }

            public void Start(Stream audioStream)
            {
                this.engine = new System.Speech.Recognition.SpeechRecognitionEngine(new System.Globalization.CultureInfo("en-US"));
                var choices = new System.Speech.Recognition.Choices(CockpitCommands);
                var gb = new System.Speech.Recognition.GrammarBuilder();
                gb.Append(choices);
                this.engine.LoadGrammar(new System.Speech.Recognition.Grammar(gb));
                this.engine.SpeechRecognized += (s, e) => this.callback(e.Result.Text, e.Result.Confidence, this.RuntimeOption);

                if (audioStream != null)
                {
                    this.engine.SetInputToAudioStream(audioStream, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
                    this.engine.RecognizeAsync(System.Speech.Recognition.RecognizeMode.Multiple);
                    this.IsRunning = true;
                    this.StatusText = "Option 1 LIVE · Windows System.Speech Listening";
                }
                else
                {
                    this.StatusText = "Option 1 STANDBY · Connect live Kinect mic to listen";
                }
            }

            public void Stop()
            {
                this.IsRunning = false;
                if (this.engine != null)
                {
                    try { this.engine.RecognizeAsyncCancel(); this.engine.Dispose(); } catch { }
                    this.engine = null;
                }
            }

            public void Dispose() { this.Stop(); }
        }
    }
}
