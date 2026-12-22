using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace KinectCore.Services
{
    /// <summary>
    /// Rate-limited background queue protecting the Kinect v1 motorized tilt actuator.
    /// Verified SDK constraint: ElevationAngle (-27..+27) requires a running sensor and >=1350ms cooldown.
    /// </summary>
    public sealed class TiltMotorController : IDisposable
    {
        public const int DefaultMinCooldownMs = 1350;

        private readonly object syncLock = new object();
        private readonly Action<int> applyAngleAction;
        private readonly Func<bool> canMoveFunc;
        private readonly Action<string> logWarningAction;
        private readonly int cooldownMs;

        private int minAngle = -27;
        private int maxAngle = 27;
        private int currentAngle;
        private int targetAngle;
        private bool workerRunning;
        private bool disposed;
        private long lastMoveTimestampTicks;

        public event EventHandler StateChanged;

        public TiltMotorController(
            Action<int> applyAngleAction,
            Func<bool> canMoveFunc,
            Action<string> logWarningAction = null,
            int cooldownMs = DefaultMinCooldownMs)
        {
            this.applyAngleAction = applyAngleAction ?? throw new ArgumentNullException(nameof(applyAngleAction));
            this.canMoveFunc = canMoveFunc ?? (() => true);
            this.logWarningAction = logWarningAction;
            this.cooldownMs = Math.Max(0, cooldownMs);
        }

        public int MinAngle
        {
            get { lock (this.syncLock) { return this.minAngle; } }
        }

        public int MaxAngle
        {
            get { lock (this.syncLock) { return this.maxAngle; } }
        }

        public int CurrentAngle
        {
            get { lock (this.syncLock) { return this.currentAngle; } }
        }

        public int TargetAngle
        {
            get { lock (this.syncLock) { return this.targetAngle; } }
        }

        public bool IsCoolingDown
        {
            get { return this.CooldownRemainingMs > 0; }
        }

        public int CooldownRemainingMs
        {
            get
            {
                long last;
                lock (this.syncLock)
                {
                    last = this.lastMoveTimestampTicks;
                }

                if (last == 0 || this.cooldownMs == 0)
                {
                    return 0;
                }

                double elapsedMs = (Stopwatch.GetTimestamp() - last) * 1000.0 / Stopwatch.Frequency;
                int remaining = (int)Math.Ceiling(this.cooldownMs - elapsedMs);
                return remaining > 0 ? remaining : 0;
            }
        }

        public void ConfigureBounds(int minElevation, int maxElevation, int initialAngle)
        {
            lock (this.syncLock)
            {
                this.minAngle = minElevation;
                this.maxAngle = maxElevation;
                int clamped = Clamp(initialAngle, minElevation, maxElevation);
                this.currentAngle = clamped;
                this.targetAngle = clamped;
            }

            this.RaiseStateChanged();
        }

        public void RequestAngle(int angle)
        {
            bool startWorker = false;
            lock (this.syncLock)
            {
                if (this.disposed) return;

                this.targetAngle = Clamp(angle, this.minAngle, this.maxAngle);
                if (!this.workerRunning)
                {
                    this.workerRunning = true;
                    startWorker = true;
                }
            }

            this.RaiseStateChanged();

            if (startWorker)
            {
                Task.Run((Action)this.ProcessQueue);
            }
        }

        private void ProcessQueue()
        {
            try
            {
                while (true)
                {
                    int desired;
                    int current;
                    int waitMs;

                    lock (this.syncLock)
                    {
                        if (this.disposed)
                        {
                            this.workerRunning = false;
                            return;
                        }

                        desired = this.targetAngle;
                        current = this.currentAngle;

                        if (desired == current)
                        {
                            this.workerRunning = false;
                            return;
                        }

                        waitMs = this.GetWaitMsLocked();
                    }

                    if (!this.canMoveFunc())
                    {
                        lock (this.syncLock)
                        {
                            this.workerRunning = false;
                        }
                        this.RaiseStateChanged();
                        return;
                    }

                    if (waitMs > 0)
                    {
                        Thread.Sleep(waitMs);
                        continue;
                    }

                    // Re-read latest coalesced target right before commanding motor.
                    lock (this.syncLock)
                    {
                        if (this.disposed)
                        {
                            this.workerRunning = false;
                            return;
                        }
                        desired = this.targetAngle;
                        if (desired == this.currentAngle)
                        {
                            this.workerRunning = false;
                            return;
                        }
                    }

                    try
                    {
                        this.applyAngleAction(desired);
                        lock (this.syncLock)
                        {
                            this.currentAngle = desired;
                            this.lastMoveTimestampTicks = Stopwatch.GetTimestamp();
                        }
                    }
                    catch (Exception ex)
                    {
                        this.logWarningAction?.Invoke("Tilt move failed: " + ex.Message);
                        lock (this.syncLock)
                        {
                            this.targetAngle = this.currentAngle;
                            this.lastMoveTimestampTicks = Stopwatch.GetTimestamp();
                            this.workerRunning = false;
                        }
                        this.RaiseStateChanged();
                        return;
                    }

                    this.RaiseStateChanged();

                    // Hold cooldown window briefly before checking for another coalesced move.
                    if (this.cooldownMs > 0)
                    {
                        Thread.Sleep(this.cooldownMs);
                    }
                }
            }
            finally
            {
                this.RaiseStateChanged();
            }
        }

        private int GetWaitMsLocked()
        {
            if (this.lastMoveTimestampTicks == 0 || this.cooldownMs == 0)
            {
                return 0;
            }

            double elapsedMs = (Stopwatch.GetTimestamp() - this.lastMoveTimestampTicks) * 1000.0 / Stopwatch.Frequency;
            int remaining = (int)Math.Ceiling(this.cooldownMs - elapsedMs);
            return remaining > 0 ? remaining : 0;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private void RaiseStateChanged()
        {
            this.StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            lock (this.syncLock)
            {
                this.disposed = true;
            }
        }
    }
}
