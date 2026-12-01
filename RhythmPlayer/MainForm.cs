using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RhythmPlayer;

internal sealed class MainForm : Form
{
    private const int HotkeyId = 0x5242;
    private const uint VK_F8 = 0x77;

    private readonly Config _cfg = Config.Load();
    private readonly KeyPresser _presser;
    private Engine? _engine;

    private readonly Label _status = new() { AutoSize = false, Height = 52, Dock = DockStyle.Top, Padding = new Padding(8, 6, 8, 0), Font = new Font("Segoe UI", 11, FontStyle.Bold) };
    private readonly Button _calib = new() { Text = "1. Étalonner les cibles", Width = 290, Height = 36 };
    private readonly Button _toggle = new() { Text = "2. Démarrer (F8)", Width = 290, Height = 36 };
    private readonly ComboBox _keys = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290 };
    private readonly ComboBox _dir = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 290 };
    private readonly NumericUpDown _latency = new() { Minimum = -150, Maximum = 250, Width = 80 };
    private readonly NumericUpDown _hold = new() { Minimum = 10, Maximum = 200, Width = 80 };
    private readonly NumericUpDown _zoneLen = new() { Minimum = 1.5m, Maximum = 10, DecimalPlaces = 1, Increment = 0.5m, Width = 80 };
    private readonly TextBox _filter = new() { Width = 290, PlaceholderText = "ex. Firefox, Chrome, Teto…" };
    private readonly CheckBox _anyColor = new() { Text = "Ignorer les couleurs des couloirs", AutoSize = true };
    private readonly Label _hues = new() { AutoSize = true };
    private readonly Label _stats = new() { AutoSize = false, Width = 300, Height = 110, Font = new Font("Consolas", 9) };
    private readonly PictureBox _preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };

    public MainForm()
    {
        Text = "Rhythm Player — joue aux jeux de rythme à ta place";
        ClientSize = new Size(820, 640);
        MinimumSize = new Size(700, 560);
        Font = new Font("Segoe UI", 9.5f);

        _presser = new KeyPresser(Engine.Now);

        _keys.Items.AddRange(["Flèches  ← ↓ ↑ →", "D F J K"]);
        _keys.SelectedIndex = _cfg.Keys == "DFJK" ? 1 : 0;
        _dir.Items.AddRange(["Les notes MONTENT vers les cibles", "Les notes DESCENDENT vers les cibles"]);
        _dir.SelectedIndex = _cfg.Downscroll ? 1 : 0;
        _latency.Value = (decimal)Math.Clamp(_cfg.LatencyMs, -150, 250);
        _hold.Value = Math.Clamp(_cfg.HoldMs, 10, 200);
        _zoneLen.Value = (decimal)Math.Clamp(_cfg.ZoneLength, 1.5, 10);
        _filter.Text = _cfg.WindowFilter;
        _anyColor.Checked = _cfg.IgnoreColors;

        var left = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 330, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(10), AutoScroll = true };
        left.Controls.Add(_calib);
        left.Controls.Add(_toggle);
        left.Controls.Add(Caption("Touches envoyées"));
        left.Controls.Add(_keys);
        left.Controls.Add(Caption("Sens de défilement"));
        left.Controls.Add(_dir);
        left.Controls.Add(Row("Avance (ms)", _latency, "Plus grand = appuie plus tôt. Monte-le si le jeu dit souvent « en retard », baisse-le si tu appuies trop tôt."));
        left.Controls.Add(Row("Durée d'appui (ms)", _hold, null));
        left.Controls.Add(Row("Longueur de zone", _zoneLen, "Hauteur lue sous les cibles, en tailles de cible."));
        left.Controls.Add(Caption("Fenêtre du jeu (titre contient)"));
        left.Controls.Add(_filter);
        left.Controls.Add(_anyColor);
        left.Controls.Add(_hues);
        left.Controls.Add(_stats);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        right.Controls.Add(_preview);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 22, Text = "Aperçu de la zone lue (vert = flèche suivie)" });

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(_status);

        _calib.Click += (_, _) => Calibrate();
        _toggle.Click += (_, _) => Toggle();
        _keys.SelectedIndexChanged += (_, _) => { _cfg.Keys = _keys.SelectedIndex == 1 ? "DFJK" : "Fleches"; Apply(); };
        _dir.SelectedIndexChanged += (_, _) => { _cfg.Downscroll = _dir.SelectedIndex == 1; Apply(true); };
        _latency.ValueChanged += (_, _) => { _cfg.LatencyMs = (double)_latency.Value; Apply(); };
        _hold.ValueChanged += (_, _) => { _cfg.HoldMs = (int)_hold.Value; Apply(); };
        _zoneLen.ValueChanged += (_, _) => { _cfg.ZoneLength = (double)_zoneLen.Value; Apply(true); };
        _filter.TextChanged += (_, _) => { _cfg.WindowFilter = _filter.Text.Trim(); Apply(); };
        _anyColor.CheckedChanged += (_, _) => { _cfg.IgnoreColors = _anyColor.Checked; Apply(true); };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Apply();
        // Interface créée en pixels à 96 ppp : on l'agrandit selon la mise à l'échelle de l'écran.
        float k = DeviceDpi / 96f;
        if (k > 1.01f) Scale(new SizeF(k, k));
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 10, 0, 2) };

    private Control Row(string label, Control input, string? tip)
    {
        var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
        var l = new Label { Text = label, Width = 170, TextAlign = ContentAlignment.MiddleLeft, Height = 26 };
        p.Controls.Add(l);
        p.Controls.Add(input);
        if (tip != null) { var tt = new ToolTip(); tt.SetToolTip(l, tip); tt.SetToolTip(input, tip); }
        return p;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.RegisterHotKey(Handle, HotkeyId, 0, VK_F8);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam == HotkeyId) Toggle();
        base.WndProc(ref m);
    }

    private void Apply(bool restart = false)
    {
        _cfg.Save();
        _presser.SetKeys(_cfg.Keys);
        _presser.HoldMs = _cfg.HoldMs;
        _presser.WindowFilter = _cfg.WindowFilter;
        _hues.Text = _cfg.IgnoreColors || _cfg.LaneHues.All(h => h < 0)
            ? "Couleurs : toute couleur vive"
            : "Couleurs des couloirs : " + string.Join("  ", _cfg.LaneHues.Select(h => h < 0 ? "?" : $"{h:0}°"));
        if (restart && _engine?.Running == true) { StopEngine(); StartEngine(); }
        UpdateStatus();
    }

    private void Calibrate()
    {
        bool wasRunning = _engine?.Running == true;
        StopEngine();
        var screen = Screen.FromPoint(Cursor.Position);
        Hide();
        Thread.Sleep(250); // laisser la fenêtre disparaître avant la capture
        using (var f = new CalibrationForm(screen))
        {
            if (f.ShowDialog() == DialogResult.OK)
            {
                var r = f.Selection;
                _cfg.RectX = r.X; _cfg.RectY = r.Y; _cfg.RectW = r.Width; _cfg.RectH = r.Height;
                _cfg.LaneHues = Engine.LearnHues(f.Shot, r, f.Origin);
            }
        }
        Show();
        Activate();
        Apply();
        if (wasRunning) StartEngine();
    }

    private void Toggle()
    {
        if (_engine?.Running == true) StopEngine(); else StartEngine();
    }

    private void StartEngine()
    {
        try
        {
            _engine?.Dispose();
            _engine = new Engine(_cfg.Clone(), _presser);
            _engine.Start();
            _presser.Pressed = _presser.Skipped = 0;
        }
        catch (Exception ex)
        {
            _engine = null;
            MessageBox.Show(this, ex.Message, "Rhythm Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        UpdateStatus();
    }

    private void StopEngine()
    {
        _engine?.Stop();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        bool on = _engine?.Running == true;
        _toggle.Text = on ? "Arrêter (F8)" : "2. Démarrer (F8)";
        if (!_cfg.IsCalibrated) { _status.Text = "Ouvre le jeu, mets-le en pause sur l'écran des cibles, puis clique « Étalonner »."; _status.BackColor = Color.FromArgb(255, 240, 200); }
        else if (on) { _status.Text = "EN JEU — le bot appuie à ta place. F8 pour arrêter."; _status.BackColor = Color.FromArgb(200, 255, 200); }
        else { _status.Text = $"Prêt. Cibles : {_cfg.RectW}×{_cfg.RectH} px à ({_cfg.RectX}, {_cfg.RectY}). Lance la chanson puis F8."; _status.BackColor = Color.FromArgb(225, 235, 255); }
    }

    private void Tick()
    {
        var e = _engine;
        if (e != null && !e.Running && e.Error != null)
        {
            var err = e.Error;
            _engine = null;
            UpdateStatus();
            MessageBox.Show(this, err, "Rhythm Player", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (e == null || !e.Running) { _stats.Text = ""; return; }
        var hl = e.HalfLen;
        _stats.Text =
            $"Images/s   : {e.Fps:0}\n" +
            $"Vitesse    : {(double.IsNaN(e.Speed) ? "mesure…" : (e.Speed * 1000).ToString("0") + " px/s")}\n" +
            $"Notes vues : {e.Notes}\n" +
            $"Appuis     : {_presser.Pressed}  (ignorés {_presser.Skipped})\n" +
            $"Rejetées   : {e.Dropped}\n" +
            $"½ flèche   : {hl[0]:0} {hl[1]:0} {hl[2]:0} {hl[3]:0} px";
        var pv = e.TakePreview();
        if (pv != null) DrawPreview(pv);
    }

    private void DrawPreview(Engine.Preview pv)
    {
        var bmp = PreviewRenderer.Render(pv);
        var old = _preview.Image;
        _preview.Image = bmp;
        old?.Dispose();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Native.UnregisterHotKey(Handle, HotkeyId);
        _timer.Stop();
        _engine?.Dispose();
        _presser.Dispose();
        _cfg.Save();
        base.OnFormClosing(e);
    }
}
