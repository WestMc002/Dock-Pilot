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
                case 0x20: return Ui.Get(TextId.KeySpace);
                case 0x11: return Ui.Get(TextId.KeyCtrl);
                case 0x10: return Ui.Get(TextId.KeyShift);
                case 0x12: return "Alt";
                case 0xA2: return Ui.Get(TextId.KeyLeftCtrl);
                case 0xA3: return Ui.Get(TextId.KeyRightCtrl);
                case 0xA0: return Ui.Get(TextId.KeyLeftShift);
                case 0xA1: return Ui.Get(TextId.KeyRightShift);
                case 0xA4: return Ui.Get(TextId.KeyLeftAlt);
                case 0xA5: return "Alt Gr";
                case 0x5B: return Ui.Get(TextId.KeyLeftWin);
                case 0x5C: return Ui.Get(TextId.KeyRightWin);
                case 0x5D: return Ui.Get(TextId.KeyMenu);
                case 0x14: return Ui.Get(TextId.KeyCapsLock);
                case 0x09: return "Tab";
                case 0x0D: return Ui.Get(TextId.KeyEnter);
                case 0x08: return Ui.Get(TextId.KeyBackspace);
                case 0x2E: return Ui.Get(TextId.KeyDelete);
                case 0x2D: return Ui.Get(TextId.KeyInsert);
                case 0x24: return Ui.Get(TextId.KeyHome);
                case 0x23: return Ui.Get(TextId.KeyEnd);
                case 0x21: return Ui.Get(TextId.KeyPageUp);
                case 0x22: return Ui.Get(TextId.KeyPageDown);
                case 0x25: return Ui.Get(TextId.KeyLeft);
                case 0x26: return Ui.Get(TextId.KeyUp);
                case 0x27: return Ui.Get(TextId.KeyRight);
                case 0x28: return Ui.Get(TextId.KeyDown);
                case 0x13: return "Pause";
                case 0x91: return Ui.Get(TextId.KeyScroll);
                case 0x2C: return Ui.Get(TextId.KeyPrint);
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
            return Ui.Get(TextId.KeyNumber, vk);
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
