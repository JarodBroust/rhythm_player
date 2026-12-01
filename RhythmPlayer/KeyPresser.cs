using System.Diagnostics;

namespace RhythmPlayer;

/// <summary>Planificateur d'appuis : appuie sur la touche du couloir à l'instant prévu (précision ~1 ms).</summary>
internal sealed class KeyPresser : IDisposable
{
    private static readonly (ushort scan, bool ext)[] Arrows = [(0x4B, true), (0x50, true), (0x48, true), (0x4D, true)]; // ← ↓ ↑ →
    private static readonly (ushort scan, bool ext)[] Dfjk = [(0x20, false), (0x21, false), (0x24, false), (0x25, false)]; // D F J K

    private readonly object _lock = new();
    private readonly List<(double at, int lane)> _presses = [];
    private readonly double[] _releaseAt = [double.NaN, double.NaN, double.NaN, double.NaN];
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly Func<double> _now;

    public volatile int HoldMs = 35;
    public (ushort scan, bool ext)[] KeyMap = Arrows;
    public string WindowFilter = "";
    public int Pressed, Skipped;
    public event Action<int, double>? OnPress; // couloir, heure prévue

    public KeyPresser(Func<double> now)
    {
        _now = now;
        _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "KeyPresser" };
        _thread.Start();
    }

    public void SetKeys(string keys) => KeyMap = keys == "DFJK" ? Dfjk : Arrows;

    public void Schedule(int lane, double at)
    {
        lock (_lock)
        {
            // Une même note vue deux fois : on garde un seul appui.
            foreach (var p in _presses) if (p.lane == lane && Math.Abs(p.at - at) < 30) return;
            _presses.Add((at, lane));
        }
        _wake.Set();
    }

    public void Clear()
    {
        lock (_lock) _presses.Clear();
        _releaseRequested = true;
        _wake.Set();
    }

    private volatile bool _releaseRequested;

    private bool WindowAllowed()
    {
        if (Native.ForegroundIsOwnProcess()) return false;
        var f = WindowFilter;
        return string.IsNullOrWhiteSpace(f) || Native.ForegroundTitle().Contains(f, StringComparison.OrdinalIgnoreCase);
    }

    private void Down(int lane)
    {
        var (scan, ext) = KeyMap[lane];
        if (!double.IsNaN(_releaseAt[lane])) Native.SendKey(scan, ext, true); // relâcher avant de rappuyer
        Native.SendKey(scan, ext, false);
        _releaseAt[lane] = _now() + HoldMs;
    }

    private void Up(int lane)
    {
        var (scan, ext) = KeyMap[lane];
        Native.SendKey(scan, ext, true);
        _releaseAt[lane] = double.NaN;
    }

    private void ReleaseAll()
    {
        for (int i = 0; i < 4; i++) if (!double.IsNaN(_releaseAt[i])) Up(i);
    }

    private void Loop()
    {
        Native.timeBeginPeriod(1);
        try
        {
            while (!_stop)
            {
                if (_releaseRequested) { _releaseRequested = false; ReleaseAll(); }
                double next = double.PositiveInfinity;
                int lane = -1, idx = -1;
                lock (_lock)
                {
                    for (int i = 0; i < _presses.Count; i++)
                        if (_presses[i].at < next) { next = _presses[i].at; lane = _presses[i].lane; idx = i; }
                }
                for (int i = 0; i < 4; i++)
                    if (!double.IsNaN(_releaseAt[i]) && _releaseAt[i] < next) { next = _releaseAt[i]; lane = 4 + i; idx = -1; }

                double now = _now();
                double wait = next - now;
                if (wait > 2.0) { _wake.WaitOne(Math.Min(50, (int)(wait - 1.5))); continue; }
                if (wait > 0) { var sw = new SpinWait(); while (_now() < next) sw.SpinOnce(-1); }

                if (lane >= 4) { Up(lane - 4); continue; }
                if (lane < 0) continue;
                lock (_lock) { if (idx < _presses.Count && _presses[idx].at == next) _presses.RemoveAt(idx); else continue; }
                if (_now() - next > 60) { Skipped++; continue; } // bien trop tard : on n'appuie pas dans le vide
                if (!WindowAllowed()) { Skipped++; continue; }
                Down(lane);
                Pressed++;
                OnPress?.Invoke(lane, next);
            }
        }
        finally
        {
            ReleaseAll();
            Native.timeEndPeriod(1);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(500);
    }
}
