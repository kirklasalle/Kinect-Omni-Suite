using System;

namespace KinectCore.Models
{
    /// <summary>
    /// 4 hot-swappable Hollywood-grade voice tiers.
    /// Default: LocalSpeedKing (NVIDIA Parakeet TDT 0.6B v3 ONNX ASR + Kokoro-82M ONNX TTS).
    /// </summary>
    public enum HollywoodVoiceTier
    {
        /// <summary>DEFAULT: 100% local Parakeet TDT 0.6B v3 + Kokoro-82M ONNX (~100-150 ms, offline).</summary>
        LocalSpeedKing,
        /// <summary>Local Parakeet TDT 0.6B v3 + Chatterbox Turbo zero-shot voice cloning server.</summary>
        LocalVoiceCloning,
        /// <summary>Local Parakeet ASR + ElevenLabs Flash v2.5 or Cartesia Sonic cloud TTS.</summary>
        CloudCinema,
        /// <summary>End-to-end multimodal Gemini Live API (bidirectional voice + optional vision).</summary>
        GeminiLiveNative
    }

    public enum CloudVoiceProvider
    {
        ElevenLabsFlashV25,
        CartesiaSonic
    }

    /// <summary>
    /// Configuration for the Hollywood Voice Stack.
    /// API keys are kept strictly in-memory (seeded from env vars if set) and never saved to disk or git.
    /// </summary>
    public sealed class HollywoodVoiceConfig
    {
        public HollywoodVoiceTier ActiveTier { get; set; } = HollywoodVoiceTier.LocalSpeedKing;
        public string DaemonBaseUrl { get; set; } = "http://127.0.0.1:8182";

        // Tier 1: Local Speed King (Kokoro-82M)
        public string KokoroVoiceId { get; set; } = "af_heart";
        public double SpeechSpeed { get; set; } = 1.0;

        // Tier 2: Local Voice Cloning (Chatterbox Turbo / OpenAI-compatible TTS)
        public string ChatterboxEndpoint { get; set; } = "http://127.0.0.1:8880/v1/audio/speech";
        public string VoiceCloneReferencePath { get; set; } = string.Empty;

        // Tier 3: Cloud Cinema Grade (ElevenLabs Flash v2.5 / Cartesia Sonic)
        public CloudVoiceProvider CloudProvider { get; set; } = CloudVoiceProvider.ElevenLabsFlashV25;
        public string CloudVoiceId { get; set; } = "JBFqnCBsd6RMkjVDRZzb"; // ElevenLabs George

        // Full Voice Cockpit: Local Ollama conversation + confirmations
        public bool EnableOllamaChat { get; set; } = true;
        public string OllamaEndpoint { get; set; } = "http://127.0.0.1:11434";
        public string OllamaModel { get; set; } = "gemma3:1b";
        public bool OllamaCpuMode { get; set; } = true;
        public bool SpokenConfirmationsEnabled { get; set; } = true;

        // In-memory-only credentials (read from environment if configured)
        public string ElevenLabsApiKey { get; set; } = Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY") ?? string.Empty;
        public string CartesiaApiKey { get; set; } = Environment.GetEnvironmentVariable("CARTESIA_API_KEY") ?? string.Empty;
        public string GeminiApiKey { get; set; } = Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty;

        public HollywoodVoiceConfig Clone()
        {
            return (HollywoodVoiceConfig)this.MemberwiseClone();
        }
    }

    public sealed class HollywoodVoiceStatus
    {
        public HollywoodVoiceTier ActiveTier { get; set; } = HollywoodVoiceTier.LocalSpeedKing;
        public bool DaemonConnected { get; set; }
        public bool KokoroReady { get; set; }
        public bool ParakeetReady { get; set; }
        public string AsrBackendLabel { get; set; } = "Parakeet TDT 0.6B v3 (ONNX)";
        public string TtsBackendLabel { get; set; } = "Kokoro-82M (ONNX)";
        public string LlmBackendLabel { get; set; } = "Ollama (gemma3:1b)";
        public bool IsSpeaking { get; set; }
        public int LastLatencyMs { get; set; }
        public string LastUtterance { get; set; } = string.Empty;
        public string LastReply { get; set; } = string.Empty;
        public bool UsingFallbackSapi { get; set; }
        public string StatusMessage { get; set; } = "Local Speed King ready — launch daemon or test SAPI fallback.";
    }

    public sealed class VoiceCommandMatch
    {
        public bool Matched { get; set; }
        public string CommandKey { get; set; } = string.Empty;
        public string SpokenConfirmation { get; set; } = string.Empty;
    }

    public sealed class VoiceDispatchResult
    {
        public bool Succeeded { get; set; }
        public string EngineUsed { get; set; } = string.Empty;
        public bool UsedFallbackSapi { get; set; }
        public int LatencyMs { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }
}
