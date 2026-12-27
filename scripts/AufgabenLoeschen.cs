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

        if (!Darf("del", "alle")) return true; // ohne Berechtigung passiert nichts

        List<string> angaben = new List<string>();
        foreach (string teil in (eingabe ?? "").Split(Trennzeichen))
        {
            if (teil.Trim().Length > 0)
                angaben.Add(teil.Trim());
        }

        if (angaben.Count == 0)
        {
            CPH.SendMessage($"@{userName} Was soll gelöscht werden? z. B.: !del 2, !del Duschen, Schlafen oder !del alle");
            return true;
        }

        try
        {
            lock (string.Intern("TodoAufgabenSperre"))
            {
                Loeschen(userId, userName, angaben);
            }
            CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Löschen fehlgeschlagen: " + ex.Message);
            CPH.SendMessage($"@{userName} Deine Aufgaben konnten nicht gelöscht werden.");
            return false;
        }

        return true;
    }

    private void Loeschen(string userId, string userName, List<string> angaben)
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
            CPH.SendMessage($"@{userName} Du hast keine Aufgaben zum Löschen.");
            return;
        }

        // Erst alles bestimmen, was gelöscht wird (Nummern beziehen sich auf die alte Liste)
        bool[] ausgewaehlt = new bool[texte.Count];
        List<string> nichtGefunden = new List<string>();

        foreach (string angabe in angaben)
        {
            if (angabe.Equals("all", StringComparison.OrdinalIgnoreCase)
                || angabe.Equals("alle", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < ausgewaehlt.Length; i++)
                    ausgewaehlt[i] = true;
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
                    if (!ausgewaehlt[i] && texte[i].Equals(angabe, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }

            if (index >= 0)
                ausgewaehlt[index] = true;
            else
                nichtGefunden.Add(angabe);
        }

        // Von hinten nach vorne löschen, damit die Zeilennummern gültig bleiben
        List<string> geloescht = new List<string>();
        for (int i = texte.Count - 1; i >= 0; i--)
        {
            if (!ausgewaehlt[i])
                continue;

            geloescht.Insert(0, texte[i]);
            zeilen.RemoveAt(positionen[i]);
        }

        if (geloescht.Count > 0)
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

            File.WriteAllLines(Dateipfad, zeilen, Encoding.UTF8);
        }

        string antwort = $"@{userName}";

        if (geloescht.Count > 0 && Antwortet("del"))
        {
            int offen = texte.Count - geloescht.Count;
            antwort += " Gelöscht: " + Kuerzen(string.Join(", ", geloescht), 250)
                + (offen == 0 ? " – deine Liste ist jetzt leer." : $" – noch {offen} übrig.");
        }

        if (nichtGefunden.Count > 0)
            antwort += " Nicht gefunden: " + Kuerzen(string.Join(", ", nichtGefunden), 100);

        if (nichtGefunden.Count > 0 || Antwortet("del")) CPH.SendMessage(antwort);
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
