// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace DockPilot
{
    /// <summary>Programmdaten. AppInfo.Version erzeugt die Erstellen.bat in Quellcode\VersionInfo.cs.</summary>
    public static partial class AppInfo
    {
        public const string Name = "Dock Pilot";

        /// <summary>Angezeigte Version: nur Haupt.Neben (z. B. 1.94); das Datum bleibt intern (Dateiversion, Tooltip im Info-Fenster).</summary>
        public static string DisplayVersion
        {
            get { return ShortVersion(Version); }
        }

        /// <summary>"1.94.2026.1204" → "1.94"; kurze Nummern bleiben unverändert.</summary>
        public static string ShortVersion(string version)
        {
            string[] parts = (version ?? "").Split('.');
            return parts.Length > 2 ? parts[0] + "." + parts[1] : version ?? "";
        }

        public static string ExeDirectory
        {
            get { return Path.GetDirectoryName(Application.ExecutablePath); }
        }

        /// <summary>Deutsche und englische Anleitung neben der EXE (auch im Release-Paket und im Update).</summary>
        public const string ManualGerman = "Anleitung.txt", ManualEnglish = "Manual.txt";

        /// <summary>
        /// Anleitung in der eingestellten Sprache: Deutsch = Anleitung.txt, sonst Manual.txt. Fehlt die Datei
        /// (die englische kommt erst mit dem zweiten Update nach der Umstellung per Update auf den PC), die andere.
        /// </summary>
        public static string ManualPath
        {
            get
            {
                bool german = L.German;
                string path = Path.Combine(ExeDirectory, german ? ManualGerman : ManualEnglish);
                if (File.Exists(path)) return path;
                string other = Path.Combine(ExeDirectory, german ? ManualEnglish : ManualGerman);
                return File.Exists(other) ? other : path;
            }
        }
    }

    internal enum DockEdge { Oben = 0, Unten = 1, Links = 2, Rechts = 3 }

    /// <summary>
    /// Einstellungen, gespeichert als %LOCALAPPDATA%\Dock Pilot\Dock Pilot.ini.
    /// Größen in Pixeln bei 100 % Skalierung (werden mit der Bildschirmskalierung multipliziert).
    /// </summary>
    /// <summary>
    /// Ein weiteres Dock (Dock 2 oder 3): eigene Einträge, eigene Position und Symbolgröße.
    /// Alles andere – Effekte, Beschriftung, Verhalten – gilt für alle Docks gemeinsam.
    /// </summary>
    internal sealed class DockPlace
    {
        public bool Enabled = false;
        public int Monitor = -1;
        public DockEdge Edge = DockEdge.Oben;
        public int EdgeDistance = 0;
        public int CenterPercent = 0;
        public int IconSize = 44;
        public int ZoomSize = 64;

        public DockPlace Clone() { return (DockPlace)MemberwiseClone(); }
    }

    internal sealed class Settings
    {
        /// <summary>Anzahl der weiteren Docks neben dem ersten (Dock 2 und Dock 3).</summary>
        public const int ExtraDocks = 2;
        public DockPlace[] Extra = { new DockPlace { Edge = DockEdge.Oben }, new DockPlace { Edge = DockEdge.Links } };
        public string Profile = "";               // aktives Profil (Zusammenstellung der Einträge aller Docks), leer = Standard
        public bool Derived = false;              // für ein weiteres Dock zusammengesetzt (ForDock): wird nie gespeichert

        public int Monitor = -1;                  // -1 = Hauptbildschirm, sonst Nummer in Screen.AllScreens
        public DockEdge Edge = DockEdge.Unten;
        public int EdgeDistance = 0;              // Abstand zum Bildschirmrand
        public int CenterPercent = 0;             // Zentrierung: -100 = ganz links bzw. oben, 0 = Mitte, 100 = ganz rechts bzw. unten
        public int IconSize = 44;                 // Symbolgröße in Ruhe
        public int ZoomSize = 72;                 // Symbolgröße unter der Maus
        public int ZoomWidth = 2;                 // wie viele Nachbarn mitwachsen
        public int Spacing = 2;                   // Abstand zwischen den Symbolen
        public int LabelSize = 14;                // Beschriftung: Schriftgröße in Pixeln
        public bool LabelBold = true;
        public string LabelFont = "";             // Schriftart der Beschriftung, leer = Windows-Standard (Segoe UI Variable bzw. Segoe UI)
        public int LabelColorMode = 0;            // 0 = weiß, 1 = schwarz, 2 = wie Windows, 3 = Akzentfarbe, 4 = eigene Farbe
        public int LabelCustomColor = 0;          // ARGB, 0 = keine
        public int LabelShadow = 10;              // Schattenstärke (Deckkraft) 0 – 10 (× 10 %)
        public int LabelShadowSize = 3;           // Schattengröße: wie weit der Schatten um die Schrift reicht (1 – 8 px)
        public int ZoomMode = 0;                  // Größen-Effekt: 0 = automatisch, 1 = Blase, 2 = Lupe (fest), 3 = anheben, 4 = aus, 5 = weiche Blase, 10 = pulsieren (6 – 9 und 11 – 15 waren früher die Hervorhebungen, siehe Highlight)
        public bool UniformIcons = false;         // Symbole auf die gleiche sichtbare Größe bringen (IconLook)
        public bool Reflection = false;           // Spiegelung unter den Symbolen (wie RocketDock)
        public bool KeepWidth = true;             // Blase: Leiste bleibt gleich breit (die übrigen Symbole rücken zusammen)
        public int KeepMode = 0;                  // Platz schaffen: 0 = übrige Symbole schrumpfen, 1 = überlappen (bleiben gleich groß)
        public int MinShrink = 50;                // übrige Symbole mindestens so groß bzw. so weit sichtbar (50 – 100 %)
        public int Reserve = 0;                   // zusätzliche Länge der Leiste an beiden Enden (px), Platz für die Blase
        public bool EdgeGrow = true;              // am ersten/letzten Symbol darf die Leiste über ihr Ende hinauswachsen
        public bool ShelfVisible = true;          // Leiste (Hintergrund) anzeigen; aus = nur Symbole
        public int ShelfOpacity = 100;            // Deckkraft der Leiste (10 – 100 %)
        public int ShelfRadius = 8;               // Eckenradius der Leiste oben (0 – 40 px), Windows 11: 8 px wie Fenster und Menüs
        public int ShelfRadiusBottom = 8;         // Eckenradius unten (ab 1.117); fehlt der Wert in der Datei, gilt der obere
        public bool Labels = true;                // Beschriftung beim Überfahren
        public bool ShowRunning = true;           // Punkt unter laufenden Programmen
        public int Highlight = 0;                 // Hervorhebung des Symbols unter der Maus, zusätzlich zum Zoom-Effekt: 0 = keine, 6 = leuchten, 7 = Fokus, 8 = federn, 9 = kippen, 11 = wackeln, 12 = Sockel, 13 = Unterstrich, 14 = entsättigen, 15 = einfärben
        public int EffectStrength = 100;          // Stärke der Hervorhebung in Prozent (20 – 200)
        public bool ShowUnpinned = false;         // laufende Programme ohne Dock-Eintrag vorübergehend am Ende zeigen
        public bool Preview = true;               // Fenstervorschau über laufenden Programmen (wie in der Taskleiste)
        public bool ActivateRunning = true;       // läuft das Programm schon: nur nach vorne holen
        public bool AutoHide = false;
        public int ShowDelay = 350;               // ms am Rand, bis das Dock erscheint
        public int HideDelay = 250;               // ms nach dem Verlassen, bis es verschwindet
        public bool HideOnFullscreen = true;      // bei Vollbild-Programmen (Spiele, Videos) nicht einblenden
        public bool Locked = false;               // Einträge sperren (kein Verschieben per Maus)
        public bool Animate = true;
        /// <summary>Sprache der Oberfläche (INI „Sprache“: Auto, DE, EN).</summary>
        public string Language = L.AutoSetting; // „Auto“ oder Code der Sprache (z. B. „de“, „en“)
        public int AnimSpeed = 1;                 // 0 = schnell, 1 = normal, 2 = langsam (Zoom, Ein-/Ausblenden, Hüpfen)
        public bool AlwaysOnTop = true;           // Bildschirmebene: immer im Vordergrund
        public bool RaiseOnHover = true;          // sonst: Maus über dem Dock holt es nach vorne (nach "Einblenden nach")
        public int HotkeyModifiers = 0;           // MOD_ALT 1, MOD_CONTROL 2, MOD_SHIFT 4, MOD_WIN 8
        public int HotkeyKey = 0;                 // 0 = kein Tastenkürzel
        public bool FirstRun = true;
        public bool UpdateCheck = true;           // kurz nach jedem Start (und alle 6 Stunden) auf GitHub nach neuen Versionen sehen
        public bool AutoInstall = false;          // neue Version ohne Rückfrage installieren, sobald Dock Pilot nicht beschäftigt ist
        // Administratorrechte beim automatischen Update abgelehnt: diese Version nicht mehr von selbst installieren (ab 1.114,
        // Updater.AutoAllowed). Nur lokal: nicht in der Sicherung, zählt nicht als ungespeicherte Änderung.
        public string UpdateDeclined = "";
        public bool KeepOldTask = false;          // alte Aufgabe „Dock Pilot“ (Autostart mit Administratorrechten) behalten, nicht mehr fragen
        public bool KeepFolders = false;          // Ordnermenüs unter „Programme“ lassen, beim Start nicht mehr fragen (LinkFolders)
        public string LastUpdateCheck = "";       // Zeitpunkt der letzten erfolgreichen Prüfung (UTC, ISO 8601)
        public bool NavPinned = true;             // Einstellungsfenster: Navigation angepinnt (wird sofort gespeichert)
        public int MenuFontSize = 95;             // Ordnermenüs: Schriftgröße in Zehntel-Punkt (95 = 9,5 pt wie alle Menüs)
        public int MenuIconSize = 18;             // Ordnermenüs: Symbolgröße in Pixeln bei 100 % (16 = wie alle Menüs)
        public int MenuRowSpacing = 1;            // Ordnermenüs: Zeilenabstand 0 = kompakt, 1 = normal, 2 = luftig
        public int MenuMaxWidth = 0;              // Ordnermenüs: Höchstbreite in Pixeln bei 100 % (0 = unbegrenzt), längere Namen mit „…“
        public int MenuMaxItems = 0;              // Ordnermenüs: höchstens so viele Einträge, danach Bildlauf (0 = bis zum Bildschirmrand)
        public bool MenuExtensions = true;        // Ordnermenüs: Dateiendungen anzeigen (Verknüpfungen immer ohne)
        public bool MenuHidden = false;           // Ordnermenüs: versteckte Dateien und Systemdateien anzeigen
        public bool MenuOpenEntry = false;        // Ordnermenüs: „Ordner öffnen“ oben im Menü
        public int MenuSubDelay = 400;            // Ordnermenüs: Untermenüs öffnen nach … ms (Windows-Standard 400)

        public Settings Clone()
        {
            Settings s = new Settings();
            s.CopyFrom(this);
            return s;
        }

        public void CopyFrom(Settings o)
        {
            Monitor = o.Monitor; Edge = o.Edge; EdgeDistance = o.EdgeDistance; CenterPercent = o.CenterPercent;
            IconSize = o.IconSize; ZoomSize = o.ZoomSize; ZoomWidth = o.ZoomWidth; ZoomMode = o.ZoomMode; Highlight = o.Highlight; EffectStrength = o.EffectStrength; Spacing = o.Spacing; Reflection = o.Reflection; UniformIcons = o.UniformIcons; KeepWidth = o.KeepWidth;
            KeepMode = o.KeepMode; MinShrink = o.MinShrink; Reserve = o.Reserve; EdgeGrow = o.EdgeGrow;
            ShelfVisible = o.ShelfVisible; ShelfOpacity = o.ShelfOpacity; ShelfRadius = o.ShelfRadius; ShelfRadiusBottom = o.ShelfRadiusBottom;
            LabelSize = o.LabelSize; LabelBold = o.LabelBold; LabelFont = o.LabelFont; LabelColorMode = o.LabelColorMode; LabelCustomColor = o.LabelCustomColor; LabelShadow = o.LabelShadow; LabelShadowSize = o.LabelShadowSize;
            Labels = o.Labels; ShowRunning = o.ShowRunning; ShowUnpinned = o.ShowUnpinned; ActivateRunning = o.ActivateRunning; Preview = o.Preview;
            AutoHide = o.AutoHide; ShowDelay = o.ShowDelay; HideDelay = o.HideDelay;
            HideOnFullscreen = o.HideOnFullscreen; Locked = o.Locked; Animate = o.Animate; Language = o.Language;
            AnimSpeed = o.AnimSpeed; AlwaysOnTop = o.AlwaysOnTop; RaiseOnHover = o.RaiseOnHover;
            HotkeyModifiers = o.HotkeyModifiers; HotkeyKey = o.HotkeyKey;
            FirstRun = o.FirstRun; UpdateCheck = o.UpdateCheck; AutoInstall = o.AutoInstall; UpdateDeclined = o.UpdateDeclined ?? ""; KeepOldTask = o.KeepOldTask; KeepFolders = o.KeepFolders; LastUpdateCheck = o.LastUpdateCheck; NavPinned = o.NavPinned;
            MenuFontSize = o.MenuFontSize; MenuIconSize = o.MenuIconSize; MenuRowSpacing = o.MenuRowSpacing; MenuMaxWidth = o.MenuMaxWidth;
            MenuMaxItems = o.MenuMaxItems; MenuExtensions = o.MenuExtensions; MenuHidden = o.MenuHidden; MenuOpenEntry = o.MenuOpenEntry; MenuSubDelay = o.MenuSubDelay;
            for (int i = 0; i < ExtraDocks; i++) Extra[i] = o.Extra[i].Clone();
            Profile = o.Profile;
        }

        /// <summary>
        /// Einstellungen für ein weiteres Dock (2 oder 3): eine Kopie mit dessen Position und Symbolgröße.
        /// Die Kopie lässt sich nicht speichern – gespeichert werden immer die gemeinsamen Einstellungen.
        /// </summary>
        public Settings ForDock(int number)
        {
            Settings c = Clone();
            c.Derived = true;
            int i = number - 2;
            if (i < 0 || i >= ExtraDocks) return c;
            DockPlace p = Extra[i];
            c.Monitor = p.Monitor;
            c.Edge = p.Edge;
            c.EdgeDistance = p.EdgeDistance;
            c.CenterPercent = p.CenterPercent;
            c.IconSize = p.IconSize;
            c.ZoomSize = Math.Max(p.IconSize, p.ZoomSize);
            return c;
        }

        /// <summary>Schriftfarbe der Beschriftung nach Einstellung.</summary>
        public static Color LabelColorFor(int mode, int custom, bool dark, Color accent)
        {
            switch (mode)
            {
                case 1: return Color.Black;
                case 2: return dark ? Color.White : Color.FromArgb(27, 27, 27);
                case 3: return accent;
                case 4: return custom == 0 ? Color.White : Color.FromArgb(255, Color.FromArgb(custom));
                default: return Color.White;
            }
        }

        public bool Vertical
        {
            get { return Edge == DockEdge.Links || Edge == DockEdge.Rechts; }
        }

        /// <summary>Ordner der Laufzeitdaten: %LOCALAPPDATA%\Dock Pilot.</summary>
        public static string DataDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name); }
        }

        public static string DataPath
        {
            get { return Path.Combine(DataDirectory, "Dock Pilot.ini"); }
        }

        /// <summary>
        /// Eigene Symbole (PNG/ICO): Kopien der aus RocketDock übernommenen Symbole und Bilder, die nach dem Namen
        /// des Eintrags oder Programms zugeordnet werden (siehe IconLoader.FromPack).
        /// </summary>
        public static string IconDirectory
        {
            get { return Path.Combine(DataDirectory, "Symbole"); }
        }

        /// <summary>Ordner der Ordnermenüs, die aus „Programme“ übernommen wurden (siehe LinkFolders).</summary>
        public static string LinkDirectory
        {
            get { return Path.Combine(DataDirectory, "Verknüpfungen"); }
        }

        public static Settings Load()
        {
            try { return LoadFrom(DataPath); }
            catch (Exception ex)
            {
                DataFile.Block(DataPath, ex.Message, true); // Standardwerte, aber die Datei bleibt unverändert
                return new Settings();
            }
        }

        /// <summary>Einstellungen aus einer beliebigen Datei (z. B. aus einer Sicherung, bevor sie eingespielt wird).
        /// Fehlt sie: Standardwerte; nicht lesbar oder zu groß: Ausnahme.</summary>
        public static Settings LoadFrom(string path)
        {
            Settings s = new Settings();
            Dictionary<string, string> v = Ini.ReadFlat(path);
            if (v == null) return s;
            s.Monitor = Ini.GetInt(v, "Bildschirm", s.Monitor, -1, 16);
            s.Edge = (DockEdge)Ini.GetInt(v, "Rand", (int)s.Edge, 0, 3);
            s.EdgeDistance = Ini.GetInt(v, "AbstandRand", s.EdgeDistance, 0, 400);
            s.CenterPercent = Ini.GetInt(v, "Zentrierung", s.CenterPercent, -100, 100);
            s.IconSize = Ini.GetInt(v, "Symbolgroesse", s.IconSize, 16, 128);
            s.ZoomSize = Ini.GetInt(v, "Zoomgroesse", s.ZoomSize, 16, 256);
            s.ZoomWidth = Ini.GetInt(v, "Zoombreite", s.ZoomWidth, 1, 6);
            s.ZoomMode = Ini.GetInt(v, "ZoomArt", -1, -1, 15);
            if (s.ZoomMode < 0)
            {
                // ältere Versionen: ZoomEffekt mit 3 = Hervorheben (entfallen), 4 = Anheben, 5 = Aus
                int old = Ini.GetInt(v, "ZoomEffekt", 0, 0, 5);
                s.ZoomMode = old == 3 ? 0 : old > 3 ? old - 1 : old;
            }
            // Hervorhebung: früher ein Wert von ZoomArt, jetzt getrennt wählbar (Größen-Effekt + Hervorhebung)
            bool wasHighlight = s.ZoomMode >= 6 && s.ZoomMode != 10;
            s.Highlight = Ini.GetInt(v, "Hervorhebung", wasHighlight ? s.ZoomMode : 0, 0, 15);
            if (s.Highlight < 6 || s.Highlight == 10) s.Highlight = 0;
            if (wasHighlight) s.ZoomMode = 4;
            s.EffectStrength = Ini.GetInt(v, "EffektStaerke", s.EffectStrength, 20, 200);
            s.Spacing = Ini.GetInt(v, "Symbolabstand", s.Spacing, 0, 30);
            s.LabelSize = Ini.GetInt(v, "SchriftGroesse", s.LabelSize, 9, 32);
            s.LabelBold = Ini.GetBool(v, "SchriftFett", s.LabelBold);
            string font;
            if (v.TryGetValue("Schriftart", out font)) s.LabelFont = (font ?? "").Trim();
            s.LabelColorMode = Ini.GetInt(v, "SchriftFarbe", s.LabelColorMode, 0, 4);
            string lc;
            if (v.TryGetValue("SchriftFarbeEigene", out lc))
            {
                int argb;
                if (int.TryParse(lc.Trim().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out argb)) s.LabelCustomColor = argb;
            }
            s.LabelShadow = Ini.GetInt(v, "SchriftSchatten", s.LabelShadow, 0, 10);
            s.LabelShadowSize = Ini.GetInt(v, "SchriftSchattenGroesse", s.LabelShadowSize, 1, 8);
            s.Labels = Ini.GetBool(v, "Beschriftung", s.Labels);
            s.ShowRunning = Ini.GetBool(v, "LaufendeMarkieren", s.ShowRunning);
            s.ShowUnpinned = Ini.GetBool(v, "LaufendeOhneEintrag", s.ShowUnpinned);
            s.Reflection = Ini.GetBool(v, "Spiegelung", s.Reflection);
            s.UniformIcons = Ini.GetBool(v, "EinheitlicheGroesse", s.UniformIcons);
            s.Preview = Ini.GetBool(v, "Fenstervorschau", s.Preview);
            s.KeepWidth = Ini.GetBool(v, "LeisteGleichBreit", s.KeepWidth);
            s.KeepMode = Ini.GetInt(v, "PlatzSchaffen", s.KeepMode, 0, 1);
            s.MinShrink = Ini.GetInt(v, "KleinsteGroesse", s.MinShrink, 50, 100);
            s.Reserve = Ini.GetInt(v, "Reserve", s.Reserve, 0, 200);
            s.EdgeGrow = Ini.GetBool(v, "AmRandHinauswachsen", s.EdgeGrow);
            s.ShelfVisible = Ini.GetBool(v, "LeisteAnzeigen", s.ShelfVisible);
            s.ShelfOpacity = Ini.GetInt(v, "LeisteDeckkraft", s.ShelfOpacity, 10, 100);
            s.ShelfRadius = Ini.GetInt(v, "LeisteEckenradius", s.ShelfRadius, 0, 40);
            s.ShelfRadiusBottom = Ini.GetInt(v, "LeisteEckenradiusUnten", s.ShelfRadius, 0, 40);
            s.ActivateRunning = Ini.GetBool(v, "LaufendeNachVorne", s.ActivateRunning);
            s.AutoHide = Ini.GetBool(v, "AutomatischAusblenden", s.AutoHide);
            s.ShowDelay = Ini.GetInt(v, "EinblendenNach", s.ShowDelay, 0, 5000);
            s.HideDelay = Ini.GetInt(v, "AusblendenNach", s.HideDelay, 0, 5000);
            s.HideOnFullscreen = Ini.GetBool(v, "VollbildAusblenden", s.HideOnFullscreen);
            s.Locked = Ini.GetBool(v, "Gesperrt", s.Locked);
            s.Animate = Ini.GetBool(v, "Animation", s.Animate);
            string language;
            if (v.TryGetValue("Sprache", out language)) s.Language = L.ParseSetting(language);
            s.AnimSpeed = Ini.GetInt(v, "AnimationTempo", s.AnimSpeed, 0, 2);
            s.AlwaysOnTop = Ini.GetBool(v, "ImmerImVordergrund", s.AlwaysOnTop);
            s.RaiseOnHover = Ini.GetBool(v, "MausHoltNachVorne", s.RaiseOnHover);
            s.HotkeyModifiers = Ini.GetInt(v, "TastenkuerzelZusatz", s.HotkeyModifiers, 0, 15);
            s.HotkeyKey = Ini.GetInt(v, "TastenkuerzelTaste", s.HotkeyKey, 0, 254);
            s.FirstRun = Ini.GetBool(v, "ErsterStart", s.FirstRun);
            s.UpdateCheck = Ini.GetBool(v, "UpdatesPruefen", s.UpdateCheck);
            s.AutoInstall = Ini.GetBool(v, "AutomatischAktualisieren", s.AutoInstall);
            string declined;
            if (v.TryGetValue("UpdateAbgelehnt", out declined)) s.UpdateDeclined = declined.Trim();
            s.MenuFontSize = Ini.GetInt(v, "OrdnermenueSchrift", s.MenuFontSize, 80, 160);
            s.MenuIconSize = Ini.GetInt(v, "OrdnermenueSymbol", s.MenuIconSize, 16, 48);
            s.MenuRowSpacing = Ini.GetInt(v, "OrdnermenueZeilenabstand", s.MenuRowSpacing, 0, 2);
            s.MenuMaxWidth = Ini.GetInt(v, "OrdnermenueBreite", s.MenuMaxWidth, 0, 1200);
            if (s.MenuMaxWidth > 0 && s.MenuMaxWidth < 200) s.MenuMaxWidth = 200;
            s.MenuMaxItems = Ini.GetInt(v, "OrdnermenueEintraege", s.MenuMaxItems, 0, 100);
            if (s.MenuMaxItems > 0 && s.MenuMaxItems < 5) s.MenuMaxItems = 5;
            s.MenuExtensions = Ini.GetBool(v, "OrdnermenueEndungen", s.MenuExtensions);
            s.MenuHidden = Ini.GetBool(v, "OrdnermenueVersteckte", s.MenuHidden);
            s.MenuOpenEntry = Ini.GetBool(v, "OrdnermenueOrdnerOeffnen", s.MenuOpenEntry);
            s.MenuSubDelay = Ini.GetInt(v, "OrdnermenueUntermenueNach", s.MenuSubDelay, 0, 2000);
            s.KeepOldTask = Ini.GetBool(v, "AlteAufgabeBehalten", s.KeepOldTask);
            s.KeepFolders = Ini.GetBool(v, "OrdnerInProgrammeLassen", s.KeepFolders);
            s.NavPinned = Ini.GetBool(v, "NavigationAngepinnt", s.NavPinned);
            s.Profile = CleanProfile(Ini.Get(v, "Profil", ""));
            for (int i = 0; i < ExtraDocks; i++)
            {
                DockPlace p = s.Extra[i];
                string k = "Dock" + (i + 2);
                p.Enabled = Ini.GetBool(v, k + "Aktiv", p.Enabled);
                p.Monitor = Ini.GetInt(v, k + "Bildschirm", p.Monitor, -1, 16);
                // noch nie eingestellt: Dock 2 gegenüber von Dock 1, Dock 3 an einer Seite – nicht genau auf Dock 1
                if (!v.ContainsKey(k + "Rand"))
                    p.Edge = i == 0 ? (DockEdge)((int)s.Edge ^ 1) : ((int)s.Edge >= 2 ? DockEdge.Oben : DockEdge.Links);
                p.Edge = (DockEdge)Ini.GetInt(v, k + "Rand", (int)p.Edge, 0, 3);
                p.EdgeDistance = Ini.GetInt(v, k + "AbstandRand", p.EdgeDistance, 0, 400);
                p.CenterPercent = Ini.GetInt(v, k + "Zentrierung", p.CenterPercent, -100, 100);
                p.IconSize = Ini.GetInt(v, k + "Symbolgroesse", p.IconSize, 16, 128);
                p.ZoomSize = Ini.GetInt(v, k + "Zoomgroesse", p.ZoomSize, 16, 256);
            }
            string last;
            if (v.TryGetValue("LetzteUpdatePruefung", out last)) s.LastUpdateCheck = last.Trim();
            if (s.ZoomSize < s.IconSize) s.ZoomSize = s.IconSize;
            return s;
        }

        public void Save()
        {
            if (Derived) return; // Kopie für ein weiteres Dock
            DataFile.TryWrite(DataPath, ToIniText(), true);
        }

        /// <summary>Wie Save, wirft aber bei einem Fehler („Speichern“ im Einstellungsfenster meldet ihn dort).</summary>
        public void SaveOrThrow()
        {
            if (Derived) return;
            DataFile.Write(DataPath, ToIniText());
        }

        /// <summary>Profilname als Ordnername: ohne unzulässige Zeichen, höchstens 40 Zeichen.</summary>
        public static string CleanProfile(string name)
        {
            name = (name ?? "").Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c.ToString(), "");
            name = name.Trim(' ', '.');
            return name.Length > 40 ? name.Substring(0, 40).Trim() : name;
        }

        /// <summary>Inhalt der Einstellungsdatei (auch zum Vergleichen, ob sich etwas geändert hat).</summary>
        private const string DeclinedKey = "UpdateAbgelehnt=";
        private const string DeclinedNote = "; Version, fuer die beim automatischen Update die Administratorrechte abgelehnt wurden (leer = keine), nicht in der Sicherung";

        /// <summary>Inhalt der Einstellungsdatei für die Sicherung: ohne die Zeilen, die nur auf diesem PC gelten.</summary>
        internal static byte[] ForBackup(byte[] data)
        {
            StringBuilder sb = new StringBuilder();
            string text = Encoding.UTF8.GetString(data); // eine Kennung am Anfang (BOM) bleibt als Zeichen erhalten
            for (int at = 0; at < text.Length; )
            {
                int end = text.IndexOf('\n', at);
                end = end < 0 ? text.Length : end + 1;
                string line = text.Substring(at, end - at), start = line.TrimStart();
                if (!start.StartsWith(DeclinedKey, StringComparison.OrdinalIgnoreCase) && line.TrimEnd() != DeclinedNote) sb.Append(line);
                at = end;
            }
            return new UTF8Encoding(false).GetBytes(sb.ToString());
        }

        public string ToIniText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; Dock Pilot " + AppInfo.Version + " - Einstellungen (Groessen in Pixel bei 100 % Skalierung)");
            sb.AppendLine("[Position]");
            sb.AppendLine("; -1 = Hauptbildschirm, sonst Nummer ab 0");
            sb.AppendLine("Bildschirm=" + Monitor);
            sb.AppendLine("; 0 = oben, 1 = unten, 2 = links, 3 = rechts");
            sb.AppendLine("Rand=" + (int)Edge);
            sb.AppendLine("AbstandRand=" + EdgeDistance);
            sb.AppendLine("; Zentrierung in Prozent: -100 = ganz links bzw. oben, 0 = Mitte, 100 = ganz rechts bzw. unten");
            sb.AppendLine("Zentrierung=" + CenterPercent);
            sb.AppendLine("; 1 = immer im Vordergrund; sonst holt die Maus das Dock nach vorne, wenn MausHoltNachVorne = 1");
            sb.AppendLine("ImmerImVordergrund=" + B(AlwaysOnTop));
            sb.AppendLine("MausHoltNachVorne=" + B(RaiseOnHover));
            sb.AppendLine("[Symbole]");
            sb.AppendLine("Symbolgroesse=" + IconSize);
            sb.AppendLine("Zoomgroesse=" + ZoomSize);
            sb.AppendLine("Zoombreite=" + ZoomWidth);
            sb.AppendLine("; Groessen-Effekt: 0 automatisch, 1 Blase, 2 Lupe, 3 anheben, 4 aus, 5 weiche Blase, 10 pulsieren");
            sb.AppendLine("ZoomArt=" + ZoomMode);
            sb.AppendLine("; 0 = keine, 6 = leuchten, 7 = Fokus, 8 = federn, 9 = kippen, 11 = wackeln, 12 = Sockel, 13 = Unterstrich, 14 = entsaettigen, 15 = einfaerben");
            sb.AppendLine("Hervorhebung=" + Highlight);
            sb.AppendLine("; Staerke der Hervorhebung in Prozent (20 - 200)");
            sb.AppendLine("EffektStaerke=" + EffectStrength);
            sb.AppendLine("Symbolabstand=" + Spacing);
            sb.AppendLine("[Beschriftung]");
            sb.AppendLine("SchriftGroesse=" + LabelSize);
            sb.AppendLine("SchriftFett=" + B(LabelBold));
            sb.AppendLine("; leer = Windows-Standard");
            sb.AppendLine("Schriftart=" + LabelFont);
            sb.AppendLine("; 0 = weiss, 1 = schwarz, 2 = wie Windows, 3 = Akzentfarbe, 4 = eigene Farbe (SchriftFarbeEigene als ARGB hex)");
            sb.AppendLine("SchriftFarbe=" + LabelColorMode);
            sb.AppendLine("SchriftFarbeEigene=" + (LabelCustomColor == 0 ? "" : LabelCustomColor.ToString("X8")));
            sb.AppendLine("; Schatten 0 - 10 (mal 10 %)");
            sb.AppendLine("SchriftSchatten=" + LabelShadow);
            sb.AppendLine("SchriftSchattenGroesse=" + LabelShadowSize);
            sb.AppendLine("Beschriftung=" + B(Labels));
            sb.AppendLine("LaufendeMarkieren=" + B(ShowRunning));
            sb.AppendLine("LaufendeOhneEintrag=" + B(ShowUnpinned));
            sb.AppendLine("Spiegelung=" + B(Reflection));
            sb.AppendLine("EinheitlicheGroesse=" + B(UniformIcons));
            sb.AppendLine("Fenstervorschau=" + B(Preview));
            sb.AppendLine("LeisteGleichBreit=" + B(KeepWidth));
            sb.AppendLine("; 0 schrumpfen, 1 überlappen");
            sb.AppendLine("PlatzSchaffen=" + KeepMode);
            sb.AppendLine("KleinsteGroesse=" + MinShrink);
            sb.AppendLine("Reserve=" + Reserve);
            sb.AppendLine("AmRandHinauswachsen=" + B(EdgeGrow));
            sb.AppendLine("LeisteAnzeigen=" + B(ShelfVisible));
            sb.AppendLine("LeisteDeckkraft=" + ShelfOpacity);
            sb.AppendLine("LeisteEckenradius=" + ShelfRadius);
            sb.AppendLine("LeisteEckenradiusUnten=" + ShelfRadiusBottom);
            sb.AppendLine("[Verhalten]");
            sb.AppendLine("LaufendeNachVorne=" + B(ActivateRunning));
            sb.AppendLine("AutomatischAusblenden=" + B(AutoHide));
            sb.AppendLine("EinblendenNach=" + ShowDelay);
            sb.AppendLine("AusblendenNach=" + HideDelay);
            sb.AppendLine("VollbildAusblenden=" + B(HideOnFullscreen));
            sb.AppendLine("Gesperrt=" + B(Locked));
            sb.AppendLine("Animation=" + B(Animate));
            sb.AppendLine("Sprache=" + L.ParseSetting(Language));
            sb.AppendLine("; 0 = schnell, 1 = normal, 2 = langsam");
            sb.AppendLine("AnimationTempo=" + AnimSpeed);
            sb.AppendLine("; Zusatztasten: 1 = Alt, 2 = Strg, 4 = Umschalt, 8 = Windows (addiert); Taste als virtueller Tastencode, 0 = aus");
            sb.AppendLine("TastenkuerzelZusatz=" + HotkeyModifiers);
            sb.AppendLine("TastenkuerzelTaste=" + HotkeyKey);
            sb.AppendLine("[Allgemein]");
            sb.AppendLine("ErsterStart=" + B(FirstRun));
            sb.AppendLine("; Kurz nach jedem Start (und alle 6 Stunden) auf GitHub nach einer neuen Version sehen (1 = ja)");
            sb.AppendLine("UpdatesPruefen=" + B(UpdateCheck));
            sb.AppendLine("; Neue Version ohne Rueckfrage installieren, sobald Dock Pilot nicht beschaeftigt ist (1 = ja)");
            sb.AppendLine("AutomatischAktualisieren=" + B(AutoInstall));
            sb.AppendLine(DeclinedNote);
            sb.AppendLine(DeclinedKey + (UpdateDeclined ?? "").Replace("\r", "").Replace("\n", ""));
            sb.AppendLine("; Alte Aufgabe \"Dock Pilot\" (Autostart mit Administratorrechten) behalten und nicht mehr nachfragen (1 = ja)");
            sb.AppendLine("AlteAufgabeBehalten=" + B(KeepOldTask));
            sb.AppendLine("; Ordner der Ordnermenues unter \"Programme\" lassen und beim Start nicht mehr nachfragen (1 = ja)");
            sb.AppendLine("OrdnerInProgrammeLassen=" + B(KeepFolders));
            sb.AppendLine("LetzteUpdatePruefung=" + LastUpdateCheck);
            sb.AppendLine("NavigationAngepinnt=" + B(NavPinned));
            sb.AppendLine("; aktives Profil (Einträge aller Docks), leer = Standard");
            sb.AppendLine("Profil=" + Profile);
            sb.AppendLine("[Ordnermenues]");
            sb.AppendLine("; Schriftgroesse in Zehntel-Punkt (95 = 9,5 pt), Symbolgroesse in Pixeln bei 100 % (16 - 48)");
            sb.AppendLine("OrdnermenueSchrift=" + MenuFontSize);
            sb.AppendLine("OrdnermenueSymbol=" + MenuIconSize);
            sb.AppendLine("; Zeilenabstand 0 = kompakt, 1 = normal, 2 = luftig; Breite in Pixeln und Eintraege: 0 = unbegrenzt");
            sb.AppendLine("OrdnermenueZeilenabstand=" + MenuRowSpacing);
            sb.AppendLine("OrdnermenueBreite=" + MenuMaxWidth);
            sb.AppendLine("OrdnermenueEintraege=" + MenuMaxItems);
            sb.AppendLine("OrdnermenueEndungen=" + B(MenuExtensions));
            sb.AppendLine("OrdnermenueVersteckte=" + B(MenuHidden));
            sb.AppendLine("OrdnermenueOrdnerOeffnen=" + B(MenuOpenEntry));
            sb.AppendLine("; Untermenues oeffnen nach ... ms (Windows-Standard 400)");
            sb.AppendLine("OrdnermenueUntermenueNach=" + MenuSubDelay);
            sb.AppendLine("[WeitereDocks]");
            sb.AppendLine("; Dock 2 und 3: eigene Einträge (Dock2.ini, Dock3.ini), eigene Position und Symbolgröße");
            for (int i = 0; i < ExtraDocks; i++)
            {
                DockPlace p = Extra[i];
                string k = "Dock" + (i + 2);
                sb.AppendLine(k + "Aktiv=" + B(p.Enabled));
                sb.AppendLine(k + "Bildschirm=" + p.Monitor);
                sb.AppendLine(k + "Rand=" + (int)p.Edge);
                sb.AppendLine(k + "AbstandRand=" + p.EdgeDistance);
                sb.AppendLine(k + "Zentrierung=" + p.CenterPercent);
                sb.AppendLine(k + "Symbolgroesse=" + p.IconSize);
                sb.AppendLine(k + "Zoomgroesse=" + p.ZoomSize);
            }
            return sb.ToString();
        }

        private static string B(bool b) { return b ? "1" : "0"; }
    }

    internal enum ItemKind { Programm, Trennlinie, Ordnermenue }

    /// <summary>Ein Eintrag im Dock: Programm/Datei/Ordner/Webseite, Trennlinie oder Ordnermenü.</summary>
    internal sealed class DockItem
    {
        public ItemKind Kind = ItemKind.Programm;
        public string Title = "";
        public string Command = "";       // Programm, Datei, Ordner, Netzwerkpfad, Webadresse oder Shell-Pfad (::{…})
        public string Arguments = "";
        public string WorkingDirectory = "";
        public string Icon = "";          // leer = Symbol des Ziels; sonst "Datei" oder "Datei?Index" (Index < 0 = Ressourcen-Nummer)
        public int ShowCmd = 0;           // 0 = normal, 1 = minimiert, 2 = maximiert
        public bool RunAsAdmin = false;
        public string Folder = "";        // nur Ordnermenü
        public bool FoldersFirst = true;  // nur Ordnermenü: Unterordner zuerst
        public bool FilesOnly = false;    // nur Ordnermenü: keine Unterordner anzeigen
        public int Sort = 0;              // nur Ordnermenü: 0 Name A–Z, 1 Name Z–A, 2 neueste zuerst, 3 älteste zuerst, 4 eigene Reihenfolge
        public string Order = "";         // nur Ordnermenü, eigene Reihenfolge: Pfade relativ zum Ordner, getrennt mit „|“
        public string Exclude = "";       // nur Ordnermenü: nicht anzeigen, Muster getrennt mit „;“ (z. B. „*.tmp; *.bak“)
        public bool HideEmpty = false;    // nur Ordnermenü: leere Unterordner ausblenden
        public bool OpenOnHover = false;  // nur Ordnermenü: schon beim Überfahren im Dock öffnen (statt per Klick)
        public int HotkeyModifiers = 0;   // eigenes Tastenkürzel: startet den Eintrag bzw. holt sein Fenster nach vorne (wie ein Klick)
        public int HotkeyKey = 0;         // 0 = keins
        public int IconScale = 100;       // Feineinstellung der Symbolgröße in Prozent (70 – 130)
        public int PreviewScale = 0;      // noch nicht gespeicherte Feineinstellung aus dem Einstellungsfenster, 0 = keine
        public bool Temp = false;         // laufendes Programm ohne eigenen Eintrag: nur vorübergehend im Dock, wird nicht gespeichert

        public DockItem Clone()
        {
            return (DockItem)MemberwiseClone();
        }

        public bool IsSeparator { get { return Kind == ItemKind.Trennlinie; } }
    }

    /// <summary>Die Einträge des Docks, gespeichert als %LOCALAPPDATA%\Dock Pilot\Dock.ini (ein Abschnitt je Eintrag).</summary>
    internal static class DockStore
    {
        /// <summary>Aktives Profil (leer = Standard): bestimmt, aus welchem Ordner die Einträge aller Docks kommen.</summary>
        public static string Profile = "";

        /// <summary>Ordner aller Profile außer dem Standardprofil (je Profil ein Unterordner).</summary>
        public static string ProfilesDirectory
        {
            get { return Path.Combine(Settings.DataDirectory, "Profile"); }
        }

        /// <summary>Ordner mit den Einträgen eines Profils (leer = Standard: der Datenordner selbst).</summary>
        public static string DirectoryOf(string profile)
        {
            return string.IsNullOrEmpty(profile) ? Settings.DataDirectory : Path.Combine(ProfilesDirectory, profile);
        }

        /// <summary>Datei mit den Einträgen eines Docks im aktiven Profil: Dock.ini, Dock2.ini, Dock3.ini.</summary>
        public static string FileFor(int dock)
        {
            return FileFor(Profile, dock);
        }

        /// <summary>Datei mit den Einträgen eines Docks in einem bestimmten Profil.</summary>
        public static string FileFor(string profile, int dock)
        {
            return Path.Combine(DirectoryOf(profile), dock <= 1 ? "Dock.ini" : "Dock" + dock + ".ini");
        }

        /// <summary>Namen der vorhandenen Profile (ohne das Standardprofil), sortiert.</summary>
        public static List<string> Profiles()
        {
            List<string> list = new List<string>();
            try
            {
                if (Directory.Exists(ProfilesDirectory))
                    foreach (string d in Directory.GetDirectories(ProfilesDirectory)) list.Add(Path.GetFileName(d));
            }
            catch { }
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return list;
        }

        public static string FilePath
        {
            get { return FileFor(1); }
        }

        public static bool Exists
        {
            get { return File.Exists(FilePath); }
        }

        public static bool ExistsFor(int dock)
        {
            return File.Exists(FileFor(dock));
        }

        public static List<DockItem> Load()
        {
            return Load(1);
        }

        public static List<DockItem> Load(int dock)
        {
            string path = FileFor(dock);
            try
            {
                List<KeyValuePair<string, Dictionary<string, string>>> sections = Ini.ReadSections(path);
                return sections == null ? new List<DockItem>() : ParseItems(sections);
            }
            catch (Exception ex)
            {
                DataFile.Block(path, ex.Message, true); // keine Einträge, aber die Datei bleibt unverändert
                return new List<DockItem>();
            }
        }

        /// <summary>Einträge aus den Abschnitten einer Dock.ini (auch für die Vorschau einer Sicherung).</summary>
        public static List<DockItem> ParseItems(List<KeyValuePair<string, Dictionary<string, string>>> sections)
        {
            List<DockItem> list = new List<DockItem>();
            foreach (KeyValuePair<string, Dictionary<string, string>> sec in sections)
            {
                if (!sec.Key.StartsWith("Eintrag", StringComparison.OrdinalIgnoreCase)) continue;
                Dictionary<string, string> v = sec.Value;
                DockItem it = new DockItem();
                string art = Ini.Get(v, "Art", "Programm").ToLowerInvariant();
                it.Kind = art.StartsWith("trenn") ? ItemKind.Trennlinie : art.StartsWith("ordner") ? ItemKind.Ordnermenue : ItemKind.Programm;
                it.Title = Ini.Get(v, "Name", "");
                it.Command = Ini.Get(v, "Ziel", "");
                it.Arguments = Ini.Get(v, "Parameter", "");
                it.WorkingDirectory = Ini.Get(v, "AusfuehrenIn", "");
                it.Icon = Ini.Get(v, "Symbol", "");
                it.IconScale = Ini.GetInt(v, "Symbolskala", 100, IconLook.MinScale, IconLook.MaxScale);
                it.ShowCmd = Ini.GetInt(v, "Fenster", 0, 0, 2);
                it.RunAsAdmin = Ini.GetBool(v, "AlsAdministrator", false);
                it.Folder = Ini.Get(v, "Ordner", "");
                it.FoldersFirst = Ini.GetBool(v, "OrdnerZuerst", true);
                it.FilesOnly = Ini.GetBool(v, "NurDateien", false);
                it.Sort = Ini.GetInt(v, "Sortierung", 0, 0, 4);
                it.Order = Ini.Get(v, "Reihenfolge", "");
                it.Exclude = Ini.Get(v, "Ausschliessen", "");
                it.HideEmpty = Ini.GetBool(v, "LeereAusblenden", false);
                it.OpenOnHover = Ini.GetBool(v, "BeimUeberfahren", false);
                it.HotkeyModifiers = Ini.GetInt(v, "KuerzelZusatz", 0, 0, 15);
                it.HotkeyKey = Ini.GetInt(v, "KuerzelTaste", 0, 0, 255);
                list.Add(it);
            }
            return list;
        }

        public static void Save(List<DockItem> items)
        {
            Save(items, 1);
        }

        public static void Save(List<DockItem> items, int dock)
        {
            DataFile.TryWrite(FileFor(dock), Serialize(items), true);
        }

        /// <summary>Text einer Dock.ini mit diesen Einträgen.</summary>
        public static string Serialize(List<DockItem> items)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; Dock Pilot - Eintraege im Dock (Reihenfolge = Reihenfolge der Abschnitte)");
            sb.AppendLine("; Art: Programm, Trennlinie oder Ordnermenue. Symbol: leer = Symbol des Ziels, sonst Datei oder Datei?Index");
            int number = 0;
            for (int i = 0; i < items.Count; i++)
            {
                DockItem it = items[i];
                if (it.Temp) continue; // nur vorübergehend im Dock
                sb.AppendLine();
                sb.AppendLine("[Eintrag" + (++number).ToString("000") + "]");
                if (it.Kind == ItemKind.Trennlinie)
                {
                    sb.AppendLine("Art=Trennlinie");
                    continue;
                }
                sb.AppendLine("Art=" + (it.Kind == ItemKind.Ordnermenue ? "Ordnermenue" : "Programm"));
                sb.AppendLine("Name=" + Ini.Clean(it.Title));
                if (it.Kind == ItemKind.Ordnermenue)
                {
                    sb.AppendLine("Ordner=" + Ini.Clean(it.Folder));
                    sb.AppendLine("OrdnerZuerst=" + (it.FoldersFirst ? "1" : "0"));
                    sb.AppendLine("NurDateien=" + (it.FilesOnly ? "1" : "0"));
                    sb.AppendLine("Sortierung=" + it.Sort);
                    if (it.Order.Length > 0) sb.AppendLine("Reihenfolge=" + Ini.Clean(it.Order));
                    if (it.Exclude.Length > 0) sb.AppendLine("Ausschliessen=" + Ini.Clean(it.Exclude));
                    if (it.HideEmpty) sb.AppendLine("LeereAusblenden=1");
                    if (it.OpenOnHover) sb.AppendLine("BeimUeberfahren=1");
                }
                else
                {
                    sb.AppendLine("Ziel=" + Ini.Clean(it.Command));
                    sb.AppendLine("Parameter=" + Ini.Clean(it.Arguments));
                    sb.AppendLine("AusfuehrenIn=" + Ini.Clean(it.WorkingDirectory));
                    sb.AppendLine("Fenster=" + it.ShowCmd);
                    sb.AppendLine("AlsAdministrator=" + (it.RunAsAdmin ? "1" : "0"));
                }
                sb.AppendLine("Symbol=" + Ini.Clean(it.Icon));
                if (it.IconScale != 100) sb.AppendLine("Symbolskala=" + it.IconScale);
                if (it.HotkeyKey > 0)
                {
                    sb.AppendLine("KuerzelZusatz=" + it.HotkeyModifiers);
                    sb.AppendLine("KuerzelTaste=" + it.HotkeyKey);
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>Einfache INI-Dateien (UTF-8).</summary>
    internal static class Ini
    {
        // Lesen: null = Datei fehlt; nicht lesbar oder zu groß = Ausnahme (nie still leere Werte, siehe DataFile)

        public static Dictionary<string, string> ReadFlat(string path)
        {
            string[] lines = DataFile.ReadLines(path, Encoding.UTF8);
            if (lines == null) return null;
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("[")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return values;
        }

        public static List<KeyValuePair<string, Dictionary<string, string>>> ReadSections(string path)
        {
            return ReadSections(path, Encoding.UTF8);
        }

        public static List<KeyValuePair<string, Dictionary<string, string>>> ReadSections(string path, Encoding enc)
        {
            string[] lines = DataFile.ReadLines(path, enc);
            return lines == null ? null : ParseSections(lines);
        }

        /// <summary>Abschnitte aus den Zeilen einer INI-Datei.</summary>
        public static List<KeyValuePair<string, Dictionary<string, string>>> ParseSections(IEnumerable<string> lines)
        {
            List<KeyValuePair<string, Dictionary<string, string>>> list = new List<KeyValuePair<string, Dictionary<string, string>>>();
            Dictionary<string, string> current = null;
            {
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        list.Add(new KeyValuePair<string, Dictionary<string, string>>(line.Substring(1, line.Length - 2), current));
                        continue;
                    }
                    if (current == null) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    current[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            return list;
        }

        public static string Clean(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        public static string Get(Dictionary<string, string> v, string key, string def)
        {
            string s;
            return v.TryGetValue(key, out s) ? s : def;
        }

        public static int GetInt(Dictionary<string, string> v, string key, int def, int min, int max)
        {
            string s;
            int i;
            if (v.TryGetValue(key, out s) && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i))
                return Math.Max(min, Math.Min(max, i));
            return def;
        }

        public static bool GetBool(Dictionary<string, string> v, string key, bool def)
        {
            string s;
            if (!v.TryGetValue(key, out s)) return def;
            s = s.Trim().ToLowerInvariant();
            return s == "1" || s == "true" || s == "ja";
        }
    }
}
