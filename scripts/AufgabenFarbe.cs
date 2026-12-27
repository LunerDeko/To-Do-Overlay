using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Kanalpunkte-Belohnung: Zuschauer wünscht sich seine Namensfarbe
public class CPHInline
{
    private static readonly string Farbpfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "farben.ini");

    // Farbnamen, die man statt eines Hex-Codes schreiben kann
    private static readonly Dictionary<string, string> Farbnamen =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "rot", "#c0142c" }, { "red", "#c0142c" },
            { "dunkelrot", "#8c252a" },
            { "blau", "#1f4e8c" }, { "blue", "#1f4e8c" },
            { "hellblau", "#3b9ae0" },
            { "türkis", "#007c89" }, { "tuerkis", "#007c89" }, { "turquoise", "#007c89" },
            { "grün", "#1f7a3f" }, { "gruen", "#1f7a3f" }, { "green", "#1f7a3f" },
            { "gelb", "#f5d000" }, { "yellow", "#f5d000" },
            { "orange", "#e8720c" },
            { "pink", "#d6246e" },
            { "rosa", "#f48fb1" },
            { "lila", "#6b2a86" }, { "violett", "#6b2a86" }, { "purple", "#6b2a86" },
            { "braun", "#6d4020" }, { "brown", "#6d4020" },
            { "schwarz", "#111111" }, { "black", "#111111" },
            { "weiß", "#ffffff" }, { "weiss", "#ffffff" }, { "white", "#ffffff" },
            { "grau", "#6b6b6b" }, { "gray", "#6b6b6b" }
        };

    public bool Execute()
    {
        CPH.TryGetArg("user", out string userName);
        CPH.TryGetArg("rawInput", out string eingabe);
        CPH.TryGetArg("rewardId", out string rewardId);
        CPH.TryGetArg("redemptionId", out string redemptionId);

        if (string.IsNullOrEmpty(userName)) return false;

        string farbe = Erkennen((eingabe ?? "").Trim());
        if (farbe == null)
        {
            Zurueckgeben(rewardId, redemptionId);
            CPH.SendMessage($"@{userName} Diese Farbe kenne ich nicht. Schreib z. B. blau, pink oder einen Hex-Code wie #ff8800.");
            return true;
        }

        try
        {
            lock (string.Intern("TodoAufgabenSperre"))
            {
                Speichern(userName, farbe);
            }
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Farbe speichern fehlgeschlagen: " + ex.Message);
            Zurueckgeben(rewardId, redemptionId);
            CPH.SendMessage($"@{userName} Deine Farbe konnte nicht gespeichert werden.");
            return false;
        }

        if (!string.IsNullOrEmpty(redemptionId))
            CPH.TwitchRedemptionFulfill(rewardId, redemptionId);

        CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
        CPH.SendMessage($"@{userName} Deine Namensfarbe ist jetzt {farbe}.");
        return true;
    }

    // Liefert #rrggbb oder null, wenn die Eingabe keine Farbe ist
    private string Erkennen(string text)
    {
        if (Farbnamen.TryGetValue(text, out string bekannt)) return bekannt;

        string hex = text.TrimStart('#');
        if (hex.Length != 3 && hex.Length != 6) return null;
        foreach (char zeichen in hex)
            if ("0123456789abcdefABCDEF".IndexOf(zeichen) < 0) return null;

        if (hex.Length == 3)
            hex = "" + hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
        return "#" + hex.ToLowerInvariant();
    }

    private void Speichern(string name, string farbe)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Farbpfad));
        var zeilen = File.Exists(Farbpfad)
            ? new List<string>(File.ReadAllLines(Farbpfad, Encoding.UTF8))
            : new List<string> { "[Farben]" };

        int stelle = zeilen.FindIndex(z => z.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase));
        if (stelle >= 0) zeilen[stelle] = name + "=" + farbe;
        else zeilen.Add(name + "=" + farbe);

        File.WriteAllLines(Farbpfad, zeilen, Encoding.UTF8);
    }

    // Kanalpunkte erstatten
    private void Zurueckgeben(string rewardId, string redemptionId)
    {
        if (!string.IsNullOrEmpty(redemptionId))
            CPH.TwitchRedemptionCancel(rewardId, redemptionId);
    }
}
