using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

// Timer im To-Do Overlay: Arbeitsphase, Pause und (wenn gewünscht) lange Pause.
// Name der Action: genau "Todo Timer". Auslöser: Commands
// !timerplay, !timerpause, !timerskip, !timerlang, !timerreset und !timer (für die Zeiten)
//
// Am Ende einer Phase bleibt der Timer bei 0 stehen. Die nächste startet erst mit !timerplay.
//
// !timerplay                                 nächste Phase starten oder angehaltenen Timer fortsetzen
// !timerpause                                anhalten
// !timerskip                                 zur nächsten Phase springen, ohne sie zu starten
// !timerlang                                 zur langen Pause wechseln, ohne sie zu starten (geht auch, wenn lange Pausen aus sind)
// !timerreset                                zurücksetzen
// !timer arbeit 45 | pause 10 | lang 20      Zeit in Minuten, auch 25:30, 1:30:00 oder 1h 5m 10s
// !timer lang an | lang aus
public class CPHInline
{
    private static readonly string Pfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "timer.json");

    private const int MaxSekunden = 24 * 3600;
    private const int PunkteOhneLangePause = 10;
    private const string Hilfe =
        "Nutze !timerplay, !timerpause, !timerskip, !timerlang oder !timerreset. Zeiten: !timer arbeit 45, !timer pause 10, !timer lang 20, !timer lang an/aus.";

    // Einstellungen (Zeiten in Sekunden)
    private int arbeit, kurz, lang, langNach;
    private bool langAn;

    // Stand: phase zählt ab 0 (gerade = Arbeit, ungerade = Pause)
    private bool laeuft;
    private int phase;
    private bool langJetzt; // lange Pause von Hand gewählt
    private long endet; // Zeitpunkt in ms, gilt nur, wenn der Timer läuft
    private long rest;  // Restzeit in ms, gilt nur, wenn er steht. 0 = Phase zu Ende, wartet auf !timerplay

    // Eigener Signalton ("" = Standardton)
    private string tonPfad, tonName;   // Ton 1: jede Phase, bei zwei Tönen nur das Ende der Arbeitsphase
    private string tonPfad2, tonName2; // Ton 2: Ende der Pause
    private string tonPfad3, tonName3; // Ton 3: Anhalten (!timerpause)

    // Eigenes Bild am Titel der Listen ("" = keins)
    private string bildPfad, bildName;
    private string chatBild, chatBildName; // nur für die Chat-Liste ("" = dasselbe wie bei der Streamer-Liste)

    // Eigene Bilder statt der Symbole im Timer ("" = Standardsymbol)
    private string arbeitBild, arbeitBildName, pauseBild, pauseBildName;

    // Der Editor schickt Töne und Bild in Teilen
    private static string tonId;
    private static string[] tonTeile;

    public bool Execute()
    {
        // Overlay und Editor schicken timerBefehl, aus dem Chat kommt rawInput
        CPH.TryGetArg("timerBefehl", out string befehl);
        bool ausChat = string.IsNullOrEmpty(befehl);
        string userName = "", recht = "";
        problem = false;

        if (ausChat)
        {
            CPH.TryGetArg("user", out userName);
            CPH.TryGetArg("userId", out string userId);
            CPH.TryGetArg("rawInput", out befehl);

            if (string.IsNullOrEmpty(userId))
            {
                CPH.LogWarn("Timer: Keine userId vorhanden. Wurde die Action per Command ausgelöst?");
                return false;
            }

            CPH.TryGetArg("command", out string command);
            command = (command ?? "").Trim().ToLowerInvariant();
            if (command.EndsWith("timerplay")) befehl = "start";
            if (command.EndsWith("timerpause")) befehl = "stop";
            if (command.EndsWith("timerskip")) befehl = "skip";
            if (command.EndsWith("timerlang")) befehl = "langepause";
            if (command.EndsWith("timerreset")) befehl = "reset";

            recht = Recht((befehl ?? "").Trim().ToLowerInvariant());
            if (!Darf(recht, "mod")) return true; // ohne Berechtigung passiert nichts
        }

        string antwort;
        JObject nachricht;
        try
        {
            lock (string.Intern("TodoTimerSperre"))
            {
                Laden();
                PhaseBeenden();
                antwort = Ausfuehren((befehl ?? "").Trim().ToLowerInvariant());
                Speichern();
                nachricht = BaueNachricht();
            }
        }
        catch (Exception ex)
        {
            CPH.LogError("Timer: " + ex.Message);
            if (ausChat) CPH.SendMessage($"@{userName} Der Timer konnte nicht geändert werden.");
            return false;
        }

        CPH.WebsocketBroadcastJson(nachricht.ToString());
        if (ausChat && antwort == "") antwort = Problem(Hilfe);
        if (ausChat && (problem || Antwortet(recht))) CPH.SendMessage($"@{userName} {antwort}");
        return true;
    }

    private bool problem; // Fehler und Hilfe schickt der Bot immer, Bestätigungen nur auf Wunsch

    private string Problem(string text)
    {
        problem = true;
        return text;
    }

    // Auch "!timer skip" braucht das Recht von !timerskip
    private static string Recht(string befehl)
    {
        switch (befehl)
        {
            case "start": case "play": case "weiter": return "timerplay";
            case "stop": case "stopp": case "pause": return "timerpause";
            case "skip": return "timerskip";
            case "langepause": case "lang": case "lange": return "timerlang";
            case "reset": return "timerreset";
        }
        return "timer";
    }

    private string Ausfuehren(string befehl)
    {
        switch (befehl)
        {
            case "status":
                return "";

            case "einstellen": // kommt nur aus dem Editor
                if (CPH.TryGetArg("timerWerte", out string werte) && !string.IsNullOrEmpty(werte))
                {
                    JObject neu = JObject.Parse(werte);
                    Aendern(Zahl(neu, "work", arbeit), Zahl(neu, "short", kurz), Zahl(neu, "long", lang),
                        neu["longOn"] != null ? (bool)neu["longOn"] : langAn, Zahl(neu, "longAfter", langNach));
                    if (neu["befehle"] is JObject befehle) BefehleSpeichern(befehle);
                }
                return "";

            case "ton": // kommt nur aus dem Editor
            case "bild":
            case "bildchat":
            case "bildarbeit":
            case "bildpause":
                DateiEmpfangen(befehl);
                return "";

            case "tonloeschen":
                TonDateienLoeschen("timer-ton-");
                tonPfad = tonName = "";
                return "Der Standardton ist wieder aktiv.";

            case "bildloeschen":
                TonDateienLoeschen("titelbild-");
                bildPfad = bildName = "";
                return "Das Bild am Titel ist entfernt.";

            case "bildchatloeschen":
                TonDateienLoeschen("titelbildchat-");
                chatBild = chatBildName = "";
                return "Das Bild der Chat-Liste ist entfernt.";

            case "bildarbeitloeschen":
                TonDateienLoeschen("timerbild-arbeit-");
                arbeitBild = arbeitBildName = "";
                return "Das Bild für die Arbeitsphase ist entfernt.";

            case "bildpauseloeschen":
                TonDateienLoeschen("timerbild-pause-");
                pauseBild = pauseBildName = "";
                return "Das Bild für die Pause ist entfernt.";

            case "tonloeschen2":
                TonDateienLoeschen("timer-ton2-");
                tonPfad2 = tonName2 = "";
                return "Der Standardton ist wieder aktiv.";

            case "tonloeschen3":
                TonDateienLoeschen("timer-ton3-");
                tonPfad3 = tonName3 = "";
                return "Der Standardton ist wieder aktiv.";

            case "langepause":
            case "lang": // !timer lang ohne Zeit dahinter
            case "lange":
                if (IstLangePause(phase) && (laeuft || rest > 0)) return "Die lange Pause ist schon dran.";
                laeuft = false;
                langJetzt = true;
                phase = Runde() - 1; // letzte Phase: danach beginnt eine neue Runde
                rest = lang * 1000L;
                return "Nächste Phase: Lange Pause. Starten mit !timerplay.";

            case "start":
            case "play":
            case "weiter":
                if (laeuft) return "Der Timer läuft schon: " + PhasenName() + ".";
                if (rest <= 0) NaechstePhase();
                laeuft = true;
                endet = Jetzt() + rest;
                return PhasenName() + " läuft.";

            case "stop":
            case "stopp":
            case "pause": // ohne Zeit dahinter: anhalten
                if (laeuft)
                {
                    rest = Math.Max(0, endet - Jetzt());
                    laeuft = false;
                }
                return "Der Timer ist angehalten.";

            case "skip":
                laeuft = false;
                NaechstePhase();
                return "Nächste Phase: " + PhasenName() + ". Starten mit !timerplay.";

            case "reset":
                Zuruecksetzen();
                return "Der Timer ist zurückgesetzt.";
        }

        string[] teile = befehl.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
        if (teile.Length != 2) return Problem(Hilfe);

        string art = teile[0];
        string wert = teile[1].Trim();
        bool istLang = art == "lang" || art == "lange" || art == "long";

        if (istLang && (wert == "an" || wert == "on"))
        {
            Aendern(arbeit, kurz, lang, true, langNach);
            return "Lange Pausen sind an (nach " + langNach + " Arbeitsphasen).";
        }
        if (istLang && (wert == "aus" || wert == "off"))
        {
            Aendern(arbeit, kurz, lang, false, langNach);
            return "Lange Pausen sind aus.";
        }

        bool istArbeit = art == "arbeit" || art == "work";
        bool istKurz = art == "pause" || art == "kurz";
        if (!istArbeit && !istKurz && !istLang) return Problem(Hilfe);

        int sekunden = ZeitLesen(wert);
        if (sekunden == 0)
            return Problem("Diese Zeit verstehe ich nicht. Schreib z. B. 25 (Minuten), 25:30, 1:30:00 oder 1h 5m 10s. Höchstens 24 Stunden.");

        if (istArbeit)
        {
            Aendern(sekunden, kurz, lang, langAn, langNach);
            return "Arbeitsphase: " + ZeitText(sekunden) + ".";
        }
        if (istKurz)
        {
            Aendern(arbeit, sekunden, lang, langAn, langNach);
            return "Pause: " + ZeitText(sekunden) + ".";
        }
        Aendern(arbeit, kurz, sekunden, langAn, langNach);
        return "Lange Pause: " + ZeitText(sekunden) + (langAn ? "." : ". Einschalten mit !timer lang an.");
    }

    // ===== Phasen =====

    // Phasen pro Runde = Anzahl der Punkte. Die lange Pause ist immer die letzte Phase.
    private int Runde()
    {
        return langAn ? langNach * 2 : PunkteOhneLangePause;
    }

    private bool IstLangePause(int nummer)
    {
        return (langAn || langJetzt) && nummer == Runde() - 1;
    }

    private int Dauer(int nummer)
    {
        if (nummer % 2 == 0) return arbeit;
        return IstLangePause(nummer) ? lang : kurz;
    }

    private string PhasenName()
    {
        if (phase % 2 == 0) return "Arbeit";
        return IstLangePause(phase) ? "Lange Pause" : "Pause";
    }

    private void NaechstePhase()
    {
        langJetzt = false;
        phase = (phase + 1) % Runde();
        rest = Dauer(phase) * 1000L;
    }

    // Abgelaufene Phase: stehen bleiben, bis !timerplay kommt
    private void PhaseBeenden()
    {
        if (!laeuft || endet > Jetzt()) return;
        laeuft = false;
        rest = 0;
    }

    // Neue Zeiten übernehmen. Die schon vergangene Zeit der laufenden Phase bleibt vergangen.
    private void Aendern(int neuArbeit, int neuKurz, int neuLang, bool neuLangAn, int neuLangNach)
    {
        long restJetzt = laeuft ? endet - Jetzt() : rest;
        bool wartet = !laeuft && rest <= 0;
        long vergangen = Dauer(phase) * 1000L - restJetzt;

        arbeit = Begrenzen(neuArbeit, 1, MaxSekunden);
        kurz = Begrenzen(neuKurz, 1, MaxSekunden);
        lang = Begrenzen(neuLang, 1, MaxSekunden);
        langAn = neuLangAn;
        langNach = Begrenzen(neuLangNach, 1, 10);

        if (langJetzt) phase = Runde() - 1;
        else if (phase >= Runde()) phase = phase % 2; // Runde ist kürzer geworden: Arbeit bleibt Arbeit

        rest = Math.Max(wartet ? 0 : 1000, Dauer(phase) * 1000L - vergangen);
        endet = Jetzt() + rest;
    }

    private void Zuruecksetzen()
    {
        laeuft = false;
        langJetzt = false;
        phase = 0;
        rest = arbeit * 1000L;
        endet = 0;
    }

    // ===== Datei =====

    private void Laden()
    {
        JObject daten = File.Exists(Pfad) ? JObject.Parse(File.ReadAllText(Pfad, Encoding.UTF8)) : new JObject();

        arbeit = Begrenzen(Zahl(daten, "work", 30 * 60), 1, MaxSekunden);
        kurz = Begrenzen(Zahl(daten, "short", 5 * 60), 1, MaxSekunden);
        lang = Begrenzen(Zahl(daten, "long", 15 * 60), 1, MaxSekunden);
        langAn = daten["longOn"] != null && (bool)daten["longOn"];
        langNach = Begrenzen(Zahl(daten, "longAfter", 5), 1, 10);

        laeuft = daten["running"] != null && (bool)daten["running"];
        phase = Begrenzen(Zahl(daten, "index", 0), 0, Runde() - 1);
        langJetzt = daten["longNow"] != null && (bool)daten["longNow"];
        endet = daten["endsAt"] != null ? (long)daten["endsAt"] : 0;
        rest = daten["remaining"] != null ? (long)daten["remaining"] : arbeit * 1000L;

        tonPfad = daten["sound"] != null ? (string)daten["sound"] : "";
        tonName = daten["soundName"] != null ? (string)daten["soundName"] : "";
        tonPfad2 = daten["sound2"] != null ? (string)daten["sound2"] : "";
        tonName2 = daten["soundName2"] != null ? (string)daten["soundName2"] : "";
        tonPfad3 = daten["sound3"] != null ? (string)daten["sound3"] : "";
        tonName3 = daten["soundName3"] != null ? (string)daten["soundName3"] : "";
        bildPfad = daten["image"] != null ? (string)daten["image"] : "";
        bildName = daten["imageName"] != null ? (string)daten["imageName"] : "";
        chatBild = daten["imageChat"] != null ? (string)daten["imageChat"] : "";
        chatBildName = daten["imageChatName"] != null ? (string)daten["imageChatName"] : "";
        arbeitBild = daten["imageWork"] != null ? (string)daten["imageWork"] : "";
        arbeitBildName = daten["imageWorkName"] != null ? (string)daten["imageWorkName"] : "";
        pauseBild = daten["imagePause"] != null ? (string)daten["imagePause"] : "";
        pauseBildName = daten["imagePauseName"] != null ? (string)daten["imagePauseName"] : "";

        // Nach einem Neustart von Streamer.bot nicht mit einem alten Timer weiterlaufen
        if (CPH.GetGlobalVar<string>("todoTimerAktiv", false) != "ja")
        {
            if (laeuft && endet <= Jetzt()) Zuruecksetzen();
            CPH.SetGlobalVar("todoTimerAktiv", "ja", false);
        }
    }

    private void Speichern()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Pfad));
        JObject daten = BaueNachricht();
        daten.Remove("event");
        daten.Remove("befehle"); // stehen in befehle.ini
        File.WriteAllText(Pfad, daten.ToString(), Encoding.UTF8);
    }

    private JObject BaueNachricht()
    {
        return new JObject
        {
            ["event"] = "todo-timer",
            ["work"] = arbeit,
            ["short"] = kurz,
            ["long"] = lang,
            ["longOn"] = langAn,
            ["longAfter"] = langNach,
            ["running"] = laeuft,
            ["index"] = phase,
            ["longNow"] = langJetzt,
            ["endsAt"] = endet,
            ["remaining"] = laeuft ? Math.Max(0, endet - Jetzt()) : rest,
            ["sound"] = tonPfad,
            ["soundName"] = tonName,
            ["sound2"] = tonPfad2,
            ["soundName2"] = tonName2,
            ["sound3"] = tonPfad3,
            ["soundName3"] = tonName3,
            ["image"] = bildPfad,
            ["imageName"] = bildName,
            ["imageChat"] = chatBild,
            ["imageChatName"] = chatBildName,
            ["imageWork"] = arbeitBild,
            ["imageWorkName"] = arbeitBildName,
            ["imagePause"] = pauseBild,
            ["imagePauseName"] = pauseBildName,
            ["befehle"] = BefehleLesen()
        };
    }

    // ===== Befehle: wer darf was, wo antwortet der Bot =====

    // Alle Scripts lesen diese Datei
    private static readonly string Befehlspfad =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "befehle.ini");

    private static void BefehleSpeichern(JObject befehle)
    {
        string text = "[Befehle]\r\n";
        foreach (var eintrag in befehle)
            text += eintrag.Key + "=" + ((string)eintrag.Value ?? "").Replace("\r", "").Replace("\n", "") + "\r\n";

        lock (string.Intern("TodoBefehleSperre"))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Befehlspfad));
            File.WriteAllText(Befehlspfad, text);
        }
    }

    private static JObject BefehleLesen()
    {
        var befehle = new JObject();
        lock (string.Intern("TodoBefehleSperre"))
        {
            if (!File.Exists(Befehlspfad)) return befehle;
            foreach (string zeile in File.ReadAllLines(Befehlspfad))
            {
                string[] paar = zeile.Split(new[] { '=' }, 2);
                if (paar.Length == 2) befehle[paar[0]] = paar[1].Trim();
            }
        }
        return befehle;
    }

    // ===== Signaltöne und Bilder =====

    // ziel: ton, bild (Titel), bildchat, bildarbeit oder bildpause
    private void DateiEmpfangen(string ziel)
    {
        bool istBild = ziel != "ton";
        CPH.TryGetArg("tonId", out string id);
        CPH.TryGetArg("tonPlatz", out string platz); // "2" = Ende der Pause, "3" = Anhalten
        CPH.TryGetArg("tonName", out string name);
        CPH.TryGetArg("tonDaten", out string daten);
        CPH.TryGetArg("tonNummer", out string nummerText);
        CPH.TryGetArg("tonAnzahl", out string anzahlText);

        int nummer = Ziffern(nummerText ?? "");
        int anzahl = Ziffern(anzahlText ?? "");
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(daten)
            || anzahl < 1 || anzahl > 200 || nummer < 0 || nummer >= anzahl) return;

        if (tonId != id || tonTeile == null || tonTeile.Length != anzahl)
        {
            tonId = id;
            tonTeile = new string[anzahl];
        }
        tonTeile[nummer] = daten;

        foreach (string teil in tonTeile)
            if (teil == null) return; // es fehlen noch Teile

        byte[] inhalt = Convert.FromBase64String(string.Concat(tonTeile));
        tonTeile = null;

        // Nur diese Dateiarten, die erste gilt als Notlösung
        string[] erlaubt = istBild ? new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp" } : new[] { ".mp3", ".wav", ".ogg" };
        string endung = erlaubt[0];
        foreach (string art in erlaubt)
            if (name.EndsWith(art, StringComparison.OrdinalIgnoreCase)) endung = art;

        string praefix = platz == "3" ? "timer-ton3-" : platz == "2" ? "timer-ton2-" : "timer-ton-";
        if (ziel == "bild") praefix = "titelbild-";
        if (ziel == "bildchat") praefix = "titelbildchat-";
        if (ziel == "bildarbeit") praefix = "timerbild-arbeit-";
        if (ziel == "bildpause") praefix = "timerbild-pause-";
        TonDateienLoeschen(praefix);
        string ordner = Path.GetDirectoryName(Pfad);
        Directory.CreateDirectory(ordner);
        string datei = Path.Combine(ordner, praefix + Jetzt() + endung); // immer neuer Name, sonst nimmt OBS die alte Datei
        File.WriteAllBytes(datei, inhalt);

        if (ziel == "bildarbeit")
        {
            arbeitBild = datei;
            arbeitBildName = name;
        }
        else if (ziel == "bildpause")
        {
            pauseBild = datei;
            pauseBildName = name;
        }
        else if (ziel == "bildchat")
        {
            chatBild = datei;
            chatBildName = name;
        }
        else if (ziel == "bild")
        {
            bildPfad = datei;
            bildName = name;
        }
        else if (platz == "3")
        {
            tonPfad3 = datei;
            tonName3 = name;
        }
        else if (platz == "2")
        {
            tonPfad2 = datei;
            tonName2 = name;
        }
        else
        {
            tonPfad = datei;
            tonName = name;
        }
    }

    private void TonDateienLoeschen(string praefix)
    {
        string ordner = Path.GetDirectoryName(Pfad);
        if (!Directory.Exists(ordner)) return;
        foreach (string datei in Directory.GetFiles(ordner, praefix + "*"))
        {
            try { File.Delete(datei); }
            catch (Exception) { } // wird gerade abgespielt: beim nächsten Mal
        }
    }

    // ===== Hilfen =====

    private static long Jetzt()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private static int Begrenzen(int wert, int min, int max)
    {
        return Math.Max(min, Math.Min(max, wert));
    }

    private static int Zahl(JObject daten, string name, int sonst)
    {
        return daten[name] != null ? (int)daten[name] : sonst;
    }

    // Liefert Sekunden oder 0, wenn die Eingabe keine gültige Zeit ist
    private static int ZeitLesen(string text)
    {
        text = text.Trim();
        long summe = text.IndexOf(':') >= 0 ? MitDoppelpunkt(text) : MitEinheiten(text);
        return summe > MaxSekunden ? 0 : (int)summe;
    }

    // 25:30 oder 1:30:00
    private static long MitDoppelpunkt(string text)
    {
        string[] teile = text.Split(':');
        if (teile.Length > 3) return 0;

        long summe = 0;
        for (int i = 0; i < teile.Length; i++)
        {
            int zahl = Ziffern(teile[i]);
            if (zahl < 0) return 0;
            if (i > 0 && (zahl > 59 || teile[i].Length > 2)) return 0;
            summe = summe * 60 + zahl;
        }
        return teile.Length < 2 ? 0 : summe;
    }

    // 25 (Minuten), 90s, 1h 5m 10s, 1 std 30 min
    private static long MitEinheiten(string text)
    {
        int nurZahl = Ziffern(text);
        if (nurZahl >= 0) return nurZahl * 60L;

        long summe = 0;
        long vorher = long.MaxValue; // Einheiten müssen kleiner werden: h, dann m, dann s
        int i = 0;
        while (i < text.Length)
        {
            int start = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;
            int zahl = Ziffern(text.Substring(start, i - start));
            while (i < text.Length && text[i] == ' ') i++;

            start = i;
            while (i < text.Length && text[i] >= 'a' && text[i] <= 'z') i++;
            long einheit = Einheit(text.Substring(start, i - start));
            while (i < text.Length && text[i] == ' ') i++;

            if (zahl < 0 || einheit == 0 || einheit >= vorher) return 0;
            summe += zahl * einheit;
            vorher = einheit;
        }
        return summe;
    }

    private static long Einheit(string wort)
    {
        switch (wort)
        {
            case "h": case "std": case "stunde": case "stunden": return 3600;
            case "m": case "min": case "minute": case "minuten": return 60;
            case "s": case "sek": case "sekunde": case "sekunden": return 1;
        }
        return 0;
    }

    // Liefert die Zahl oder -1, wenn der Text nicht aus 1 bis 5 Ziffern besteht
    private static int Ziffern(string text)
    {
        if (text.Length < 1 || text.Length > 5) return -1;
        int zahl = 0;
        foreach (char zeichen in text)
        {
            if (zeichen < '0' || zeichen > '9') return -1;
            zahl = zahl * 10 + (zeichen - '0');
        }
        return zahl;
    }

    private static string ZeitText(int sekunden)
    {
        string text = "";
        if (sekunden >= 3600) text += sekunden / 3600 + " h ";
        if (sekunden / 60 % 60 > 0) text += sekunden / 60 % 60 + " min ";
        if (sekunden % 60 > 0) text += sekunden % 60 + " s";
        return text.Trim();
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
