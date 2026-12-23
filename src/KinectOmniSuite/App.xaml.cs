using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using KinectCore.Models;
using KinectCore.Services;

namespace KinectOmniSuite
{
    public partial class App : Application
    {
        private Timer uiWatchdogTimer;
        private int watchdogInFlight;
        private long lastStallLogTick;

        protected override void OnStartup(StartupEventArgs e)
        {
            DiagnosticTraceLogger.Instance.WriteStartupBanner("v1.4.0");

            this.DispatcherUnhandledException += this.OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += this.OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += this.OnUnobservedTaskException;

            // Lightweight UI Dispatcher stall watchdog (logs lag > 200 ms, throttled to 1/3s)
            this.uiWatchdogTimer = new Timer(this.CheckUiResponsiveness, null, 1500, 250);

            DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "APP", "WPF application startup initialized with async trace logger and UI stall watchdog.");
            base.OnStartup(e);
        }

        private void CheckUiResponsiveness(object state)
        {
            if (Interlocked.Exchange(ref this.watchdogInFlight, 1) != 0) return;

            var disp = this.Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished)
            {
                Interlocked.Exchange(ref this.watchdogInFlight, 0);
                return;
            }

            long sentTicks = Stopwatch.GetTimestamp();
            try
            {
                disp.BeginInvoke(DispatcherPriority.Normal, (Action)(() =>
                {
                    double elapsedMs = (Stopwatch.GetTimestamp() - sentTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Exchange(ref this.watchdogInFlight, 0);
                    if (elapsedMs > 200.0)
                    {
                        long nowTick = Stopwatch.GetTimestamp();
                        long last = Interlocked.Read(ref this.lastStallLogTick);
                        if ((nowTick - last) / (double)Stopwatch.Frequency >= 3.0)
                        {
                            Interlocked.Exchange(ref this.lastStallLogTick, nowTick);
                            DiagnosticTraceLogger.Instance.WritePerf("UI-STALL",
                                string.Format("UI Dispatcher round-trip lag detected: {0:0.0} ms", elapsedMs));
                        }
                    }
                }));
            }
            catch
            {
                Interlocked.Exchange(ref this.watchdogInFlight, 0);
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            DiagnosticTraceLogger.Instance.LogException("WPF", "Unhandled UI Dispatcher Exception", e.Exception);
            DiagnosticTraceLogger.Instance.Flush(1000);
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            DiagnosticTraceLogger.Instance.LogException("DOMAIN", "Unhandled AppDomain Exception (IsTerminating=" + e.IsTerminating + ")", ex);
            DiagnosticTraceLogger.Instance.Flush(1000);
        }

        private void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            DiagnosticTraceLogger.Instance.LogException("TASK", "Unobserved background Task Exception", e.Exception);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (this.uiWatchdogTimer != null)
            {
                this.uiWatchdogTimer.Dispose();
                this.uiWatchdogTimer = null;
            }
            DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "APP", "WPF application exiting cleanly (ExitCode=" + e.ApplicationExitCode + ").");
            DiagnosticTraceLogger.Instance.Shutdown();
            base.OnExit(e);
        }
    }
}
