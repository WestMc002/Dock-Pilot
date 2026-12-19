// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DockPilot
{
    /// <summary>Anzeigenamen für Tasten und Vergleich von Tastencodes (Strg/Umschalt/Alt egal ob links oder rechts).</summary>
    internal static class KeyNames
    {
        public const int Escape = 0x1B;

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetKeyNameText(int lParam, StringBuilder lpString, int cchSize);

        public static string Get(int vk)
        {
            switch (vk)
            {
                case 0x20: return L.T("Leertaste");
                case 0x11: return L.T("Strg");
                case 0x10: return L.T("Umschalt");
                case 0x12: return "Alt";
                case 0xA2: return L.T("Strg links");
                case 0xA3: return L.T("Strg rechts");
                case 0xA0: return L.T("Umschalt links");
                case 0xA1: return L.T("Umschalt rechts");
                case 0xA4: return L.T("Alt links");
                case 0xA5: return "Alt Gr";
                case 0x5B: return L.T("Windows links");
                case 0x5C: return L.T("Windows rechts");
                case 0x5D: return L.T("Menütaste");
                case 0x14: return L.T("Feststelltaste");
                case 0x09: return "Tab";
                case 0x0D: return L.T("Eingabe");
                case 0x08: return L.T("Rücktaste");
                case 0x2E: return L.T("Entf");
                case 0x2D: return L.T("Einfg");
                case 0x24: return L.T("Pos1");
                case 0x23: return L.T("Ende");
                case 0x21: return L.T("Bild auf");
                case 0x22: return L.T("Bild ab");
                case 0x25: return L.T("Pfeil links");
                case 0x26: return L.T("Pfeil oben");
                case 0x27: return L.T("Pfeil rechts");
                case 0x28: return L.T("Pfeil unten");
                case 0x13: return "Pause";
                case 0x91: return L.T("Rollen");
                case 0x2C: return L.T("Druck");
            }
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            try
            {
                uint sc = MapVirtualKey((uint)vk, 0);
                if (sc != 0)
                {
                    StringBuilder sb = new StringBuilder(64);
                    if (GetKeyNameText((int)(sc << 16), sb, sb.Capacity) > 0)
                    {
                        string n = sb.ToString();
                        return n.Length == 1 ? n.ToUpperInvariant() : n;
                    }
                }
            }
            catch { }
            return L.F("Taste {0}", vk);
        }

        /// <summary>Passt der gedrückte Tastencode (aus dem Tastatur-Hook) zur eingestellten Taste?</summary>
        public static bool Matches(int configured, uint vk)
        {
            if (configured == (int)vk) return true;
            switch (configured)
            {
                case 0x11: return vk == 0xA2 || vk == 0xA3;
                case 0x10: return vk == 0xA0 || vk == 0xA1;
                case 0x12: return vk == 0xA4 || vk == 0xA5;
            }
            return false;
        }
    }
}
