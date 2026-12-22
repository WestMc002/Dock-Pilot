// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace DockPilot
{
    internal static class Program
    {
        /// <summary>Versuchskennung aus „--nach-update &lt;Kennung&gt;“ (ab 1.71), sonst null.</summary>
        internal static string UpdateAttempt;

        /// <summary>„--aktualisieren“: Dock Pilot lief mit Administratorrechten und hat sich für das Update mit normalen
        /// Rechten neu gestartet – nach dem Start ohne weitere Rückfrage aktualisieren.</summary>
        internal static bool InstallNow;

        /// <summary>Nach „--aktualisieren“ mit übernommenem Auftrag: Version und SHA-256 (aus dem signierten Manifest) des
        /// Release, dem in der alten Instanz zugestimmt wurde. Nur genau dieses Release wird ohne Rückfrage installiert.</summary>
        internal static string ApprovedVersion, ApprovedSha256;

        /// <summary>„--aktualisieren“, aber das Ende der alten Instanz ließ sich nicht bestätigen: nicht installieren.</summary>
        internal static bool OldInstanceUnclear;

        [STAThread]
        private static int Main(string[] args)
        {
            // Screenshots für GitHub: eigener Lauf ohne Dock, Tray-Symbol und Einzelinstanz-Sperre
            if (args.Length > 0 && string.Equals(args[0], "--screenshots", StringComparison.OrdinalIgnoreCase))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                L.Set("de"); // Screenshots für GitHub immer deutsch
                string dir = args.Length > 1 ? args[1] : Path.Combine(AppInfo.ExeDirectory, "Screenshots");
                return Demo.RunScreenshots(dir) ? 0 : 1;
            }

            // Sprache für Meldungen vor dem Start des Docks (die Einstellung liest TrayContext erneut)
            try { L.Set(Settings.LoadFrom(Settings.DataPath).Language); }
            catch { L.Set(L.AutoSetting); }

            // Neustart durch das Update-Skript: warten, bis sich die alte Instanz beendet hat
            bool afterUpdate = Array.Exists(args, a => string.Equals(a, "--nach-update", StringComparison.OrdinalIgnoreCase));
            // ab 1.71 folgt die Versuchskennung (32 Hex-Zeichen): nur das Ergebnis genau dieses Versuchs lesen
            int at = Array.FindIndex(args, a => string.Equals(a, "--nach-update", StringComparison.OrdinalIgnoreCase));
            if (at >= 0 && at + 1 < args.Length && Updater.IsAttemptId(args[at + 1])) UpdateAttempt = args[at + 1];
            // „--aktualisieren <Prozess-ID> <Kennung>“ (ab 1.97): Prozess-ID der alten (erhöhten) Instanz und einmalige
            // Kennung ihres Updateauftrags. Installiert wird nur, wenn der Auftrag über den Kanal (Named Pipe) dieser
            // Instanz übernommen und bestätigt ist; sonst läuft Dock Pilot normal weiter (globale Vorgabe vom 07.12.2026).
            // Das geschieht vor der Einzelinstanz-Sperre, denn die alte Instanz hält sie, bis sie die Bestätigung hat.
            int an = Array.FindIndex(args, a => string.Equals(a, "--aktualisieren", StringComparison.OrdinalIgnoreCase));
            int oldPid = 0;
            long oldStart = 0;
            if (an >= 0)
            {
                string token = an + 2 < args.Length ? args[an + 2] : null;
                if (an + 1 < args.Length)
                    int.TryParse(args[an + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out oldPid);
                string refused = Updater.AcceptRestart(oldPid, token, out oldStart, out ApprovedVersion, out ApprovedSha256);
                InstallNow = refused == null;
                if (refused != null)
                    DockPilot.Log.Write("Update", "Start mit „--aktualisieren“ ohne Updateauftrag – nicht installiert (" + refused + ").");
            }
            bool restart = afterUpdate || InstallNow;
            // gemeinsame Frist für das Ende der alten Instanz und die Freigabe der Sperre
            DateTime until = DateTime.UtcNow.AddSeconds(30);
            // erst installieren, wenn die alte Instanz nachweislich beendet ist (Prozess-ID plus Startzeit), nicht schon,
            // wenn sie die Einzelinstanz-Sperre freigibt
            if (InstallNow && !Updater.WaitForOldInstance(oldPid, oldStart, 30000))
            {
                InstallNow = false;
                OldInstanceUnclear = true;
                DockPilot.Log.Write("Update", "Update nicht installiert – das Ende der bisherigen Instanz ließ sich nicht bestätigen.");
            }

            bool created;
            Mutex lockHandle = SingleInstance.Acquire(restart, until, out created);
            if (lockHandle == null || !created)
            {
                if (lockHandle != null) lockHandle.Dispose();
                // Läuft schon – dort das Dock einblenden (bei einer Instanz mit Administratorrechten aus Versionen bis 1.88
                // ist das Ereignis nicht erreichbar; dann bleibt es still beim Beenden)
                try
                {
                    EventWaitHandle ev = EventWaitHandle.OpenExisting(TrayContext.ShowSettingsEventName);
                    ev.Set();
                    ev.Dispose();
                }
                catch { }
                if (restart)
                {
                    DockPilot.Log.Write("Update", "Neustart nach dem Update abgebrochen – die bisherige Instanz läuft noch.");
                    if (OldInstanceUnclear)
                        MessageBox.Show(L.T("Update nicht installiert – die bisherige Dock-Pilot-Instanz hat sich nicht beendet.\n\nDock Pilot läuft in der bisherigen Version weiter."), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return 0;
            }
            using (Mutex mutex = lockHandle)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e)
                {
                    Log(e.Exception);
                    MessageBox.Show(L.F("Unerwarteter Fehler:\n\n{0}\n\nDetails stehen in Fehler.log im Datenordner.", e.Exception.Message),
                        AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
                {
                    Log(e.ExceptionObject as Exception);
                };
                // Einstellungen und Einträge lesbar? Sonst fragen, bevor irgendetwas geschrieben wird
                Theme.Accent = Theme.SystemAccent;
                if (!DataFile.CheckAtStart()) return 0;
                // /tray: nach dem Update nur im Infobereich starten (Einstellungsfenster war vorher zu)
                bool tray = Array.Exists(args, a => string.Equals(a, "/tray", StringComparison.OrdinalIgnoreCase));
                Application.Run(new TrayContext(afterUpdate, tray));
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>Technische Details gehören ins Protokoll, nicht in die Meldung.</summary>
        internal static void Log(Exception ex)
        {
            // über das gemeinsame Fehlerprotokoll (ab 256 KB wird es in Fehler.alt.log umbenannt)
            DockPilot.Log.Write("Fehler", ex);
        }
    }
}
