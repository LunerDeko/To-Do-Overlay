using System;
using System.IO;

public class CPHInline
{
    // Offene Liste und Archiv (dieselben Pfade wie in den anderen Scripts)
    private static readonly string Dateipfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben.ini");

    private static readonly string Archivpfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben_erledigt.ini");

    public bool Execute()
    {
        CPH.TryGetArg("userId", out string userId);
        CPH.TryGetArg("user", out string userName);
        CPH.TryGetArg("rawInput", out string eingabe);
        CPH.TryGetArg("broadcastUserId", out string streamerId);

        if (string.IsNullOrEmpty(userId))
        {
            CPH.LogWarn("Aufgaben: Keine userId vorhanden. Wurde die Action per Command ausgelöst?");
            return false;
        }

        bool istStreamer = userId == streamerId;

        if (!Darf("reset", "mod")) return true; // ohne Berechtigung passiert nichts

        // Alle außer dem Streamer müssen mit "ja" bestätigen.
        // Ohne Bestätigung passiert absichtlich nichts, auch keine Chatnachricht.
        if (!istStreamer && !string.Equals((eingabe ?? "").Trim(), "ja", StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            // File.Delete meldet keinen Fehler, wenn die Datei nicht existiert
            if (Directory.Exists(Path.GetDirectoryName(Dateipfad)))
            {
                File.Delete(Dateipfad);
                File.Delete(Archivpfad);
                File.Delete(Path.Combine(Path.GetDirectoryName(Dateipfad), "tag.ini")); // Tageszähler
            }
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Reset fehlgeschlagen: " + ex.Message);
            CPH.SendMessage($"@{userName} Das Löschen ist fehlgeschlagen.");
            return false;
        }

        CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
        CPH.LogInfo("Aufgaben: Reset ausgeführt von " + userName);
        if (Antwortet("reset")) CPH.SendMessage($"@{userName} Alle Aufgabenlisten und das Archiv wurden gelöscht.");
        return true;
    }

    // ===== Rechte und Antworten (Editor, Kategorie "Befehle") =====

    // Der Streamer darf immer. Sonst zählt, was in data\befehle.ini steht, z. B. task=mod,vip
    private bool Darf(string befehl, string standard)
    {
        CPH.TryGetArg("userId", out string id);
        if (id == CPH.TwitchGetBroadcaster().UserId) return true;

        CPH.TryGetArg("isModerator", out bool istMod);
        CPH.TryGetArg("isVip", out bool istVip);
        CPH.TryGetArg("isSubscribed", out bool istAbo);
        CPH.TryGetArg("role", out int rolle); // 2 = VIP, 3 = Moderator

        string rollen = "," + BefehlEinstellung(befehl, standard) + ",";
        return rollen.Contains(",alle,")
            || (rollen.Contains(",mod,") && (istMod || rolle == 3))
            || (rollen.Contains(",vip,") && (istVip || rolle == 2))
            || (rollen.Contains(",abo,") && istAbo);
    }

    // Soll der Bot bestätigen, wenn alles geklappt hat? Fehler meldet er immer
    private bool Antwortet(string befehl)
    {
        return BefehlEinstellung("antwort." + befehl, "aus") == "an";
    }

    private string BefehlEinstellung(string schluessel, string standard)
    {
        string pfad = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "befehle.ini");
        lock (string.Intern("TodoBefehleSperre"))
        {
            if (!File.Exists(pfad)) return standard;
            foreach (string zeile in File.ReadAllLines(pfad))
                if (zeile.StartsWith(schluessel + "=")) return zeile.Substring(schluessel.Length + 1).Trim();
        }
        return standard;
    }
}
