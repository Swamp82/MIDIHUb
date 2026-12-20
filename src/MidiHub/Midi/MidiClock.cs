using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MidiHub.Midi;

/// <summary>
/// Sends MIDI clock (24 ticks per beat) on its own high-priority thread, timed with a Stopwatch: it sleeps until
/// just before each tick and spins the last moment, so ticks stay within a fraction of a millisecond.
/// The tempo can change while running.
/// </summary>
internal sealed class MidiClock : IDisposable
{
    private readonly object _lock = new();
    private Thread? _thread;
    private volatile bool _running;
    private double _bpm = 120;
    private Func<Action<int>?> _target = () => null;

    public double Bpm
    {
        get { lock (_lock) return _bpm; }
        set { lock (_lock) _bpm = Math.Clamp(value, Core.Rc5.MinBpm, Core.Rc5.MaxBpm); }
    }

    public bool Running => _running;

    private long _ticks;

    /// <summary>Ticks sent since the last <see cref="ResetTicks"/> (24 per beat), for a beat light.</summary>
    public long Ticks => Interlocked.Read(ref _ticks);

    /// <summary>Counts from beat 1 again (call when sending Start).</summary>
    public void ResetTicks() => Interlocked.Exchange(ref _ticks, 0);

    /// <summary>Starts ticking to whatever <paramref name="target"/> returns (asked again each tick, so a replugged device is picked up).</summary>
    public void Start(Func<Action<int>?> target)
    {
        _target = target;
        if (_running) return;
        _running = true;
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "MIDI clock" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(500);
        _thread = null;
    }

    private void Run()
    {
        timeBeginPeriod(1);
        try
        {
            var watch = Stopwatch.StartNew();
            double next = 0;
            while (_running)
            {
                double now = watch.Elapsed.TotalMilliseconds;
                double wait = next - now;
                if (wait > 2) { Thread.Sleep((int)(wait - 1.5)); continue; }
                if (wait > 0) { Thread.SpinWait(50); continue; }

                _target()?.Invoke(Core.Rc5.Clock);
                Interlocked.Increment(ref _ticks);
                double tick = Core.Rc5.TickMilliseconds(Bpm);
                next += tick;
                if (now - next > tick * 4) next = now + tick; // fell far behind (PC asleep?): don't burst
            }
        }
        finally
        {
            timeEndPeriod(1);
        }
    }

    public void Dispose() => Stop();

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
}
