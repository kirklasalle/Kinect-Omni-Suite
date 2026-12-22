using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using KinectCore.Models;

namespace KinectBridge.Services
{
    /// <summary>
    /// Zero-dependency OSC 1.0 UDP streamer emitting fused mocap telemetry:
    /// /kinect/skeleton/&lt;JointName&gt; (x, y, z, trackingState)
    /// /kinect/face/pose (yaw, pitch, roll, tx, ty, tz)
    /// /kinect/face/au (jawLower, browRaiser, browLower, lipStretcher, lipRaiser, lipCornerDepressor)
    /// /kinect/hand/left &amp; /kinect/hand/right (normX, normY, gripped)
    /// /kinect/audio/angle (beamDeg, sourceDeg, confidence)
    /// /kinect/art/note (midiNote, velocity, motionEnergy, activePlayerCount)
    /// </summary>
    public sealed class OscMocapStreamer : IDisposable
    {
        private readonly object syncLock = new object();
        private UdpClient udp;
        private IPEndPoint target;
        private long packetsSent;

        public long PacketsSent
        {
            get { lock (this.syncLock) { return this.packetsSent; } }
        }

        public bool IsConfigured
        {
            get { lock (this.syncLock) { return this.udp != null && this.target != null; } }
        }

        public void Configure(string host, int port)
        {
            this.Stop();
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                ip = IPAddress.Loopback;
            }
            lock (this.syncLock)
            {
                this.target = new IPEndPoint(ip, Math.Max(1, Math.Min(65535, port)));
                this.udp = new UdpClient();
            }
        }

        public void Stop()
        {
            lock (this.syncLock)
            {
                if (this.udp != null)
                {
                    this.udp.Close();
                    this.udp = null;
                }
                this.target = null;
            }
        }

        public void SendBodyFrame(BodyFrameData body)
        {
            if (body == null || !body.HasTrackedSkeleton) return;

            foreach (var kv in body.Joints)
            {
                var j = kv.Value;
                this.SendPacket(BuildOscMessage(
                    "/kinect/skeleton/" + j.JointType,
                    j.X, j.Y, j.Z, (int)j.TrackingState));
            }

            var f = body.Face;
            if (f != null && f.TrackSuccessful)
            {
                this.SendPacket(BuildOscMessage(
                    "/kinect/face/pose",
                    (float)f.YawDeg, (float)f.PitchDeg, (float)f.RollDeg,
                    f.TranslationX, f.TranslationY, f.TranslationZ));
                this.SendPacket(BuildOscMessage(
                    "/kinect/face/au",
                    f.JawLower, f.BrowRaiser, f.BrowLower, f.LipStretcher, f.LipRaiser, f.LipCornerDepressor));
            }

            this.SendPacket(BuildOscMessage("/kinect/hand/left", body.LeftHandNormX, body.LeftHandNormY, body.LeftHandGripped ? 1 : 0));
            this.SendPacket(BuildOscMessage("/kinect/hand/right", body.RightHandNormX, body.RightHandNormY, body.RightHandGripped ? 1 : 0));
        }

        public void SendAudioTelemetry(AudioTelemetryData audio)
        {
            if (audio == null) return;
            this.SendPacket(BuildOscMessage(
                "/kinect/audio/angle",
                (float)audio.BeamAngleDeg, (float)audio.SourceAngleDeg, (float)audio.SourceConfidence));
        }

        public void SendInteractiveArt(InteractiveArtState art)
        {
            if (art == null) return;
            this.SendPacket(BuildOscMessage(
                "/kinect/art/note",
                art.MidiNote, art.MidiVelocity, (float)art.MotionEnergy, art.ActivePlayerCount));
        }

        private void SendPacket(byte[] packet)
        {
            if (packet == null) return;
            UdpClient client;
            IPEndPoint ep;
            lock (this.syncLock)
            {
                client = this.udp;
                ep = this.target;
            }
            if (client == null || ep == null) return;
            try
            {
                client.Send(packet, packet.Length, ep);
                lock (this.syncLock) { this.packetsSent++; }
            }
            catch
            {
                // Best-effort UDP delivery.
            }
        }

        /// <summary>
        /// Builds an OSC 1.0 compliant binary packet (4-byte null-padded address, type tag string, big-endian payload).
        /// </summary>
        public static byte[] BuildOscMessage(string address, params object[] args)
        {
            var buf = new List<byte>(64);
            AppendOscString(buf, address);

            var tags = new StringBuilder(",");
            if (args != null)
            {
                foreach (object a in args)
                {
                    if (a is int) tags.Append('i');
                    else if (a is float) tags.Append('f');
                    else if (a is double) tags.Append('f');
                    else tags.Append('s');
                }
            }
            AppendOscString(buf, tags.ToString());

            if (args != null)
            {
                foreach (object a in args)
                {
                    if (a is int iv)
                    {
                        byte[] b = BitConverter.GetBytes(iv);
                        if (BitConverter.IsLittleEndian) Array.Reverse(b);
                        buf.AddRange(b);
                    }
                    else if (a is float fv)
                    {
                        byte[] b = BitConverter.GetBytes(fv);
                        if (BitConverter.IsLittleEndian) Array.Reverse(b);
                        buf.AddRange(b);
                    }
                    else if (a is double dv)
                    {
                        byte[] b = BitConverter.GetBytes((float)dv);
                        if (BitConverter.IsLittleEndian) Array.Reverse(b);
                        buf.AddRange(b);
                    }
                    else
                    {
                        AppendOscString(buf, a != null ? a.ToString() : string.Empty);
                    }
                }
            }

            return buf.ToArray();
        }

        private static void AppendOscString(List<byte> buf, string value)
        {
            byte[] raw = Encoding.ASCII.GetBytes(value ?? string.Empty);
            buf.AddRange(raw);
            buf.Add(0); // null terminator
            while (buf.Count % 4 != 0) buf.Add(0);
        }

        public void Dispose()
        {
            this.Stop();
        }
    }
}
