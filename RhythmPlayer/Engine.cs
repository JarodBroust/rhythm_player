using System.Diagnostics;

namespace RhythmPlayer;

/// <summary>
/// Cœur du bot. Capture en boucle une bande d'écran sous les cibles, repère dans chaque couloir le bord avant
/// de chaque flèche (couleur vive du couloir), suit chaque flèche d'une image à l'autre pour connaître sa vitesse,
/// puis calcule l'instant où son centre passera sur le centre de la cible et y programme l'appui de touche.
/// </summary>
internal sealed unsafe class Engine : IDisposable
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static double Now() => Clock.ElapsedTicks * 1000.0 / Stopwatch.Frequency;

    private sealed class Track
    {
        public int Id, Count, Missed;
        public double Lead, LastT, FirstLead, FirstT;
        public double HitAt = double.NaN;
        public readonly List<(double t, double lead)> Samples = [];
    }

    public readonly record struct Seg(int Start, int End, bool Matched);

    /// <summary>Instantané pour l'aperçu de l'interface.</summary>
    public sealed class Preview
    {
        public int Width, Height, ZoneStart, BandHalf;
        public bool Downscroll;
        public byte[] Pixels = [];
        public int[] LaneX = new int[4];
        public List<Seg>[] Segs = [[], [], [], []];
    }

    private readonly Config _cfg;
    private readonly KeyPresser _presser;
    private Thread? _thread;
    private volatile bool _running;

    // Géométrie (pixels écran)
    private byte[]? _bg;
    private int _size, _targetY, _bw, _zs, _n, _x0, _yTop, _w;
    private readonly int[] _laneX = new int[4];
    private bool _down;

    // Suivi
    private readonly List<Track>[] _tracks = [[], [], [], []];
    private readonly List<(double lead, double until)>[] _static = [[], [], [], []]; // décors immobiles à ignorer
    private int _nextId;
    private readonly List<double> _speeds = [];
    private readonly List<int>[] _lens = [[], [], [], []];
    private readonly double[] _halfLen = new double[4];
    private double _speed = double.NaN; // px/ms vers la cible

    // Statistiques publiques
    public volatile int Notes, Dropped;
    public readonly int[] LaneNotes = new int[4], LaneTracks = new int[4], DropStill = new int[4], DropLost = new int[4], DropShort = new int[4];
    public double Fps { get; private set; }
    public double Speed => _speed;
    public double[] HalfLen => _halfLen;
    public bool Running => _running;
    public string? Error { get; private set; }

    // Aperçu
    private volatile bool _previewWanted;
    private Preview? _preview;
    private readonly object _previewLock = new();

    public Engine(Config cfg, KeyPresser presser)
    {
        _cfg = cfg;
        if (cfg.IgnoreColors) cfg.LaneHues = [-1, -1, -1, -1];
        _presser = presser;
    }

    public void Start()
    {
        if (_running) return;
        if (!_cfg.IsCalibrated) throw new InvalidOperationException("Étalonne d'abord les cibles.");
        Setup();
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Capture" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(1000);
        _thread = null;
        _presser.Clear();
    }

    private void Setup()
    {
        _size = _cfg.RectH;
        _targetY = _cfg.RectY + _cfg.RectH / 2;
        _down = _cfg.Downscroll;
        for (int i = 0; i < 4; i++) _laneX[i] = _cfg.RectX + (int)Math.Round(_cfg.RectW * (2 * i + 1) / 8.0);
        _bw = Math.Max(3, (int)Math.Round(_cfg.RectW / 4.0 * 0.30));
        _zs = (int)Math.Round(_cfg.ZoneStart * _size);
        int ze = _zs + (int)Math.Round(_cfg.ZoneLength * _size);
        var vs = SystemInformation.VirtualScreen;
        int yBot;
        if (!_down) { _yTop = _targetY + _zs; yBot = Math.Min(_targetY + ze, vs.Bottom); }
        else { yBot = _targetY - _zs + 1; _yTop = Math.Max(_targetY - ze, vs.Top); }
        _n = yBot - _yTop;
        if (_n < _size) throw new InvalidOperationException("La zone de lecture sort de l'écran : agrandis la fenêtre du jeu ou réduis « Longueur de zone ».");
        _x0 = _cfg.RectX;
        _w = _cfg.RectW;
        for (int i = 0; i < 4; i++)
        {
            _tracks[i].Clear();
            _static[i].Clear();
            _lens[i].Clear();
            _halfLen[i] = 0.30 * _size;
        }
        _speeds.Clear();
        _speed = double.NaN;
        Notes = Dropped = 0;
    }

    private int RowOf(int i) => _down ? _n - 1 - i : i;

    public Preview? TakePreview()
    {
        _previewWanted = true;
        lock (_previewLock) { var p = _preview; _preview = null; return p; }
    }

    private void Loop()
    {
        Native.timeBeginPeriod(1);
        var fill = new int[_n];
        var hue = new int[_n];
        var segs = new List<(int s, int e, int fillSum, int hueSum)>();
        int frames = 0;
        double fpsT = Now();
        try
        {
            using var grab = new ScreenGrabber(_w, _n);
            var ranges = new (int, int)[4];
            for (int i = 0; i < 4; i++) ranges[i] = (Math.Max(0, _laneX[i] - _x0 - _bw), Math.Min(_w - 1, _laneX[i] - _x0 + _bw));
            var background = new Background(_w, _n, ranges);
            while (_running)
            {
                double t0 = Now();
                byte* bits = grab.Grab(_x0, _yTop);
                double t = (t0 + Now()) / 2;
                background.Offer(bits, t);
                _bg = background.Model;
                bool wantPreview = _previewWanted;
                Preview? pv = null;
                if (wantPreview)
                {
                    pv = new Preview { Width = _w, Height = _n, ZoneStart = _zs, BandHalf = _bw, Downscroll = _down, Pixels = new byte[_w * _n * 4] };
                    new Span<byte>(bits, _w * _n * 4).CopyTo(pv.Pixels);
                    for (int i = 0; i < 4; i++) pv.LaneX[i] = _laneX[i] - _x0;
                }

                for (int lane = 0; lane < 4; lane++)
                {
                    _curHalf = _halfLen[lane];
                    Classify(bits, lane, fill, hue);
                    FindSegments(fill, hue, segs);
                    var matched = Update(lane, segs, t);
                    if (pv != null)
                        for (int k = 0; k < segs.Count; k++) pv.Segs[lane].Add(new Seg(segs[k].s, segs[k].e, matched[k]));
                }

                if (pv != null)
                {
                    lock (_previewLock) _preview = pv;
                    _previewWanted = false;
                }

                frames++;
                double now = Now();
                if (now - fpsT >= 1000) { Fps = frames * 1000 / (now - fpsT); frames = 0; fpsT = now; }
                if (now - t0 < 1.5) Thread.Sleep(1);
            }
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _running = false;
        }
        finally
        {
            Native.timeEndPeriod(1);
        }
    }

    // ---- Couleur ----

    /// <summary>0 = fond, 1 = reflet blanc, 2 = couleur du couloir.</summary>
    private int PixelKind(byte b, byte g, byte r, double laneHue)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max < 110) return 0;
        double s = (max - min) / (double)max;
        if (s < 0.25) return max > 215 ? 1 : 0;
        if (s < 0.4) return 0;
        if (laneHue < 0) return 2;
        double h = Hue(r, g, b, max, min);
        double d = Math.Abs(h - laneHue);
        if (d > 180) d = 360 - d;
        return d <= _cfg.HueTolerance ? 2 : 0;
    }

    public static double Hue(int r, int g, int b, int max, int min)
    {
        double c = max - min;
        if (c == 0) return 0;
        double h = max == r ? (g - b) / c : max == g ? 2 + (b - r) / c : 4 + (r - g) / c;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    // Type de chaque pixel de la bande du couloir : 0 fond, 1 reflet blanc, 2 couleur du couloir, 3 sombre (contour).
    private byte[] _kind = [];
    private int _cols;

    private void Classify(byte* bits, int lane, int[] fill, int[] hue)
    {
        double laneHue = _cfg.LaneHues.Length > lane ? _cfg.LaneHues[lane] : -1;
        int cx = _laneX[lane] - _x0;
        int c0 = Math.Max(0, cx - _bw), c1 = Math.Min(_w - 1, cx + _bw);
        _cols = c1 - c0 + 1;
        var bg = _bg;
        if (_kind.Length != _n * _cols) _kind = new byte[_n * _cols];
        for (int i = 0; i < _n; i++)
        {
            byte* row = bits + RowOf(i) * _w * 4;
            int f = 0, h = 0, o = i * _cols;
            for (int x = c0; x <= c1; x++)
            {
                byte* p = row + x * 4;
                int k = PixelKind(p[0], p[1], p[2], laneHue);
                if (k == 0 && Math.Max(p[0], Math.Max(p[1], p[2])) < 85) k = 3;
                if (bg != null)
                {
                    // Pareil que le décor habituel : ce n'est pas une flèche.
                    int ob = (RowOf(i) * _w + x) * 4;
                    if (Math.Abs(p[0] - bg[ob]) + Math.Abs(p[1] - bg[ob + 1]) + Math.Abs(p[2] - bg[ob + 2]) < 45) k = 0;
                }
                _kind[o + x - c0] = (byte)k;
                if (k == 1 || k == 2) f++;
                if (k == 2) h++;
            }
            fill[i] = f * 5 >= _cols * 2 ? f : 0; // au moins 40 % de la bande
            hue[i] = h;
        }
    }

    private int[] _onset = [], _offset = [];

    /// <summary>
    /// Repère les flèches par leurs bords. Avant (côté cible) : contour sombre puis couleur du couloir. Arrière :
    /// couleur du couloir puis contour sombre. Un décor coloré (faisceaux, écran géant) n'a pas ce motif, même s'il a
    /// la même couleur que les flèches. Résultat : (bord avant, bord arrière, 1 si l'arrière est mesuré, 0).
    /// Un bord avant à 0 veut dire « coupé par le début de la zone ».
    /// </summary>
    private void FindSegments(int[] fill, int[] hue, List<(int s, int e, int fillSum, int hueSum)> segs)
    {
        segs.Clear();
        if (_onset.Length != _n) { _onset = new int[_n]; _offset = new int[_n]; }
        Array.Clear(_onset);
        Array.Clear(_offset);
        int edge = Math.Max(3, (int)Math.Round(0.08 * _size));
        int minRun = Math.Max(3, (int)Math.Round(0.1 * _size)); // un halo est plus fin qu'une flèche
        bool bgReady = _bg != null;
        for (int c = 0; c < _cols; c++)
        {
            int lastDark = int.MinValue / 2, pendingEnd = -1, runStart = -1;
            bool runOnset = false;
            for (int i = 0; i <= _n; i++)
            {
                int k = i < _n ? _kind[i * _cols + c] : 0;
                bool isFill = k == 1 || k == 2;
                if (k == 3)
                {
                    lastDark = i;
                    if (pendingEnd >= 0 && i - pendingEnd <= edge) { _offset[pendingEnd]++; pendingEnd = -1; }
                }
                if (isFill && runStart < 0) { runStart = i; runOnset = k == 2 && (i - lastDark <= edge || (bgReady && i > 0)); }
                else if (!isFill && runStart >= 0)
                {
                    if (i - runStart >= minRun)
                    {
                        if (runOnset) _onset[runStart]++;
                        pendingEnd = i - 1;
                        if (k == 3 || bgReady) { _offset[pendingEnd]++; pendingEnd = -1; }
                    }
                    runStart = -1;
                }
                if (pendingEnd >= 0 && i - pendingEnd > edge) pendingEnd = -1;
            }
        }
        int win = Math.Max(3, (int)Math.Round(0.25 * _size));
        int thr = Math.Max(2, (int)Math.Round(0.25 * _cols));
        int skip = Math.Max(win, (int)Math.Round(0.5 * _size));
        int i0 = 0;
        var leads = new List<int>();
        while (i0 < _n)
        {
            if (_onset[i0] == 0) { i0++; continue; }
            int sum = 0;
            for (int j = i0; j < Math.Min(_n, i0 + win); j++) sum += _onset[j];
            if (sum < thr) { i0++; continue; }
            // Bord avant = là où une bonne part des colonnes a déjà basculé (pas un pixel isolé du décor).
            int lead = i0, acc = 0;
            for (int j = i0; j < Math.Min(_n, i0 + win); j++) { acc += _onset[j]; if (acc * 2 >= thr) { lead = j; break; } }
            leads.Add(lead);
            i0 = lead + skip;
        }
        for (int q = 0; q < leads.Count; q++)
        {
            int lead = leads[q];
            int next = q + 1 < leads.Count ? leads[q + 1] : int.MaxValue;
            int lo = lead + (int)(0.3 * _size), hi = Math.Min(_n - 1, lead + (int)(1.1 * _size));
            int trail = -1;
            if (next > lead + (int)(1.2 * _size) && hi < _n - 1)
            {
                for (int r = hi; r >= lo; r--)
                {
                    if (_offset[r] == 0) continue;
                    int sum = 0;
                    for (int j = r; j > Math.Max(lead, r - win); j--) sum += _offset[j];
                    if (sum < thr) continue;
                    int acc = 0;
                    for (int j = r; j > Math.Max(lead, r - win); j--) { acc += _offset[j]; if (acc * 2 >= thr) { trail = j; break; } }
                    break;
                }
            }
            bool clipped = lead < edge;
            int e = trail >= 0 ? trail : Math.Min(_n - 1, lead + (int)Math.Round(2 * _curHalf));
            segs.Add((clipped ? 0 : lead, e, trail >= 0 ? 1 : 0, 0));
        }
    }

    private double _curHalf;

    // ---- Suivi des flèches ----

    private readonly List<bool> _matched = [];

    private List<bool> Update(int lane, List<(int s, int e, int fillSum, int hueSum)> segs, double t)
    {
        var tracks = _tracks[lane];
        _matched.Clear();
        for (int k = 0; k < segs.Count; k++) _matched.Add(false);
        bool haveSpeed = !double.IsNaN(_speed);

        // Associer chaque flèche suivie au segment le plus proche de sa position prévue.
        tracks.Sort((a, b) => a.Lead.CompareTo(b.Lead));
        foreach (var tr in tracks)
        {
            double pred = haveSpeed ? tr.Lead - _speed * (t - tr.LastT) : tr.Lead;
            double tol = haveSpeed ? Math.Max(4, 0.15 * _size) : 0.35 * _size;
            int best = -1;
            double bestD = double.MaxValue;
            for (int k = 0; k < segs.Count; k++)
            {
                if (_matched[k] || segs[k].s == 0) continue; // bord avant coupé par le début de zone : inutilisable
                double lead = _zs + segs[k].s;
                if (!haveSpeed && lead > tr.Lead + 2) continue;
                double d = Math.Abs(lead - pred);
                if (d <= tol && d < bestD) { bestD = d; best = k; }
            }
            if (best < 0) { tr.Missed++; continue; }
            _matched[best] = true;
            tr.Missed = 0;
            double newLead = _zs + segs[best].s;
            tr.Count++;
            if (tr.Samples.Count == 0 || newLead != tr.Lead)
            {
                tr.Lead = newLead;
                tr.LastT = t;
                tr.Samples.Add((t, newLead));
                if (tr.Samples.Count > 80) tr.Samples.RemoveAt(0);
            }
            // Longueur d'une flèche entière (ni coupée en début ni en fin de zone).
            if (tr.Count >= 3 && segs[best].fillSum == 1)
            {
                var l = _lens[lane];
                l.Add(segs[best].e - segs[best].s + 1);
                if (l.Count > 61) l.RemoveAt(0);
                if (l.Count >= 5) _halfLen[lane] = Median(l) / 2.0;
            }
            Predict(lane, tr);
        }

        // Ce qui ne bouge pas (ou pas assez vite) n'est pas une flèche : on l'oublie et on ignore cet endroit un moment.
        var still = _static[lane];
        still.RemoveAll(x => x.until < t);
        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            var tr = tracks[i];
            double age = t - tr.FirstT;
            if (age < 220) continue;
            double need = haveSpeed ? 0.5 * _speed * age : 3;
            if (tr.FirstLead - tr.Lead >= need) continue;
            still.Add((tr.Lead, t + 1500));
            tracks.RemoveAt(i);
            Dropped++;
            DropStill[lane]++;
        }

        // Nouvelles flèches : seulement dans la partie lointaine de la zone (elles arrivent toujours de là).
        for (int k = 0; k < segs.Count; k++)
        {
            if (_matched[k] || segs[k].s == 0) continue;
            if (segs[k].s < 0.4 * _n) continue;
            double l0 = _zs + segs[k].s;
            bool isStill = false;
            foreach (var x in still) if (Math.Abs(x.lead - l0) <= 3) { isStill = true; break; }
            if (isStill) continue;
            LaneTracks[lane]++;
            var tr = new Track { Id = ++_nextId, Lead = l0, LastT = t, FirstLead = l0, FirstT = t, Count = 1 };
            tr.Samples.Add((t, tr.Lead));
            tracks.Add(tr);
            _matched[k] = true;
        }

        // Flèches sorties de la zone par le haut : on programme l'appui. Les autres disparues sont abandonnées.
        for (int i = tracks.Count - 1; i >= 0; i--)
        {
            var tr = tracks[i];
            if (tr.Missed == 0) continue;
            double pred = !double.IsNaN(_speed) ? tr.Lead - _speed * (t - tr.LastT) : tr.Lead;
            bool exited = pred < _zs + 0.3 * _size || tr.Lead < _zs + 0.3 * _size;
            if (exited)
            {
                FinishSpeed(tr);
                Predict(lane, tr);
                if (tr.Count >= 4 && !double.IsNaN(tr.HitAt))
                {
                    _presser.Schedule(lane, tr.HitAt);
                    Notes++;
                    LaneNotes[lane]++;
                }
                else { Dropped++; DropShort[lane]++; }
                tracks.RemoveAt(i);
            }
            else if (tr.Missed > 6)
            {
                Dropped++;
                DropLost[lane]++;
                tracks.RemoveAt(i);
            }
        }
        return _matched;
    }

    /// <summary>Pente (px/ms, positive vers la cible) par moindres carrés sur les mesures de la flèche.</summary>
    private static double OwnSpeed(Track tr)
    {
        var s = tr.Samples;
        if (s.Count < 6 || s[^1].t - s[0].t < 150) return double.NaN;
        double mt = 0, ml = 0;
        foreach (var (t, l) in s) { mt += t; ml += l; }
        mt /= s.Count; ml /= s.Count;
        double num = 0, den = 0;
        foreach (var (t, l) in s) { num += (t - mt) * (l - ml); den += (t - mt) * (t - mt); }
        if (den <= 0) return double.NaN;
        double v = -num / den;
        return v > 0 ? v : double.NaN;
    }

    private void FinishSpeed(Track tr)
    {
        double v = OwnSpeed(tr);
        if (double.IsNaN(v)) return;
        _speeds.Add(v);
        if (_speeds.Count > 25) _speeds.RemoveAt(0);
        // Changement de chanson ou de vitesse : on oublie les anciennes mesures.
        if (!double.IsNaN(_speed) && Math.Abs(v - _speed) > 0.25 * _speed && _speeds.Count >= 3)
        {
            int n = _speeds.Count;
            bool allNew = Math.Abs(_speeds[n - 2] - v) < 0.1 * v && Math.Abs(_speeds[n - 3] - v) < 0.1 * v;
            if (allNew) _speeds.RemoveRange(0, n - 3);
        }
        _speed = Median(_speeds);
    }

    private void Predict(int lane, Track tr)
    {
        double v = !double.IsNaN(_speed) ? _speed : OwnSpeed(tr);
        if (double.IsNaN(v) || tr.Samples.Count < 3) return;
        // Position lissée avec la vitesse connue, sur les 300 dernières ms.
        double last = tr.Samples[^1].t, a = 0;
        int n = 0;
        foreach (var (t, l) in tr.Samples)
        {
            if (last - t > 300) continue;
            a += l + v * t;
            n++;
        }
        a /= n;
        // centre de la flèche = bord avant + demi-longueur ; il touche la cible quand il vaut 0.
        tr.HitAt = (a + _halfLen[lane]) / v - _cfg.LatencyMs;
    }

    private static double Median(List<double> l)
    {
        var c = l.ToArray();
        Array.Sort(c);
        return c.Length % 2 == 1 ? c[c.Length / 2] : (c[c.Length / 2 - 1] + c[c.Length / 2]) / 2;
    }

    private static double Median(List<int> l)
    {
        var c = l.ToArray();
        Array.Sort(c);
        return c.Length % 2 == 1 ? c[c.Length / 2] : (c[c.Length / 2 - 1] + c[c.Length / 2]) / 2.0;
    }

    // ---- Étalonnage des couleurs ----

    /// <summary>Teinte du contour lumineux de chaque cible (pic de l'histogramme des pixels vifs), ou -1.</summary>
    public static double[] LearnHues(Bitmap shot, Rectangle targets, Point shotOrigin)
    {
        var hues = new double[4];
        for (int lane = 0; lane < 4; lane++)
        {
            int cx = targets.X + (int)Math.Round(targets.Width * (2 * lane + 1) / 8.0) - shotOrigin.X;
            int cy = targets.Y + targets.Height / 2 - shotOrigin.Y;
            int half = Math.Max(4, Math.Min(targets.Width / 8, targets.Height / 2));
            var bins = new double[36];
            var px = new List<double>();
            int total = 0;
            for (int y = cy - half; y <= cy + half; y++)
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x < 0 || y < 0 || x >= shot.Width || y >= shot.Height) continue;
                    total++;
                    var c = shot.GetPixel(x, y);
                    int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                    double sat = max == 0 ? 0 : (max - min) / (double)max;
                    if (max < 170 || sat < 0.55) continue;
                    double h = Hue(c.R, c.G, c.B, max, min);
                    bins[(int)(h / 10) % 36] += sat * max;
                    px.Add(h);
                }
            int peak = 0;
            double bestW = -1;
            for (int k = 0; k < 36; k++)
            {
                double w = bins[(k + 35) % 36] + bins[k] + bins[(k + 1) % 36];
                if (w > bestW) { bestW = w; peak = k; }
            }
            double center = peak * 10 + 5, sx = 0, sy = 0;
            int n = 0;
            foreach (var h in px)
            {
                double d = Math.Abs(h - center);
                if (d > 180) d = 360 - d;
                if (d > 20) continue;
                sx += Math.Cos(h * Math.PI / 180);
                sy += Math.Sin(h * Math.PI / 180);
                n++;
            }
            if (n < Math.Max(8, total * 0.01)) { hues[lane] = -1; continue; }
            double deg = Math.Atan2(sy, sx) * 180 / Math.PI;
            hues[lane] = Math.Round(deg < 0 ? deg + 360 : deg, 1);
        }
        return hues;
    }

    public void Dispose() => Stop();
}
