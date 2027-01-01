// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Sicherung: Einträge, Einstellungen und übernommene Symbole in einer Datei

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DockPilot
{
    /// <summary>
    /// Sichert „Dock Pilot.ini“, „Dock.ini“ und den Ordner „Symbole“ in eine einzige Textdatei (*.dockpilot)
    /// und spielt sie wieder ein, z. B. auf einem zweiten PC. Aufbau: Abschnitte „[[Name]]“, Inhalt jeweils Base64 in einer Zeile.
    /// Der Pfad des Symbolordners wird mitgesichert und beim Einspielen in der Dock.ini auf den neuen Ordner umgeschrieben.
    /// </summary>
    internal static class Backup
    {
        public const string Extension = ".dockpilot";
        public static string Filter { get { return L.T("Dock-Pilot-Sicherung (*.dockpilot)|*.dockpilot|Alle Dateien (*.*)|*.*"); } }
        private const string Header = "; Dock Pilot Sicherung 1";
        private const string SecSettings = "Einstellungen", SecDock = "Dock", SecIconDir = "Symbolordner", SecIcon = "Symbol:",
            SecLinkDir = "Verknüpfungsordner", SecLink = "Verknüpfung:";

        /// <summary>Sicherung schreiben. Rückgabe: Fehlertext oder null.</summary>
        public static string Export(string file)
        {
            try
            {
                // gleich als Bytes sammeln; die Grenze der ganzen Datei gilt bei jedem Abschnitt, nicht erst beim Schreiben
                MemoryStream sb = new MemoryStream();
                AddLine(sb, Header);
                Add(sb, SecSettings, Settings.ForBackup(ReadOwn(Settings.DataPath)));
                Add(sb, SecDock, ReadOwn(DockStore.FilePath));
                // weitere Docks (aktives Profil) – ältere Versionen überlesen diese Abschnitte
                for (int n = 2; n <= Settings.ExtraDocks + 1; n++)
                    if (DockStore.ExistsFor(n)) Add(sb, SecDock + n, ReadOwn(DockStore.FileFor(n)));
                Add(sb, SecIconDir, Encoding.UTF8.GetBytes(Settings.IconDirectory));
                // höchstens so viele Symbole, wie das Einlesen annimmt (MaxParts abzüglich Einstellungen, Docks und Symbolordner)
                // Verknüpfungen der übernommenen Ordnermenüs (ab 1.115) – ältere Versionen überlesen diese Abschnitte
                List<KeyValuePair<string, string>> links = LinkFolders.LinkFiles();
                int icons = 0, maxIcons = MaxParts - 3 - Settings.ExtraDocks - (links.Count > 0 ? links.Count + 1 : 0);
                if (maxIcons < 0) throw new Exception(L.T("Der Ordner „Verknüpfungen“ enthält zu viele Dateien für eine Sicherung."));
                if (links.Count > 0) Add(sb, SecLinkDir, Encoding.UTF8.GetBytes(Settings.LinkDirectory));
                foreach (KeyValuePair<string, string> link in links)
                {
                    byte[] data = SafeIo.ReadBytes(link.Value, MaxLink);
                    if (data != null) Add(sb, SecLink + link.Key, data);
                }
                if (Directory.Exists(Settings.IconDirectory))
                    foreach (string f in Directory.GetFiles(Settings.IconDirectory))
                    {
                        // nur Symbole, keine großen Dateien; ein Öffnen, Grenze beim Lesen
                        byte[] data = SafeIo.ReadBytes(f, 4 * 1024 * 1024);
                        if (data == null) continue;
                        if (++icons > maxIcons) throw new Exception(L.F("Der Symbolordner enthält zu viele Dateien für eine Sicherung (höchstens {0}).", maxIcons));
                        Add(sb, SecIcon + Path.GetFileName(f), data);
                    }
                DataFile.WriteBytes(file, sb.ToArray(), MaxFile);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Eigene Datei für die Sicherung lesen (gleiche Grenze wie beim Einlesen); fehlt sie: leer.</summary>
        private static byte[] ReadOwn(string path)
        {
            if (!File.Exists(path)) return new byte[0];
            byte[] data = SafeIo.ReadBytes(path, MaxText);
            if (data == null) throw new IOException(L.F("Die Datei ist zu groß (mehr als {0} MB).", MaxText / 1024 / 1024) + " " + Path.GetFileName(path));
            return data;
        }

        /// <summary>Abschnitt anhängen; würde die Sicherung damit größer als MaxFile, vorher abbrechen (noch vor dem Umwandeln).</summary>
        private static void Add(MemoryStream sb, string name, byte[] data)
        {
            string title = "[[" + name + "]]";
            long size = Encoding.UTF8.GetByteCount(title) + ((long)data.Length + 2) / 3 * 4 + 2 * Environment.NewLine.Length;
            if (sb.Length + size > MaxFile)
                throw new Exception(L.F("Die Sicherung wird zu groß (mehr als {0} MB). Im Symbolordner liegen zu viele große Dateien.", MaxFile / 1024 / 1024));
            AddLine(sb, title);
            AddLine(sb, Convert.ToBase64String(data));
        }

        private static void AddLine(MemoryStream sb, string line)
        {
            byte[] raw = new UTF8Encoding(false).GetBytes(line + Environment.NewLine);
            sb.Write(raw, 0, raw.Length);
        }

        // Grenzen beim Einlesen: Eine Sicherung enthält nur kleine Textdateien und Symbole (beim Sichern höchstens 4 MB je Symbol)
        private const long MaxFile = 64L * 1024 * 1024;     // ganze Datei
        private const int MaxParts = 5000;                  // Abschnitte
        private const int MaxText = DataFile.MaxIni;        // Einstellungen bzw. Einträge eines Docks: wie beim regulären Lesen und Speichern
        private const int MaxIcon = 4 * 1024 * 1024;        // ein Symbol
        private const int MaxLink = 1024 * 1024;            // eine Verknüpfung
        private const long MaxTotal = 64L * 1024 * 1024;    // alle Inhalte zusammen
        private static readonly string[] IconTypes = { ".png", ".ico", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".icl" };

        /// <summary>
        /// Sicherung lesen und vollständig prüfen, ohne etwas zu ändern. Wirft eine Ausnahme mit verständlichem Text,
        /// wenn die Datei keine (gültige) Sicherung ist oder zu groß.
        /// </summary>
        public static BackupContent Open(string file)
        {
            if (!File.Exists(file)) throw new Exception(L.T("Die Datei wurde nicht gefunden."));
            string tooLarge = L.T("Die Datei ist zu groß für eine Sicherung von Dock Pilot.");
            Dictionary<string, byte[]> parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            // ein Öffnen, die Grenze gilt beim Lesen (nicht nur für die vorher abgefragte Größe)
            using (StreamReader reader = new StreamReader(new SafeIo.Limited(
                new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read), MaxFile, tooLarge), Encoding.UTF8))
            {
                string first = reader.ReadLine();
                if (first == null || !first.StartsWith("; Dock Pilot Sicherung", StringComparison.Ordinal))
                    throw new Exception(L.T("Die Datei ist keine Sicherung von Dock Pilot."));
                string name = null, raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    string line = raw.Trim();
                    if (line.StartsWith("[[", StringComparison.Ordinal) && line.EndsWith("]]", StringComparison.Ordinal))
                    {
                        name = line.Substring(2, line.Length - 4);
                        continue;
                    }
                    if (name == null || line.StartsWith(";", StringComparison.Ordinal)) continue;
                    bool icon = name.StartsWith(SecIcon, StringComparison.OrdinalIgnoreCase);
                    if (line.Length == 0)
                    {
                        // leere Zeile direkt nach dem Namen: Die Datei war beim Sichern leer oder fehlte (Einstellungen = Standard-
                        // werte, Dock = keine Einträge). Fehlt auch diese Zeile, ist die Sicherung abgeschnitten und bleibt
                        // unvollständig. Der Name gilt weiter, falls der Inhalt erst nach der Leerzeile kommt.
                        if (!icon && !parts.ContainsKey(name)) AddPart(parts, name, new byte[0]);
                        continue;
                    }
                    int limit = icon ? MaxIcon : name.StartsWith(SecLink, StringComparison.OrdinalIgnoreCase) ? MaxLink : MaxText;
                    if ((long)line.Length * 3 / 4 > limit + 4)
                        throw new Exception(L.F("Die Sicherung enthält einen zu großen Abschnitt („{0}“).", Short(name)));
                    byte[] data;
                    try { data = Convert.FromBase64String(line); }
                    catch { throw new Exception(L.F("Die Sicherung ist beschädigt (Abschnitt „{0}“).", Short(name))); }
                    total += data.Length;
                    if (total > MaxTotal) throw new Exception(L.T("Die Sicherung ist zu groß."));
                    AddPart(parts, name, data);
                    name = null;
                }
            }
            if (!parts.ContainsKey(SecSettings) || !parts.ContainsKey(SecDock))
                throw new Exception(L.T("Die Sicherung ist unvollständig (Einstellungen oder Einträge fehlen)."));

            BackupContent c = new BackupContent();
            c.SettingsData = parts[SecSettings];
            // globales Tastenkürzel des Docks (Tastatursteuerung) aus den Einstellungen der Sicherung
            Dictionary<string, string> flat = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in new UTF8Encoding(false).GetString(StripBom(c.SettingsData)).Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq > 0 && !line.StartsWith(";", StringComparison.Ordinal)) flat[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            c.DockHotkeyModifiers = Ini.GetInt(flat, "TastenkuerzelZusatz", 0, 0, 15);
            c.DockHotkeyKey = Ini.GetInt(flat, "TastenkuerzelTaste", 0, 0, 254);
            // Verknüpfungen der Ordnermenüs: nur .lnk und .url mit zulässigem Pfad; ihr Inhalt wird hier schon geprüft
            foreach (KeyValuePair<string, byte[]> part in parts)
            {
                if (!part.Key.StartsWith(SecLink, StringComparison.OrdinalIgnoreCase)) continue;
                string linkName = part.Key.Substring(SecLink.Length);
                if (LinkFolders.IsLinkName(linkName)) c.Links.Add(new BackupLink { Name = linkName, Data = part.Value, Check = LinkCheck.Read(linkName, part.Value) });
            }
            // Symbole: nur Bilddateien mit einfachem Dateinamen, nichts anderes landet im Symbolordner
            foreach (KeyValuePair<string, byte[]> part in parts)
            {
                if (!part.Key.StartsWith(SecIcon, StringComparison.OrdinalIgnoreCase)) continue;
                string iconName = part.Key.Substring(SecIcon.Length).Trim();
                bool ok = iconName.Length > 0 && iconName.Length <= 120 && iconName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                          iconName.Trim('.').Length > 0 && Array.IndexOf(IconTypes, Path.GetExtension(iconName).ToLowerInvariant()) >= 0;
                if (ok) c.Icons.Add(new KeyValuePair<string, byte[]>(iconName, part.Value));
                else c.SkippedIcons++;
            }
            // Einträge: Pfad des Symbolordners auf diesen PC bzw. dieses Benutzerkonto umschreiben, dann einlesen
            byte[] oldDir;
            string from = parts.TryGetValue(SecIconDir, out oldDir) ? Encoding.UTF8.GetString(oldDir).TrimEnd('\\') : "";
            string to = Settings.IconDirectory.TrimEnd('\\');
            string fromLinks = parts.TryGetValue(SecLinkDir, out oldDir) ? Encoding.UTF8.GetString(oldDir).TrimEnd('\\') : "";
            string toLinks = Settings.LinkDirectory.TrimEnd('\\');
            for (int n = 1; n <= Settings.ExtraDocks + 1; n++)
            {
                byte[] data;
                if (!parts.TryGetValue(n == 1 ? SecDock : SecDock + n, out data)) continue;
                string text = new UTF8Encoding(false).GetString(StripBom(data));
                if (from.Length > 3 && !from.Equals(to, StringComparison.OrdinalIgnoreCase))
                    text = ReplaceIgnoreCase(text, from + "\\", to + "\\");
                if (fromLinks.Length > 3 && !fromLinks.Equals(toLinks, StringComparison.OrdinalIgnoreCase))
                    text = ReplaceIgnoreCase(text, fromLinks + "\\", toLinks + "\\");
                List<DockItem> items = DockStore.ParseItems(Ini.ParseSections(text.Split('\n')));
                c.Docks.Add(new KeyValuePair<int, List<DockItem>>(n, items));
            }
            return c;
        }

        /// <summary>
        /// Verweist der Pfad (nach Auflösen der Umgebungsvariablen) auf einen anderen Rechner? Schon das Laden des
        /// Symbols würde ihn ansprechen, und Windows meldet sich dabei unter Umständen mit dem eigenen Konto an.
        /// Erkannt werden \\Server\Freigabe, \\?\UNC\…, //Server/…, file://Server/… und verbundene Netzlaufwerke
        /// (z. B. Z:, über den Laufwerkstyp).
        /// </summary>
        public static bool IsNetwork(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string s;
            try { s = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')); }
            catch { s = path.Trim(); }
            // erweiterte Pfade (\\?\…, \\.\…): UNC ist Netzwerk, ein Laufwerk wird normal weiter geprüft,
            // alles andere (Volume-GUID, Geräte, Pipes …) ist unklar und gilt deshalb als Netzwerk
            if (s.StartsWith(@"\\?\", StringComparison.Ordinal) || s.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                string rest = s.Substring(4);
                if (rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) return true;
                if (rest.Length >= 2 && rest[1] == ':' && char.IsLetter(rest[0]) && (rest.Length == 2 || rest[2] == '\\'))
                    s = rest;
                else
                    return true;
            }
            if (s.StartsWith(@"\\", StringComparison.Ordinal) || s.StartsWith("//", StringComparison.Ordinal) ||
                s.StartsWith(@"\/", StringComparison.Ordinal) || s.StartsWith(@"/\", StringComparison.Ordinal))
                return true;
            if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                if (!Uri.TryCreate(s, UriKind.Absolute, out uri)) return true; // unklar: lieber als Netzwerk behandeln
                if (uri.IsUnc || (uri.Host.Length > 0 && !uri.IsLoopback)) return true;
                s = uri.LocalPath;
            }
            // verbundenes Netzlaufwerk (z. B. Z:): Der Laufwerkstyp lässt sich abfragen, ohne den Server anzusprechen.
            // Laufwerkstyp unbekannt (Abfrage scheitert, Typ Unknown/NoRootDirectory): wie Netzwerk behandeln, damit ohne
            // Freigabe kein Zugriff erfolgt
            if (s.Length >= 2 && s[1] == ':' && char.IsLetter(s[0]))
            {
                try
                {
                    DriveType type = new DriveInfo(s.Substring(0, 1)).DriveType;
                    if (type == DriveType.Network || type == DriveType.Unknown || type == DriveType.NoRootDirectory) return true;
                }
                catch { return true; }
                return IsRedirected(s);
            }
            // nicht vollständig angegebene Pfade mit Ordnerteil (relativ wie „..\Ordner\Datei“ oder „\Ordner“ ohne
            // Laufwerk): wie beim Öffnen auflösen und das Ergebnis prüfen – über eine Umleitung könnte es sonst
            // unbemerkt auf eine Freigabe zeigen. Adressen wie „shell:…“ oder „https://…“ sind keine Dateipfade.
            if ((s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0) && s.IndexOf(':') < 0)
            {
                string full;
                try { full = Path.GetFullPath(s); }
                catch { return true; }
                if (full.Length >= 3 && full[1] == ':' && char.IsLetter(full[0])) return IsNetwork(full);
                return true; // unklar: lieber als Netzwerk behandeln
            }
            return false;
        }

        /// <summary>
        /// Netzwerkprüfung für eine Symbolangabe ("Datei?Index"): genauso aufgelöst wie beim Laden (Umgebungsvariablen,
        /// relative Angaben im Symbolordner), dann wie jeder andere Pfad geprüft.
        /// </summary>
        public static bool IsNetworkIcon(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            if (IsNetwork(IconLoader.SplitSpecRaw(spec))) return true;
            int index;
            string file;
            try { file = IconLoader.SplitSpec(spec, out index); }
            catch { return true; }
            if (string.IsNullOrEmpty(file)) return false;
            try { file = Path.GetFullPath(file); }
            catch { return true; }
            return IsNetwork(file);
        }

        /// <summary>
        /// Enthält der lokale Pfad eine Umleitung (Reparse Point: symbolische Verknüpfung, Junction, eingebundenes
        /// Laufwerk …)? Sie könnte auf ein Netzwerkziel zeigen; der Pfad wird dann wie ein Netzwerkpfad behandelt.
        /// Geprüft werden nur die Attribute der vorhandenen Teile selbst (ohne der Umleitung zu folgen), von der
        /// Wurzel bis zum ersten fehlenden Teil. Unklare Fälle gelten als umgeleitet.
        /// </summary>
        private static bool IsRedirected(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root) || root.Length != 3 || root[1] != ':') return true;
                string current = root;
                foreach (string part in full.Substring(root.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    current = Path.Combine(current, part);
                    if (!File.Exists(current) && !Directory.Exists(current)) return false; // fehlt: dahinter wird nichts geöffnet
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
                }
                return false;
            }
            catch { return true; }
        }

        /// <summary>Verwendet der Eintrag einen Netzwerkpfad (Ziel, Ordner, „Ausführen in“, mit <paramref name="icon"/> auch das Symbol)?</summary>
        public static bool UsesNetwork(DockItem it, bool icon)
        {
            if (it.IsSeparator) return false;
            if (IsNetwork(it.Kind == ItemKind.Ordnermenue ? it.Folder : it.Command) || IsNetwork(it.WorkingDirectory)) return true;
            return icon && IsNetworkIcon(it.Icon);
        }

        /// <summary>Gelesenen Abschnitt aufnehmen, auch einen leeren; mehr als MaxParts verschiedene: abbrechen.</summary>
        private static void AddPart(Dictionary<string, byte[]> parts, string name, byte[] data)
        {
            if (parts.Count >= MaxParts && !parts.ContainsKey(name)) throw new Exception(L.T("Die Sicherung enthält zu viele Abschnitte."));
            parts[name] = data;
        }

        private static string Short(string name)
        {
            return name.Length > 40 ? name.Substring(0, 40) + "…" : name;
        }

        /// <summary>
        /// Geprüfte Sicherung einspielen: ersetzt „Dock Pilot.ini“ und die Einträge der Docks und ergänzt den Ordner
        /// „Symbole“. Ohne <paramref name="withAdmin"/> bzw. <paramref name="withHotkeys"/> kommen die Einträge ohne
        /// „Als Administrator“ bzw. ohne Tastenkürzel; ohne <paramref name="withNetwork"/> fehlen Einträge mit
        /// Netzwerkpfaden (ein Symbol von einem Netzwerkpfad wird nur entfernt); für Verknüpfungen in Ordnermenüs gilt beides genauso; ohne <paramref name="withLinks"/> bleibt der
        /// Ordner „Verknüpfungen“, wie er ist. Alles wird erst vollständig in einen Hilfsordner geschrieben;
        /// die bisherigen Einstellungen und Einträge bleiben als „.vor-import“ daneben liegen. Geht beim Ersetzen etwas
        /// schief, kommt der bisherige Stand zurück. Rückgabe: Fehlertext oder null.
        /// </summary>
        public static string Import(BackupContent c, bool withAdmin, bool withHotkeys, bool withNetwork, bool withLinks, Settings current)
        {
            string stage = Path.Combine(Settings.DataDirectory, "Wiederherstellen-" + Guid.NewGuid().ToString("N"));
            List<string[]> plan = new List<string[]>();   // { Hilfsdatei, Ziel, Sicherung des alten Stands oder null }
            List<string[]> done = new List<string[]>();
            try
            {
                // 1. alles in den Hilfsordner schreiben (hier scheitert es am ehesten, z. B. bei vollem Datenträger)
                SafeFile.CreateFolder(stage);
                int no = 0;
                foreach (KeyValuePair<string, byte[]> icon in c.Icons)
                {
                    string staged = Path.Combine(stage, "s" + (++no));
                    DataFile.WriteBytes(staged, icon.Value, MaxFile);
                    plan.Add(new[] { staged, Path.Combine(Settings.IconDirectory, icon.Key), null });
                }
                if (withLinks)
                    foreach (BackupLink link in c.Links)
                    {
                        // mit Netzwerkpfad oder nicht eindeutig prüfbar: wie Einträge nur mit Zustimmung
                        if (!withNetwork && link.Check.Risk != LinkRisk.None) continue;
                        string staged = Path.Combine(stage, "v" + (++no));
                        byte[] data = withNetwork ? link.Data : link.Check.WithoutNetworkHints(link.Data);
                        if (!withAdmin && link.Check.Admin) data = LinkCheck.WithoutAdmin(data);
                        DataFile.WriteBytes(staged, data, MaxLink);
                        plan.Add(new[] { staged, LinkFolders.PathOf(link.Name), null });
                    }
                foreach (KeyValuePair<int, List<DockItem>> dock in c.Docks)
                {
                    List<DockItem> items = new List<DockItem>();
                    foreach (DockItem it in dock.Value)
                    {
                        if (!withNetwork && UsesNetwork(it, false)) continue;
                        DockItem copy = it.Clone();
                        if (!withNetwork && IsNetworkIcon(copy.Icon)) copy.Icon = "";
                        if (!withAdmin) copy.RunAsAdmin = false;
                        if (!withHotkeys) { copy.HotkeyKey = 0; copy.HotkeyModifiers = 0; }
                        items.Add(copy);
                    }
                    string staged = Path.Combine(stage, "d" + dock.Key);
                    DataFile.Write(staged, DockStore.Serialize(items));
                    plan.Add(new[] { staged, DockStore.FileFor(dock.Key), null });
                }
                // Einstellungen schon hier endgültig machen (Zustände dieses PCs und die Zustimmung zum Dock-Kürzel),
                // damit nach einem Abbruch mitten im Einspielen nie die unveränderten Werte der Sicherung gelten
                string raw = Path.Combine(stage, "e-roh");
                DataFile.WriteBytes(raw, c.SettingsData, DataFile.MaxIni);
                Settings final = Settings.LoadFrom(raw);
                ApplyLocal(final, current, withHotkeys);
                string settings = Path.Combine(stage, "e");
                DataFile.Write(settings, final.ToIniText());
                plan.Add(new[] { settings, Settings.DataPath, null }); // zuletzt

                // 2. bisherigen Stand sichern – klappt das nicht, wird nichts ersetzt
                no = 0;
                foreach (string[] step in plan)
                {
                    // beim Start nicht gelesen („Ohne Speichern weiter“): bleibt bis zum Neustart unverändert
                    if (DataFile.IsBlocked(step[1]))
                        throw new IOException(L.F("Die Datei konnte beim Start nicht gelesen werden und bleibt bis zum nächsten Start unverändert: {0}", Path.GetFileName(step[1])));
                    if (!File.Exists(step[1])) continue;
                    bool icon = step[1].StartsWith(Settings.IconDirectory, StringComparison.OrdinalIgnoreCase) ||
                                step[1].StartsWith(Settings.LinkDirectory, StringComparison.OrdinalIgnoreCase);
                    // Symbole und Verknüpfungen: alter Stand im Hilfsordner; Einstellungen und Einträge als „.vor-import“ daneben
                    step[2] = icon ? Path.Combine(stage, "alt" + (++no)) : step[1] + ".vor-import";
                    Put(step[1], step[2]);
                }

                // 3. ersetzen
                foreach (string[] step in plan)
                {
                    done.Add(step);
                    Put(step[0], step[1]);
                }
            }
            catch (Exception ex)
            {
                // bisherigen Stand zurückholen: ersetzte Dateien zurückkopieren, neu angelegte entfernen
                bool restored = true;
                for (int i = done.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (done[i][2] != null) Put(done[i][2], done[i][1]);
                        else if (File.Exists(done[i][1])) SafeFile.DeleteFile(done[i][1]);
                    }
                    catch { restored = false; }
                }
                if (restored) TryDelete(stage);
                return ex.Message + (done.Count == 0 ? "" : restored
                    ? "\n\n" + L.T("Der bisherige Stand wurde wiederhergestellt.")
                    : "\n\n" + L.F("Der bisherige Stand konnte nicht vollständig wiederhergestellt werden. Die alten Dateien liegen in:\n{0}", stage));
            }
            TryDelete(stage);
            return null;
        }

        /// <summary>
        /// Werte, die zu diesem PC gehören, aus den bisherigen Einstellungen übernehmen: Update-Schalter, letzte
        /// Prüfung, Stecknadel, aktives Profil; das Dock-Kürzel nur mit Zustimmung aus der Sicherung.
        /// </summary>
        public static void ApplyLocal(Settings target, Settings current, bool withHotkeys)
        {
            target.FirstRun = false;
            target.UpdateDeclined = current == null ? "" : current.UpdateDeclined; // nie aus der Sicherung
            if (current == null) return;
            target.NavPinned = current.NavPinned;
            target.LastUpdateCheck = current.LastUpdateCheck;
            target.UpdateCheck = current.UpdateCheck;
            target.AutoInstall = current.AutoInstall;
            target.KeepFolders = current.KeepFolders;
            target.KeepOldTask = current.KeepOldTask; // Entscheidung zur alten Aufgabe gilt für diesen PC
            target.Profile = current.Profile;
            if (!withHotkeys)
            {
                target.HotkeyModifiers = current.HotkeyModifiers;
                target.HotkeyKey = current.HotkeyKey;
            }
        }

        /// <summary>
        /// Datei in einem Schritt einsetzen (DataFile/SafeFile: Hilfsdatei im Zielordner, dann ersetzen). Bricht Dock Pilot
        /// dabei ab, bleibt das Ziel entweder alt oder neu, nie halb geschrieben.
        /// </summary>
        private static void Put(string source, string target)
        {
            byte[] data = SafeIo.ReadBytes(source, (int)Math.Min(MaxFile, new FileInfo(source).Length));
            if (data == null) throw new IOException(L.F("Die Datei ist zu groß (mehr als {0} MB).", MaxFile / 1024 / 1024) + " " + Path.GetFileName(source));
            DataFile.WriteBytes(target, data, MaxFile);
        }

        /// <summary>Hilfsordner entfernen: die Dateien einzeln (als Administrator geprüft), dann den leeren Ordner.</summary>
        private static void TryDelete(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir)) SafeFile.DeleteFile(f);
                Directory.Delete(dir, false);
            }
            catch { }
        }

        private static byte[] StripBom(byte[] data)
        {
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                byte[] rest = new byte[data.Length - 3];
                Array.Copy(data, 3, rest, 0, rest.Length);
                return rest;
            }
            return data;
        }

        private static string ReplaceIgnoreCase(string text, string from, string to)
        {
            StringBuilder sb = new StringBuilder();
            int pos = 0;
            while (true)
            {
                int i = text.IndexOf(from, pos, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                sb.Append(text, pos, i - pos);
                sb.Append(to);
                pos = i + from.Length;
            }
            sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }
    }

    /// <summary>Geprüfter Inhalt einer Sicherung (noch nicht eingespielt).</summary>
    internal sealed class BackupContent
    {
        public byte[] SettingsData;
        /// <summary>Einträge je Dock (1 = Hauptdock), Pfade schon auf diesen PC umgeschrieben.</summary>
        public readonly List<KeyValuePair<int, List<DockItem>>> Docks = new List<KeyValuePair<int, List<DockItem>>>();
        public readonly List<KeyValuePair<string, byte[]>> Icons = new List<KeyValuePair<string, byte[]>>();
        /// <summary>Verknüpfungen der Ordnermenüs, Name = Pfad ab dem Ordner „Verknüpfungen“.</summary>
        public readonly List<BackupLink> Links = new List<BackupLink>();
        /// <summary>Globales Tastenkürzel des Docks in der Sicherung (0 = keins); nur mit „Tastenkürzel übernehmen“.</summary>
        public int DockHotkeyModifiers, DockHotkeyKey;
        /// <summary>Abschnitte mit Symbolen, die nicht übernommen werden (kein Bild oder ungültiger Name).</summary>
        public int SkippedIcons;

        public int Count(Func<DockItem, bool> test)
        {
            int n = 0;
            foreach (KeyValuePair<int, List<DockItem>> dock in Docks)
                foreach (DockItem it in dock.Value)
                    if (test(it)) n++;
            return n;
        }

        public int EntryCount { get { return Count(delegate (DockItem it) { return !it.IsSeparator; }); } }
        public int AdminCount { get { return Count(delegate (DockItem it) { return !it.IsSeparator && it.Kind == ItemKind.Programm && it.RunAsAdmin; }); } }
        public int HotkeyCount { get { return Count(delegate (DockItem it) { return !it.IsSeparator && it.HotkeyKey > 0; }); } }
        public int NetworkCount { get { return Count(delegate (DockItem it) { return Backup.UsesNetwork(it, true); }); } }
    }
}
