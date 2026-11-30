// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading;

namespace DockPilot
{
    /// <summary>
    /// Arbeit, die ein Beenden für ein Update nicht unterbrechen darf (Dateien in den Papierkorb legen oder
    /// zurücklegen, Verknüpfungen anlegen, Sicherung schreiben oder wiederherstellen, RocketDock-Import).
    /// Ab der Bestätigung eines Updates ist die Sperre zu (Close): Neue Arbeit startet dann nicht mehr; laufende wird
    /// abgewartet, bevor das Update-Skript startet, und unmittelbar vor dem Beenden noch einmal geprüft. Scheitert das
    /// Update oder wird das Beenden abgebrochen, öffnet Open die Sperre wieder.
    /// Vorgabe „Hintergrundarbeit vor dem Beenden“ (29.11.2026), Vorbild Sync Pilot 1.113 (Runner.CloseGate).
    /// </summary>
    internal static class Work
    {
        private static int _running;
        private static int _closed;

        /// <summary>Anzahl laufender Arbeiten.</summary>
        public static int Running { get { return Thread.VolatileRead(ref _running); } }

        /// <summary>Ist die Sperre zu (Update bestätigt, Dock Pilot wird gleich beendet)?</summary>
        public static bool Closed { get { return Thread.VolatileRead(ref _closed) != 0; } }

        /// <summary>
        /// Arbeit beginnen. false = Dock Pilot wird gerade für ein Update beendet; dann nichts tun (mit Hinweis, wenn
        /// quiet nicht gesetzt ist). Nach true immer Exit aufrufen (try/finally).
        /// </summary>
        public static bool Enter(bool quiet = false)
        {
            // erst zählen, dann die Sperre prüfen (Close setzt erst die Sperre, dann liest es den Zähler)
            Interlocked.Increment(ref _running);
            if (Thread.VolatileRead(ref _closed) == 0) return true;
            Interlocked.Decrement(ref _running);
            if (!quiet)
                MessageBox.Show("Dock Pilot wird gerade aktualisiert und gleich neu gestartet. Bitte danach noch einmal versuchen.",
                    AppInfo.Name, System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
            return false;
        }

        public static void Exit()
        {
            if (Interlocked.Decrement(ref _running) < 0) Interlocked.Exchange(ref _running, 0);
        }

        /// <summary>
        /// Sperre schließen und höchstens timeoutMs warten, bis keine Arbeit mehr läuft. false = läuft noch (die Sperre
        /// ist dann wieder offen). Mit timeoutMs = 0 nur prüfen (für Aufrufe im UI-Thread, die nicht warten dürfen).
        /// </summary>
        public static bool Close(int timeoutMs)
        {
            Interlocked.Exchange(ref _closed, 1);
            DateTime until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (Thread.VolatileRead(ref _running) > 0)
            {
                if (DateTime.UtcNow >= until)
                {
                    Open();
                    return false;
                }
                Thread.Sleep(200);
            }
            return true;
        }

        /// <summary>Sperre wieder öffnen (Update gescheitert oder Beenden abgebrochen).</summary>
        public static void Open()
        {
            Interlocked.Exchange(ref _closed, 0);
        }
    }
}
