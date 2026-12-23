using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Speech.Synthesis;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using KinectCore.Models;

namespace KinectCore.Services
{
    /// <summary>
    /// Full Voice Cockpit engine implementing IVoiceResponseEngine across 4 hot-swappable tiers:
    ///   1. LocalSpeedKing (DEFAULT): Parakeet TDT 0.6B v3 ONNX ASR + Kokoro-82M ONNX TTS
    ///   2. LocalVoiceCloning: Parakeet ASR + Chatterbox Turbo zero-shot cloning
    ///   3. CloudCinema: Parakeet ASR + ElevenLabs Flash v2.5 / Cartesia Sonic
    ///   4. GeminiLiveNative: End-to-end multimodal Gemini Live API
    /// Includes direct Kinect command routing, local Ollama conversation, and graceful SAPI fallback.
    /// Zero external NuGet dependencies (.NET Framework 4.8.1 x64).
    /// </summary>
    public sealed class HollywoodVoiceEngine : IVoiceResponseEngine, IDisposable
    {
        public static readonly string[] KokoroVoicePresets =
        {
            "af_heart", "am_fenrir", "am_michael", "bf_emma", "bm_george", "af_bella", "af_nova"
        };

        private static readonly Tuple<string[], string, string>[] CommandRules =
        {
            Tuple.Create(new[] { "tilt up", "look up", "raise camera" }, "tilt up", "Tilting up."),
            Tuple.Create(new[] { "tilt down", "look down", "lower camera" }, "tilt down", "Tilting down."),
            Tuple.Create(new[] { "level camera", "center tilt", "level" }, "level", "Leveling sensor."),
            Tuple.Create(new[] { "infrared mode", "night vision", "ir mode" }, "infrared mode", "Active infrared engaged."),
            Tuple.Create(new[] { "color mode", "rgb mode", "normal camera" }, "color mode", "RGB color restored."),
            Tuple.Create(new[] { "desk profile", "desk mode" }, "desk profile", "Switching to Desk profile."),
            Tuple.Create(new[] { "room profile", "full room", "room mode" }, "room profile", "Switching to Full-Room profile."),
            Tuple.Create(new[] { "scan profile", "3d scan mode", "handheld scan" }, "scan profile", "Switching to 3D Scan profile."),
            Tuple.Create(new[] { "x-ray skull", "xray skull", "x-ray mirror", "show skeleton", "anatomy" }, "x-ray skull", "Opening X-Ray Mirror."),
            Tuple.Create(new[] { "take snapshot", "capture snapshot", "save snapshot", "snapshot" }, "take snapshot", "Snapshot captured."),
            Tuple.Create(new[] { "disarm sentry", "sentry off", "stand down" }, "disarm sentry", "Spatial sentry disarmed."),
            Tuple.Create(new[] { "arm sentry", "sentry on", "guard room" }, "arm sentry", "Spatial sentry armed."),
            Tuple.Create(new[] { "start timer", "resume timer" }, "start timer", "Workshop timer started."),
            Tuple.Create(new[] { "pause timer", "stop timer" }, "pause timer", "Workshop timer paused."),
            Tuple.Create(new[] { "reset timer" }, "reset timer", "Workshop timer reset."),
            Tuple.Create(new[] { "calibrate posture", "lock posture", "calibrate desk" }, "calibrate posture", "Posture baseline calibrated."),
            Tuple.Create(new[] { "start scan", "begin scan" }, "start scan", "3D Fusion scan started."),
            Tuple.Create(new[] { "pause scan", "stop scan" }, "pause scan", "3D Fusion scan paused."),
            Tuple.Create(new[] { "export mesh", "save mesh", "save scan" }, "export mesh", "Exporting 3D mesh.")
        };

        private readonly object syncLock = new object();
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        private HollywoodVoiceConfig config = new HollywoodVoiceConfig();
        private HollywoodVoiceStatus status = new HollywoodVoiceStatus();
        private SpeechSynthesizer sapiFallback;
        private volatile bool stickyCpuFallback;
        private bool disposed;

        public event EventHandler<HollywoodVoiceStatus> StatusChanged;
        public event EventHandler<VoiceCommandMatch> CockpitCommandMatched;
        public event Action<string> LogMessage;

        public string EngineName => this.GetBackendDisplayName(this.Config.ActiveTier);
        public bool IsConfigured => true;

        public HollywoodVoiceConfig Config
        {
            get { lock (this.syncLock) { return this.config.Clone(); } }
        }

        public HollywoodVoiceStatus GetStatus()
        {
            lock (this.syncLock)
            {
                return new HollywoodVoiceStatus
                {
                    ActiveTier = this.status.ActiveTier,
                    DaemonConnected = this.status.DaemonConnected,
                    KokoroReady = this.status.KokoroReady,
                    ParakeetReady = this.status.ParakeetReady,
                    AsrBackendLabel = this.status.AsrBackendLabel,
                    TtsBackendLabel = this.status.TtsBackendLabel,
                    LlmBackendLabel = this.status.LlmBackendLabel,
                    IsSpeaking = this.status.IsSpeaking,
                    LastLatencyMs = this.status.LastLatencyMs,
                    LastUtterance = this.status.LastUtterance,
                    LastReply = this.status.LastReply,
                    UsingFallbackSapi = this.status.UsingFallbackSapi,
                    StatusMessage = this.status.StatusMessage
                };
            }
        }

        public void UpdateConfig(HollywoodVoiceConfig updated, bool pushToDaemon = true)
        {
            if (updated == null) return;
            updated.SpeechSpeed = Math.Max(0.7, Math.Min(1.4, updated.SpeechSpeed));

            lock (this.syncLock)
            {
                this.config = updated.Clone();
                this.status.ActiveTier = updated.ActiveTier;
                this.status.TtsBackendLabel = this.GetBackendDisplayName(updated.ActiveTier);
                this.status.AsrBackendLabel = updated.ActiveTier == HollywoodVoiceTier.GeminiLiveNative
                    ? "Gemini Live Audio"
                    : "Parakeet TDT 0.6B v3 (ONNX)";
                this.status.LlmBackendLabel = updated.EnableOllamaChat
                    ? "Ollama (" + updated.OllamaModel + ")"
                    : "Commands Only";
                this.status.StatusMessage = string.Format("Tier: {0} · Voice: {1}", updated.ActiveTier, updated.KokoroVoiceId);
            }

            this.EmitStatus();
            if (pushToDaemon)
            {
                Task.Run(() => this.PushConfigToDaemonAsync());
            }
        }

        public void SelectTier(HollywoodVoiceTier tier)
        {
            var cfg = this.Config;
            cfg.ActiveTier = tier;
            this.UpdateConfig(cfg, pushToDaemon: true);
            this.LogMessage?.Invoke("Hollywood Voice tier switched to: " + tier);
        }

        public static VoiceCommandMatch MatchCockpitCommand(string transcript)
        {
            if (string.IsNullOrWhiteSpace(transcript))
            {
                return new VoiceCommandMatch { Matched = false };
            }

            string norm = transcript.Trim().ToLowerInvariant()
                .Replace(".", string.Empty)
                .Replace(",", string.Empty)
                .Replace("!", string.Empty)
                .Replace("?", string.Empty);

            foreach (var rule in CommandRules)
            {
                foreach (string phrase in rule.Item1)
                {
                    if (norm.Contains(phrase))
                    {
                        return new VoiceCommandMatch
                        {
                            Matched = true,
                            CommandKey = rule.Item2,
                            SpokenConfirmation = rule.Item3
                        };
                    }
                }
            }

            return new VoiceCommandMatch { Matched = false };
        }

        public void SpeakAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Task.Run(() => this.SynthesizeOrDispatchAsync(text, null));
        }

        public async Task<VoiceDispatchResult> SynthesizeOrDispatchAsync(string text, string voiceOverride = null)
        {
            var result = new VoiceDispatchResult();
            if (string.IsNullOrWhiteSpace(text))
            {
                result.ErrorMessage = "Empty text";
                return result;
            }

            var cfg = this.Config;
            string voice = !string.IsNullOrWhiteSpace(voiceOverride) ? voiceOverride : cfg.KokoroVoiceId;
            var sw = Stopwatch.StartNew();

            lock (this.syncLock)
            {
                this.status.IsSpeaking = true;
                this.status.LastReply = text;
            }
            this.EmitStatus();

            try
            {
                // Fast TCP probe avoids 2,039 ms Windows connection-refused lag when daemon isn't running!
                if (!this.status.DaemonConnected && !IsLocalPortListening(cfg.DaemonBaseUrl, 120))
                {
                    throw new InvalidOperationException("Voice daemon offline (127.0.0.1:8182)");
                }

                // First try the local Hollywood Voice Daemon (supports all 4 tiers seamlessly)
                var daemonPayload = new Dictionary<string, object>
                {
                    { "text", text },
                    { "tier", cfg.ActiveTier.ToString() },
                    { "voice", voice },
                    { "speed", cfg.SpeechSpeed },
                    { "chatterbox_url", cfg.ChatterboxEndpoint },
                    { "reference_wav", cfg.VoiceCloneReferencePath },
                    { "cloud_provider", cfg.CloudProvider.ToString() },
                    { "cloud_voice_id", cfg.CloudVoiceId },
                    { "api_key", GetActiveTierApiKey(cfg) }
                };

                string daemonReply = await this.PostJsonAsync(cfg.DaemonBaseUrl.TrimEnd('/') + "/v1/speak", this.json.Serialize(daemonPayload), 15000);
                var parsed = this.json.Deserialize<Dictionary<string, object>>(daemonReply);
                bool ok = parsed != null && parsed.ContainsKey("ok") && Convert.ToBoolean(parsed["ok"]);
                if (ok)
                {
                    sw.Stop();
                    int lat = parsed.ContainsKey("latency_ms") ? Convert.ToInt32(parsed["latency_ms"]) : (int)sw.ElapsedMilliseconds;
                    string eng = parsed.ContainsKey("engine") ? Convert.ToString(parsed["engine"]) : cfg.ActiveTier.ToString();
                    lock (this.syncLock)
                    {
                        this.status.DaemonConnected = true;
                        this.status.UsingFallbackSapi = false;
                        this.status.LastLatencyMs = lat;
                        this.status.StatusMessage = string.Format("Spoke via {0} ({1} ms)", eng, lat);
                    }
                    result.Succeeded = true;
                    result.EngineUsed = eng;
                    result.LatencyMs = lat;
                    return result;
                }
                else
                {
                    string err = parsed != null && parsed.ContainsKey("error") ? Convert.ToString(parsed["error"]) : "Daemon returned ok=false";
                    this.LogMessage?.Invoke("Voice daemon notice: " + err + " — using SAPI fallback.");
                }
            }
            catch (Exception ex)
            {
                lock (this.syncLock) { this.status.DaemonConnected = false; }
                this.LogMessage?.Invoke("Hollywood daemon unreachable (" + ex.Message + ") — using built-in SAPI fallback.");
            }
            finally
            {
                lock (this.syncLock) { this.status.IsSpeaking = false; }
            }

            // Built-in graceful Windows SAPI fallback (zero external dependencies)
            try
            {
                this.SpeakViaSapiFallback(text, cfg.SpeechSpeed);
                sw.Stop();
                lock (this.syncLock)
                {
                    this.status.UsingFallbackSapi = true;
                    this.status.LastLatencyMs = (int)sw.ElapsedMilliseconds;
                    this.status.StatusMessage = string.Format("SAPI fallback ({0} ms) — launch voice daemon for Kokoro-82M neural TTS", (int)sw.ElapsedMilliseconds);
                }
                result.Succeeded = true;
                result.UsedFallbackSapi = true;
                result.EngineUsed = "Windows SAPI Fallback";
                result.LatencyMs = (int)sw.ElapsedMilliseconds;
            }
            catch (Exception sapiEx)
            {
                result.Succeeded = false;
                result.ErrorMessage = sapiEx.Message;
            }
            finally
            {
                lock (this.syncLock) { this.status.IsSpeaking = false; }
                this.EmitStatus();
            }

            return result;
        }

        public async Task<string> ProcessUtteranceAsync(string text, Func<string> spatialContextProvider = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var cfg = this.Config;
            lock (this.syncLock)
            {
                this.status.LastUtterance = text.Trim();
            }
            this.EmitStatus();

            VoiceCommandMatch match = MatchCockpitCommand(text);
            if (match.Matched)
            {
                this.CockpitCommandMatched?.Invoke(this, match);
                if (cfg.SpokenConfirmationsEnabled && !string.IsNullOrEmpty(match.SpokenConfirmation))
                {
                    await this.SynthesizeOrDispatchAsync(match.SpokenConfirmation);
                }
                return match.SpokenConfirmation;
            }

            if (!cfg.EnableOllamaChat)
            {
                string msg = "Command not recognized (Ollama chat disabled).";
                lock (this.syncLock) { this.status.LastReply = msg; }
                this.EmitStatus();
                return msg;
            }

            string reply = await this.AskOllamaAsync(text, spatialContextProvider != null ? spatialContextProvider() : string.Empty);
            if (!string.IsNullOrWhiteSpace(reply))
            {
                await this.SynthesizeOrDispatchAsync(reply);
            }
            return reply;
        }

        public async Task<string> AskOllamaAsync(string prompt, string spatialContext)
        {
            var cfg = this.Config;
            string model = string.IsNullOrWhiteSpace(cfg.OllamaModel) ? "gemma3:1b" : cfg.OllamaModel.Trim();
            var sw = Stopwatch.StartNew();

            string systemPrompt = "You are Kinect Omni-Suite's concise, crisp engineering cockpit voice assistant. Reply in 1 to 2 short spoken sentences with no markdown or emojis.";
            if (!string.IsNullOrWhiteSpace(spatialContext))
            {
                systemPrompt += " Live telemetry: " + spatialContext;
            }

            string url = cfg.OllamaEndpoint.TrimEnd('/') + "/api/chat";
            Exception firstError = null;
            bool useCpu = cfg.OllamaCpuMode || this.stickyCpuFallback;

            // Attempt 1: Compact KV cache (num_ctx=1024); defaults to CPU mode (num_gpu=0) to avoid Pascal sm_61 CUDA stalls & keep 4 GB VRAM free
            try
            {
                string content = await this.CallOllamaChatOnceAsync(url, model, systemPrompt, prompt, forceCpu: useCpu, timeoutMs: useCpu ? 25000 : 12000);
                sw.Stop();
                lock (this.syncLock)
                {
                    this.status.LastReply = content;
                    this.status.StatusMessage = string.Format("Ollama {0} ({1}) replied in {2} ms", model, useCpu ? "CPU" : "GPU", sw.ElapsedMilliseconds);
                }
                DiagnosticTraceLogger.Instance.WritePerf("OLLAMA", string.Format("Model={0} Mode={1} Latency={2}ms", model, useCpu ? "CPU" : "GPU", sw.ElapsedMilliseconds));
                this.EmitStatus();
                return content;
            }
            catch (Exception ex)
            {
                firstError = ex;
                DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Warning, "OLLAMA",
                    string.Format("Attempt 1 failed for model '{0}' (cpu={1}): {2}", model, useCpu, ex.Message));
            }

            // Attempt 2: Self-healing fallback for HTTP 500 / CUDA OOM / timeout -> sticky CPU inference (num_gpu=0)
            string msg1 = firstError != null ? firstError.Message : string.Empty;
            bool isModelMissing = msg1.Contains("HTTP 404") || msg1.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isServerOom = msg1.Contains("HTTP 500") || msg1.IndexOf("memory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               msg1.IndexOf("cuda", StringComparison.OrdinalIgnoreCase) >= 0 || msg1.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isServerOom && !useCpu)
            {
                this.stickyCpuFallback = true;
            }

            if (isModelMissing)
            {
                var installed = await this.DiscoverOllamaModelsAsync();
                string picked = PickBestLightweightModel(installed);
                if (!string.IsNullOrEmpty(picked))
                {
                    model = picked;
                    DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "OLLAMA", "Configured model missing; retrying with installed model '" + model + "'.");
                }
            }

            if ((isServerOom && !useCpu) || isModelMissing)
            {
                try
                {
                    bool retryCpu = isServerOom || useCpu;
                    string retryNote = isServerOom ? "sticky CPU fallback (num_gpu=0)" : "model fallback";
                    DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "OLLAMA", string.Format("Retrying Ollama '{0}' using {1}...", model, retryNote));
                    string content = await this.CallOllamaChatOnceAsync(url, model, systemPrompt, prompt, forceCpu: retryCpu, timeoutMs: 30000);
                    sw.Stop();
                    lock (this.syncLock)
                    {
                        this.status.LastReply = content;
                        this.status.StatusMessage = string.Format("Ollama {0} ({1}) replied in {2} ms", model, retryCpu ? "CPU" : "GPU", sw.ElapsedMilliseconds);
                    }
                    DiagnosticTraceLogger.Instance.WritePerf("OLLAMA", string.Format("Model={0} Fallback={1} Latency={2}ms", model, retryNote, sw.ElapsedMilliseconds));
                    this.EmitStatus();
                    return content;
                }
                catch (Exception retryEx)
                {
                    firstError = retryEx;
                }
            }

            string err = "Ollama error (" + (firstError != null ? firstError.Message : "unknown") + ").";
            lock (this.syncLock)
            {
                this.status.LastReply = err;
                this.status.StatusMessage = err;
            }
            this.EmitStatus();
            return err;
        }

        private async Task<string> CallOllamaChatOnceAsync(string url, string model, string systemPrompt, string prompt, bool forceCpu, int timeoutMs)
        {
            var options = new Dictionary<string, object>
            {
                { "num_ctx", 1024 },
                { "num_predict", 90 }
            };
            if (forceCpu)
            {
                options["num_gpu"] = 0;
            }

            var payload = new Dictionary<string, object>
            {
                { "model", model },
                { "stream", false },
                { "options", options },
                { "messages", new object[]
                    {
                        new Dictionary<string, object> { { "role", "system" }, { "content", systemPrompt } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", prompt } }
                    }
                }
            };

            string resp = await this.PostJsonAsync(url, this.json.Serialize(payload), timeoutMs);
            var parsed = this.json.Deserialize<Dictionary<string, object>>(resp);
            if (parsed != null && parsed.ContainsKey("message"))
            {
                var msgObj = parsed["message"] as Dictionary<string, object>;
                return msgObj != null && msgObj.ContainsKey("content") ? Convert.ToString(msgObj["content"]).Trim() : string.Empty;
            }
            return string.Empty;
        }

        public static string PickBestLightweightModel(List<string> installed)
        {
            if (installed == null || installed.Count == 0) return null;
            string[] preferred = { "gemma3:1b", "qwen2:0.5b", "gemma3:270m", "llama3.2:3b", "llama3.2:1b" };
            foreach (string p in preferred)
            {
                if (installed.Exists(m => string.Equals(m, p, StringComparison.OrdinalIgnoreCase))) return p;
            }
            return installed[0];
        }

        public async Task<bool> CheckDaemonHealthAsync()
        {
            var cfg = this.Config;
            try
            {
                string url = cfg.DaemonBaseUrl.TrimEnd('/') + "/health";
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
                bool kokoro = d != null && d.ContainsKey("kokoro_ready") && Convert.ToBoolean(d["kokoro_ready"]);
                bool parakeet = d != null && d.ContainsKey("parakeet_ready") && Convert.ToBoolean(d["parakeet_ready"]);
                lock (this.syncLock)
                {
                    this.status.DaemonConnected = ok;
                    this.status.KokoroReady = kokoro;
                    this.status.ParakeetReady = parakeet;
                    this.status.UsingFallbackSapi = !ok;
                    this.status.StatusMessage = ok
                        ? string.Format("ONLINE · Parakeet:{0} · Kokoro:{1}", parakeet ? "ON" : "OFF", kokoro ? "ON" : "OFF")
                        : "Daemon reported offline";
                }
                this.EmitStatus();
                return ok;
            }
            catch
            {
                lock (this.syncLock)
                {
                    this.status.DaemonConnected = false;
                    this.status.KokoroReady = false;
                    this.status.ParakeetReady = false;
                    this.status.StatusMessage = "Daemon offline (127.0.0.1:8182) — click LAUNCH DAEMON or use SAPI fallback.";
                }
                this.EmitStatus();
                return false;
            }
        }

        public async Task<bool> PushConfigToDaemonAsync()
        {
            var cfg = this.Config;
            if (!this.status.DaemonConnected && !IsLocalPortListening(cfg.DaemonBaseUrl, 100))
            {
                return false;
            }
            try
            {
                var payload = new Dictionary<string, object>
                {
                    { "active_tier", cfg.ActiveTier.ToString() },
                    { "voice", cfg.KokoroVoiceId },
                    { "speed", cfg.SpeechSpeed },
                    { "chatterbox_url", cfg.ChatterboxEndpoint },
                    { "reference_wav", cfg.VoiceCloneReferencePath },
                    { "cloud_provider", cfg.CloudProvider.ToString() },
                    { "cloud_voice_id", cfg.CloudVoiceId },
                    { "elevenlabs_api_key", cfg.ElevenLabsApiKey },
                    { "cartesia_api_key", cfg.CartesiaApiKey },
                    { "gemini_api_key", cfg.GeminiApiKey }
                };
                await this.PostJsonAsync(cfg.DaemonBaseUrl.TrimEnd('/') + "/v1/config", this.json.Serialize(payload), 2500);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<List<string>> DiscoverOllamaModelsAsync()
        {
            var list = new List<string>();
            var cfg = this.Config;
            try
            {
                string body = await Task.Run(() =>
                {
                    var req = (HttpWebRequest)WebRequest.Create(cfg.OllamaEndpoint.TrimEnd('/') + "/api/tags");
                    req.Timeout = 2500;
                    using (var resp = req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                });
                var d = this.json.Deserialize<Dictionary<string, object>>(body);
                if (d != null && d.ContainsKey("models") && d["models"] is System.Collections.ArrayList arr)
                {
                    foreach (object item in arr)
                    {
                        if (item is Dictionary<string, object> md && md.ContainsKey("name"))
                        {
                            list.Add(Convert.ToString(md["name"]));
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        private void SpeakViaSapiFallback(string text, double speed)
        {
            if (this.disposed) return;
            SpeechSynthesizer synth;
            lock (this.syncLock)
            {
                if (this.sapiFallback == null)
                {
                    this.sapiFallback = new SpeechSynthesizer();
                    this.sapiFallback.SetOutputToDefaultAudioDevice();
                }
                synth = this.sapiFallback;
                int rate = Math.Max(-5, Math.Min(5, (int)Math.Round((speed - 1.0) * 10.0)));
                synth.Rate = rate;
            }

            // Non-blocking async speech so UI and voice pipelines never stall for seconds!
            synth.SpeakAsyncCancelAll();
            synth.SpeakAsync(text);
        }

        private async Task<string> PostJsonAsync(string url, string jsonBody, int timeoutMs)
        {
            return await Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentLength = bytes.Length;
                try
                {
                    using (var s = req.GetRequestStream())
                    {
                        s.Write(bytes, 0, bytes.Length);
                    }
                    using (var resp = req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                }
                catch (WebException wex)
                {
                    sw.Stop();
                    int code = 0;
                    string errBody = string.Empty;
                    var httpResp = wex.Response as HttpWebResponse;
                    if (httpResp != null)
                    {
                        code = (int)httpResp.StatusCode;
                        try
                        {
                            using (var es = httpResp.GetResponseStream())
                            {
                                if (es != null)
                                {
                                    using (var esr = new StreamReader(es, Encoding.UTF8))
                                    {
                                        errBody = esr.ReadToEnd();
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                    DiagnosticTraceLogger.Instance.WriteHttpFailure("HTTP", "POST", url, code, string.IsNullOrWhiteSpace(errBody) ? wex.Message : errBody, sw.ElapsedMilliseconds);
                    string summary = string.IsNullOrWhiteSpace(errBody) ? wex.Message : errBody.Replace("\r", " ").Replace("\n", " ");
                    if (summary.Length > 200) summary = summary.Substring(0, 200) + "...";
                    throw new InvalidOperationException(code > 0 ? string.Format("HTTP {0}: {1}", code, summary) : summary, wex);
                }
            });
        }

        private static bool IsLocalPortListening(string baseUrl, int connectTimeoutMs)
        {
            try
            {
                var uri = new Uri(baseUrl);
                using (var tcp = new System.Net.Sockets.TcpClient())
                {
                    var ar = tcp.BeginConnect(uri.Host, uri.Port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(Math.Max(40, connectTimeoutMs));
                    if (!ok) return false;
                    tcp.EndConnect(ar);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetActiveTierApiKey(HollywoodVoiceConfig cfg)
        {
            if (cfg.ActiveTier == HollywoodVoiceTier.GeminiLiveNative) return cfg.GeminiApiKey ?? string.Empty;
            if (cfg.ActiveTier == HollywoodVoiceTier.CloudCinema)
            {
                return cfg.CloudProvider == CloudVoiceProvider.CartesiaSonic
                    ? (cfg.CartesiaApiKey ?? string.Empty)
                    : (cfg.ElevenLabsApiKey ?? string.Empty);
            }
            return string.Empty;
        }

        private string GetBackendDisplayName(HollywoodVoiceTier tier)
        {
            switch (tier)
            {
                case HollywoodVoiceTier.LocalVoiceCloning: return "Chatterbox Turbo (Local Clone)";
                case HollywoodVoiceTier.CloudCinema:
                    return this.config.CloudProvider == CloudVoiceProvider.CartesiaSonic ? "Cartesia Sonic (Cloud)" : "ElevenLabs Flash v2.5 (Cloud)";
                case HollywoodVoiceTier.GeminiLiveNative: return "Gemini Live API (Native)";
                default: return "Kokoro-82M (ONNX Local)";
            }
        }

        private void EmitStatus()
        {
            this.StatusChanged?.Invoke(this, this.GetStatus());
        }

        public void Dispose()
        {
            if (this.disposed) return;
            this.disposed = true;
            lock (this.syncLock)
            {
                if (this.sapiFallback != null)
                {
                    try { this.sapiFallback.Dispose(); } catch { }
                    this.sapiFallback = null;
                }
            }
        }
    }
}
