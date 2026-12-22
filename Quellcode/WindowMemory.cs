// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DockPilot
{
    /// <summary>
    /// Größe und Bildschirm des Einstellungsfensters („Design › Fenstergröße und -position“, „Veränderbare Fenster“).
    /// Steht nur auf diesem PC in „Fenster.ini“ im Datenordner: nicht in „Dock Pilot.ini“, nicht in Sicherungen,
    /// zählt nicht als ungespeicherte Änderung. Der Screenshot-Modus liest und schreibt nichts.
    /// Größe ohne Skalierung (Pixel bei 100 %), ohne Hinweisleiste; Position nur mit „Fensterposition merken“.
    /// </summary>
    internal sealed class WindowMemory
    {
        /// <summary>Layout-Version: eine höhere Zahl verwirft die gespeicherte Größe einmal (nach größeren Umbauten).</summary>
        private const int LayoutVersion = 1;

        public int Width, Height;                 // Innenmaß ohne Skalierung, 0 = Standardgröße
        public bool Maximized;
        public string Screen = "";                // Gerätename des Bildschirms beim letzten Schließen
        public bool RememberPosition;             // Schalter „Fensterposition merken“ (Standard aus)
        public bool HasPosition;
        public int X, Y;                          // linke obere Ecke in Bildschirmpixeln (nur mit RememberPosition)

        internal static string FilePath
        {
            get { return Path.Combine(Settings.DataDirectory, "Fenster.ini"); }
        }

        public static WindowMemory Load()
        {
            WindowMemory m = new WindowMemory();
            if (Demo.Active) return m;
            try
            {
                System.Collections.Generic.Dictionary<string, string> v = Ini.ReadFlat(FilePath);
                if (v == null) return m;
                m.RememberPosition = Ini.GetBool(v, "PositionMerken", false);
                if (Ini.GetInt(v, "Layout", 0, 0, 1000) != LayoutVersion) return m; // Größe einmal verwerfen
                m.Width = Ini.GetInt(v, "Breite", 0, 0, 20000);
                m.Height = Ini.GetInt(v, "Hoehe", 0, 0, 20000);
                m.Maximized = Ini.GetBool(v, "Maximiert", false);
                m.Screen = Ini.Clean(Ini.Get(v, "Bildschirm", ""));
                m.HasPosition = v.ContainsKey("Links") && v.ContainsKey("Oben");
                m.X = Ini.GetInt(v, "Links", 0, -100000, 100000);
                m.Y = Ini.GetInt(v, "Oben", 0, -100000, 100000);
            }
            catch (Exception ex) { DataFile.Block(FilePath, ex.Message, false); } // Standardgröße, Datei bleibt unverändert
            return m;
        }

        public void Save()
        {
            if (Demo.Active) return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; Einstellungsfenster: nur dieser PC, nicht in Sicherungen. Groesse in Pixeln bei 100 %.");
            sb.AppendLine("[Einstellungsfenster]");
            sb.AppendLine("Layout=" + LayoutVersion.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Breite=" + Width.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Hoehe=" + Height.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Maximiert=" + (Maximized ? "1" : "0"));
            sb.AppendLine("Bildschirm=" + Ini.Clean(Screen));
            sb.AppendLine("PositionMerken=" + (RememberPosition ? "1" : "0"));
            if (RememberPosition && HasPosition)
            {
                sb.AppendLine("Links=" + X.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Oben=" + Y.ToString(CultureInfo.InvariantCulture));
            }
            DataFile.TryWrite(FilePath, sb.ToString(), false); // nur Fenstergröße: Fehler nur ins Protokoll
        }
    }
}
