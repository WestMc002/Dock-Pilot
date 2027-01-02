// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Ordner der Ordnermenüs aus „Programme“ in den Datenordner übernehmen

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace DockPilot
{
    /// <summary>
    /// Ordnermenüs, deren Ordner unter „Programme“ im Ordner von RocketDock oder Dock Pilot liegen (ab 1.115): Dort lässt sich
    /// ohne Administratorrechte nichts ablegen, und mit dem Ordner von RocketDock verschwinden auch die Menüs. Die Ordner
    /// werden nach „Verknüpfungen“ im Datenordner kopiert und die Einträge aller Docks und Profile umgestellt. Die alten
    /// Ordner bleiben unverändert liegen. Andere Ordner unter „Programme“ werden nie angefasst (dort liegen echte Programme).
    /// </summary>
    internal static class LinkFolders
    {
        private const int MaxFiles = 10000, MaxFile = 64 * 1024 * 1024;
        private const long MaxTotal = 512L * 1024 * 1024;
        private const string StagePrefix = "Ordner-";
        private static readonly char Sep = Path.DirectorySeparatorChar;

        /// <summary>Ordner unter „Programme“, aus denen übernommen wird.</summary>
        private static List<string> OldRoots()
        {
            List<string> roots = new List<string>();
            foreach (string name in new[] { "ProgramFiles(x86)", "ProgramFiles", "ProgramW6432" })
            {
                string programs = Full(Environment.GetEnvironmentVariable(name));
                if (programs == null) continue;
                foreach (string folder in new[] { "RocketDock", "Dock Pilot" }) AddOnce(roots, Path.Combine(programs, folder));
                string own = Full(AppInfo.ExeDirectory);
                if (own != null && Under(own, programs)) AddOnce(roots, own);
            }
            return roots;
        }

        private static void AddOnce(List<string> list, string path)
        {
            if (!list.Exists(delegate (string p) { return p.Equals(path, StringComparison.OrdinalIgnoreCase); })) list.Add(path);
        }

        /// <summary>Vollständiger Pfad ohne \ am Ende; null, wenn leer, nicht vollständig angegeben oder ungültig.</summary>
        internal static string Full(string path)
        {
            try
            {
                string p = IconLoader.Expand(path);
                if (p.Length == 0 || !Path.IsPathRooted(p)) return null;
                return Path.GetFullPath(p).TrimEnd(Sep);
            }
            catch { return null; }
        }

        internal static bool Under(string path, string root)
        {
            return path.StartsWith(root + Sep, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Betroffene Ordner aller Docks und Profile, nur die obersten (Unterordner kommen mit). Leer = nichts zu tun. Der
        /// Programmordner selbst zählt nicht, nur Ordner darin. Nicht gelesene Dateien bleiben außen vor.
        /// </summary>
        public static List<string> Find()
        {
            List<string> roots = OldRoots(), found = new List<string>();
            foreach (string file in Files())
                foreach (DockItem it in ReadItems(file))
                {
                    if (it.IsSeparator) continue;
                    // auch ein einfacher Eintrag, der auf einen solchen Ordner zeigt
                    string folder = Full(it.Kind == ItemKind.Ordnermenue ? it.Folder : it.Command);
                    if (folder == null || !roots.Exists(delegate (string r) { return Under(folder, r); })) continue;
                    if (Directory.Exists(folder)) AddOnce(found, folder);
                }
            List<string> top = found.FindAll(delegate (string f) { return !found.Exists(delegate (string o) { return Under(f, o); }); });
            top.Sort(StringComparer.CurrentCultureIgnoreCase);
            return top;
        }

        /// <summary>Dateien mit Einträgen: alle Docks aller Profile.</summary>
        private static List<string> Files()
        {
            List<string> profiles = DockStore.Profiles(), files = new List<string>();
            profiles.Insert(0, "");
            foreach (string profile in profiles)
                for (int n = 1; n <= Settings.ExtraDocks + 1; n++)
                {
                    string file = DockStore.FileFor(profile, n);
                    if (File.Exists(file) && !DataFile.IsBlocked(file)) files.Add(file);
                }
            return files;
        }

        private static List<DockItem> ReadItems(string file)
        {
            List<KeyValuePair<string, Dictionary<string, string>>> sections = Ini.ReadSections(file);
            return sections == null ? new List<DockItem>() : DockStore.ParseItems(sections);
        }

        /// <summary>
        /// Ordner in den Datenordner kopieren. Erst vollständig in einen Hilfsordner, dann umbenennen: Scheitert etwas, bleibt
        /// nichts Halbes zurück. Die Verknüpfungen darin werden gleich geprüft und angepasst (fix). Läuft im Hintergrund, in einem
        /// STA-Thread. Rückgabe: alter Ordner → neuer Ordner; wirft bei jedem Fehler.
        /// </summary>
        public static Dictionary<string, string> Copy(List<string> sources, out LinkFix fix)
        {
            string stage = Path.Combine(Settings.DataDirectory, StagePrefix + Guid.NewGuid().ToString("N"));
            RemoveOldStages();
            fix = null;
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> done = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                SafeFile.CreateFolder(stage);
                int files = 0;
                long total = 0;
                foreach (string source in sources)
                {
                    string name = NameFor(source), free = name;
                    for (int n = 2; Exists(Path.Combine(Settings.LinkDirectory, free)) || Exists(Path.Combine(stage, free)); n++) free = name + " (" + n + ")";
                    CopyTree(source, Path.Combine(stage, free), ref files, ref total);
                    map[source] = Path.Combine(Settings.LinkDirectory, free);
                }
                // erst jetzt stehen alle neuen Ordner fest: Verknüpfungen noch im Hilfsordner prüfen
                fix = new LinkFix(OldRoots(), map);
                fix.Folder(stage);
                SafeFile.CreateFolder(Settings.LinkDirectory);
                foreach (KeyValuePair<string, string> m in map)
                {
                    Directory.Move(Path.Combine(stage, Path.GetFileName(m.Value)), m.Value);
                    done[m.Key] = m.Value;
                }
                return map;
            }
            catch
            {
                Remove(done, fix);
                throw;
            }
            finally { DeleteTree(stage); }
        }

        /// <summary>
        /// Schon übernommene Verknüpfungen noch einmal prüfen und anpassen (ab 1.116, Einstellungen › Allgemein): Symbole, die es
        /// am alten Ort nicht mehr gibt, sucht LinkFix in „Symbole“. Läuft im Hintergrund, in einem STA-Thread.
        /// </summary>
        public static LinkFix Check()
        {
            LinkFix fix = new LinkFix(OldRoots(), new Dictionary<string, string>());
            if (!Directory.Exists(Settings.LinkDirectory)) return fix;
            fix.Folder(Settings.LinkDirectory);
            // Windows merkt sich Symbole je Datei: neu nachsehen lassen
            try { foreach (KeyValuePair<string, string> link in LinkFiles()) SHChangeNotify(0x2000 /* SHCNE_UPDATEITEM */, 5 /* SHCNF_PATHW */, link.Value, IntPtr.Zero); }
            catch (Exception ex) { Log.Write("Verknüpfungen prüfen", ex); }
            return fix;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

        private static bool Exists(string path)
        {
            return Directory.Exists(path) || File.Exists(path);
        }

        /// <summary>Name im Datenordner: wie der Ordner; für „…\RocketDock\Verknüpfungen“ selbst der Name des Programmordners.</summary>
        private static string NameFor(string source)
        {
            string name = Path.GetFileName(source);
            if (!name.Equals("Verknüpfungen", StringComparison.OrdinalIgnoreCase)) return name;
            string parent = Path.GetFileName(Path.GetDirectoryName(source) ?? "");
            return string.IsNullOrEmpty(parent) ? name : parent;
        }

        private static void CopyTree(string from, string to, ref int files, ref long total)
        {
            // einer Umleitung (Junction, symbolische Verknüpfung) nicht folgen: lieber gar nicht übernehmen als unvollständig
            if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
                throw new IOException(L.F("Der Ordner enthält eine Umleitung und wird nicht übernommen:\n{0}", from));
            SafeFile.CreateFolder(to);
            foreach (string file in Directory.GetFiles(from))
            {
                FileInfo info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(L.F("Der Ordner enthält eine Umleitung und wird nicht übernommen:\n{0}", file));
                total += info.Length;
                if (++files > MaxFiles || total > MaxTotal)
                    throw new IOException(L.F("Die Ordner sind zu groß (mehr als {0} Dateien oder {1} MB).", MaxFiles, MaxTotal / 1024 / 1024));
                string target = Path.Combine(to, info.Name);
                DataFile.Copy(file, target, MaxFile);
                if (new FileInfo(target).Length != info.Length) throw new IOException(L.F("Die Datei wurde nicht vollständig kopiert:\n{0}", file));
                try
                {
                    File.SetLastWriteTimeUtc(target, info.LastWriteTimeUtc); // Sortierung „Neueste zuerst“
                    FileAttributes keep = info.Attributes & (FileAttributes.Hidden | FileAttributes.System); // z. B. desktop.ini
                    if (keep != 0) File.SetAttributes(target, File.GetAttributes(target) | keep);
                }
                catch (Exception ex) { Log.Write("Ordner übernehmen", ex); } // Inhalt stimmt, nur Datum oder Attribute fehlen
            }
            foreach (string folder in Directory.GetDirectories(from)) CopyTree(folder, Path.Combine(to, Path.GetFileName(folder)), ref files, ref total);
            try { Directory.SetLastWriteTimeUtc(to, Directory.GetLastWriteTimeUtc(from)); } catch { }
        }

        /// <summary>
        /// Einträge aller Docks und Profile auf die neuen Ordner umstellen (im UI-Thread, wenn gerade niemand etwas ändert).
        /// Scheitert eine Datei, kommen die schon geänderten zurück und die Ausnahme geht weiter.
        /// </summary>
        public static void UpdateItems(Dictionary<string, string> map, LinkFix fix)
        {
            List<KeyValuePair<string, byte[]>> changed = new List<KeyValuePair<string, byte[]>>();
            try
            {
                foreach (string file in Files())
                {
                    byte[] old = SafeIo.ReadBytes(file, DataFile.MaxIni);
                    List<DockItem> items = ReadItems(file);
                    bool change = false;
                    foreach (DockItem it in items)
                    {
                        if (it.IsSeparator) continue;
                        it.Folder = Map(it.Folder, map, ref change);
                        it.Command = Map(it.Command, map, ref change);
                        it.WorkingDirectory = Map(it.WorkingDirectory, map, ref change);
                        string icon = IconLoader.SplitSpecRaw(it.Icon);
                        if (icon.Length > 0) {
                            // auch ein Symbol, das noch direkt im Ordner von RocketDock liegt
                            bool rooted = Path.IsPathRooted(IconLoader.Expand(icon));
                            string moved = rooted ? fix.Icon(icon) : null;
                            if (moved != null) { it.Icon = moved + it.Icon.Substring(icon.Length); change = true; }
                            else if (rooted) fix.CheckIcon(it.Title, icon);
                        }
                    }
                    if (!change) continue;
                    changed.Add(new KeyValuePair<string, byte[]>(file, old));
                    DataFile.Write(file, DockStore.Serialize(items));
                }
            }
            catch
            {
                foreach (KeyValuePair<string, byte[]> c in changed)
                    try { DataFile.WriteBytes(c.Key, c.Value, DataFile.MaxIni); }
                    catch (Exception ex) { Log.Write("Ordner übernehmen, zurückstellen", ex); }
                throw;
            }
        }

        /// <summary>Liegt der Pfad in einem übernommenen Ordner (oder ist es einer), den neuen Pfad liefern, sonst unverändert.</summary>
        private static string Map(string value, Dictionary<string, string> map, ref bool change)
        {
            string path = string.IsNullOrEmpty(value) ? null : Full(value);
            if (path == null) return value;
            foreach (KeyValuePair<string, string> m in map)
            {
                bool same = path.Equals(m.Key, StringComparison.OrdinalIgnoreCase);
                if (!same && !Under(path, m.Key)) continue;
                change = true;
                return same ? m.Value : m.Value + path.Substring(m.Key.Length);
            }
            return value;
        }

        /// <summary>Gerade angelegte Kopien wieder entfernen (nur nach einem Fehler).</summary>
        public static void Remove(Dictionary<string, string> map, LinkFix fix)
        {
            if (fix != null)
                foreach (string icon in fix.NewIcons) try { SafeFile.DeleteFile(icon); } catch { }
            foreach (string folder in map.Values) DeleteTree(folder);
        }

        /// <summary>Hilfsordner eines abgebrochenen Versuchs entfernen.</summary>
        private static void RemoveOldStages()
        {
            try
            {
                if (!Directory.Exists(Settings.DataDirectory)) return;
                foreach (string dir in Directory.GetDirectories(Settings.DataDirectory, StagePrefix + "*"))
                {
                    Guid id;
                    if (Guid.TryParseExact(Path.GetFileName(dir).Substring(StagePrefix.Length), "N", out id)) DeleteTree(dir);
                }
            }
            catch { }
        }

        private static void DeleteTree(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } // folgt Umleitungen nicht
            catch (Exception ex) { Log.Write("Ordner übernehmen, aufräumen", ex); }
        }

        // ------------------------------------------------------------------ Sicherung

        /// <summary>Verknüpfungen (.lnk, .url) im Datenordner mit ihrem Pfad ab „Verknüpfungen“, für die Sicherung.</summary>
        public static List<KeyValuePair<string, string>> LinkFiles()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            if (Directory.Exists(Settings.LinkDirectory)) Collect(Settings.LinkDirectory, "", list);
            return list;
        }

        private static void Collect(string dir, string prefix, List<KeyValuePair<string, string>> list)
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = prefix + Path.GetFileName(file);
                if (IsLinkName(name)) list.Add(new KeyValuePair<string, string>(name, file));
            }
            foreach (string sub in Directory.GetDirectories(dir)) Collect(sub, prefix + Path.GetFileName(sub) + "\\", list);
        }

        /// <summary>
        /// Zulässiger Name einer Verknüpfung in einer Sicherung: nur .lnk und .url, Teile ohne verbotene Zeichen, kein „..“,
        /// damit nichts außerhalb von „Verknüpfungen“ landet.
        /// </summary>
        public static bool IsLinkName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 200) return false;
            string[] parts = name.Split('\\');
            if (parts.Length > 10) return false;
            foreach (string part in parts)
            {
                if (part.Length == 0 || part.IndexOfAny(new[] { ':', '/', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
                foreach (char c in part) if (c < ' ') return false;
                if (part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal)) return false; // auch „.“ und „..“
                string bare = part.Split('.')[0].Trim().ToUpperInvariant();
                if (bare == "CON" || bare == "PRN" || bare == "AUX" || bare == "NUL" ||
                    (bare.Length == 4 && (bare.StartsWith("COM", StringComparison.Ordinal) || bare.StartsWith("LPT", StringComparison.Ordinal)))) return false;
            }
            return name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Ziel einer Verknüpfung aus der Sicherung.</summary>
        public static string PathOf(string name)
        {
            return Path.Combine(Settings.LinkDirectory, name.Replace('\\', Sep));
        }
    }
}
