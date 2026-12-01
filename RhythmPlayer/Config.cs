using System.Text.Json;

namespace RhythmPlayer;

/// <summary>Réglages, enregistrés dans %APPDATA%\RhythmPlayer\settings.json.</summary>
public sealed class Config
{
    /// <summary>Rectangle (pixels physiques de l'écran) qui entoure les 4 cibles.</summary>
    public int RectX { get; set; }
    public int RectY { get; set; }
    public int RectW { get; set; }
    public int RectH { get; set; }

    /// <summary>false : les notes montent vers des cibles en haut (concert de Teto). true : elles descendent.</summary>
    public bool Downscroll { get; set; }

    /// <summary>"Fleches" (← ↓ ↑ →) ou "DFJK".</summary>
    public string Keys { get; set; } = "Fleches";

    /// <summary>Avance (ms) donnée à chaque appui pour compenser le retard de l'affichage. Négatif = plus tard.</summary>
    public double LatencyMs { get; set; } = 14;

    /// <summary>Durée d'appui de chaque touche (ms).</summary>
    public int HoldMs { get; set; } = 35;

    /// <summary>Début de la zone de lecture, en tailles de cible depuis le centre des cibles.</summary>
    public double ZoneStart { get; set; } = 1.1;

    /// <summary>Longueur de la zone de lecture, en tailles de cible.</summary>
    public double ZoneLength { get; set; } = 4.5;

    /// <summary>Teinte de chaque couloir (0-360), apprise à l'étalonnage ; -1 = toute couleur vive.</summary>
    public double[] LaneHues { get; set; } = [-1, -1, -1, -1];

    public double HueTolerance { get; set; } = 32;

    /// <summary>true : accepte toute couleur vive au lieu de la couleur apprise de chaque couloir.</summary>
    public bool IgnoreColors { get; set; }

    /// <summary>N'appuie que si le titre de la fenêtre active contient ce texte (vide = toute fenêtre sauf ce programme).</summary>
    public string WindowFilter { get; set; } = "";

    public bool IsCalibrated => RectW > 20 && RectH > 10;

    private static string PathOf()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RhythmPlayer");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "settings.json");
    }

    public static Config Load()
    {
        try
        {
            var p = PathOf();
            if (File.Exists(p)) return JsonSerializer.Deserialize<Config>(File.ReadAllText(p)) ?? new Config();
        }
        catch { }
        return new Config();
    }

    public void Save()
    {
        try { File.WriteAllText(PathOf(), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }

    public Config Clone() => JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(this))!;
}
