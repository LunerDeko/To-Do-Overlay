using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public class CPHInline
{
    // Zeichen, an denen mehrere Angaben getrennt werden
    private static readonly char[] Trennzeichen = { ',' };

    // Muss derselbe Pfad sein wie in den anderen Scripts
    private static readonly string Dateipfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben.ini");

    // Hier landen die abgehakten Aufgaben
    private static readonly string Archivpfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben_erledigt.ini");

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

        if (!Darf("done", "alle")) return true; // ohne Berechtigung passiert nichts

        List<string> angaben = new List<string>();
        foreach (string teil in (eingabe ?? "").Split(Trennzeichen))
        {
            if (teil.Trim().Length > 0)
                angaben.Add(teil.Trim());
        }

        if (angaben.Count == 0)
        {
            CPH.SendMessage($"@{userName} Was ist erledigt? z. B.: !done 2, !done Duschen, Schlafen oder !done alle");
            return true;
        }

        try
        {
            lock (string.Intern("TodoAufgabenSperre"))
            {
                Abhaken(userId, userName, angaben);
            }
            CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Abhaken fehlgeschlagen: " + ex.Message);
            CPH.SendMessage($"@{userName} Deine Aufgaben konnten nicht abgehakt werden.");
            return false;
        }

        return true;
    }

    private void Abhaken(string userId, string userName, List<string> angaben)
    {
        List<string> zeilen = File.Exists(Dateipfad)
            ? new List<string>(File.ReadAllLines(Dateipfad, Encoding.UTF8))
            : new List<string>();

        // Zeilennummern und Texte der eigenen Aufgaben sammeln
        List<int> positionen = new List<int>();
        List<string> texte = new List<string>();
        int start = zeilen.IndexOf("[" + userId + "]");

        if (start >= 0)
        {
            for (int i = start + 1; i < zeilen.Count && !zeilen[i].StartsWith("["); i++)
            {
                string[] paar = zeilen[i].Split(new[] { '=' }, 2);
                if (paar.Length == 2 && paar[0].StartsWith("task"))
                {
                    positionen.Add(i);
                    texte.Add(paar[1]);
                }
            }
        }

        if (texte.Count == 0)
        {
            CPH.SendMessage($"@{userName} Du hast keine offenen Aufgaben.");
            return;
        }

        // Erst alles bestimmen, was abgehakt wird (Nummern beziehen sich auf die alte Liste)
        bool[] erledigt = new bool[texte.Count];
        List<string> nichtGefunden = new List<string>();

        foreach (string angabe in angaben)
        {
            if (angabe.Equals("all", StringComparison.OrdinalIgnoreCase)
                || angabe.Equals("alle", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < erledigt.Length; i++)
                    erledigt[i] = true;
                continue;
            }

            int index = -1;
            if (int.TryParse(angabe, out int nummer))
            {
                if (nummer >= 1 && nummer <= texte.Count)
                    index = nummer - 1;
            }
            else
            {
                // Bei doppelten Aufgaben die erste noch nicht gewählte nehmen
                for (int i = 0; i < texte.Count; i++)
                {
                    if (!erledigt[i] && texte[i].Equals(angabe, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }

            if (index >= 0)
                erledigt[index] = true;
            else
                nichtGefunden.Add(angabe);
        }

        // Von hinten nach vorne löschen, damit die Zeilennummern gültig bleiben
        List<string> abgehakt = new List<string>();
        for (int i = texte.Count - 1; i >= 0; i--)
        {
            if (!erledigt[i])
                continue;

            abgehakt.Insert(0, texte[i]);
            zeilen.RemoveAt(positionen[i]);
        }

        if (abgehakt.Count > 0)
        {
            // Verbleibende Aufgaben neu durchnummerieren
            int neueNummer = 0;
            for (int i = start + 1; i < zeilen.Count && !zeilen[i].StartsWith("["); i++)
            {
                string[] paar = zeilen[i].Split(new[] { '=' }, 2);
                if (paar.Length == 2 && paar[0].StartsWith("task"))
                {
                    neueNummer++;
                    zeilen[i] = "task" + neueNummer + "=" + paar[1];
                }
            }

            // Erst archivieren, dann aus der offenen Liste entfernen
            Archivieren(userId, userName, abgehakt, erledigt);
            File.WriteAllLines(Dateipfad, zeilen, Encoding.UTF8);
            TagZaehlen(userId, abgehakt.Count);
        }

        string antwort = $"@{userName}";

        if (abgehakt.Count > 0 && Antwortet("done"))
        {
            int offen = texte.Count - abgehakt.Count;
            antwort += " Erledigt: " + Kuerzen(string.Join(", ", abgehakt), 250)
                + (offen == 0 ? " – alles geschafft!" : $" – noch {offen} offen.");
        }

        if (nichtGefunden.Count > 0)
            antwort += " Nicht gefunden: " + Kuerzen(string.Join(", ", nichtGefunden), 100);

        if (nichtGefunden.Count > 0 || Antwortet("done")) CPH.SendMessage(antwort);
    }

    // Speichert erledigte Aufgaben mit Zeitpunkt in einer zweiten Datei
    private void Archivieren(string userId, string userName, List<string> abgehakt, bool[] erledigt)
    {
        List<string> zeilen = File.Exists(Archivpfad)
            ? new List<string>(File.ReadAllLines(Archivpfad, Encoding.UTF8))
            : new List<string>();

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

        // Ende des Abschnitts und höchste Nummer ermitteln
        int ende = start + 1;
        int nummer = 0;
        var belegt = new List<int>(); // Plätze bereits erledigter Aufgaben
        while (ende < zeilen.Count && !zeilen[ende].StartsWith("["))
        {
            string[] paar = zeilen[ende].Split(new[] { '=' }, 2);
            if (paar.Length == 2 && paar[0].StartsWith("done")
                && int.TryParse(paar[0].Substring(4), out int vorhanden))
            {
                nummer = Math.Max(nummer, vorhanden);
            }
            if (paar.Length == 2 && paar[0].StartsWith("platz")
                && int.TryParse(paar[1], out int platz))
            {
                belegt.Add(platz);
            }
            ende++;
        }

        // Leerzeilen am Abschnittsende überspringen
        while (ende > start + 1 && zeilen[ende - 1].Trim().Length == 0)
            ende--;

        // An welcher Stelle der angezeigten Liste stand jede abgehakte Aufgabe?
        List<int> plaetze = new List<int>();
        int stelle = 0;
        for (int i = 0; i < erledigt.Length; i++)
        {
            stelle++;
            while (belegt.Contains(stelle)) stelle++;
            if (erledigt[i]) plaetze.Add(stelle);
        }

        int k = 0;
        string zeitpunkt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        foreach (string aufgabe in abgehakt)
        {
            nummer++;
            zeilen.Insert(ende++, "done" + nummer + "=" + aufgabe);
            zeilen.Insert(ende++, "zeit" + nummer + "=" + zeitpunkt);
            zeilen.Insert(ende++, "platz" + nummer + "=" + plaetze[k++]);
        }

        File.WriteAllLines(Archivpfad, zeilen, Encoding.UTF8);
    }

    // Zählt in data\tag.ini, wie viele Aufgaben heute erledigt wurden. !hide ändert daran nichts.
    // Ein neuer Tag beginnt um 6 Uhr, damit ein Stream nach Mitternacht noch dazugehört
    // (dieselbe Uhrzeit steht in TodoOverlayStart.cs)
    private void TagZaehlen(string userId, int anzahl)
    {
        string pfad = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "tag.ini");
        string heute = DateTime.Now.AddHours(-6).ToString("yyyy-MM-dd");
        int streamer = 0, chat = 0;

        if (File.Exists(pfad))
        {
            string[] zeilen = File.ReadAllLines(pfad);
            if (Array.IndexOf(zeilen, "tag=" + heute) >= 0)
            {
                foreach (string zeile in zeilen)
                {
                    if (zeile.StartsWith("streamer=")) int.TryParse(zeile.Substring(9), out streamer);
                    if (zeile.StartsWith("chat=")) int.TryParse(zeile.Substring(5), out chat);
                }
            }
        }

        if (userId == CPH.TwitchGetBroadcaster().UserId) streamer += anzahl;
        else chat += anzahl;

        File.WriteAllLines(pfad, new[] { "[Tag]", "tag=" + heute, "streamer=" + streamer, "chat=" + chat });
    }

    private string Kuerzen(string text, int laenge)
    {
        return text.Length > laenge ? text.Substring(0, laenge) + "..." : text;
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
