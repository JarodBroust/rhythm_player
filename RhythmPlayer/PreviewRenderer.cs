using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RhythmPlayer;

/// <summary>Dessine la zone lue avec les segments détectés (vert = flèche suivie, rouge = ignoré).</summary>
internal static class PreviewRenderer
{
    public static Bitmap Render(Engine.Preview pv)
    {
        var bmp = new Bitmap(pv.Width, pv.Height, PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, pv.Width, pv.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        for (int y = 0; y < pv.Height; y++)
            Marshal.Copy(pv.Pixels, y * pv.Width * 4, data.Scan0 + y * data.Stride, pv.Width * 4);
        bmp.UnlockBits(data);
        using var g = Graphics.FromImage(bmp);
        using var band = new Pen(Color.FromArgb(90, Color.White));
        using var ok = new Pen(Color.Lime, 2);
        using var bad = new Pen(Color.Red, 1);
        for (int lane = 0; lane < 4; lane++)
        {
            int x = pv.LaneX[lane];
            g.DrawLine(band, x - pv.BandHalf, 0, x - pv.BandHalf, pv.Height);
            g.DrawLine(band, x + pv.BandHalf, 0, x + pv.BandHalf, pv.Height);
            foreach (var s in pv.Segs[lane])
            {
                int y0 = pv.Downscroll ? pv.Height - 1 - s.End : s.Start;
                int y1 = pv.Downscroll ? pv.Height - 1 - s.Start : s.End;
                g.DrawRectangle(s.Matched ? ok : bad, x - pv.BandHalf - 3, y0, pv.BandHalf * 2 + 6, Math.Max(1, y1 - y0));
                int lead = pv.Downscroll ? y1 : y0;
                g.DrawLine(Pens.Yellow, x - pv.BandHalf - 8, lead, x + pv.BandHalf + 8, lead);
            }
        }
        return bmp;
    }
}
