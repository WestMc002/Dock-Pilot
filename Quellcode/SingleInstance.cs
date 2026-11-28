// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace DockPilot
{
    /// <summary>
    /// Einzelinstanz-Sperre und Ereignis „Dock einblenden“ mit ausdrücklichen Zugriffsrechten für das eigene
    /// Benutzerkonto. Ohne sie bekäme ein mit Administratorrechten gestartetes Dock Pilot Objekte, die nur Administratoren
    /// und SYSTEM öffnen dürfen; die mit normalen Rechten neu gestartete Instanz (Update, „--aktualisieren“) käme dann
    /// nicht an die Sperre. Das Konto (SID) ist mit und ohne Administratorrechte dasselbe.
    /// </summary>
    internal static class SingleInstance
    {
        private const string MutexName = "DockPilot_SingleInstance";

        /// <summary>
        /// Sperre holen. wait = Neustart nach einem Update: bis until auf die Freigabe warten (auch, wenn eine ältere
        /// Instanz mit Administratorrechten die Sperre ohne passende Zugriffsrechte hält). Rückgabe null = kein Zugriff;
        /// sonst die Sperre, created = true, wenn sie jetzt dieser Instanz gehört. Der Aufrufer gibt sie mit Dispose frei.
        /// </summary>
        internal static Mutex Acquire(bool wait, DateTime until, out bool created)
        {
            while (true)
            {
                Mutex m = TryCreate(out created);
                if (m != null)
                {
                    if (created || !wait) return m;
                    try { created = m.WaitOne(Remaining(until)); }
                    catch (AbandonedMutexException) { created = true; }
                    if (!created) Log.Write("Start", "Die Einzelinstanz-Sperre wurde nach dem Neustart nicht rechtzeitig frei.");
                    return m;
                }
                // kein Zugriff: Die Sperre gehört einer Instanz mit Administratorrechten ohne passende Zugriffsrechte
                // (Versionen bis 1.88). Beim Neustart nach einem Update warten, bis sie verschwindet.
                if (!wait) return null;
                if (DateTime.UtcNow >= until)
                {
                    Log.Write("Start", "Kein Zugriff auf die Einzelinstanz-Sperre – eine Instanz mit Administratorrechten läuft noch.");
                    return null;
                }
                Thread.Sleep(250);
            }
        }

        private static Mutex TryCreate(out bool created)
        {
            created = false;
            try
            {
                MutexSecurity security = null;
                SecurityIdentifier me = CurrentUser();
                if (me != null)
                {
                    security = new MutexSecurity();
                    security.AddAccessRule(new MutexAccessRule(me, MutexRights.FullControl, AccessControlType.Allow));
                }
                return security != null ? new Mutex(true, MutexName, out created, security) : new Mutex(true, MutexName, out created);
            }
            catch (UnauthorizedAccessException) { created = false; return null; }
        }

        /// <summary>Ereignis „Dock einblenden“ anlegen (gleiche Zugriffsrechte wie die Sperre); im Fehlerfall unbenannt.</summary>
        internal static EventWaitHandle CreateShowEvent(string name)
        {
            try
            {
                bool createdNew;
                SecurityIdentifier me = CurrentUser();
                if (me == null) return new EventWaitHandle(false, EventResetMode.AutoReset, name);
                EventWaitHandleSecurity security = new EventWaitHandleSecurity();
                security.AddAccessRule(new EventWaitHandleAccessRule(me, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                return new EventWaitHandle(false, EventResetMode.AutoReset, name, out createdNew, security);
            }
            catch (Exception ex)
            {
                Log.Write("Start", "Ereignis zum Einblenden nicht verfügbar: " + ex.Message);
                return new EventWaitHandle(false, EventResetMode.AutoReset);
            }
        }

        private static SecurityIdentifier CurrentUser()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return id.User;
            }
            catch { return null; }
        }

        private static int Remaining(DateTime until)
        {
            return (int)Math.Max(0, Math.Min(int.MaxValue, (until - DateTime.UtcNow).TotalMilliseconds));
        }
    }
}
