using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

// Sendet Aufgaben und Stil an das Overlay
public class CPHInline
{
    private static readonly string Ordner =
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");

    // Farben, die neue Namen der Reihe nach bekommen
    private static readonly string[] Palette =
        { "#8c252a", "#1f4e8c", "#1f5c4a", "#6b2a86", "#7a4a00", "#a0185a", "#005f6b", "#3d3a9e" };

    public bool Execute()
    {
        SendeStil();

        JObject nachricht;
        lock (string.Intern("TodoAufgabenSperre"))
        {
            // Kommt nur vom Knopf „Alle Namensfarben löschen“ im Editor
            string ergebnis = null;
            if (CPH.TryGetArg("farbenLoeschen", out string loeschen) && loeschen == "ja")
                ergebnis = FarbenLoeschen();

            nachricht = BaueListen();
            if (ergebnis != null) nachricht["farbenGeloescht"] = ergebnis;
        }
        CPH.WebsocketBroadcastJson(nachricht.ToString());
        return true;
    }

    // Löscht alle Namensfarben, die alten bleiben als farben_alt.ini liegen
    private string FarbenLoeschen()
    {
        try
        {
            string pfad = Path.Combine(Ordner, "farben.ini");
            if (File.Exists(pfad))
            {
                File.Copy(pfad, Path.Combine(Ordner, "farben_alt.ini"), true);
                File.Delete(pfad);
            }
            return "ok";
        }
        catch (Exception ex)
        {
            CPH.LogError("Aufgaben: Namensfarben löschen fehlgeschlagen: " + ex.Message);
            return "fehler";
        }
    }

    private void SendeStil()
    {
        string pfad = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "todo-overlay-stil.json");
        if (!File.Exists(pfad)) return;

        var nachricht = new JObject { ["event"] = "todo-style", ["style"] = JObject.Parse(File.ReadAllText(pfad)) };
        CPH.WebsocketBroadcastJson(nachricht.ToString());
    }

    private JObject BaueListen()
    {
        var namen = new Dictionary<string, string>();
        string archiv = Path.Combine(Ordner, "aufgaben_erledigt.ini");
        var offen = Lesen(Path.Combine(Ordner, "aufgaben.ini"), "task", namen);
        var erledigt = Lesen(archiv, "done", namen);
        var plaetze = Lesen(archiv, "platz", namen);

        var ids = new List<string>(offen.Keys);
        foreach (string id in erledigt.Keys)
            if (!ids.Contains(id)) ids.Add(id);

        string streamerId = CPH.TwitchGetBroadcaster().UserId;
        var streamer = new JArray();
        var chat = new JArray();

        foreach (string id in ids)
        {
            var liste = new JArray();
            if (offen.ContainsKey(id))
                foreach (var eintrag in offen[id])
                    liste.Add(new JObject { ["text"] = eintrag.Value, ["done"] = false });

            // Erledigte wieder an ihren alten Platz setzen (platzN gehört zu doneN)
            if (erledigt.ContainsKey(id))
            {
                var werte = new Dictionary<int, int>();
                if (plaetze.ContainsKey(id))
                    foreach (var p in plaetze[id])
                        if (int.TryParse(p.Value, out int wert)) werte[p.Key] = wert;

                int vorne = 0; // ältere Einträge ohne Platz stehen oben
                var mitPlatz = new List<KeyValuePair<int, string>>(); // Platz, Text
                foreach (var eintrag in erledigt[id])
                {
                    if (werte.ContainsKey(eintrag.Key))
                        mitPlatz.Add(new KeyValuePair<int, string>(werte[eintrag.Key], eintrag.Value));
                    else
                        liste.Insert(vorne++, new JObject { ["text"] = eintrag.Value, ["done"] = true });
                }

                // Von oben nach unten einsetzen, damit jeder Platz stimmt
                mitPlatz.Sort((x, y) => x.Key.CompareTo(y.Key));
                foreach (var eintrag in mitPlatz)
                {
                    int platz = Math.Max(0, Math.Min(eintrag.Key - 1, liste.Count));
                    liste.Insert(platz, new JObject { ["text"] = eintrag.Value, ["done"] = true });
                }
            }

            if (liste.Count == 0) continue;

            if (id == streamerId)
            {
                streamer = liste;
            }
            else
            {
                string name = namen.ContainsKey(id) ? namen[id] : id;
                chat.Add(new JObject { ["id"] = id, ["user"] = name, ["color"] = Farbe(name), ["tasks"] = liste });
            }
        }

        ZeitenSetzen(chat);

        return new JObject { ["event"] = "todo-data", ["streamerId"] = streamerId, ["streamer"] = streamer, ["chat"] = chat, ["tag"] = TagLesen() };
    }

    // Heute erledigte Aufgaben, gezählt von AufgabenAbhaken.cs. Ein neuer Tag beginnt um 6 Uhr
    private JObject TagLesen()
    {
        var tag = new JObject { ["streamer"] = 0, ["chat"] = 0 };
        string pfad = Path.Combine(Ordner, "tag.ini");
        if (!File.Exists(pfad)) return tag;

        string[] zeilen = File.ReadAllLines(pfad);
        if (Array.IndexOf(zeilen, "tag=" + DateTime.Now.AddHours(-6).ToString("yyyy-MM-dd")) < 0) return tag;

        foreach (string zeile in zeilen)
        {
            string[] paar = zeile.Split(new[] { '=' }, 2);
            if (paar.Length == 2 && int.TryParse(paar[1], out int anzahl)) tag[paar[0]] = anzahl;
        }
        return tag;
    }

    // Merkt sich in data\reihenfolge.ini, wann eine Chat-Aufgabe zum ersten Mal da war.
    // Jede Zeile: Nummer|userId|Text - kleinere Nummer = früher hinzugefügt
    private void ZeitenSetzen(JArray chat)
    {
        string pfad = Path.Combine(Ordner, "reihenfolge.ini");
        var bekannt = new Dictionary<string, List<long>>();
        long hoechste = 0;

        if (File.Exists(pfad))
        {
            foreach (string zeile in File.ReadAllLines(pfad, Encoding.UTF8))
            {
                string[] teile = zeile.Split(new[] { '|' }, 2);
                if (teile.Length != 2 || !long.TryParse(teile[0], out long nummer)) continue;

                if (!bekannt.ContainsKey(teile[1])) bekannt[teile[1]] = new List<long>();
                bekannt[teile[1]].Add(nummer);
                hoechste = Math.Max(hoechste, nummer);
            }
        }

        // Nur noch vorhandene Aufgaben werden wieder gespeichert
        var neu = new List<string>();
        foreach (JObject person in chat)
        {
            string id = (string)person["id"];
            foreach (JObject aufgabe in (JArray)person["tasks"])
            {
                string schluessel = id + "|" + (string)aufgabe["text"];
                long nummer;
                if (bekannt.ContainsKey(schluessel) && bekannt[schluessel].Count > 0)
                {
                    nummer = bekannt[schluessel][0];
                    bekannt[schluessel].RemoveAt(0);
                }
                else
                {
                    nummer = ++hoechste;
                }

                aufgabe["seit"] = nummer;
                neu.Add(nummer + "|" + schluessel);
            }
        }

        if (!Directory.Exists(Ordner)) return;
        File.WriteAllLines(pfad, neu, Encoding.UTF8);
    }

    // Liest eine INI: je Benutzer die Zeilen mit dem Schlüssel <art>N=...
    private Dictionary<string, List<KeyValuePair<int, string>>> Lesen(string pfad, string art, Dictionary<string, string> namen)
    {
        var ergebnis = new Dictionary<string, List<KeyValuePair<int, string>>>();
        if (!File.Exists(pfad)) return ergebnis;

        string id = null;
        foreach (string zeile in File.ReadAllLines(pfad, Encoding.UTF8))
        {
            if (zeile.StartsWith("[") && zeile.EndsWith("]"))
            {
                id = zeile.Substring(1, zeile.Length - 2);
                continue;
            }

            string[] paar = zeile.Split(new[] { '=' }, 2);
            if (id == null || paar.Length != 2) continue;

            if (paar[0] == "name")
            {
                namen[id] = paar[1];
            }
            else if (paar[0].StartsWith(art)
                && int.TryParse(paar[0].Substring(art.Length), out int nummer))
            {
                if (!ergebnis.ContainsKey(id))
                    ergebnis[id] = new List<KeyValuePair<int, string>>();
                ergebnis[id].Add(new KeyValuePair<int, string>(nummer, paar[1]));
            }
        }
        return ergebnis;
    }

    // Farbe aus data\farben.ini holen oder neu vergeben (dort von Hand änderbar)
    private string Farbe(string name)
    {
        string pfad = Path.Combine(Ordner, "farben.ini");
        var zeilen = File.Exists(pfad)
            ? new List<string>(File.ReadAllLines(pfad, Encoding.UTF8))
            : new List<string> { "[Farben]" };

        foreach (string zeile in zeilen)
        {
            string[] paar = zeile.Split(new[] { '=' }, 2);
            if (paar.Length == 2 && paar[0].Equals(name, StringComparison.OrdinalIgnoreCase))
                return paar[1].Trim();
        }

        string farbe = Palette[(zeilen.Count - 1) % Palette.Length];
        zeilen.Add(name + "=" + farbe);
        Directory.CreateDirectory(Ordner);
        File.WriteAllLines(pfad, zeilen, Encoding.UTF8);
        return farbe;
    }
}
