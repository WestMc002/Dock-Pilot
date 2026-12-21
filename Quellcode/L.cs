// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
//
// Texte der Oberfläche nach „Sprachen › Texte und weitere Sprachen“ und „Einheitliche Technik in L.cs“
// (Referenz KeePass Fluent Theme, L.cs).
// Die Texte stehen im Code auf Deutsch: L.T("deutscher Text"), mit Platzhaltern L.F("… {0} …", wert).
// Je Sprache eine Tabelle „deutscher Text → Übersetzung“ in einer eigenen Datei L.<Code>.cs (partial class L
// mit einer Methode, die das Wörterbuch liefert); diese Datei enthält nur die Technik.
// Protokoll, Fehlerdetails, Skripte und INI-Schlüssel bleiben deutsch.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace DockPilot
{
    internal static partial class L
    {
        /// <summary>Eine Sprache: Code (z. B. „en“, „pt-BR“), Name in der Sprache selbst (für das Menü) und
        /// Tabelle (null für Deutsch, die Sprache der Texte im Code).</summary>
        internal sealed class Language
        {
            public readonly string Code;
            public readonly string NativeName;
            public readonly Dictionary<string, string> Map;

            public Language(string code, string nativeName, Dictionary<string, string> map)
            {
                Code = code;
                NativeName = nativeName;
                Map = map;
            }
        }

        /// <summary>Wert der Einstellung „Sprache“ für „Automatisch“ (gespeichert wird sonst der Code).</summary>
        internal const string AutoSetting = "Auto";

        private static readonly Dictionary<string, string> s_en;
        private static readonly Language[] s_languages;
        private static volatile Language s_cur;
        private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");
        private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-GB");

        static L()
        {
            s_en = En();
            // Feste Reihenfolge im Sprachmenü: de, en, fr, es, pt-BR, pt-PT, it, ru, pl, nl, zh-Hans, ja, tr –
            // nur die vorhandenen. Eine neue Sprache (L.<Code>.cs) kommt hier an ihren festen Platz.
            s_languages = new Language[] {
                new Language("de", "Deutsch", null),
                new Language("en", "English", s_en)
            };
            s_cur = s_languages[0]; // Deutsch, bis Program/TrayContext die Einstellung setzen
        }

        /// <summary>Alle Sprachen in der festen Reihenfolge (für das Menü).</summary>
        internal static Language[] Languages
        {
            get { return (Language[])s_languages.Clone(); }
        }

        /// <summary>Aktuelle Sprache der Oberfläche.</summary>
        internal static Language Current
        {
            get { return s_cur; }
        }

        /// <summary>Die Oberfläche ist deutsch (z. B. für Anleitung.txt und das Datumsformat).</summary>
        internal static bool German
        {
            get { return s_cur.Map == null; }
        }

        /// <summary>Unterstützte Sprache zu einem Code oder einer Einstellung, sonst null. Vergleicht den ganzen
        /// Code und den Teil vor dem Bindestrich („en-US“ → „en“); ältere Versionen speicherten „DE“ bzw. „EN“.
        /// Meldet das System nur „pt“, gilt Portugiesisch (Brasilien), solange es nur eine Fassung gibt.</summary>
        internal static Language Find(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            string c = code.Trim().Replace('_', '-');
            foreach (Language l in s_languages)
                if (string.Equals(l.Code, c, StringComparison.OrdinalIgnoreCase)) return l;
            int dash = c.IndexOf('-');
            string head = dash > 0 ? c.Substring(0, dash) : c;
            foreach (Language l in s_languages)
                if (string.Equals(l.Code, head, StringComparison.OrdinalIgnoreCase)) return l;
            foreach (Language l in s_languages) // „pt“ → „pt-BR“ (steht vor „pt-PT“)
                if (l.Code.StartsWith(head + "-", StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        /// <summary>Sprache, die „Automatisch“ ergibt: die Anzeigesprache von Windows; gibt es sie nicht, Englisch.</summary>
        internal static Language AutoLanguage
        {
            get
            {
                Language l = null;
                try { l = Find(Thread.CurrentThread.CurrentUICulture.Name); } catch { }
                return l ?? Find("en");
            }
        }

        /// <summary>Sprache zu einer Einstellung: Code einer vorhandenen Sprache, sonst automatisch.</summary>
        internal static Language Resolve(string setting)
        {
            if (string.Equals((setting ?? "").Trim(), AutoSetting, StringComparison.OrdinalIgnoreCase)) return AutoLanguage;
            return Find(setting) ?? AutoLanguage;
        }

        /// <summary>Sprache der Oberfläche festlegen (Code oder „Auto“).</summary>
        internal static void Set(string setting)
        {
            s_cur = Resolve(setting);
        }

        /// <summary>Wert aus der INI und für die INI: Code einer vorhandenen Sprache (auch „DE“/„EN“ älterer
        /// Versionen, gespeichert wird dann „de“/„en“), sonst „Auto“.</summary>
        internal static string ParseSetting(string value)
        {
            Language l = Find(value);
            return l != null ? l.Code : AutoSetting;
        }

        /// <summary>Text in der aktuellen Sprache (fehlt er, englisch, sonst deutsch).</summary>
        internal static string T(string de)
        {
            Language cur = s_cur;
            if (de == null || cur.Map == null) return de;
            string s;
            if (cur.Map.TryGetValue(de, out s)) return s;
            if (cur.Map != s_en && s_en.TryGetValue(de, out s)) return s;
            return de;
        }

        /// <summary>Text mit Platzhaltern {0}, {1} … in der aktuellen Sprache.</summary>
        internal static string F(string de, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, T(de), args);
        }

        /// <summary>Schlüssel eines Tabelleneintrags mit Kontext: Kontext + U+0004 + Text (wie gettext). Für gleiche
        /// deutsche Texte mit verschiedener Bedeutung, wenn sich der deutsche Text nicht eindeutig formulieren lässt
        /// (Regel „Sprachen › Gleiche deutsche Texte mit verschiedener Bedeutung“). In der Tabelle: { K("Text", "Kontext"), "…" }.</summary>
        internal static string K(string de, string kontext)
        {
            return string.IsNullOrEmpty(kontext) ? de : kontext + "\u0004" + de;
        }

        /// <summary>Text mit Kontext in der aktuellen Sprache; der Kontext wird nicht angezeigt.
        /// Rückfall: Zielsprache → Englisch (beide mit Kontext) → deutscher Text.</summary>
        internal static string T(string de, string kontext)
        {
            if (string.IsNullOrEmpty(kontext)) return T(de);
            Language cur = s_cur;
            if (de == null || cur.Map == null) return de;
            string key = K(de, kontext), s;
            if (cur.Map.TryGetValue(key, out s)) return s;
            if (cur.Map != s_en && s_en.TryGetValue(key, out s)) return s;
            return de;
        }

        /// <summary>Text mit Kontext und Platzhaltern {0}, {1} … (eigener Name, weil F("Text", "Kontext") mehrdeutig wäre).</summary>
        internal static string FC(string de, string kontext, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, T(de, kontext), args);
        }

        internal static string Date(DateTime value)
        {
            return German ? value.ToString("dd.MM.yyyy", GermanCulture) : value.ToString("d MMM yyyy", EnglishCulture);
        }

        /// <summary>Text in Anführungszeichen der Sprache: „x“ bzw. “x”.</summary>
        internal static string Quote(string text)
        {
            return German ? "\u201E" + text + "\u201C" : "\u201C" + text + "\u201D";
        }

        /// <summary>„1 Eintrag“ bzw. „n Einträge“.</summary>
        internal static string Items(int count)
        {
            return count == 1 ? T("1 Eintrag") : F("{0} Einträge", count);
        }
    }
}
