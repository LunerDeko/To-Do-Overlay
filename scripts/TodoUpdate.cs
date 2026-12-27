using System;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;

// Lädt Editor und Overlay aus dem GitHub-Repository und ersetzt die beiden Dateien.
// Name der Action: genau "Todo Update". Kein Auslöser, der Editor startet sie.
public class CPHInline
{
    // Nur von hier wird geladen, und nur diese beiden Dateien werden ersetzt
    private const string Quelle = "https://raw.githubusercontent.com/LunerDeko/To-Do-Overlay/main/";
    private static readonly string[] Dateien = { "todo-editor.html", "todo-overlay.html" };

    public bool Execute()
    {
        CPH.TryGetArg("updateOrdner", out string ordner);

        var antwort = new JObject { ["event"] = "todo-update", ["ok"] = false };
        try
        {
            lock (string.Intern("TodoUpdateSperre"))
            {
                antwort["version"] = Aktualisieren(ordner);
                antwort["ok"] = true;
            }
        }
        catch (Exception ex)
        {
            CPH.LogError("Todo Update: " + ex.Message);
            antwort["fehler"] = ex.Message;
        }

        CPH.WebsocketBroadcastJson(antwort.ToString());
        return true;
    }

    private string Aktualisieren(string ordner)
    {
        // Der Ordner kommt vom Editor. Er muss schon beide Dateien enthalten
        if (string.IsNullOrEmpty(ordner) || !Path.IsPathRooted(ordner))
            throw new Exception("Der Ordner des Editors ist unbekannt.");
        foreach (string datei in Dateien)
            if (!File.Exists(Path.Combine(ordner, datei)))
                throw new Exception(datei + " fehlt im Ordner des Editors.");

        // Erst alles laden und prüfen, dann ersetzen
        string version;
        var inhalte = new byte[Dateien.Length][];
        string zusatz = "?t=" + DateTime.UtcNow.Ticks; // keine zwischengespeicherte Fassung
        version = (string)JObject.Parse(Encoding.UTF8.GetString(Laden("version.json" + zusatz)))["version"];

        for (int i = 0; i < Dateien.Length; i++)
        {
            inhalte[i] = Laden(Dateien[i] + zusatz);
            if (!Encoding.UTF8.GetString(inhalte[i]).Contains("<meta name=\"todo-version\" content=\"" + version + "\">"))
                throw new Exception("GitHub hat noch nicht alle neuen Dateien. Versuch es in etwa 5 Minuten noch einmal.");
        }

        // Alte Dateien sichern
        string sicherung = Path.Combine(ordner, "Sicherung vor Update");
        Directory.CreateDirectory(sicherung);
        foreach (string datei in Dateien)
            File.Copy(Path.Combine(ordner, datei), Path.Combine(sicherung, datei), true);

        try
        {
            for (int i = 0; i < Dateien.Length; i++)
                File.WriteAllBytes(Path.Combine(ordner, Dateien[i]), inhalte[i]);
        }
        catch (Exception)
        {
            // Nie eine halbe Aktualisierung zurücklassen
            foreach (string datei in Dateien)
                File.Copy(Path.Combine(sicherung, datei), Path.Combine(ordner, datei), true);
            throw;
        }
        return version;
    }

    // Lädt eine Datei aus dem Repository. WebClient steckt in der System.dll, die in Streamer.bot nicht
    // eingebunden ist. Deshalb wird er erst beim Ausführen gesucht, so kompiliert das Script ohne sie.
    private static byte[] Laden(string datei)
    {
        Type typ = Type.GetType("System.Net.WebClient, System, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true);
        object netz = Activator.CreateInstance(typ);
        try
        {
            MethodInfo laden = typ.GetMethod("DownloadData", new[] { typeof(string) });
            return (byte[])laden.Invoke(netz, new object[] { Quelle + datei });
        }
        catch (TargetInvocationException ex)
        {
            // Der eigentliche Fehler steckt im inneren
            string grund = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            throw new Exception("Download von GitHub fehlgeschlagen: " + grund);
        }
        finally
        {
            ((IDisposable)netz).Dispose();
        }
    }
}
