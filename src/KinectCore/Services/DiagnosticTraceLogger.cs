using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using KinectCore.Models;
using Microsoft.Kinect;

namespace KinectCore.Services
{
    /// <summary>
    /// Lock-free async diagnostic trace logger writing millisecond-timestamped entries,
    /// performance metrics, state transitions, HTTP error bodies, and daemon stdio streams
    /// on a dedicated background writer thread so UI and sensor threads experience zero I/O latency.
    /// </summary>
    public sealed class DiagnosticTraceLogger : IDisposable
    {
        private static readonly Lazy<DiagnosticTraceLogger> LazyInstance =
            new Lazy<DiagnosticTraceLogger>(() => new DiagnosticTraceLogger());

        private readonly object memoryLock = new object();
        private readonly Queue<string> recentLines = new Queue<string>();
        private readonly ConcurrentQueue<string> writeQueue = new ConcurrentQueue<string>();
        private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);
        private readonly ManualResetEvent flushDoneEvent = new ManualResetEvent(true);
        private readonly Thread writerThread;
        private readonly string logsDirectory;
        private readonly string sessionLogPath;
        private readonly string latestLogPath;
        private readonly string repoMirrorLatestPath;

        private volatile bool stopping;
        private volatile bool flushRequested;
        private bool headerWritten;
        private long droppedLines;

        public static DiagnosticTraceLogger Instance => LazyInstance.Value;

        public string LogsDirectory => this.logsDirectory;
        public string LogFilePath => this.sessionLogPath;
        public string LatestLogPath => this.latestLogPath;
        public long DroppedLineCount => Interlocked.Read(ref this.droppedLines);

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

                // Truncate latest logs once at startup, then write in batches on background thread
                // without holding open write locks (keeps File.ReadAllText / editors / Get-Content happy).
                try { File.WriteAllText(this.latestLogPath, string.Empty, Encoding.UTF8); } catch { }
                if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
                {
                    try { File.WriteAllText(this.repoMirrorLatestPath, string.Empty, Encoding.UTF8); } catch { }
                }
            }
            catch { }

            this.writerThread = new Thread(this.WriterLoop)
            {
                IsBackground = true,
                Name = "KinectTraceWriter",
                Priority = ThreadPriority.BelowNormal
            };
            this.writerThread.Start();
        }

        public void WriteStartupBanner(string appVersion)
        {
            lock (this.memoryLock)
            {
                if (this.headerWritten) return;
                this.headerWritten = true;
            }

            var sb = new StringBuilder();
            sb.AppendLine("========================================================================");
            sb.AppendFormat("  Kinect Omni-Suite Diagnostic Trace Log ({0})", appVersion).AppendLine();
            sb.AppendFormat("  Started (Local): {0:yyyy-MM-dd HH:mm:ss.fff}", DateTime.Now).AppendLine();
            sb.AppendFormat("  OS: {0} | 64-bit Process: {1} | CLR: {2}", Environment.OSVersion, Environment.Is64BitProcess, Environment.Version).AppendLine();
            sb.AppendFormat("  Logical CPUs: {0} | WorkingSet: {1:0.0} MB", Environment.ProcessorCount, Environment.WorkingSet / (1024.0 * 1024.0)).AppendLine();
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
            this.EnqueueRaw(sb.ToString());
        }

        public void Write(EngineLogLevel level, string category, string message)
        {
            this.WriteFormatted(level.ToString().ToUpperInvariant(), category ?? "CORE", message ?? string.Empty);
        }

        public void WritePerf(string subsystem, string metrics)
        {
            this.WriteFormatted("PERF", subsystem ?? "PERF", metrics ?? string.Empty);
        }

        public void WriteStateTransition(string subsystem, string fromState, string toState, string reason = null)
        {
            string msg = string.IsNullOrEmpty(reason)
                ? string.Format("{0} -> {1}", fromState ?? "?", toState ?? "?")
                : string.Format("{0} -> {1} ({2})", fromState ?? "?", toState ?? "?", reason);
            this.WriteFormatted("STATE", subsystem ?? "STATE", msg);
        }

        public void WriteHttpFailure(string subsystem, string method, string url, int statusCode, string responseBody, long elapsedMs)
        {
            string body = responseBody ?? string.Empty;
            if (body.Length > 1000) body = body.Substring(0, 1000) + "...<truncated>";
            body = body.Replace("\r", " ").Replace("\n", " ");
            this.WriteFormatted("HTTPERR", subsystem ?? "HTTP",
                string.Format("{0} {1} -> HTTP {2} ({3} ms) | Body: {4}", method ?? "POST", url ?? "", statusCode, elapsedMs, body));
        }

        public void WriteDaemonOutput(string daemonName, bool isStdErr, string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string tag = (daemonName ?? "DAEMON").ToUpperInvariant() + (isStdErr ? "-ERR" : "-OUT");
            this.WriteFormatted("DAEMON", tag, line);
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
            lock (this.memoryLock)
            {
                var arr = this.recentLines.ToArray();
                if (arr.Length <= maxLines) return arr;
                var slice = new string[maxLines];
                Array.Copy(arr, arr.Length - maxLines, slice, 0, maxLines);
                return slice;
            }
        }

        public void Flush(int timeoutMs = 2000)
        {
            if (this.stopping) return;
            this.flushDoneEvent.Reset();
            this.flushRequested = true;
            this.wakeEvent.Set();
            this.flushDoneEvent.WaitOne(Math.Max(50, timeoutMs));
        }

        public void Shutdown()
        {
            if (this.stopping) return;
            this.Flush(1500);
            this.stopping = true;
            this.wakeEvent.Set();
            try { this.writerThread.Join(1500); } catch { }
            this.CloseWriters();
        }

        public void Dispose()
        {
            this.Shutdown();
            this.wakeEvent.Dispose();
            this.flushDoneEvent.Dispose();
        }

        private void WriteFormatted(string levelTag, string category, string message)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [T{1:00}] [{2,-7}] [{3,-10}] {4}",
                DateTime.Now,
                Thread.CurrentThread.ManagedThreadId,
                levelTag,
                category,
                message);

            lock (this.memoryLock)
            {
                this.recentLines.Enqueue(line);
                while (this.recentLines.Count > 500) this.recentLines.Dequeue();
            }

            this.EnqueueRaw(line + Environment.NewLine);
        }

        private void EnqueueRaw(string chunk)
        {
            if (this.writeQueue.Count > 20000)
            {
                Interlocked.Increment(ref this.droppedLines);
                return;
            }
            this.writeQueue.Enqueue(chunk);
            this.wakeEvent.Set();
        }

        private void WriterLoop()
        {
            var batch = new StringBuilder(16384);
            while (true)
            {
                if (this.writeQueue.IsEmpty && !this.flushRequested && !this.stopping)
                {
                    this.wakeEvent.WaitOne(50);
                }

                batch.Clear();
                string item;
                while (this.writeQueue.TryDequeue(out item))
                {
                    batch.Append(item);
                    if (batch.Length >= 65536 && !this.flushRequested && !this.stopping) break;
                }

                if (batch.Length > 0)
                {
                    string text = batch.ToString();
                    AppendBatchSafe(this.sessionLogPath, text);
                    AppendBatchSafe(this.latestLogPath, text);
                    if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
                    {
                        AppendBatchSafe(this.repoMirrorLatestPath, text);
                    }
                }

                if (this.flushRequested || this.stopping)
                {
                    batch.Clear();
                    while (this.writeQueue.TryDequeue(out item))
                    {
                        batch.Append(item);
                    }
                    if (batch.Length > 0)
                    {
                        string text = batch.ToString();
                        AppendBatchSafe(this.sessionLogPath, text);
                        AppendBatchSafe(this.latestLogPath, text);
                        if (!string.IsNullOrEmpty(this.repoMirrorLatestPath))
                        {
                            AppendBatchSafe(this.repoMirrorLatestPath, text);
                        }
                    }
                    this.flushRequested = false;
                    this.flushDoneEvent.Set();
                }

                if (this.stopping && this.writeQueue.IsEmpty)
                {
                    break;
                }
            }
        }

        private static void AppendBatchSafe(string path, string text)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(text)) return;
            try
            {
                using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 16384))
                using (var sw = new StreamWriter(fs, Encoding.UTF8))
                {
                    sw.Write(text);
                }
            }
            catch { }
        }

        private void CloseWriters()
        {
            // No persistent file handles held open between batches.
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
