namespace Loupedeck.PhotocraftPlugin
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>A value read from PhotoCraft, plus the layer it belongs to (if any).</summary>
    public readonly record struct DialReading(Double Value, Int64? Target);

    /// <summary>
    /// One continuous dial value (brush size, layer opacity, exposure…).
    ///
    /// Dial ticks arrive faster than a round trip to PhotoCraft, so this keeps a local copy:
    /// the first tick of a gesture reads the real value, later ticks move the local copy, and
    /// the newest value is sent at most every ~30 ms (latest wins, in order). Each gesture
    /// carries one "coalesce" key so PhotoCraft can fold a whole turn into one undo step.
    /// </summary>
    public sealed class DialChannel
    {
        private const Int32 GestureGapMs = 700;
        private const Int32 StaleMs = 1500;
        private const Int32 FlushMs = 30;

        private static Int32 s_gestureCounter;

        private readonly PhotoCraftClient _client;
        private readonly String _key;
        private readonly Func<Boolean, Task<DialReading?>> _read;
        private readonly Func<Double, Int64?, String, Task> _write;
        private readonly Func<Double, Int32, Double> _step;
        private readonly Double _min;
        private readonly Double _max;
        private readonly Func<Double, String> _format;
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly Object _lock = new();

        private Double? _value;
        private Int64? _target;
        private Double _pendingDiff;
        private Boolean _reading;
        private Boolean _flushScheduled;
        private Double? _lastSent;
        private DateTime _lastTouchUtc = DateTime.MinValue;
        private DateTime _lastReadUtc = DateTime.MinValue;
        private String _gesture = "";

        public DialChannel(
            PhotoCraftClient client,
            String key,
            Func<Boolean, Task<DialReading?>> read,
            Func<Double, Int64?, String, Task> write,
            Func<Double, Int32, Double> step,
            Double min,
            Double max,
            Func<Double, String> format)
        {
            this._client = client;
            this._key = key;
            this._read = read;
            this._write = write;
            this._step = step;
            this._min = min;
            this._max = max;
            this._format = format;
        }

        /// <summary>Called (from any thread) whenever the shown value changes.</summary>
        public Action Changed { get; set; }

        public String Display
        {
            get
            {
                lock (this._lock)
                {
                    return this._value is Double v ? this._format(v) : "–";
                }
            }
        }

        /// <summary>A dial tick (positive = clockwise).</summary>
        public void Turn(Int32 diff)
        {
            var needRead = false;
            lock (this._lock)
            {
                var now = DateTime.UtcNow;
                var gap = (now - this._lastTouchUtc).TotalMilliseconds;
                if (gap > GestureGapMs)
                {
                    this._gesture = $"loupedeck:{this._key}:{Interlocked.Increment(ref s_gestureCounter)}";
                }
                var stale = this._value == null || gap > StaleMs;
                this._lastTouchUtc = now;

                if (stale || this._reading)
                {
                    this._pendingDiff += diff;
                    if (!this._reading)
                    {
                        this._reading = true;
                        needRead = true;
                    }
                }
                else
                {
                    this._value = this.Clamp(this._step(this._value.Value, diff));
                    this.ScheduleFlush();
                }
            }

            if (needRead)
            {
                _ = this.ReadThenApplyAsync(userInitiated: true);
            }
            this.Changed?.Invoke();
        }

        /// <summary>Sets an exact value (dial press / reset).</summary>
        public void Set(Double value)
        {
            var needRead = false;
            lock (this._lock)
            {
                this._gesture = $"loupedeck:{this._key}:{Interlocked.Increment(ref s_gestureCounter)}";
                this._lastTouchUtc = DateTime.UtcNow;
                if (this._target == null && this._value == null)
                {
                    // We don't know which layer yet: read first, then apply.
                    this._pendingDiff = 0;
                    this._reading = true;
                    needRead = true;
                }
                this._value = this.Clamp(value);
                this._lastSent = null;
                if (!needRead)
                {
                    this.ScheduleFlush();
                }
            }
            if (needRead)
            {
                var v = value;
                _ = Task.Run(async () =>
                {
                    await this.ReadThenApplyAsync(userInitiated: true).ConfigureAwait(false);
                    lock (this._lock)
                    {
                        this._value = this.Clamp(v);
                        this._lastSent = null;
                        this.ScheduleFlush();
                    }
                });
            }
            this.Changed?.Invoke();
        }

        /// <summary>Refreshes the shown value if it is old (for the dial's label).</summary>
        public void RefreshIfStale()
        {
            lock (this._lock)
            {
                if (this._reading || (DateTime.UtcNow - this._lastReadUtc).TotalMilliseconds < 2000
                    || (DateTime.UtcNow - this._lastTouchUtc).TotalMilliseconds < StaleMs
                    || !this._client.IsConnected)
                {
                    return;
                }
                this._reading = true;
            }
            _ = this.ReadThenApplyAsync(userInitiated: false);
        }

        public void Forget()
        {
            lock (this._lock)
            {
                this._value = null;
                this._target = null;
                this._lastSent = null;
            }
            this.Changed?.Invoke();
        }

        private async Task ReadThenApplyAsync(Boolean userInitiated)
        {
            DialReading? r = null;
            try
            {
                r = await this._read(userInitiated).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                PluginLog.Warning($"Reading {this._key}: {e.Message}");
            }

            lock (this._lock)
            {
                this._reading = false;
                this._lastReadUtc = DateTime.UtcNow;
                if (r is not DialReading reading)
                {
                    this._value = null;
                    this._target = null;
                    this._pendingDiff = 0;
                }
                else
                {
                    this._target = reading.Target;
                    var diff = (Int32)Math.Round(this._pendingDiff);
                    this._pendingDiff = 0;
                    this._value = diff == 0 ? reading.Value : this.Clamp(this._step(reading.Value, diff));
                    this._lastSent = reading.Value;
                    if (diff != 0)
                    {
                        this.ScheduleFlush();
                    }
                }
            }
            this.Changed?.Invoke();
        }

        // Caller holds _lock.
        private void ScheduleFlush()
        {
            if (this._flushScheduled)
            {
                return;
            }
            this._flushScheduled = true;
            _ = Task.Run(async () =>
            {
                await Task.Delay(FlushMs).ConfigureAwait(false);
                await this._sendLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    Double v;
                    Int64? target;
                    String gesture;
                    lock (this._lock)
                    {
                        this._flushScheduled = false;
                        if (this._value is not Double cur || this._lastSent == cur)
                        {
                            return;
                        }
                        v = cur;
                        target = this._target;
                        gesture = this._gesture;
                        this._lastSent = cur;
                    }
                    await this._write(v, target, gesture).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    PluginLog.Warning($"Setting {this._key}: {e.Message}");
                    this.Forget(); // re-read on the next tick
                }
                finally
                {
                    this._sendLock.Release();
                }
            });
        }

        private Double Clamp(Double v) => Math.Clamp(v, this._min, this._max);
    }

    /// <summary>
    /// Turns dial ticks into one-shot commands (zoom in/out, rotate, history step),
    /// in order, without letting a fast spin queue up hundreds of them.
    /// </summary>
    public sealed class TickStepper
    {
        private const Int32 MaxQueued = 4;
        private readonly Func<Int32, Task> _stepOnce;
        private readonly Object _lock = new();
        private Int32 _queued;
        private Boolean _running;

        public TickStepper(Func<Int32, Task> stepOnce) => this._stepOnce = stepOnce;

        public void Turn(Int32 diff)
        {
            lock (this._lock)
            {
                this._queued = Math.Clamp(this._queued + diff, -MaxQueued, MaxQueued);
                if (this._running)
                {
                    return;
                }
                this._running = true;
            }
            _ = Task.Run(this.DrainAsync);
        }

        private async Task DrainAsync()
        {
            while (true)
            {
                Int32 dir;
                lock (this._lock)
                {
                    if (this._queued == 0)
                    {
                        this._running = false;
                        return;
                    }
                    dir = Math.Sign(this._queued);
                    this._queued -= dir;
                }
                try
                {
                    await this._stepOnce(dir).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    PluginLog.Warning("Dial step: " + e.Message);
                    lock (this._lock)
                    {
                        this._queued = 0;
                        this._running = false;
                    }
                    return;
                }
            }
        }
    }
}
