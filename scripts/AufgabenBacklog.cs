using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public class CPHInline
{
    // Muss derselbe Pfad sein wie im Script "AufgabenHinzufuegen"
    private static readonly string Dateipfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben.ini");

    // Twitch erlaubt höchstens 500 Zeichen pro Nachricht
    private const int MaxLaenge = 450;

    public bool Execute()
    {
        CPH.TryGetArg("userId", out string userId);
        CPH.TryGetArg("user", out string userName);
        CPH.TryGetArg("rawInput", out string eingabe);
        CPH.TryGetArg("isModerator", out bool istModerator);
        CPH.TryGetArg("broadcastUserId", out string streamerId);

        if (string.IsNullOrEmpty(userId))
        {
            CPH.LogWarn("Aufgaben: Keine userId vorhanden. Wurde die Action per Command ausgelöst?");
            return false;
        }

        if (!Darf("backlog", "alle")) return true; // ohne Berechtigung passiert nichts

        // Der Streamer selbst darf auch alle Listen sehen
        bool darfAlle = istModerator || userId == streamerId;

        // Optionaler Name hinter dem Befehl, z. B. "!backlog @Max"
        string[] woerter = (eingabe ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        string gesucht = woerter.Length > 0 ? woerter[0].TrimStart('@') : "";

        bool eigeneListe = gesucht.Length == 0
            || string.Equals(gesucht, userName, StringComparison.OrdinalIgnoreCase);

        if (!eigeneListe && !darfAlle)
        {
            CPH.SendMessage($"@{userName} Nur Moderatoren können die Listen anderer anzeigen.");
            return true;
        }

        List<string> aufgaben;
        try
        {
            aufgaben = eigeneListe
                ? Lesen(userId, null)
                : Lesen(null, gesucht);
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Lesen fehlgeschlagen: " + ex.Message);
            CPH.SendMessage($"@{userName} Die Aufgaben konnten nicht gelesen werden.");
            return false;
        }

        string besitzer = eigeneListe ? "Deine Aufgaben" : "Aufgaben von " + gesucht;

        if (aufgaben.Count == 0)
        {
            CPH.SendMessage($"@{userName} {besitzer}: keine Einträge gefunden.");
            return true;
        }

        Senden($"@{userName} {besitzer}: ", aufgaben);
        return true;
    }

    // Sucht den Abschnitt entweder über die userId oder über den Namen
    private List<string> Lesen(string userId, string name)
    {
        List<string> ergebnis = new List<string>();
        if (!File.Exists(Dateipfad))
            return ergebnis;

        string[] zeilen = File.ReadAllLines(Dateipfad, Encoding.UTF8);
        bool imAbschnitt = false;

        for (int i = 0; i < zeilen.Length; i++)
        {
            string zeile = zeilen[i];

            if (zeile.StartsWith("["))
            {
                // Ein neuer Abschnitt beginnt
                if (userId != null)
                {
                    imAbschnitt = zeile == "[" + userId + "]";
                }
                else
                {
                    // Die Zeile "name=" steht direkt unter der Abschnittsüberschrift
                    imAbschnitt = i + 1 < zeilen.Length
                        && string.Equals(zeilen[i + 1], "name=" + name, StringComparison.OrdinalIgnoreCase);
                }
                continue;
            }

            if (!imAbschnitt)
                continue;

            string[] paar = zeile.Split(new[] { '=' }, 2);
            if (paar.Length == 2 && paar[0].StartsWith("task"))
                ergebnis.Add(paar[0].Substring(4) + ". " + paar[1]);
        }

        return ergebnis;
    }

    // Verteilt lange Listen auf mehrere Chatnachrichten
    private void Senden(string anfang, List<string> aufgaben)
    {
        string nachricht = anfang;
        bool leer = true;

        foreach (string aufgabe in aufgaben)
        {
            // Sehr lange einzelne Aufgaben kürzen
            string text = aufgabe.Length > 300 ? aufgabe.Substring(0, 300) + "..." : aufgabe;

            if (!leer && nachricht.Length + text.Length + 3 > MaxLaenge)
            {
                CPH.SendMessage(nachricht);
                nachricht = "";
                leer = true;
            }

            nachricht += (leer ? "" : " | ") + text;
            leer = false;
        }

        CPH.SendMessage(nachricht);
    }

    // ===== Rechte (Editor, Kategorie "Befehle") =====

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
