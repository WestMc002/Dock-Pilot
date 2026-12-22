// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DockPilot
{
    /// <summary>
    /// Eigene Einstellungs- und Datendateien („Eigene Dateien speichern“ und „Eigene Einstellungs- und Datendateien
    /// laden“, ab 1.110). Schreiben: über die gemeinsame SafeFile.cs (Hilfsdatei, dann in einem Schritt ersetzen; als
    /// Administrator mit Ordnerprüfung); bei einem Fehler bleibt die bisherige Datei. Lesen: Eine vorhandene, aber nicht
    /// lesbare oder zu große Datei wird gemeldet und bis zum Neustart nicht mehr geschrieben.
    /// </summary>
    internal static class DataFile
    {
        /// <summary>Obergrenze für eine INI-Datei – beim Lesen und beim Schreiben gleich.</summary>
        internal const int MaxIni = 4 * 1024 * 1024;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, string> BlockedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Zeigt eine Meldung an (vom Tray gesetzt, sobald das Dock läuft); darf aus jedem Thread gerufen werden.</summary>
        internal static Action<string> Report;

        // ------------------------------------------------------------------ Lesen

        /// <summary>
        /// Zeilen einer Datei; null nur, wenn es sie nicht gibt. Nicht lesbar oder zu groß: IOException mit dem Grund.
        /// Ist die Datei nur kurz gesperrt (z. B. Virenschutz), wird es bis zu einer halben Sekunde erneut versucht.
        /// </summary>
        internal static string[] ReadLines(string path, Encoding enc)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    string[] lines = SafeIo.ReadLines(path, MaxIni, enc);
                    if (lines == null) throw new InvalidDataException(L.F("Die Datei ist zu groß (mehr als {0} MB).", MaxIni / 1024 / 1024));
                    return lines;
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (InvalidDataException) { throw; }
                catch (IOException) { if (attempt >= 5) throw; }
                Thread.Sleep(100);
            }
        }

        /// <summary>Diese Datei wurde nicht geladen: bis zum Neustart nicht schreiben.</summary>
        internal static bool IsBlocked(string path)
        {
            lock (Gate) return BlockedFiles.ContainsKey(Path.GetFullPath(path));
        }

        /// <summary>Die Einstellungen wurden nicht geladen: auch außerhalb der Datei nichts nach Standardwerten ändern.</summary>
        internal static bool SettingsBlocked
        {
            get { return IsBlocked(Settings.DataPath); }
        }

        /// <summary>Datei als nicht geladen merken und den Grund ins Fehlerprotokoll schreiben; report = auch anzeigen.</summary>
        internal static void Block(string path, string reason, bool report)
        {
            lock (Gate)
            {
                string full = Path.GetFullPath(path);
                if (BlockedFiles.ContainsKey(full)) return; // schon gemeldet
                BlockedFiles[full] = reason;
            }
            Log.Write("Datei lesen", Path.GetFileName(path) + " nicht geladen, wird bis zum Neustart nicht geschrieben: " + reason);
            Action<string> show = Report;
            if (report && show != null)
                show(L.F("Diese Datei konnte nicht gelesen werden:\n{0}\n\n{1}\n\nBis zum nächsten Start speichert Dock Pilot nichts in diese Datei.", path, reason));
        }

        /// <summary>
        /// Beim Start: Einstellungen, Dock-Einträge des aktiven Profils und Fenstergröße prüfen. Ist eine Datei nicht
        /// lesbar, fragen: „Neu beginnen“, „Ohne Speichern weiter“ (Vorauswahl) oder „Beenden“. false = beenden.
        /// </summary>
        internal static bool CheckAtStart()
        {
            if (!CheckOne(Settings.DataPath)) return false;
            Settings s = null;
            if (!SettingsBlocked) try { s = Settings.LoadFrom(Settings.DataPath); } catch { }
            string profile = s != null ? s.Profile : "";
            if (profile.Length > 0 && !Directory.Exists(DockStore.DirectoryOf(profile))) profile = "";
            DockStore.Profile = profile;
            for (int n = 1; n <= Settings.ExtraDocks + 1; n++)
                if (n == 1 || (s != null && s.Extra[n - 2].Enabled))
                    if (!CheckOne(DockStore.FileFor(n))) return false;
            return CheckOne(WindowMemory.FilePath);
        }

        private static bool CheckOne(string path)
        {
            while (true)
            {
                string reason;
                try { ReadLines(path, Encoding.UTF8); return true; }
                catch (Exception ex) { reason = ex.Message; }
                Log.Write("Datei lesen", Path.GetFileName(path) + ": " + reason);
                DialogResult answer = MessageBox.ShowChoice(
                    L.F("Diese Datei konnte nicht gelesen werden:\n{0}\n\n{1}\n\n„Neu beginnen“ legt eine neue Datei an, die alte bleibt daneben erhalten. „Ohne Speichern weiter“ startet mit Standardwerten und lässt die Datei unverändert; Änderungen gehen dann beim Beenden verloren.", path, reason),
                    new[] { L.T("Neu beginnen"), L.T("Ohne Speichern weiter"), L.T("Beenden") },
                    new[] { DialogResult.Yes, DialogResult.No, DialogResult.Abort }, 1, MessageBoxIcon.Warning);
                if (answer == DialogResult.Abort) return false;
                if (answer != DialogResult.Yes) { Block(path, reason, false); return true; }
                try { SetAside(path); return true; }
                catch (Exception ex)
                {
                    Log.Write("Neu beginnen", ex);
                    MessageBox.Show(L.F("Die alte Datei konnte nicht umbenannt werden:\n{0}\n\n{1}", path, ex.Message),
                        AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        /// <summary>„Neu beginnen“: alte Datei in „&lt;Name&gt;-alt-&lt;Datum&gt;“ umbenennen; eine vorhandene wird nie überschrieben.</summary>
        private static void SetAside(string path)
        {
            string dir = Path.GetDirectoryName(path), ext = Path.GetExtension(path);
            string stem = Path.GetFileNameWithoutExtension(path) + "-alt-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string name = stem + ext;
            for (int n = 2; File.Exists(Path.Combine(dir, name)); n++) name = stem + "-" + n.ToString(CultureInfo.InvariantCulture) + ext;
            SafeFile.RenameFile(path, name);
        }

        // ------------------------------------------------------------------ Schreiben

        /// <summary>
        /// INI-Datei schreiben, ohne eine Ausnahme zu werfen. Ein Fehler steht im Fehlerprotokoll und wird je Datei einmal
        /// angezeigt (report). Eine nicht geladene Datei bleibt ohne weitere Meldung unverändert. true = gespeichert.
        /// </summary>
        internal static bool TryWrite(string path, string text, bool report)
        {
            if (IsBlocked(path)) return false;
            try
            {
                Write(path, text);
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Datei speichern", Path.GetFileName(path) + ": " + ex.Message);
                bool first;
                lock (Gate) first = Reported.Add(Path.GetFullPath(path));
                Action<string> show = Report;
                if (report && first && show != null)
                    show(L.F("Diese Datei konnte nicht gespeichert werden:\n{0}\n\n{1}", path, ex.Message));
                return false;
            }
        }

        /// <summary>INI-Datei schreiben (UTF-8 ohne BOM); wirft bei jedem Fehler, auch bei einer nicht geladenen Datei.</summary>
        internal static void Write(string path, string text)
        {
            WriteBytes(path, new UTF8Encoding(false).GetBytes(text), MaxIni);
        }

        /// <summary>
        /// Datei in einem Schritt ersetzen bzw. anlegen. Größer als max (Grenze beim Lesen): nicht schreiben. SafeFile
        /// übernimmt die Zugriffsrechte der bisherigen Datei. Kein Rückfall auf direktes Überschreiben.
        /// </summary>
        internal static void WriteBytes(string path, byte[] data, long max)
        {
            string full = Path.GetFullPath(path);
            lock (Gate)
            {
                string reason;
                if (BlockedFiles.TryGetValue(full, out reason))
                    throw new IOException(L.F("Die Datei konnte beim Start nicht gelesen werden und bleibt bis zum nächsten Start unverändert: {0}", Path.GetFileName(full)));
                if (data.Length > max) throw new IOException(L.F("Die Datei ist zu groß (mehr als {0} MB).", max / 1024 / 1024));
                // eigener Datenordner: fehlende Ordner anlegen, als Administrator nur nach Prüfung; gewählte Ziele: über den Pfad
                bool own = full.StartsWith(Path.GetFullPath(Settings.DataDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                SafeFile.WriteBytes(full, data, true, own);
            }
        }

        /// <summary>Datei über eine Hilfsdatei kopieren (Symbole, Einträge eines neuen Profils), höchstens max Bytes.</summary>
        internal static void Copy(string source, string target, int max)
        {
            byte[] data = SafeIo.ReadBytes(source, (int)Math.Min(max, new FileInfo(source).Length));
            if (data == null) throw new IOException(L.F("Die Datei ist zu groß (mehr als {0} MB).", max / 1024 / 1024));
            WriteBytes(target, data, max);
        }
    }
}
