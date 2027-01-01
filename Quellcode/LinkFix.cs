// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Übernommene Verknüpfungen prüfen: nichts soll noch in den alten Ordner zeigen

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace DockPilot
{
    /// <summary>
    /// Verknüpfungen (.lnk, .url) in den kopierten Ordnern prüfen (ab 1.115, siehe LinkFolders): Liegt ihr Symbol im Ordner von
    /// RocketDock, wird das Bild nach „Symbole“ kopiert und die Verknüpfung umgestellt; Ziele in einem mitkopierten Ordner
    /// zeigen danach auf die Kopie. Was sich nicht anpassen lässt (z. B. ein Programm im Ordner von RocketDock), steht in Left.
    /// Geändert werden nur die Kopien, nie die alten Dateien. Ziele werden dabei nicht aufgelöst oder gestartet.
    /// </summary>
    internal sealed class LinkFix
    {
        private static readonly string[] ImageTypes = { ".ico", ".icl", ".png", ".bmp", ".jpg", ".jpeg", ".gif" };
        private readonly List<string> _roots;
        private readonly Dictionary<string, string> _map;
        private readonly Dictionary<string, string> _icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Anzahl angepasster Verknüpfungen.</summary>
        public int Fixed;
        /// <summary>Namen der Verknüpfungen, die weiter in den alten Ordner zeigen.</summary>
        public readonly List<string> Left = new List<string>();
        /// <summary>Dafür neu nach „Symbole“ kopierte Bilder (nach einem Fehler wieder entfernen).</summary>
        public readonly List<string> NewIcons = new List<string>();

        /// <summary>Verknüpfung (.lnk) öffnen; für Tests austauschbar.</summary>
        internal static Func<string, ShellLink> OpenLink = delegate (string path) { return new ComShellLink(path); };

        /// <param name="roots">alte Programmordner (RocketDock, Dock Pilot unter „Programme“)</param>
        /// <param name="map">alter Ordner → neuer Ordner</param>
        public LinkFix(List<string> roots, Dictionary<string, string> map)
        {
            _roots = roots;
            _map = map;
        }

        /// <summary>Alle Verknüpfungen eines Ordners mit Unterordnern.</summary>
        public void Folder(string dir)
        {
            foreach (string file in Directory.GetFiles(dir))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".lnk" && ext != ".url") continue;
                try
                {
                    DateTime time = File.GetLastWriteTimeUtc(file);
                    bool rest = false;
                    bool changed = ext == ".lnk" ? Link(file, ref rest) : Url(file, ref rest);
                    if (changed)
                    {
                        Fixed++;
                        try { File.SetLastWriteTimeUtc(file, time); } catch { } // Sortierung „Neueste zuerst“
                    }
                    if (rest) Left.Add(Path.GetFileNameWithoutExtension(file));
                }
                catch (Exception ex)
                {
                    // eine nicht lesbare Verknüpfung hält die Übernahme nicht auf: Kopie bleibt, wie sie ist
                    Log.Write("Verknüpfung prüfen", Path.GetFileName(file) + ": " + ex.Message);
                    Left.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            foreach (string sub in Directory.GetDirectories(dir)) Folder(sub);
        }

        private bool Link(string file, ref bool rest)
        {
            bool changed = false;
            using (ShellLink link = OpenLink(file))
            {
                string target = Moved(link.Target), dir = Moved(link.WorkingDirectory), args = MovedText(link.Arguments), icon = Icon(link.Icon);
                if (target != null) { link.Target = target; changed = true; }
                if (dir != null) { link.WorkingDirectory = dir; changed = true; }
                if (args != null) { link.Arguments = args; changed = true; }
                if (icon != null) { link.Icon = icon; changed = true; }
                if (changed) link.Save();
            }
            // noch einmal lesen: Steht danach wirklich nichts mehr vom alten Ordner darin?
            using (ShellLink link = OpenLink(file))
                rest = Old(link.Target) || Old(link.WorkingDirectory) || Old(link.Icon) || OldText(link.Arguments);
            return changed;
        }

        private bool Url(string file, ref bool rest)
        {
            byte[] raw = SafeIo.ReadBytes(file, 1024 * 1024);
            if (raw == null) return false;
            Encoding enc = raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE ? Encoding.Unicode
                : raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? Encoding.UTF8 : Encoding.Default;
            string[] lines = enc.GetString(raw).Split('\n'); // Zeilenenden und Kennung am Anfang bleiben erhalten
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r'), end = lines[i].Substring(line.Length);
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim(), next = null;
                if (key.Equals("IconFile", StringComparison.OrdinalIgnoreCase)) next = Icon(value);
                else if (key.Equals("WorkingDirectory", StringComparison.OrdinalIgnoreCase)) next = Moved(value);
                else if (key.Equals("URL", StringComparison.OrdinalIgnoreCase))
                {
                    if (!value.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
                    Uri uri;
                    if (!Uri.TryCreate(value, UriKind.Absolute, out uri)) continue;
                    next = Moved(uri.LocalPath);
                    if (next != null) next = new Uri(next).AbsoluteUri;
                    else if (Old(uri.LocalPath)) rest = true;
                }
                else continue;
                // lässt sich der neue Pfad in der Kodierung der Datei nicht schreiben, bleibt die Zeile
                if (next != null && enc.GetString(enc.GetBytes(next)) == next)
                {
                    lines[i] = line.Substring(0, eq + 1) + next + end;
                    changed = true;
                }
                else if (Old(value)) rest = true;
            }
            if (changed) DataFile.WriteBytes(file, enc.GetBytes(string.Join("\n", lines)), 2 * 1024 * 1024);
            return changed;
        }

        /// <summary>Neuer Pfad, wenn der alte in einem kopierten Ordner liegt; sonst null.</summary>
        private string Moved(string path)
        {
            string full = LinkFolders.Full(path);
            if (full == null) return null;
            foreach (KeyValuePair<string, string> m in _map)
            {
                if (full.Equals(m.Key, StringComparison.OrdinalIgnoreCase)) return m.Value;
                if (LinkFolders.Under(full, m.Key)) return m.Value + full.Substring(m.Key.Length);
            }
            return null;
        }

        /// <summary>Parameter: kopierte Ordner im Text ersetzen; null = nichts zu tun.</summary>
        private string MovedText(string text)
        {
            string t = text ?? "";
            foreach (KeyValuePair<string, string> m in _map)
                for (int at = 0; (at = t.IndexOf(m.Key, at, StringComparison.OrdinalIgnoreCase)) >= 0; )
                {
                    int next = at + m.Key.Length;
                    // nur ganze Ordnernamen: „…\Spiele“ nicht in „…\Spiele Launcher“ ersetzen
                    if (next < t.Length && t[next] != Path.DirectorySeparatorChar && t[next] != '"') { at = next; continue; }
                    t = t.Substring(0, at) + m.Value + t.Substring(next);
                    at += m.Value.Length;
                }
            return t == (text ?? "") ? null : t;
        }

        private bool Old(string path)
        {
            string full = LinkFolders.Full(path), own = LinkFolders.Full(AppInfo.ExeDirectory);
            // eine Verknüpfung auf das laufende Dock Pilot selbst ist in Ordnung
            if (full != null && own != null && LinkFolders.Under(full, own) && full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            return full != null && _roots.Exists(delegate (string r) { return full.Equals(r, StringComparison.OrdinalIgnoreCase) || LinkFolders.Under(full, r); });
        }

        private bool OldText(string text)
        {
            string t;
            try { t = Environment.ExpandEnvironmentVariables(text ?? ""); } catch { t = text ?? ""; }
            return _roots.Exists(delegate (string r) { return t.IndexOf(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0; });
        }

        /// <summary>
        /// Symboldatei aus dem alten Ordner: liegt sie in einem kopierten Ordner, dorthin zeigen; sonst das Bild nach „Symbole“
        /// kopieren. null = nichts zu tun oder nicht möglich (fehlt, kein Bild).
        /// </summary>
        public string Icon(string file)
        {
            string moved = Moved(file);
            if (moved != null) return moved;
            if (!Old(file)) return null;
            string full = LinkFolders.Full(file), known;
            if (_icons.TryGetValue(full, out known)) return known;
            if (Array.IndexOf(ImageTypes, Path.GetExtension(full).ToLowerInvariant()) < 0 || !File.Exists(full)) return null;
            byte[] data = SafeIo.ReadBytes(full, 16 * 1024 * 1024);
            if (data == null) return null;
            // Vorhandene Bilder nie überschreiben: Ist genau dieses Bild schon da (z. B. vom Import), wird es mitbenutzt. Sonst mit
            // dem Zusatz „(Verknüpfung)“ ablegen: Ein Bild, das wie ein Eintrag oder Programm heißt, würde sonst dessen Symbol im
            // Dock ersetzen (IconLoader.FromPack).
            string name = Path.GetFileNameWithoutExtension(full), ext = Path.GetExtension(full), target = Path.Combine(Settings.IconDirectory, name + ext);
            if (!File.Exists(target) || !SameContent(target, data))
            {
                name += " (Verknüpfung)";
                target = Path.Combine(Settings.IconDirectory, name + ext);
                for (int n = 2; File.Exists(target) && !SameContent(target, data); n++) target = Path.Combine(Settings.IconDirectory, name + " " + n + ext);
            }
            if (!File.Exists(target))
            {
                DataFile.WriteBytes(target, data, 16 * 1024 * 1024);
                NewIcons.Add(target);
            }
            _icons[full] = target;
            return target;
        }

        private static bool SameContent(string file, byte[] data)
        {
            if (new FileInfo(file).Length != data.Length) return false;
            byte[] other = SafeIo.ReadBytes(file, data.Length);
            if (other == null || other.Length != data.Length) return false;
            for (int i = 0; i < data.Length; i++) if (other[i] != data[i]) return false;
            return true;
        }
    }

    /// <summary>Inhalt einer Verknüpfung (.lnk), soweit Dock Pilot ihn anpasst.</summary>
    internal abstract class ShellLink : IDisposable
    {
        public abstract string Target { get; set; }
        public abstract string Arguments { get; set; }
        public abstract string WorkingDirectory { get; set; }
        /// <summary>Symboldatei ohne Nummer; die Nummer bleibt beim Setzen erhalten.</summary>
        public abstract string Icon { get; set; }
        public abstract void Save();
        public virtual void Dispose() { }
    }

    /// <summary>
    /// Verknüpfung über IShellLinkW laden, ändern und speichern. Alles andere darin (Tastenkürzel, Fenstergröße, „Als
    /// Administrator“, App-Kennung) bleibt erhalten. Nur in einem STA-Thread verwenden. Das Ziel wird nicht gesucht (kein Resolve).
    /// </summary>
    internal sealed class ComShellLink : ShellLink
    {
        private readonly string _path;
        private object _com;
        private IShellLinkW Link { get { return (IShellLinkW)_com; } }

        public ComShellLink(string path)
        {
            _path = path;
            _com = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
            try { ((IPersistFile)_com).Load(path, 2 /* STGM_READWRITE */); }
            catch { Dispose(); throw; }
        }

        public override string Target
        {
            get { StringBuilder sb = new StringBuilder(2048); Link.GetPath(sb, sb.Capacity, IntPtr.Zero, 4 /* SLGP_RAWPATH */); return sb.ToString(); }
            set { Link.SetPath(value); }
        }

        public override string Arguments
        {
            get { StringBuilder sb = new StringBuilder(8192); Link.GetArguments(sb, sb.Capacity); return sb.ToString(); }
            set { Link.SetArguments(value); }
        }

        public override string WorkingDirectory
        {
            get { StringBuilder sb = new StringBuilder(2048); Link.GetWorkingDirectory(sb, sb.Capacity); return sb.ToString(); }
            set { Link.SetWorkingDirectory(value); }
        }

        public override string Icon
        {
            get { int index; StringBuilder sb = new StringBuilder(2048); Link.GetIconLocation(sb, sb.Capacity, out index); return sb.ToString(); }
            set { int index; StringBuilder sb = new StringBuilder(2048); Link.GetIconLocation(sb, sb.Capacity, out index); Link.SetIconLocation(value, index); }
        }

        public override void Save()
        {
            ((IPersistFile)_com).Save(_path, true);
        }

        public override void Dispose()
        {
            if (_com != null) Marshal.FinalReleaseComObject(_com);
            _com = null;
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder icon, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string icon, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
