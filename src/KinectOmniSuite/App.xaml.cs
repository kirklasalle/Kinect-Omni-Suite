using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using KinectCore.Models;
using KinectCore.Services;

namespace KinectOmniSuite
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DiagnosticTraceLogger.Instance.WriteStartupBanner("v1.3.1");

            this.DispatcherUnhandledException += this.OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += this.OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += this.OnUnobservedTaskException;

            DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "APP", "WPF application startup initialized with global trace hooks.");
            base.OnStartup(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            DiagnosticTraceLogger.Instance.LogException("WPF", "Unhandled UI Dispatcher Exception", e.Exception);
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            DiagnosticTraceLogger.Instance.LogException("DOMAIN", "Unhandled AppDomain Exception (IsTerminating=" + e.IsTerminating + ")", ex);
        }

        private void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            DiagnosticTraceLogger.Instance.LogException("TASK", "Unobserved background Task Exception", e.Exception);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DiagnosticTraceLogger.Instance.Write(EngineLogLevel.Info, "APP", "WPF application exiting cleanly (ExitCode=" + e.ApplicationExitCode + ").");
            base.OnExit(e);
        }
    }
}
