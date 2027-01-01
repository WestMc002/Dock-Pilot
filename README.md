# Dock Pilot

**Deutsch** · [English version](README.en.md)

<table>
  <tr>
    <td><img src="Screenshots/hell.png" alt="Dock, hell"></td>
    <td><img src="Screenshots/dunkel.png" alt="Dock, dunkel"></td>
  </tr>
  <tr>
    <td align="center">Hell</td>
    <td align="center">Dunkel</td>
  </tr>
</table>

Autor: Günther Schoder · [www.westmc002.de](https://www.westmc002.de)

Programmleiste am Bildschirmrand – ein moderner Nachfolger des bekannten RocketDock für Windows 10 und 11. Programme, Dateien, Ordner, Webseiten und Ordnermenüs sind einen Klick entfernt; unter der Maus werden die Symbole fließend größer.

## Funktionen

- **Dock an jedem Bildschirmrand** (oben, unten, links, rechts) auf jedem Bildschirm, scharf bei jeder Skalierung
- **Zoom-Effekte:** Blase (auf Wunsch, ohne dass die Leiste breiter wird), weiche Blase, Lupe, anheben, pulsieren oder aus – frei kombinierbar mit einer Hervorhebung (leuchten, Sockel, Unterstrich, einfärben, kippen, wackeln, federn, Fokus, entsättigen) in einstellbarer Stärke, mit Live-Vorschau in den Einstellungen; passt das Dock nicht auf den Bildschirm, werden die Symbole automatisch kleiner
- **Laufende Programme** werden markiert; ein Klick holt das Fenster nach vorne wie in der Taskleiste (Umschalt + Klick oder Mittelklick startet neu), das Mausrad blättert durch ihre Fenster, will ein Fenster Aufmerksamkeit, hüpft und leuchtet sein Symbol; auf Wunsch erscheinen auch laufende Programme ohne Dock-Eintrag
- **Bis zu drei Docks** – z. B. eines je Bildschirm – mit eigenen Einträgen, eigener Position und Symbolgröße; **Profile** schalten die Einträge aller Docks auf einmal um (wie mehrere Desktops)
- **Tastatursteuerung:** nach dem Tastenkürzel wählen die Pfeiltasten ein Symbol, Enter startet es, die Menütaste öffnet das Kontextmenü; jeder Eintrag kann außerdem ein eigenes globales Tastenkürzel bekommen
- **Fenstervorschau** wie in der Taskleiste: Maus auf ein laufendes Programm zeigt Live-Vorschaubilder seiner Fenster, Klick wechselt dorthin, × schließt
- **Aussehen einstellbar:** Symbole auf Wunsch einheitlich groß (durchsichtiger Rand zählt nicht, Feineinstellung je Symbol), Beschriftung (Schriftart, Größe, fett, Farbe, Schatten), Spiegelung, Deckkraft und Eckenradius der Leiste oder nur Symbole; eigene Symbole, nach Programmnamen zugeordnet
- **Ordnermenüs:** ein Ordner öffnet sich als Menü mit Untermenüs – ideal für Sammlungen von Verknüpfungen (Ersatz für das KkMenu-Docklet); Sortierung frei wählbar, Tippen springt zum Eintrag, hineingezogene Dateien werden als Verknüpfung abgelegt; Schrift- und Symbolgröße, Zeilenabstand, Höchstbreite und -höhe, Dateiendungen, versteckte Dateien, Ausschlussmuster und Öffnen beim Überfahren einstellbar
- **Zuletzt verwendet:** Rechtsklick auf ein Programm öffnet die zuletzt damit verwendeten Dateien (wo vorhanden aus der Sprungliste von Windows); das **Papierkorb**-Symbol zeigt leer/voll, Leeren über das Menü
- **Ziehen und Ablegen:** Programme, Verknüpfungen, Dateien und Ordner aus dem Explorer ins Dock ziehen; Dateien auf ein Programm ziehen öffnet sie damit; Reihenfolge per Ziehen ändern, Symbol aus dem Dock oder Eintrag aus einem Ordnermenü ziehen entfernt es (mit Rückgängig); die Symbole gleiten sanft an ihren Platz
- **Automatisch ausblenden** mit einstellbarer Verzögerung, **verborgen bei Vollbild-Programmen** (Spiele, Videos), **Tastenkürzel** zum Ein- und Ausblenden
- **Windows-11-Design:** Hintergrund wie ein aktives Fenster (Mica), Hell/Dunkel, Windows-Akzentfarbe, Menüs im Windows-11-Stil
- **RocketDock übernehmen:** Einträge, Trennlinien, Ordnermenüs, eigene Symbole, Größen, Position, automatisches Ausblenden und Tastenkürzel aus der `Settings.ini` von RocketDock; Ordner der Ordnermenüs unter „Programme“ kopiert Dock Pilot auf Wunsch in den eigenen Datenordner
- **Sicherung:** Einträge, Einstellungen und Symbole in eine Datei sichern und wiederherstellen, z. B. auf einem zweiten PC
- **Updates:** sieht kurz nach jedem Start (und im laufenden Betrieb alle 6 Stunden) auf GitHub nach einer neuen Version und aktualisiert sich auf Klick selbst – oder ohne Rückfrage, wenn „Automatisch aktualisieren“ eingeschaltet ist (Standard: aus); die Einstellungen bleiben erhalten. Updates sind vom Herausgeber signiert; Dock Pilot installiert nur Pakete mit gültiger Signatur; die Dateien werden in einem Schritt ersetzt, ein unterbrochenes Update lässt sich auf die vorherige Version zurücksetzen
- **Deutsch und Englisch:** Sprache automatisch nach Windows oder in den Einstellungen wählbar; Anleitung in beiden Sprachen (`Anleitung.txt`, `Manual.txt`). Weitere Sprachen für die Oberfläche gerne als Beitrag (Issue)
- **Ohne Installation:** entpacken und starten – die Einstellungen liegen in `%LOCALAPPDATA%\Dock Pilot`

Die ausführliche Anleitung steht in [Anleitung.txt](Anleitung.txt) (Englisch: [Manual.txt](Manual.txt)).

## Installation

1. Das ZIP `Dock-Pilot-<Version>.zip` aus den [Releases](https://github.com/WestMc002/Dock-Pilot/releases) herunterladen.
2. In einen eigenen Ordner mit Schreibrechten entpacken (z. B. `C:\Tools\Dock Pilot`) und `Dock Pilot.exe` starten – keine Installation nötig.
3. Ist RocketDock installiert, bietet Dock Pilot beim ersten Start an, dessen Einträge zu übernehmen. Danach RocketDock beenden und aus dem Autostart nehmen.
4. Optional: in den Einstellungen „Mit Windows starten“ einschalten.

Voraussetzungen: Windows 10 oder 11 mit .NET Framework 4.x (in Windows enthalten).

## Selbst kompilieren

`Erstellen.bat` im Projektordner starten. Sie

- kompiliert mit dem C#-Compiler des .NET Framework 4 (keine weitere Software nötig),
- vergibt die Versionsnummer automatisch (Haupt.Neben.Jahr.MonatTag),
- bewahrt die bisherige EXE auf und sichert das Projekt unter `Backup`,
- fragt am Ende nach „1 Nur Testbau“ oder „2 Release“ (ohne Antwort nach 10 Sekunden 1). „2 Release“ erstellt zusätzlich das signierte Paket und startet eine Test-VM; das geht nur mit dem Signaturschlüssel des Herausgebers, zum Selbstkompilieren reicht „1 Nur Testbau“.

Die Screenshots für diese Seite entstehen mit `"Dock Pilot.exe" --screenshots` (nur Beispieldaten).

## Screenshots

<table>
  <tr>
    <td><img src="Screenshots/vorschau-hell.png" alt="Fenstervorschau, hell"></td>
    <td><img src="Screenshots/vorschau-dunkel.png" alt="Fenstervorschau, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Fenstervorschau</td></tr>
  <tr>
    <td><img src="Screenshots/ordnermenue-hell.png" alt="Ordnermenü, hell"></td>
    <td><img src="Screenshots/ordnermenue-dunkel.png" alt="Ordnermenü, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Ordnermenü</td></tr>
  <tr>
    <td><img src="Screenshots/menue-hell.png" alt="Kontextmenü, hell"></td>
    <td><img src="Screenshots/menue-dunkel.png" alt="Kontextmenü, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Rechtsklick auf einen Eintrag</td></tr>
  <tr>
    <td><img src="Screenshots/einstellungen-hell.png" alt="Einstellungen, hell"></td>
    <td><img src="Screenshots/einstellungen-dunkel.png" alt="Einstellungen, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Einstellungen</td></tr>
  <tr>
    <td><img src="Screenshots/eigenschaften-hell.png" alt="Eigenschaften, hell"></td>
    <td><img src="Screenshots/eigenschaften-dunkel.png" alt="Eigenschaften, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Eigenschaften eines Eintrags</td></tr>
  <tr>
    <td><img src="Screenshots/info-hell.png" alt="Info, hell"></td>
    <td><img src="Screenshots/info-dunkel.png" alt="Info, dunkel"></td>
  </tr>
  <tr><td colspan="2" align="center">Info über Dock Pilot</td></tr>
</table>

## Projektaufbau

| Ordner / Datei | Inhalt |
|---|---|
| `Quellcode` | C#-Quellcode und Manifest |
| `Resources` | eingebettete Ressourcen (Icon, Logo) |
| `Screenshots` | Bilder für diese Seite |
| `Release` | signiertes Release-Paket (ZIP und Manifest) |
| `Erstellen.bat` | Build-Skript |
| `Anleitung.txt` | Anleitung (Deutsch) |
| `Manual.txt` | Anleitung (Englisch) |

## Lizenz

GNU General Public License v3.0 oder später – [LICENSE](LICENSE).

© 2026 Günther Schoder

**Ausnahme:** Das GS-Logo (`Resources/GS-Logo.png`) ist von der GPL ausgenommen. Alle Rechte vorbehalten; es darf nur zusammen mit diesem Programm in unveränderter Form weitergegeben werden.

Dieses Projekt ist ein unabhängiger Nachfolger, angeregt durch RocketDock (Punk Software). Es enthält keinen Code daraus und ist nicht mit Punk Software verbunden; RocketDock ist ein Name von Punk Software. Dock Pilot kann die Einstellungsdatei von RocketDock übernehmen.

Dieses Projekt ist nicht mit Microsoft verbunden und wird nicht von Microsoft unterstützt; Windows ist eine Marke der Microsoft Corporation.
