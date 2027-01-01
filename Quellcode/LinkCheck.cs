// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Verknüpfungen aus einer Sicherung prüfen, bevor sie geschrieben werden

using System;
using System.Collections.Generic;
using System.Text;

namespace DockPilot
{
    /// <summary>Ergebnis der Prüfung einer Verknüpfung.</summary>
    internal enum LinkRisk
    {
        /// <summary>Alle Pfade gelesen, alle örtlich (oder eine Internetadresse).</summary>
        None,
        /// <summary>Ziel, Arbeitsordner, Symbol oder Parameter verweisen auf einen anderen Rechner.</summary>
        Network,
        /// <summary>Inhalt nicht eindeutig lesbar (beschädigt, App-Verknüpfung, unbekannter Abschnitt).</summary>
        Unclear
    }

    /// <summary>
    /// Inhalt einer .lnk- oder .url-Datei aus einer Sicherung lesen (ab 1.115). Nur die Bytes werden gelesen (Aufbau nach
    /// [MS-SHLLINK]), Windows wird nicht gefragt: Schon das Öffnen über die Windows-Oberfläche könnte ein Netzwerkziel ansprechen.
    /// Streng: Was nicht eindeutig örtlich ist, gilt als Netzwerk oder als nicht prüfbar.
    /// </summary>
    internal sealed class LinkCheck
    {
        /// <summary>Netzwerkprüfung eines Pfads; für Tests austauschbar.</summary>
        internal static Func<string, bool> IsNetwork = Backup.IsNetwork;

        public LinkRisk Risk = LinkRisk.None;
        public string Target = "";
        /// <summary>„Als Administrator ausführen“ steht in der Verknüpfung.</summary>
        public bool Admin;

        /// <summary>
        /// Das Ziel ist eine Internetadresse. Kein Risiko im Sinn von Risk: Sie öffnet sich erst beim Anklicken im Browser, und der
        /// Schalter „Netzwerkfreigaben“ meint nur andere Rechner im Netzwerk (wie bei den Dock-Einträgen). Die Vorschau zeigt es an.
        /// </summary>
        public bool Web { get { return IsWeb(Target); } }

        internal static bool IsWeb(string target)
        {
            string t = (target ?? "").Trim().Trim('"');
            return t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private LinkCheck() { }

        public static LinkCheck Read(string name, byte[] data)
        {
            LinkCheck c = new LinkCheck();
            try
            {
                if (name.EndsWith(".url", StringComparison.OrdinalIgnoreCase)) c.ReadUrl(data);
                else c.ReadLnk(data);
            }
            catch { c.Raise(LinkRisk.Unclear); } // zu kurz oder widersprüchlich
            return c;
        }

        /// <summary>„Als Administrator ausführen“ aus einer Verknüpfung entfernen (Kopie).</summary>
        public static byte[] WithoutAdmin(byte[] data)
        {
            byte[] copy = (byte[])data.Clone();
            if (copy.Length > AdminByte) copy[AdminByte] &= 0xDF;
            return copy;
        }

        private const int AdminByte = 0x15; // Bit 0x20 = SLDF_RUNAS_USER

        private void Raise(LinkRisk risk)
        {
            if (Risk != LinkRisk.Network) Risk = risk; // Netzwerk ist die genauere Aussage
        }

        /// <summary>Ein Pfad aus der Verknüpfung (leer = nichts).</summary>
        private void CheckPath(string path)
        {
            string p = (path ?? "").Trim().Trim('"');
            if (p.Length == 0) return;
            if (p.IndexOf("://", StringComparison.Ordinal) >= 0 && !p.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) { Raise(LinkRisk.Network); return; }
            string full = Environment.ExpandEnvironmentVariables(p);
            if (IsNetwork(full) || HasShare(full)) { Raise(LinkRisk.Network); return; }
            int first = full.IndexOf('%');
            if (first >= 0 && full.IndexOf('%', first + 1) > first + 1) Raise(LinkRisk.Unclear); // unbekannte Umgebungsvariable
        }

        /// <summary>Steht irgendwo im Text der Anfang einer Freigabe (\\Server) oder file:?</summary>
        private static bool HasShare(string text)
        {
            return text.IndexOf(@"\\", StringComparison.Ordinal) >= 0 || text.IndexOf("file:", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ------------------------------------------------------------------ .url

        private void ReadUrl(byte[] data)
        {
            Encoding enc = data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE ? Encoding.Unicode
                : data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? Encoding.UTF8 : Encoding.Default;
            string text = enc.GetString(data).TrimStart('\uFEFF');
            if (text.IndexOf('\0') >= 0) { Raise(LinkRisk.Unclear); return; }
            foreach (string raw in text.Split('\r', '\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    // zweiter Satz von Werten in eigener Kodierung (UTF-7): nicht prüfbar
                    if (line.StartsWith("[InternetShortcut.", StringComparison.OrdinalIgnoreCase)) Raise(LinkRisk.Unclear);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant(), value = line.Substring(eq + 1).Trim();
                if (value.Length == 0) continue;
                if (key == "url" || key == "baseurl")
                {
                    if (key == "url" && Target.Length == 0) Target = value;
                    Uri uri;
                    if (!Uri.TryCreate(value.Trim('"'), UriKind.Absolute, out uri)) Raise(LinkRisk.Unclear);
                    else if (uri.IsFile || uri.IsUnc) { if (uri.IsUnc || IsNetwork(uri.LocalPath)) Raise(LinkRisk.Network); }
                    // andere Arten von Adressen (z. B. steam:) können eine Freigabe enthalten, auch verschlüsselt (%5C%5C)
                    else if (!IsWeb(value) && (HasShare(value) || HasShare(Uri.UnescapeDataString(value)))) Raise(LinkRisk.Network);
                }
                else if (key == "iconfile" || key == "workingdirectory") CheckPath(value);
                else if (key == "idlist") Raise(LinkRisk.Unclear); // Ziel in binärer Form
                else if (HasShare(value)) Raise(LinkRisk.Network);
            }
            if (Target.Length == 0) Raise(LinkRisk.Unclear);
        }

        // ------------------------------------------------------------------ .lnk

        private byte[] _d;
        private int _shareInfo = -1, _share, _shareSize, _tracker = -1, _trackerSize; // Angaben über andere Rechner

        /// <summary>
        /// Kopie ohne die Angaben, mit denen Windows ein fehlendes Ziel auf dem ursprünglichen PC sucht: Freigabename des
        /// Laufwerks und Herkunft (Rechnername). Das örtliche Ziel bleibt. Nur für eine .lnk-Datei mit Risk = None.
        /// </summary>
        public byte[] WithoutNetworkHints(byte[] data)
        {
            byte[] copy = (byte[])data.Clone();
            if (_shareInfo >= 0)
            {
                copy[_shareInfo + 8] &= 0xFD;                          // Kennzeichen „Freigabe vorhanden“
                Array.Clear(copy, _shareInfo + 20, 4);                 // Verweis darauf
                Array.Clear(copy, _share, _shareSize);
            }
            if (_tracker < 0) return copy;
            byte[] cut = new byte[copy.Length - _trackerSize];
            Buffer.BlockCopy(copy, 0, cut, 0, _tracker);
            Buffer.BlockCopy(copy, _tracker + _trackerSize, cut, _tracker, cut.Length - _tracker);
            return cut;
        }

        private int U16(int at) { return _d[at] | _d[at + 1] << 8; }

        private int I32(int at)
        {
            int v = BitConverter.ToInt32(_d, at);
            if (v < 0) throw new FormatException();
            return v;
        }

        private static readonly byte[] ThisPc = new Guid("20D04FE0-3AEA-1069-A2D8-08002B30309D").ToByteArray();
        private static readonly byte[] Network = new Guid("208D2C60-3AEA-1069-A2D7-08002B30309D").ToByteArray();

        private void ReadLnk(byte[] data)
        {
            _d = data;
            if (I32(0) != 0x4C || new Guid(Part(4, 16)) != new Guid("00021401-0000-0000-C000-000000000046")) throw new FormatException();
            uint flags = BitConverter.ToUInt32(_d, 0x14);
            Admin = (flags & 0x2000) != 0;
            bool unicode = (flags & 0x80) != 0;
            int at = 0x4C;
            if ((flags & 0x1) != 0)
            {
                int size = U16(at);
                CheckIdList(at + 2, size);
                at += 2 + size;
            }
            if ((flags & 0x2) != 0)
            {
                int size = I32(at);
                if (size < 0x1C || at + size > _d.Length) throw new FormatException();
                CheckLinkInfo(at, size);
                at += size;
            }
            // Zeichenketten: Beschreibung, relativer Pfad, Arbeitsordner, Parameter, Symboldatei
            for (int bit = 2; bit <= 6; bit++)
            {
                if ((flags & (1u << bit)) == 0) continue;
                int chars = U16(at), bytes = unicode ? chars * 2 : chars;
                if (at + 2 + bytes > _d.Length) throw new FormatException();
                string s = (unicode ? Encoding.Unicode : Encoding.Default).GetString(_d, at + 2, bytes);
                at += 2 + bytes;
                if (bit == 2) continue;
                if (bit == 5) { if (HasShare(Environment.ExpandEnvironmentVariables(s))) Raise(LinkRisk.Network); }
                else CheckPath(s);
            }
            // Zusatzabschnitte
            while (at + 4 <= _d.Length)
            {
                int size = I32(at);
                if (size < 4) break;
                if (size < 8 || at + size > _d.Length) throw new FormatException();
                uint kind = BitConverter.ToUInt32(_d, at + 4);
                switch (kind)
                {
                    case 0xA0000001: // Ziel mit Umgebungsvariablen
                    case 0xA0000007: // Symbol mit Umgebungsvariablen
                        if (size != 0x314) throw new FormatException();
                        string ansi = Z(Encoding.Default.GetString(_d, at + 8, 260)), wide = Z(Encoding.Unicode.GetString(_d, at + 268, 520));
                        CheckPath(ansi);
                        CheckPath(wide);
                        if (kind == 0xA0000001 && Target.Length == 0) Target = wide.Length > 0 ? wide : ansi;
                        break;
                    case 0xA000000C: // zweite Fassung der ID-Liste
                        CheckIdList(at + 8, size - 8);
                        break;
                    case 0xA0000009: // Eigenschaften: nur nach Freigaben durchsuchen
                        if (HasShareBytes(at + 8, size - 8)) Raise(LinkRisk.Network);
                        break;
                    case 0xA0000003: // Herkunft (Rechnername), entfernt WithoutNetworkHints
                        if (_tracker >= 0) throw new FormatException();
                        _tracker = at;
                        _trackerSize = size;
                        break;
                    case 0xA0000002: // Konsole
                    case 0xA0000004: // Konsole, Zeichensatz
                    case 0xA0000005: // besonderer Ordner
                    case 0xA000000B: // bekannter Ordner
                        break;
                    default: // z. B. Windows-Installer-Kennung, Kompatibilität oder unbekannt
                        Raise(LinkRisk.Unclear);
                        break;
                }
                at += size;
            }
            if (Target.Length == 0) Raise(LinkRisk.Unclear); // z. B. App aus dem Store
        }

        private byte[] Part(int at, int count)
        {
            byte[] b = new byte[count];
            Buffer.BlockCopy(_d, at, b, 0, count);
            return b;
        }

        private static string Z(string s)
        {
            int end = s.IndexOf('\0');
            return end < 0 ? s : s.Substring(0, end);
        }

        /// <summary>
        /// Weg zum Ziel in der Windows-Oberfläche. Nur „Dieser PC → Laufwerk → Ordner und Dateien“ gilt als geprüft, denn Windows
        /// geht beim Öffnen zuerst nach dieser Liste, nicht nach dem Pfad im Klartext.
        /// </summary>
        private void CheckIdList(int at, int size)
        {
            int end = at + size, no = 0;
            if (end > _d.Length) throw new FormatException();
            if (HasShareBytes(at, size)) Raise(LinkRisk.Network);
            while (at + 2 <= end)
            {
                int len = U16(at);
                if (len == 0) return;
                if (len < 3 || at + len > end) throw new FormatException();
                int type = _d[at + 2];
                if (no == 0)
                {
                    if (type != 0x1F || len < 20) { Raise(LinkRisk.Unclear); return; }
                    byte[] id = Part(at + 4, 16);
                    if (Same(id, Network)) { Raise(LinkRisk.Network); return; }
                    if (!Same(id, ThisPc)) { Raise(LinkRisk.Unclear); return; }
                }
                else if (no == 1)
                {
                    if ((type & 0x70) != 0x20 || len < 6 || _d[at + 4] != ':') { Raise(LinkRisk.Unclear); return; }
                    CheckPath((char)_d[at + 3] + ":\\");
                }
                else if ((type & 0x70) == 0x40) { Raise(LinkRisk.Network); return; }
                else if ((type & 0x70) != 0x30) { Raise(LinkRisk.Unclear); return; }
                no++;
                at += len;
            }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            for (int i = 0; i < b.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void CheckLinkInfo(int at, int size)
        {
            int header = I32(at + 4), flags = I32(at + 8);
            if (header < 0x1C || header > size) throw new FormatException();
            if ((flags & 1) == 0) { if ((flags & 2) != 0) Raise(LinkRisk.Network); return; }
            // Örtlicher Pfad und zusätzlich eine Freigabe: So schreibt Windows Ziele auf einem freigegebenen Laufwerk des eigenen
            // PCs. Das Ziel ist örtlich; die Freigabe entfernt WithoutNetworkHints
            if ((flags & 2) != 0)
            {
                int share = I32(at + 20), shareSize = I32(at + share);
                if (share < header || share + shareSize > size) throw new FormatException();
                _shareInfo = at;
                _share = at + share;
                _shareSize = shareSize;
            }
            int volume = I32(at + 12), local = I32(at + 16), suffix = I32(at + 24);
            if (volume + 8 > size || local >= size || suffix >= size) throw new FormatException();
            if (I32(at + volume + 4) == 4) Raise(LinkRisk.Network); // Laufwerkstyp „Netzwerk“
            string path = Ansi(at + local, at + size) + Ansi(at + suffix, at + size);
            CheckPath(path);
            if (header >= 0x24)
            {
                int wLocal = I32(at + 28), wSuffix = I32(at + 32);
                if (wLocal >= size || wSuffix >= size) throw new FormatException();
                if (wLocal > 0)
                {
                    path = Wide(at + wLocal, at + size) + (wSuffix > 0 ? Wide(at + wSuffix, at + size) : "");
                    CheckPath(path);
                }
            }
            Target = path;
        }

        private string Ansi(int at, int end)
        {
            int n = at;
            while (n < end && _d[n] != 0) n++;
            return Encoding.Default.GetString(_d, at, n - at);
        }

        private string Wide(int at, int end)
        {
            int n = at;
            while (n + 1 < end && (_d[n] != 0 || _d[n + 1] != 0)) n += 2;
            return Encoding.Unicode.GetString(_d, at, n - at);
        }

        /// <summary>Zwei umgekehrte Schrägstriche hintereinander, als ANSI oder UTF-16 (an jeder Stelle)?</summary>
        private bool HasShareBytes(int at, int size)
        {
            int end = Math.Min(_d.Length, at + size);
            for (int i = at; i + 1 < end; i++)
            {
                if (_d[i] != 0x5C) continue;
                if (_d[i + 1] == 0x5C) return true;
                if (i + 3 < end && _d[i + 1] == 0 && _d[i + 2] == 0x5C && _d[i + 3] == 0) return true;
            }
            return false;
        }
    }

    /// <summary>Geprüfte Verknüpfung in einer Sicherung.</summary>
    internal sealed class BackupLink
    {
        public string Name;   // Pfad ab dem Ordner „Verknüpfungen“
        public byte[] Data;
        public LinkCheck Check;
    }
}
