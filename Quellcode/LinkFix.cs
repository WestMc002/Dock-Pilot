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
        /// <summary>Anzahl geprüfter Verknüpfungen.</summary>
        public int Checked;
        /// <summary>Was offen bleibt: fehlende Symbole, Pfade in den alten Ordner, nicht lesbare Verknüpfungen.</summary>
        public readonly List<LinkIssue> Left = new List<LinkIssue>();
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
                string name = Path.GetFileNameWithoutExtension(file);
                Checked++;
                try
                {
                    DateTime time = File.GetLastWriteTimeUtc(file);
                    bool changed = ext == ".lnk" ? Link(file, name) : Url(file, name);
                    if (changed)
                    {
                        Fixed++;
                        try { File.SetLastWriteTimeUtc(file, time); } catch { } // Sortierung „Neueste zuerst“
                    }
                }
                catch (Exception ex)
                {
                    // eine nicht lesbare Verknüpfung hält die Übernahme nicht auf: Kopie bleibt, wie sie ist
                    Log.Write("Verknüpfung prüfen", Path.GetFileName(file) + ": " + ex.Message);
                    Add(name, LinkTrouble.Unreadable, ex.Message);
                }
            }
            foreach (string sub in Directory.GetDirectories(dir))
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) Folder(sub); // Umleitungen nicht folgen
        }

        private void Add(string name, LinkTrouble trouble, string detail)
        {
            if (!Left.Exists(delegate (LinkIssue i) { return i.Name == name && i.Trouble == trouble && i.Detail == detail; }))
                Left.Add(new LinkIssue { Name = name, Trouble = trouble, Detail = detail });
        }

        /// <summary>Was nach dem Anpassen noch im Pfad steht, als offen vermerken.</summary>
        private void CheckPath(string name, string path)
        {
            if (Old(path)) Add(name, LinkTrouble.OldPath, LinkFolders.Full(path));
        }

        /// <summary>Wie CheckPath für das Symbol: Fehlt das Bild, zählt sein Dateiname (so muss es in „Symbole“ heißen).</summary>
        public void CheckIcon(string name, string icon)
        {
            string full = LinkFolders.Full(icon);
            if (full != null && Ours(full) && IsImage(full) && !File.Exists(full)) Add(name, LinkTrouble.MissingIcon, Path.GetFileName(full));
            else CheckPath(name, icon);
        }

        private bool Link(string file, string name)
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
            {
                CheckPath(name, link.Target);
                CheckPath(name, link.WorkingDirectory);
                CheckIcon(name, link.Icon);
                if (OldText(link.Arguments)) Add(name, LinkTrouble.OldPath, link.Arguments);
            }
            return changed;
        }

        private bool Url(string file, string name)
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
                bool icon = key.Equals("IconFile", StringComparison.OrdinalIgnoreCase);
                if (icon) next = Icon(value);
                else if (key.Equals("WorkingDirectory", StringComparison.OrdinalIgnoreCase)) next = Moved(value);
                else if (key.Equals("URL", StringComparison.OrdinalIgnoreCase))
                {
                    if (!value.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
                    Uri uri;
                    if (!Uri.TryCreate(value, UriKind.Absolute, out uri)) continue;
                    next = Moved(uri.LocalPath);
                    if (next != null) next = new Uri(next).AbsoluteUri;
                    else CheckPath(name, uri.LocalPath);
                }
                else continue;
                // lässt sich der neue Pfad in der Kodierung der Datei nicht schreiben, bleibt die Zeile
                if (next != null && enc.GetString(enc.GetBytes(next)) == next)
                {
                    lines[i] = line.Substring(0, eq + 1) + next + end;
                    changed = true;
                }
                else if (icon) CheckIcon(name, value);
                else CheckPath(name, value);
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

        private static bool IsImage(string full)
        {
            return Array.IndexOf(ImageTypes, Path.GetExtension(full).ToLowerInvariant()) >= 0;
        }

        /// <summary>
        /// Symbol, um das sich Dock Pilot kümmert: im alten Ordner oder in einem Ordner „Symbole“ von Dock Pilot (auch dem eines
        /// anderen Benutzers, z. B. nach dem Wiederherstellen einer Sicherung). Netzwerkpfade nie: nicht einmal nachsehen.
        /// </summary>
        private bool Ours(string full)
        {
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            if (Old(full)) return true;
            string dir = Path.GetDirectoryName(full);
            return dir != null && Path.GetFileName(dir).Equals(Path.GetFileName(Settings.IconDirectory), StringComparison.OrdinalIgnoreCase) &&
                (dir.Equals(Settings.IconDirectory, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(Path.GetFileName(Path.GetDirectoryName(dir)), "Dock Pilot", StringComparison.OrdinalIgnoreCase));
        }

        private bool OldText(string text)
        {
            string t;
            try { t = Environment.ExpandEnvironmentVariables(text ?? ""); } catch { t = text ?? ""; }
            return _roots.Exists(delegate (string r) { return t.IndexOf(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0; });
        }

        /// <summary>
        /// Symboldatei aus dem alten Ordner: liegt sie in einem kopierten Ordner, dorthin zeigen; sonst das Bild nach „Symbole“
        /// kopieren. Gibt es das Bild dort nicht mehr, gilt ein gleichnamiges in „Symbole“ (ab 1.116; RocketDock schon gelöscht).
        /// null = nichts zu tun oder nicht möglich (fehlt auch dort, kein Bild).
        /// </summary>
        public string Icon(string file)
        {
            string moved = Moved(file);
            if (moved != null) return moved;
            string full = LinkFolders.Full(file), known;
            if (full == null || !Ours(full) || !IsImage(full)) return null;
            if (_icons.TryGetValue(full, out known)) return known;
            if (!File.Exists(full))
            {
                string own = Path.Combine(Settings.IconDirectory, Path.GetFileName(full));
                if (!File.Exists(own)) return null;
                _icons[full] = own;
                return own;
            }
            if (!Old(full)) return null; // liegt schon in „Symbole“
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

    internal enum LinkTrouble { MissingIcon, OldPath, Unreadable }

    /// <summary>Offener Punkt einer Verknüpfung. Detail: Dateiname des fehlenden Symbols, alter Pfad oder Fehlertext.</summary>
    internal sealed class LinkIssue
    {
        public string Name, Detail;
        public LinkTrouble Trouble;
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
