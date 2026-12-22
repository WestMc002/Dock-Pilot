// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;

namespace DockPilot
{
    /// <summary>
    /// Fehlerprotokoll Fehler.log im Datenordner (wie Wake on LAN). Schreibt nur bei Fehlern,
    /// wirft selbst nie eine Ausnahme und benennt die Datei ab 256 KB in Fehler.alt.log um.
    /// </summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        private const long MaxBytes = 256 * 1024;

        public static string FilePath
        {
            get { return Path.Combine(Settings.DataDirectory, "Fehler.log"); }
        }

        public static void Write(string area, string text)
        {
            if (Demo.Active) return;
            try
            {
                lock (Gate)
                {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + AppInfo.Version + "  " + area + ": " +
                        (text ?? "").Replace("\r\n", " | ").Replace('\n', ' ').Replace('\r', ' ');
                    // ab 256 KB vorher in Fehler.alt.log umbenennen; nie über eine Verknüpfung oder einen umgeleiteten Ordner
                    SafeFile.Append(FilePath, line + Environment.NewLine, MaxBytes, "Fehler.alt.log");
                }
            }
            catch { }
        }

        public static void Write(string area, Exception ex)
        {
            if (ex == null) return;
            Write(area, ex.GetType().Name + ": " + ex.Message + " | " + (ex.StackTrace ?? "").Trim());
        }
    }
}