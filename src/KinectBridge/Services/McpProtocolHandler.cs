using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using KinectBridge.Models;
using KinectCore.Models;

namespace KinectBridge.Services
{
    /// <summary>
    /// JSON-RPC 2.0 handler implementing MCP Streamable HTTP (POST /mcp) with 13 discrete tools,
    /// 4 read-only resources, and strict enforcement of all 4 cockpit privacy guardrails.
    /// Golden Rule: never streams 30 FPS frames or continuous PCM through MCP JSON-RPC.
    /// </summary>
    public sealed class McpProtocolHandler
    {
        public const string ProtocolVersion = "2025-03-26";

        private readonly KinectBridgeServer server;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public McpProtocolHandler(KinectBridgeServer server)
        {
            this.server = server;
        }

        public string HandleJsonRpc(string requestBody, string caller)
        {
            Dictionary<string, object> req;
            try
            {
                req = this.json.Deserialize<Dictionary<string, object>>(requestBody);
            }
            catch
            {
                return this.BuildError(null, -32700, "Parse error");
            }

            if (req == null)
            {
                return this.BuildError(null, -32600, "Invalid Request");
            }

            object id = req.ContainsKey("id") ? req["id"] : null;
            string method = req.ContainsKey("method") && req["method"] != null ? req["method"].ToString() : string.Empty;
            var paramsDict = req.ContainsKey("params") ? req["params"] as Dictionary<string, object> : new Dictionary<string, object>();

            if (method == "notifications/initialized")
            {
                return string.Empty;
            }

            switch (method)
            {
                case "initialize":
                    this.server.RecordAudit(caller, "MCP", "initialize", true, "Client connected");
                    return this.BuildResult(id, new Dictionary<string, object>
                    {
                        { "protocolVersion", ProtocolVersion },
                        { "capabilities", new Dictionary<string, object>
                            {
                                { "tools", new Dictionary<string, object>() },
                                { "resources", new Dictionary<string, object>() }
                            }
                        },
                        { "serverInfo", new Dictionary<string, object>
                            {
                                { "name", "kinect-omni-suite" },
                                { "version", "1.3.0" }
                            }
                        }
                    });

                case "ping":
                    return this.BuildResult(id, new Dictionary<string, object>());

                case "tools/list":
                    return this.BuildResult(id, new Dictionary<string, object> { { "tools", BuildToolDefinitions() } });

                case "tools/call":
                    return this.HandleToolCall(id, paramsDict, caller);

                case "resources/list":
                    return this.BuildResult(id, new Dictionary<string, object> { { "resources", BuildResourceDefinitions() } });

                case "resources/read":
                    return this.HandleResourceRead(id, paramsDict, caller);

                default:
                    return this.BuildError(id, -32601, "Method not found: " + method);
            }
        }

        private string HandleToolCall(object id, Dictionary<string, object> paramsDict, string caller)
        {
            string name = paramsDict != null && paramsDict.ContainsKey("name") ? Convert.ToString(paramsDict["name"]) : string.Empty;
            var args = paramsDict != null && paramsDict.ContainsKey("arguments") ? paramsDict["arguments"] as Dictionary<string, object> : new Dictionary<string, object>();
            BridgeConfig cfg = this.server.Config;

            switch (name)
            {
                case "kinect_get_status":
                    if (!cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    this.server.RecordAudit(caller, "MCP", name, true, "Returned sensor status");
                    return this.ToolTextResult(id, this.server.BuildStatusPayload());

                case "kinect_get_spatial_summary":
                    if (!cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    this.server.RecordAudit(caller, "MCP", name, true, "Returned spatial summary");
                    return this.ToolTextResult(id, this.server.BuildSpatialSummaryPayload());

                case "kinect_measure_point":
                    if (!cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    int x = GetInt(args, "x", 320);
                    int y = GetInt(args, "y", 240);
                    var reading = this.server.Engine.MeasureDepthPoint(x, y);
                    this.server.RecordAudit(caller, "MCP", name, true, string.Format("Measured ({0},{1})", x, y));
                    return this.ToolTextResult(id, reading ?? (object)new { error = "No depth frame available" });

                case "kinect_get_stream_endpoints":
                    this.server.RecordAudit(caller, "MCP", name, true, "Returned Layer 4A stream URLs");
                    return this.ToolTextResult(id, this.server.BuildStatusSnapshot());

                case "kinect_capture_frame":
                    if (!cfg.AllowCameraCaptures) return this.DenyTool(id, caller, name, "Camera capture scope is OFF in Bridge & Agent Hub.");
                    string stream = GetString(args, "stream", "rgb");
                    string base64 = this.server.CaptureStreamPngBase64(stream, out string mimeErr);
                    if (base64 == null) return this.ToolErrorResult(id, mimeErr ?? "Frame unavailable");
                    this.server.RecordAudit(caller, "MCP", name, true, "Captured " + stream);
                    return this.BuildResult(id, new Dictionary<string, object>
                    {
                        { "content", new object[]
                            {
                                new Dictionary<string, object> { { "type", "image" }, { "data", base64 }, { "mimeType", "image/png" } }
                            }
                        }
                    });

                case "kinect_get_recent_speech":
                    if (!cfg.AllowAudioTranscripts) return this.DenyTool(id, caller, name, "Audio/speech scope is OFF in Bridge & Agent Hub.");
                    this.server.RecordAudit(caller, "MCP", name, true, "Returned recent speech");
                    return this.ToolTextResult(id, this.server.GetRecentSpeechPayload());

                case "kinect_set_profile":
                    if (!cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    string profStr = GetString(args, "profile", "desk");
                    PhysicalSetupProfile prof = ParseProfile(profStr);
                    this.server.Engine.ApplyProfile(prof);
                    this.server.RecordAudit(caller, "MCP", name, true, "Profile -> " + prof);
                    return this.ToolTextResult(id, new { ok = true, profile = prof.ToString() });

                case "kinect_set_tilt":
                    if (!cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    int angle = GetInt(args, "angle_deg", 0);
                    this.server.Engine.RequestTiltAngle(angle);
                    this.server.RecordAudit(caller, "MCP", name, true, string.Format("Tilt queued -> {0}°", angle));
                    return this.ToolTextResult(id, new { ok = true, requestedAngle = angle, note = "Queued via 1350ms rate-limited motor controller" });

                case "kinect_fusion_control":
                    if (!cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    string action = GetString(args, "action", "pause");
                    string format = GetString(args, "format", "ply");
                    object res = this.server.ExecuteFusionAction(action, format);
                    this.server.RecordAudit(caller, "MCP", name, true, action + " (" + format + ")");
                    return this.ToolTextResult(id, res);

                case "kinect_sentry_control":
                    string sentryAction = GetString(args, "action", "status").ToLowerInvariant();
                    bool needsHw = sentryAction == "arm" || sentryAction == "disarm";
                    if (needsHw && !cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    if (!needsHw && !cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    object sentryRes = this.server.ExecuteSentryAction(sentryAction);
                    this.server.RecordAudit(caller, "MCP", name, true, sentryAction);
                    return this.ToolTextResult(id, sentryRes);

                case "kinect_speak":
                    if (!cfg.AllowAudioTranscripts) return this.DenyTool(id, caller, name, "Audio/speech scope is OFF in Bridge & Agent Hub.");
                    string speakText = GetString(args, "text", string.Empty);
                    string speakVoice = GetString(args, "voice", string.Empty);
                    if (string.IsNullOrWhiteSpace(speakText)) return this.ToolErrorResult(id, "Parameter 'text' is required.");
                    object speakRes = this.server.ExecuteVoiceSpeak(speakText, speakVoice);
                    this.server.RecordAudit(caller, "MCP", name, true, "Spoke " + speakText.Length + " chars");
                    return this.ToolTextResult(id, speakRes);

                case "kinect_upscale_video":
                    string upAct = GetString(args, "action", "status").ToLowerInvariant();
                    bool upNeedsHw = upAct == "start" || upAct == "cancel";
                    if (upNeedsHw && !cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    if (!upNeedsHw && !cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    object upRes = this.server.ExecuteUpscaleAction(upAct, args);
                    this.server.RecordAudit(caller, "MCP", name, true, "Upscale " + upAct);
                    return this.ToolTextResult(id, upRes);

                case "kinect_inspect_cameras":
                    string camAct = GetString(args, "action", "list").ToLowerInvariant();
                    bool camNeedsHw = camAct == "select";
                    if (camNeedsHw && !cfg.AllowHardwareControl) return this.DenyTool(id, caller, name, "Hardware control scope is OFF in Bridge & Agent Hub.");
                    if (!camNeedsHw && !cfg.AllowTelemetryRead) return this.DenyTool(id, caller, name, "Telemetry read scope disabled in cockpit.");
                    object camRes = this.server.ExecuteCameraInspectAction(camAct, GetString(args, "device_id", string.Empty));
                    this.server.RecordAudit(caller, "MCP", name, true, "Cameras " + camAct);
                    return this.ToolTextResult(id, camRes);

                default:
                    return this.ToolErrorResult(id, "Unknown tool: " + name);
            }
        }

        private string HandleResourceRead(object id, Dictionary<string, object> paramsDict, string caller)
        {
            string uri = paramsDict != null && paramsDict.ContainsKey("uri") ? Convert.ToString(paramsDict["uri"]) : string.Empty;
            BridgeConfig cfg = this.server.Config;
            if (!cfg.AllowTelemetryRead)
            {
                this.server.RecordAudit(caller, "MCP", "resources/read", false, "Telemetry scope OFF for " + uri);
                return this.BuildError(id, -32001, "Permission denied: Read Telemetry & Status is disabled.");
            }

            object payload;
            switch (uri)
            {
                case "kinect://status":
                    payload = this.server.BuildStatusPayload();
                    break;
                case "kinect://telemetry/latest":
                    payload = this.server.BuildSpatialSummaryPayload();
                    break;
                case "kinect://events/recent":
                    payload = this.server.GetRecentAuditEntries();
                    break;
                case "kinect://exports/meshes":
                    payload = this.server.GetExportedMeshesList();
                    break;
                default:
                    return this.BuildError(id, -32002, "Unknown resource URI: " + uri);
            }

            this.server.RecordAudit(caller, "MCP", "resources/read", true, uri);
            return this.BuildResult(id, new Dictionary<string, object>
            {
                { "contents", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "uri", uri },
                            { "mimeType", "application/json" },
                            { "text", this.json.Serialize(payload) }
                        }
                    }
                }
            });
        }

        private string DenyTool(object id, string caller, string tool, string reason)
        {
            this.server.RecordAudit(caller, "MCP", tool, false, reason);
            return this.ToolErrorResult(id, "PERMISSION_DENIED: " + reason);
        }

        private string ToolTextResult(object id, object payload)
        {
            return this.BuildResult(id, new Dictionary<string, object>
            {
                { "content", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "type", "text" },
                            { "text", this.json.Serialize(payload) }
                        }
                    }
                }
            });
        }

        private string ToolErrorResult(object id, string message)
        {
            return this.BuildResult(id, new Dictionary<string, object>
            {
                { "isError", true },
                { "content", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "type", "text" },
                            { "text", message }
                        }
                    }
                }
            });
        }

        private string BuildResult(object id, object result)
        {
            return this.json.Serialize(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "result", result }
            });
        }

        private string BuildError(object id, int code, string message)
        {
            return this.json.Serialize(new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", new Dictionary<string, object> { { "code", code }, { "message", message } } }
            });
        }

        private static object[] BuildToolDefinitions()
        {
            return new object[]
            {
                ToolDef("kinect_get_status", "Returns sensor health, capabilities, active profile, tilt angle, accelerometer level, and FPS.", new { }),
                ToolDef("kinect_get_spatial_summary", "Returns metric user distances, joint angles, 6-DOF head pose, facial Animation Units, and audio bearing.", new { }),
                ToolDef("kinect_measure_point", "Returns exact 3D camera-space (X, Y, Z) meters for a depth pixel (x, y).", new { x = new { type = "integer" }, y = new { type = "integer" } }),
                ToolDef("kinect_get_stream_endpoints", "Golden Rule helper: returns Layer 4A WebSocket, OBS, and OSC URLs instead of streaming 30 FPS over MCP.", new { }),
                ToolDef("kinect_capture_frame", "Captures an on-demand snapshot PNG (rgb, depth, ir, or matte). Requires Camera Captures scope.", new { stream = new { type = "string", @enum = new[] { "rgb", "depth", "ir", "matte" } } }),
                ToolDef("kinect_get_recent_speech", "Returns recent recognized voice commands / transcripts and speaker angle. Requires Audio scope.", new { }),
                ToolDef("kinect_set_profile", "Switches setup profile (desk, full_room, handheld_scan). Requires Hardware Control scope.", new { profile = new { type = "string", @enum = new[] { "desk", "full_room", "handheld_scan" } } }),
                ToolDef("kinect_set_tilt", "Queues motorized tilt (-27 to +27 deg) via 1350ms rate-limited motor worker. Requires Hardware Control scope.", new { angle_deg = new { type = "integer" } }),
                ToolDef("kinect_fusion_control", "Controls Kinect Fusion 3D scan (start, pause, reset, export_mesh) with format ply|obj|stl. Requires Hardware Control scope.", new { action = new { type = "string" }, format = new { type = "string" } }),
                ToolDef("kinect_sentry_control", "Controls or queries Night-Vision Spatial Sentry (status, list_events require Telemetry; arm, disarm require Hardware Control).", new { action = new { type = "string", @enum = new[] { "arm", "disarm", "status", "list_events" } } }),
                ToolDef("kinect_speak", "Speaks text through the active Hollywood Voice Stack tier (default Local Speed King Kokoro-82M, graceful SAPI fallback). Requires Audio scope.", new { text = new { type = "string" }, voice = new { type = "string" } }),
                ToolDef("kinect_upscale_video", "Controls or queries the Super-Resolution & Mastering Studio (status requires Telemetry; start/cancel require Hardware Control).", new { action = new { type = "string", @enum = new[] { "status", "start", "cancel" } }, input_path = new { type = "string" }, resolution = new { type = "string", @enum = new[] { "720p", "1080p", "2k" } }, framing = new { type = "string", @enum = new[] { "4x3", "16x9_crop", "16x9_pillarbox" } }, frame_kind = new { type = "string" }, tier = new { type = "string", @enum = new[] { "realtime", "fast_neural", "world_class" } } }),
                ToolDef("kinect_inspect_cameras", "Audits all connected Kinect sensors, RGB webcams, virtual cameras, and audio inputs with format/control ranges and 9-workspace readiness matrix (list/inspect_active require Telemetry; select requires Hardware Control).", new { action = new { type = "string", @enum = new[] { "list", "inspect_active", "select" } }, device_id = new { type = "string" } })
            };
        }

        private static object ToolDef(string name, string description, object properties)
        {
            return new Dictionary<string, object>
            {
                { "name", name },
                { "description", description },
                { "inputSchema", new Dictionary<string, object>
                    {
                        { "type", "object" },
                        { "properties", properties }
                    }
                }
            };
        }

        private static object[] BuildResourceDefinitions()
        {
            return new object[]
            {
                new { uri = "kinect://status", name = "Sensor & Bridge Status", mimeType = "application/json" },
                new { uri = "kinect://telemetry/latest", name = "Latest Spatial Telemetry", mimeType = "application/json" },
                new { uri = "kinect://events/recent", name = "Recent Audit & Agent Events", mimeType = "application/json" },
                new { uri = "kinect://exports/meshes", name = "Saved 3D Mesh Exports", mimeType = "application/json" }
            };
        }

        private static PhysicalSetupProfile ParseProfile(string s)
        {
            string norm = (s ?? string.Empty).ToLowerInvariant();
            if (norm.Contains("room")) return PhysicalSetupProfile.FullRoom;
            if (norm.Contains("scan") || norm.Contains("hand")) return PhysicalSetupProfile.Handheld3DScan;
            return PhysicalSetupProfile.Desk;
        }

        private static string GetString(Dictionary<string, object> d, string key, string fallback)
        {
            return d != null && d.TryGetValue(key, out object v) && v != null ? v.ToString() : fallback;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int fallback)
        {
            if (d != null && d.TryGetValue(key, out object v) && v != null)
            {
                int res;
                if (int.TryParse(v.ToString(), out res)) return res;
            }
            return fallback;
        }
    }
}
