using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public class CPHInline
{
    // ===== Einstellungen =====
    // Zeichen, an denen mehrere Aufgaben getrennt werden
    private static readonly char[] Trennzeichen = { ',' };

    // Die Datei landet im Unterordner "data" deines Streamer.bot-Ordners
    private static readonly string Dateipfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben.ini");

    // Verhindert, dass zwei Nachrichten gleichzeitig in die Datei schreiben
    private static readonly object DateiSperre = string.Intern("TodoAufgabenSperre"); // gilt für alle Scripts

    public bool Execute()
    {
        CPH.TryGetArg("userId", out string userId);
        CPH.TryGetArg("user", out string userName);
        CPH.TryGetArg("rawInput", out string eingabe);

        if (string.IsNullOrEmpty(userId))
        {
            CPH.LogWarn("Aufgaben: Keine userId vorhanden. Wurde die Action per Command ausgelöst?");
            return false;
        }

        if (!Darf("task", "alle")) return true; // ohne Berechtigung passiert nichts

        // Eingabe aufteilen und leere Einträge verwerfen
        List<string> neueAufgaben = new List<string>();
        List<string> abgelehnt = new List<string>(); // Aufgabe samt Grund
        foreach (string teil in (eingabe ?? "").Split(Trennzeichen))
        {
            string aufgabe = teil.Replace("\r", " ").Replace("\n", " ").Trim();
            if (aufgabe.Length == 0)
                continue;

            // Zahlen und "all"/"alle" haben bei !done und !del eine eigene Bedeutung
            if (int.TryParse(aufgabe, out _))
                abgelehnt.Add($"\"{Kuerzen(aufgabe)}\" (besteht nur aus einer Zahl)");
            else if (aufgabe.Equals("all", StringComparison.OrdinalIgnoreCase)
                || aufgabe.Equals("alle", StringComparison.OrdinalIgnoreCase))
                abgelehnt.Add($"\"{aufgabe}\" (ist ein reserviertes Wort)");
            else
                neueAufgaben.Add(aufgabe);
        }

        if (neueAufgaben.Count == 0 && abgelehnt.Count == 0)
        {
            CPH.SendMessage($"@{userName} Bitte gib eine Aufgabe an, z. B.: !task Spülen, Wäsche machen");
            return true;
        }

        string antwort = $"@{userName}";

        if (neueAufgaben.Count > 0)
        {
            try
            {
                lock (DateiSperre)
                {
                    Speichern(userId, userName, neueAufgaben);
                }
            }
            catch (Exception ex)
            {
                CPH.LogError("Aufgaben: Speichern fehlgeschlagen: " + ex.Message);
                CPH.SendMessage($"@{userName} Deine Aufgaben konnten nicht gespeichert werden.");
                return false;
            }

            CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
            if (Antwortet("task")) antwort += $" {neueAufgaben.Count} Aufgabe(n) gespeichert!";
        }

        if (abgelehnt.Count > 0)
            antwort += " Nicht hinzugefügt: " + string.Join(", ", abgelehnt);

        // Twitch erlaubt höchstens 500 Zeichen pro Nachricht
        if (antwort.Length > 450)
            antwort = antwort.Substring(0, 450) + "...";

        if (abgelehnt.Count > 0 || Antwortet("task")) CPH.SendMessage(antwort);
        return true;
    }

    private string Kuerzen(string text)
    {
        return text.Length > 20 ? text.Substring(0, 20) + "..." : text;
    }

    private void Speichern(string userId, string userName, List<string> neueAufgaben)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Dateipfad));

        List<string> zeilen = File.Exists(Dateipfad)
            ? new List<string>(File.ReadAllLines(Dateipfad, Encoding.UTF8))
            : new List<string>();

        // Abschnitt des Benutzers suchen, ggf. neu anlegen
        string kopf = "[" + userId + "]";
        int start = zeilen.IndexOf(kopf);
        if (start < 0)
        {
            if (zeilen.Count > 0)
                zeilen.Add("");
            start = zeilen.Count;
            zeilen.Add(kopf);
            zeilen.Add("name=" + userName);
        }

        // Ende des Abschnitts und höchste Aufgabennummer ermitteln
        int ende = start + 1;
        int hoechsteNummer = 0;
        while (ende < zeilen.Count && !zeilen[ende].StartsWith("["))
        {
            string[] paar = zeilen[ende].Split(new[] { '=' }, 2);
            if (paar.Length == 2 && paar[0].StartsWith("task")
                && int.TryParse(paar[0].Substring(4), out int nummer))
            {
                hoechsteNummer = Math.Max(hoechsteNummer, nummer);
            }
            ende++;
        }

        // Leerzeilen am Abschnittsende überspringen
        while (ende > start + 1 && zeilen[ende - 1].Trim().Length == 0)
            ende--;

        foreach (string aufgabe in neueAufgaben)
        {
            hoechsteNummer++;
            zeilen.Insert(ende, "task" + hoechsteNummer + "=" + aufgabe);
            ende++;
        }

        File.WriteAllLines(Dateipfad, zeilen, Encoding.UTF8);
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
