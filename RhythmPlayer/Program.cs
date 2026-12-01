using System.Globalization;
using System.Text;

namespace RhythmPlayer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--headless")) return Headless(args);
        Application.Run(new MainForm());
        return 0;
    }

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>
    /// Mode test sans interface :
    /// --headless --rect x,y,w,h --seconds 40 [--latency 25] [--filter titre] [--log fichier] [--snap image.png] [--any-color]
    /// </summary>
    private static int Headless(string[] args)
    {
        var inv = CultureInfo.InvariantCulture;
        var cfg = new Config();
        var r = (Arg(args, "--rect") ?? "").Split(',').Select(s => int.Parse(s, inv)).ToArray();
        cfg.RectX = r[0]; cfg.RectY = r[1]; cfg.RectW = r[2]; cfg.RectH = r[3];
        if (Arg(args, "--latency") is { } lat) cfg.LatencyMs = double.Parse(lat, inv);
        if (Arg(args, "--keys") is { } keys) cfg.Keys = keys;
        cfg.WindowFilter = Arg(args, "--filter") ?? "";
        cfg.Downscroll = args.Contains("--down");
        double seconds = double.Parse(Arg(args, "--seconds") ?? "30", inv);
        var log = new StringBuilder();

        // Apprendre les couleurs des couloirs sur l'écran actuel.
        var rect = new Rectangle(cfg.RectX, cfg.RectY, cfg.RectW, cfg.RectH);
        var area = Rectangle.Inflate(rect, 10, 10);
        area.Height += (int)((cfg.ZoneStart + cfg.ZoneLength) * cfg.RectH);
        using (var shot = new Bitmap(area.Width, area.Height))
        {
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            if (!args.Contains("--any-color")) cfg.LaneHues = Engine.LearnHues(shot, rect, area.Location);
            if (Arg(args, "--snap") is { } snap) shot.Save(snap);
        }
        log.AppendLine("hues " + string.Join(" ", cfg.LaneHues.Select(h => h.ToString("0.0", inv))));

        using var presser = new KeyPresser(Engine.Now);
        presser.SetKeys(cfg.Keys);
        presser.HoldMs = cfg.HoldMs;
        presser.WindowFilter = cfg.WindowFilter;
        var presses = new List<string>();
        presser.OnPress += (lane, at) => { lock (presses) presses.Add($"{lane} {at.ToString("0.0", inv)}"); };

        using var engine = new Engine(cfg, presser);
        engine.Start();
        double end = Engine.Now() + seconds * 1000;
        var dump = Arg(args, "--dump");
        int dumps = 0;
        double nextLog = Engine.Now() + 1000;
        while (Engine.Now() < end && engine.Running)
        {
            Thread.Sleep(dump != null ? 150 : 1000);
            if (dump != null && dumps < 120 && engine.TakePreview() is { } pv)
                using (var bmp = PreviewRenderer.Render(pv)) bmp.Save(Path.Combine(dump, $"f{dumps++:000}.png"));
            if (Engine.Now() < nextLog) continue;
            nextLog += 1000;
            log.AppendLine($"t={Engine.Now() / 1000:0.0} fps={engine.Fps:0} v={engine.Speed * 1000:0.0}px/s notes={engine.Notes} pressed={presser.Pressed} skipped={presser.Skipped} dropped={engine.Dropped} half={string.Join(",", engine.HalfLen.Select(h => h.ToString("0.0", inv)))} lanes={string.Join(",", engine.LaneNotes)} tracks={string.Join(",", engine.LaneTracks)} still={string.Join(",", engine.DropStill)} lost={string.Join(",", engine.DropLost)} short={string.Join(",", engine.DropShort)}");
        }
        engine.Stop();
        if (engine.Error != null) log.AppendLine("ERREUR " + engine.Error);
        lock (presses) log.AppendLine("presses " + presses.Count);
        var path = Arg(args, "--log") ?? "rhythm-headless.log";
        File.WriteAllText(path, log.ToString());
        return 0;
    }
}
