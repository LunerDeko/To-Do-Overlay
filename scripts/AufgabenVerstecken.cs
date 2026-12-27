using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// !hide: entfernt erledigte Aufgaben aus Anzeige und Archiv.
// Wer den Befehl nutzen darf, steht im Editor unter "Befehle". Alle außer dem Streamer: nur Chat-Liste.
// Streamer: !hide (nur eigene), !hide chat (nur Chat), !hide all / alles (beide)
public class CPHInline
{
    private static readonly string Archivpfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "aufgaben_erledigt.ini");

    public bool Execute()
    {
        CPH.TryGetArg("userId", out string userId);
        CPH.TryGetArg("user", out string userName);
        CPH.TryGetArg("rawInput", out string eingabe);

        if (!Darf("hide", "alle")) return true; // ohne Berechtigung passiert nichts

        string streamerId = CPH.TwitchGetBroadcaster().UserId;
        bool istStreamer = userId == streamerId;
        string wahl = (eingabe ?? "").Trim().ToLowerInvariant();

        bool alles = wahl == "all" || wahl == "alles" || wahl == "alle";

        // Bei einem Tippfehler lieber nichts löschen
        if (istStreamer && wahl != "" && wahl != "chat" && !alles)
        {
            CPH.SendMessage($"@{userName} Nutze !hide, !hide chat oder !hide all.");
            return true;
        }

        bool chatLeeren = !istStreamer || wahl == "chat" || alles;
        bool streamerLeeren = istStreamer && (wahl == "" || alles);

        try
        {
            lock (string.Intern("TodoAufgabenSperre"))
            {
                if (!File.Exists(Archivpfad)) return true;

                var rest = new List<string>();
                bool behalten = true;
                foreach (string zeile in File.ReadAllLines(Archivpfad, Encoding.UTF8))
                {
                    if (zeile.StartsWith("["))
                        behalten = zeile == "[" + streamerId + "]" ? !streamerLeeren : !chatLeeren;
                    if (behalten) rest.Add(zeile);
                }
                File.WriteAllLines(Archivpfad, rest, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Verstecken fehlgeschlagen: " + ex.Message);
            return false;
        }

        CPH.RunAction("Todo Overlay Start", false); // Overlay aktualisieren
        if (Antwortet("hide")) CPH.SendMessage($"@{userName} Erledigte Aufgaben wurden entfernt.");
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
