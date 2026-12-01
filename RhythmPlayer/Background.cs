namespace RhythmPlayer;

/// <summary>
/// Modèle du décor : médiane, pixel par pixel, de photos de la zone prises toutes les 200 ms sur ~3 s.
/// Les flèches passent vite et ne restent jamais assez longtemps au même endroit pour entrer dans la médiane ;
/// le décor (même de la couleur d'une flèche) y entre. Calculé en arrière-plan pour ne pas ralentir la capture.
/// </summary>
internal sealed class Background
{
    private const int K = 15;
    private const double Every = 200;
    private readonly int _w, _h;
    private readonly (int c0, int c1)[] _ranges;
    private readonly byte[][] _snaps = new byte[K][];
    private int _count, _idx;
    private double _next;
    private volatile bool _busy;

    /// <summary>Décor actuel (BGRA, même format que la capture), ou null tant qu'il n'est pas prêt.</summary>
    public volatile byte[]? Model;

    public Background(int w, int h, (int c0, int c1)[] ranges)
    {
        _w = w;
        _h = h;
        _ranges = ranges;
    }

    public unsafe void Offer(byte* frame, double t)
    {
        if (t < _next) return;
        _next = t + Every;
        var snap = _snaps[_idx] ??= new byte[_w * _h * 4];
        new Span<byte>(frame, snap.Length).CopyTo(snap);
        _idx = (_idx + 1) % K;
        _count = Math.Min(K, _count + 1);
        if (_count >= 5 && !_busy)
        {
            _busy = true;
            var snaps = _snaps.Take(_count).Select(s => (byte[])s.Clone()).ToArray();
            Task.Run(() =>
            {
                try { Model = Compute(snaps); }
                finally { _busy = false; }
            });
        }
    }

    private byte[] Compute(byte[][] snaps)
    {
        var bg = new byte[_w * _h * 4];
        int n = snaps.Length;
        var v = new byte[n];
        foreach (var (c0, c1) in _ranges)
            for (int y = 0; y < _h; y++)
                for (int x = c0; x <= c1; x++)
                {
                    int o = (y * _w + x) * 4;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        for (int k = 0; k < n; k++) v[k] = snaps[k][o + ch];
                        // tri par insertion (n ≤ 15)
                        for (int a = 1; a < n; a++)
                        {
                            byte key = v[a];
                            int b = a - 1;
                            while (b >= 0 && v[b] > key) { v[b + 1] = v[b]; b--; }
                            v[b + 1] = key;
                        }
                        bg[o + ch] = v[n / 2];
                    }
                }
        return bg;
    }
}
