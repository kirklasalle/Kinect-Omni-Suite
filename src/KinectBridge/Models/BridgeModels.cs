using System;

namespace KinectBridge.Models
{
    public sealed class BridgeConfig
    {
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 8181;
        public bool AllowLanAccess { get; set; }
        public string BearerToken { get; set; } = string.Empty;

        public bool OscEnabled { get; set; }
        public string OscTargetHost { get; set; } = "127.0.0.1";
        public int OscTargetPort { get; set; } = 9000;

        // 4 Independent Cockpit Privacy & Hardware Safety Guardrail Scopes (Default-Safe)
        public bool AllowTelemetryRead { get; set; } = true;
        public bool AllowCameraCaptures { get; set; }
        public bool AllowAudioTranscripts { get; set; }
        public bool AllowHardwareControl { get; set; }

        public BridgeConfig Clone()
        {
            return (BridgeConfig)this.MemberwiseClone();
        }
    }

    public sealed class BridgeAuditEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Caller { get; set; } = "local";
        public string Protocol { get; set; } = "REST";
        public string Action { get; set; } = string.Empty;
        public bool Allowed { get; set; }
        public string Detail { get; set; } = string.Empty;

        public override string ToString()
        {
            return string.Format("[{0:HH:mm:ss}] [{1}] [{2}] {3} — {4} ({5})",
                this.Timestamp,
                this.Protocol,
                this.Allowed ? "OK" : "DENIED",
                this.Action,
                this.Detail,
                this.Caller);
        }
    }

    public sealed class BridgeStatusSnapshot
    {
        public bool IsRunning { get; set; }
        public string BaseUrl { get; set; } = "http://127.0.0.1:8181";
        public string WebSocketTelemetryUrl { get; set; } = "ws://127.0.0.1:8181/ws/telemetry";
        public string WebSocketAudioPcmUrl { get; set; } = "ws://127.0.0.1:8181/ws/audio-pcm";
        public string McpUrl { get; set; } = "http://127.0.0.1:8181/mcp";
        public string OpenApiUrl { get; set; } = "http://127.0.0.1:8181/api/v1/openapi.json";
        public string ObsMatteUrl { get; set; } = "http://127.0.0.1:8181/obs/matte?stream=matte";
        public string ObsIrUrl { get; set; } = "http://127.0.0.1:8181/obs/ir?stream=ir";
        public string OscTarget { get; set; } = "127.0.0.1:9000";
        public int ConnectedWebSocketClients { get; set; }
        public long TotalRequests { get; set; }
        public long DeniedRequests { get; set; }
        public long OscPacketsSent { get; set; }
        public bool IsAgentActive { get; set; }
        public string StatusMessage { get; set; } = "Bridge Offline";
    }
}
