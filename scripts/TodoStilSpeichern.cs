using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

// Speichert die Einstellungen aus dem Editor und schickt sie sofort an das Overlay.
// Name der Action: genau "Todo Stil speichern". Kein Auslöser, der Editor startet sie.
public class CPHInline
{
    public bool Execute()
    {
        // Derselbe Pfad steht in TodoOverlayStart.cs
        string pfad = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "todo-overlay-stil.json");

        if (!CPH.TryGetArg("overlayStyle", out string text) || string.IsNullOrEmpty(text))
        {
            CPH.LogWarn("Todo Stil: Keine Einstellungen erhalten. Diese Action wird vom Editor gestartet.");
            return false;
        }

        try
        {
            JObject stil = JObject.Parse(text); // Ungültiges gar nicht erst speichern
            lock (string.Intern("TodoStilSperre"))
            {
                File.WriteAllText(pfad, stil.ToString(), Encoding.UTF8);
            }

            var nachricht = new JObject { ["event"] = "todo-style", ["style"] = stil };
            CPH.WebsocketBroadcastJson(nachricht.ToString());
            return true;
        }
        catch (Exception ex)
        {
            CPH.LogError("Todo Stil: Speichern fehlgeschlagen: " + ex.Message);
            return false;
        }
    }
}
