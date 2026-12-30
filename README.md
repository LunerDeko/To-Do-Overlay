# To-Do-Overlay

To-Do-Listen und Timer für OBS, gesteuert über Streamer.bot.

- `todo-editor.html`: Editor für Aussehen, Timer und Befehle
- `todo-overlay.html`: Overlay für die Browserquellen in OBS
- `scripts/`: C#-Code für die Actions in Streamer.bot
- `version.json`: aktuelle Version und Neuerungen, damit der Editor Updates findet

## Updates

Der Editor sucht beim Öffnen nach einer neuen Version. **Update installieren** lädt beide HTML-Dateien über die Streamer.bot-Action `Todo Update` herunter und sichert vorher die alten.

Die C#-Scripts ersetzt man in Streamer.bot von Hand. Der Editor zeigt an, welche nach einem Update neu sind, und kopiert den Code per Knopf.

## Actions in Streamer.bot

Je Script eine Action mit der Sub-Action **Execute C# Code**. Vor dem Kompilieren unter **References** auf **Find Refs** klicken. Der WebSocket-Server läuft auf `127.0.0.1`, Port `6968`, ohne Authentication.

| Script | Name der Action | Auslöser |
| --- | --- | --- |
| `TodoOverlayStart.cs` | genau `Todo Overlay Start` | keiner |
| `TodoStilSpeichern.cs` | genau `Todo Stil speichern` | keiner |
| `TodoUpdate.cs` | genau `Todo Update` | keiner |
| `TodoTimer.cs` | genau `Todo Timer` | !timerplay, !timerpause, !timerskip, !timerlang, !timerreset, !timer |
| `AufgabenHinzufuegen.cs` | `Aufgaben hinzufügen` | !task |
| `AufgabenBacklog.cs` | `Aufgaben anzeigen` | !backlog |
| `AufgabenAbhaken.cs` | `Aufgaben abhaken` | !done |
| `AufgabenLoeschen.cs` | `Aufgaben löschen` | !del |
| `AufgabenVerstecken.cs` | `Aufgaben verstecken` | !hide |
| `AufgabenReset.cs` | `Aufgaben leeren` | !clear |
| `AufgabenFarbe.cs` | `Aufgaben Farbe` | Kanalpunkte-Belohnung |

## Neue Version veröffentlichen

1. In beiden HTML-Dateien die Nummer bei `<meta name="todo-version" content="…">` erhöhen.
2. In `version.json` dieselbe Nummer bei `version` eintragen und oben in `verlauf` einen Eintrag ergänzen. Unter `scripts` stehen Scripts, die in Streamer.bot von Hand ersetzt werden müssen.
3. Alle geänderten Dateien zusammen hochladen.
