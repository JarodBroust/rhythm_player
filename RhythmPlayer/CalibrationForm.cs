using System.Drawing.Drawing2D;

namespace RhythmPlayer;

/// <summary>Capture figée de l'écran sur laquelle on trace un rectangle autour des 4 cibles.</summary>
internal sealed class CalibrationForm : Form
{
    public Bitmap Shot { get; }
    public Point Origin { get; }
    public Rectangle Selection { get; private set; } // coordonnées écran

    private Point? _start;
    private Rectangle _drag; // coordonnées fenêtre

    public CalibrationForm(Screen screen)
    {
        var b = screen.Bounds;
        Origin = b.Location;
        Shot = new Bitmap(b.Width, b.Height);
        using (var g = Graphics.FromImage(Shot)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = b;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = new Rectangle(Origin, Shot.Size);
        Activate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _start = e.Location; _drag = new Rectangle(e.Location, Size.Empty); Invalidate(); }
        else if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; Close(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_start is not { } s) return;
        _drag = Rectangle.FromLTRB(Math.Min(s.X, e.X), Math.Min(s.Y, e.Y), Math.Max(s.X, e.X), Math.Max(s.Y, e.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_start == null) return;
        _start = null;
        if (_drag.Width < 40 || _drag.Height < 10) { Invalidate(); return; }
        Selection = new Rectangle(_drag.X + Origin.X, _drag.Y + Origin.Y, _drag.Width, _drag.Height);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImageUnscaled(Shot, 0, 0);
        using (var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
        using (var region = new Region(ClientRectangle))
        {
            if (_drag.Width > 0) region.Exclude(_drag);
            g.FillRegion(dim, region);
        }
        if (_drag.Width > 0)
        {
            using var pen = new Pen(Color.Lime, 2);
            g.DrawRectangle(pen, _drag);
            using var thin = new Pen(Color.FromArgb(200, Color.Lime)) { DashStyle = DashStyle.Dash };
            for (int i = 1; i < 4; i++)
            {
                int x = _drag.X + _drag.Width * i / 4;
                g.DrawLine(thin, x, _drag.Top, x, _drag.Bottom);
            }
            int cy = _drag.Y + _drag.Height / 2;
            g.DrawLine(thin, _drag.Left, cy, _drag.Right, cy);
        }
        const string text = "Trace un rectangle qui entoure exactement les 4 cibles (← ↓ ↑ →), bord à bord.\n" +
                            "Chaque flèche doit tomber dans une case. Échap ou clic droit : annuler.";
        using var font = new Font("Segoe UI", 14, FontStyle.Bold);
        var size = g.MeasureString(text, font);
        var box = new RectangleF((Width - size.Width) / 2 - 12, 20, size.Width + 24, size.Height + 16);
        using (var bg = new SolidBrush(Color.FromArgb(220, 20, 20, 30))) g.FillRectangle(bg, box);
        g.DrawString(text, font, Brushes.White, box.X + 12, box.Y + 8);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Shot.Dispose();
        base.Dispose(disposing);
    }
}
