using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Thread-safe persistent diagnostic trace logger writing millisecond-timestamped entries
    /// (plus full exception stacks &amp; startup environment/hardware inventory) to rolling disk logs.
    /// </summary>
    public sealed class DiagnosticTraceLogger
    {
        private static readonly Lazy<DiagnosticTraceLogger> LazyInstance =
            new Lazy<DiagnosticTraceLogger>(() => new DiagnosticTraceLogger());

        private readonly object syncLock = new object();
        private readonly Queue<string> recentLines = new Queue<string>();
        private readonly string logsDirectory;
        private readonly string sessionLogPath;
        private readonly string latestLogPath;
        private readonly string repoMirrorLatestPath;
        private bool headerWritten;

        public static DiagnosticTraceLogger Instance => LazyInstance.Value;

        public string LogsDirectory => this.logsDirectory;
        public string LogFilePath => this.sessionLogPath;
        public string LatestLogPath => this.latestLogPath;

        public DiagnosticTraceLogger(string customLogsDirectory = null)
        {
            if (!string.IsNullOrWhiteSpace(customLogsDirectory))
            {
                this.logsDirectory = customLogsDirectory;
                this.repoMirrorLatestPath = null;
            }
            else
            {
                this.logsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
                this.repoMirrorLatestPath = DetectRepoMirrorPath();
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            this.sessionLogPath = Path.Combine(this.logsDirectory, "kinect_trace_" + stamp + ".log");
            this.latestLogPath = Path.Combine(this.logsDirectory, "kinect_trace_latest.log");

            try
            {
                Directory.CreateDirectory(this.logsDirectory);
                if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(this.repoMirrorLatestPath));
                }
                // Truncate latest log for this new session
                File.WriteAllText(this.latestLogPath, string.Empty, Encoding.UTF8);
                if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
                {
                    File.WriteAllText(this.repoMirrorLatestPath, string.Empty, Encoding.UTF8);
                }
            }
            catch { }
        }

        public void WriteStartupBanner(string appVersion)
        {
            lock (this.syncLock)
            {
                if (this.headerWritten) return;
                this.headerWritten = true;
            }

            var sb = new StringBuilder();
            sb.AppendLine("========================================================================");
            sb.AppendFormat("  Kinect Omni-Suite Diagnostic Trace Log ({0})", appVersion).AppendLine();
            sb.AppendFormat("  Started (Local): {0:yyyy-MM-dd HH:mm:ss.fff}", DateTime.Now).AppendLine();
            sb.AppendFormat("  OS: {0} | 64-bit Process: {1} | CLR: {2}", Environment.OSVersion, Environment.Is64BitProcess, Environment.Version).AppendLine();
            sb.AppendFormat("  BaseDir: {0}", AppDomain.CurrentDomain.BaseDirectory).AppendLine();
            sb.AppendFormat("  KINECTSDK10_DIR: {0}", Environment.GetEnvironmentVariable("KINECTSDK10_DIR") ?? "<unset>").AppendLine();
            sb.AppendFormat("  KINECT_TOOLKIT_DIR: {0}", Environment.GetEnvironmentVariable("KINECT_TOOLKIT_DIR") ?? "<unset>").AppendLine();
            sb.AppendFormat("  Session Log: {0}", this.sessionLogPath).AppendLine();

            try
            {
                int count = KinectSensor.KinectSensors.Count;
                sb.AppendFormat("  KinectSensor.KinectSensors.Count: {0}", count).AppendLine();
                for (int i = 0; i < count; i++)
                {
                    var s = KinectSensor.KinectSensors[i];
                    sb.AppendFormat("    [{0}] Status={1} | UniqueId='{2}' | ConnId='{3}' | IsRunning={4}",
                        i, s.Status, s.UniqueKinectId, s.DeviceConnectionId, s.IsRunning).AppendLine();
                }
            }
            catch (Exception ex)
            {
                sb.AppendFormat("  KinectSensor enumeration error: {0}: {1}", ex.GetType().Name, ex.Message).AppendLine();
            }
            sb.AppendLine("========================================================================");
            this.AppendRaw(sb.ToString());
        }

        public void Write(EngineLogLevel level, string category, string message)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [T{1:00}] [{2,-7}] [{3,-8}] {4}",
                DateTime.Now,
                Thread.CurrentThread.ManagedThreadId,
                level.ToString().ToUpperInvariant(),
                category ?? "CORE",
                message ?? string.Empty);

            this.AppendLine(line);
        }

        public void LogException(string category, string context, Exception ex)
        {
            if (ex == null)
            {
                this.Write(EngineLogLevel.Fault, category, context + " (null exception)");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendFormat("{0} -> {1} (HResult=0x{2:X8}): {3}", context, ex.GetType().FullName, ex.HResult, ex.Message);
            if (!string.IsNullOrEmpty(ex.StackTrace))
            {
                sb.AppendLine().Append("    StackTrace: ").Append(ex.StackTrace.Replace(Environment.NewLine, Environment.NewLine + "                "));
            }
            Exception inner = ex.InnerException;
            while (inner != null)
            {
                sb.AppendLine().AppendFormat("    InnerException: {0} (0x{1:X8}): {2}", inner.GetType().FullName, inner.HResult, inner.Message);
                inner = inner.InnerException;
            }
            this.Write(EngineLogLevel.Fault, category, sb.ToString());
        }

        public string[] GetRecentLines(int maxLines = 200)
        {
            lock (this.syncLock)
            {
                var arr = this.recentLines.ToArray();
                if (arr.Length <= maxLines) return arr;
                var slice = new string[maxLines];
                Array.Copy(arr, arr.Length - maxLines, slice, 0, maxLines);
                return slice;
            }
        }

        private void AppendLine(string line)
        {
            lock (this.syncLock)
            {
                this.recentLines.Enqueue(line);
                while (this.recentLines.Count > 500) this.recentLines.Dequeue();
                this.AppendRawUnsafe(line + Environment.NewLine);
            }
        }

        private void AppendRaw(string text)
        {
            lock (this.syncLock)
            {
                this.AppendRawUnsafe(text);
            }
        }

        private void AppendRawUnsafe(string text)
        {
            try { File.AppendAllText(this.sessionLogPath, text, Encoding.UTF8); } catch { }
            try { File.AppendAllText(this.latestLogPath, text, Encoding.UTF8); } catch { }
            if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
            {
                try { File.AppendAllText(this.repoMirrorLatestPath, text, Encoding.UTF8); } catch { }
            }
        }

        private static string DetectRepoMirrorPath()
        {
            try
            {
                string dir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
                {
                    if (File.Exists(Path.Combine(dir, "KinectOmniSuite.sln")))
                    {
                        return Path.Combine(dir, "Logs", "kinect_trace_latest.log");
                    }
                    dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
            }
            catch { }
            return null;
        }
    }
}
