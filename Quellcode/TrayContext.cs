// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DockPilot
{
    /// <summary>Startet das Dock und das Tray-Symbol (Einstellungen, Updates, Beenden).</summary>
    internal sealed class TrayContext : ApplicationContext
    {
        public const string ShowSettingsEventName = "DockPilot_ShowSettings";

        private readonly Settings _settings;
        private readonly DockWindow _dock;
        private readonly NotifyIcon _tray;
        private readonly Icon _appIcon;
        private readonly Icon _trayIcon;
        private readonly EventWaitHandle _showEvent;
        private readonly RegisteredWaitHandle _showWait;
        private readonly Control _invoker;
        private readonly System.Windows.Forms.Timer _updateTimer;
        private readonly System.Windows.Forms.Timer _autoRetry; // automatisches Update verschoben: in 5 Minuten erneut versuchen
        private SettingsForm _form;
        private readonly ContextMenuStrip _trayMenu;
        private Point _menuAnchor;
        private bool _balloonIsUpdate;
        private string _notifiedVersion;

        /// <param name="afterUpdate">Neustart durch das Update-Skript (--nach-update): Ergebnis anzeigen.</param>
        /// <param name="trayOnly">Nach dem Update nur im Infobereich (/tray); sonst wieder die Einstellungen öffnen.</param>
        public TrayContext(bool afterUpdate, bool trayOnly)
        {
            _invoker = new Control();
            IntPtr h = _invoker.Handle;
            GC.KeepAlive(h);

            Theme.Accent = Theme.SystemAccent;
            _settings = Settings.Load();
            if (!Demo.Active) Ui.Language = Ui.ResolveLanguage(_settings.Language);
            if (_settings.Profile.Length > 0 && !Directory.Exists(DockStore.DirectoryOf(_settings.Profile))) _settings.Profile = ""; // Profilordner fehlt
            DockStore.Profile = _settings.Profile;
            _appIcon = LoadIcon(32);
            _trayIcon = LoadIcon(SystemInformation.SmallIconSize.Width);
            Autostart.UpdateMovedPath();

            // Erster Start: RocketDock gefunden? Dann anbieten, alles zu übernehmen
            List<DockItem> items = DockStore.Load();
            bool firstStart = !DockStore.Exists;
            if (firstStart)
            {
                string rd = RocketDockImport.Find();
                if (rd != null && MessageBox.Show(
                    Ui.Get(TextId.RocketDockFound),
                    AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    List<DockItem> imported = RunImport(rd, null);
                    if (imported != null) items = imported;
                }
                if (items.Count == 0) items = DefaultItems();
                DockStore.Save(items);
            }

            _dock = new DockWindow(_settings, items);
            _dock.Shared = _settings;
            _dock.SharedChanged = delegate { SyncDocks(null); };
            _dock.HotkeyPressed = delegate { foreach (DockWindow d in _extra) if (d != null) d.ToggleQuiet(); };
            _dock.OpenSettings = ShowSettings;
            _dock.ShowAbout = delegate { AboutDialog.ShowFor(VisibleForm); };
            _dock.ExitApp = ExitApp;
            _dock.Show();
            SyncDocks(null);

            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = AppInfo.Name;
            _trayMenu = new ContextMenuStrip();
            KeepOpenForToggles(_trayMenu);
            _trayMenu.Opening += delegate (object sender, System.ComponentModel.CancelEventArgs e)
            {
                BuildTrayMenu(); // jedes Mal frisch: Design, Akzentfarbe und Zustände aktuell
                _menuAnchor = Cursor.Position;
                e.Cancel = false;
            };
            _trayMenu.Opened += delegate
            {
                // bei mehreren Bildschirmen nicht auf den Nachbarbildschirm ragen (globale Vorgabe)
                MenuHelper.KeepOnScreen(_trayMenu, _menuAnchor);
                MenuHelper.RoundCorners(_trayMenu);
            };
            _tray.ContextMenuStrip = _trayMenu;
            // Linksklick und Doppelklick = Einstellungen, Rechtsklick = Menü
            _tray.MouseClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowSettings();
            };
            _tray.MouseDoubleClick += delegate (object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowSettings();
            };
            _tray.Visible = true;

            // mit Zugriffsrechten für das eigene Konto: auch ein normaler Start erreicht eine Instanz mit Administratorrechten
            _showEvent = SingleInstance.CreateShowEvent(ShowSettingsEventName);
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, delegate
            {
                // zweiter Programmstart: nur das Dock einblenden (die Einstellungen öffnet das Tray-Symbol)
                try
                {
                    _invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        _dock.ShowNow();
                        foreach (DockWindow d in _extra) if (d != null) d.ShowNow();
                    });
                }
                catch { }
            }, null, -1, false);

            if (_settings.FirstRun)
            {
                _settings.FirstRun = false;
                _settings.Save();
                _tray.ShowBalloonTip(7000, Ui.Get(TextId.RunningTitle),
                    Ui.Get(TextId.RunningText),
                    ToolTipIcon.Info);
            }
            if (!_dock.HotkeyOk && _settings.HotkeyKey > 0)
                _tray.ShowBalloonTip(6000, Ui.Get(TextId.HotkeyTakenTitle),
                    Ui.Get(TextId.HotkeyTakenText, ComboHotkeyBox.Describe(_settings.HotkeyModifiers, _settings.HotkeyKey)),
                    ToolTipIcon.Warning);
            WarnIfRocketDockRunning();

            // ---------- Updates (Vorlage: WindowGrid / Fensterpositionen wiederherstellen) ----------
            if (afterUpdate)
            {
                string result = Updater.LastResult(Program.UpdateAttempt);
                // kurze, verständliche Meldung; der technische Text steht im Fehlerprotokoll
                if (result != null && result.StartsWith("OK "))
                    _tray.ShowBalloonTip(6000, Ui.Get(TextId.UpdatedTitle), Ui.Get(TextId.UpdatedText, AppInfo.ShortVersion(result.Substring(2).Trim())), ToolTipIcon.Info);
                else if (result != null && result.StartsWith("ZURUECK"))
                    _tray.ShowBalloonTip(6000, Ui.Get(TextId.RestoredTitle), Ui.Get(TextId.RestoredText), ToolTipIcon.Info);
                else if (result != null)
                {
                    Log.Write("Update", result);
                    _tray.ShowBalloonTip(8000, Ui.Get(TextId.UpdateNotInstalled),
                        Ui.Get(TextId.UpdateFailedText), ToolTipIcon.Warning);
                }
                // Einstellungen waren vor dem Update offen: wieder öffnen
                if (!trayOnly) _invoker.BeginInvoke((MethodInvoker)ShowSettings);
            }
            AboutDialog.LiveSettings = _settings;
            // „Automatisch aktualisieren“ eingeschaltet bzw. Info-Fenster geschlossen: sofort versuchen,
            // wenn schon eine neue Version bekannt ist
            AboutDialog.AutoInstallChanged = delegate { _invoker.BeginInvoke((MethodInvoker)TryAutoUpdate); };
            AboutDialog.StartInstall = delegate
            {
                _invoker.BeginInvoke((MethodInvoker)delegate { Updater.InstallInteractive(VisibleForm, _invoker, null); });
            };
            Updater.AvailableChanged += delegate { NotifyUpdate(); };
            Updater.ExitRequested += delegate { ExitWhenIdle(); };
            _tray.BalloonTipClicked += delegate
            {
                if (_balloonIsUpdate) Updater.InstallInteractive(VisibleForm, _invoker, null);
            };
            _tray.BalloonTipClosed += delegate { _balloonIsUpdate = false; };
            // still im Hintergrund (globale Vorgabe): etwa 15 s nach jedem Start ohne 20-Stunden-Sperre,
            // danach alle 6 Stunden nachsehen, ob die Prüfung fällig ist (höchstens alle 20 Stunden).
            // Abschaltbar im Info-Fenster („Automatisch prüfen“).
            _updateTimer = new System.Windows.Forms.Timer();
            _updateTimer.Interval = 15000;
            _updateTimer.Tick += delegate
            {
                bool atStart = _updateTimer.Interval != 6 * 60 * 60 * 1000;
                _updateTimer.Interval = 6 * 60 * 60 * 1000;
                if (Demo.Active || !_settings.UpdateCheck) return;
                if (atStart || Updater.Due(_settings))
                    Updater.CheckAsync(_settings, _invoker, false, delegate { TryAutoUpdate(); });
            };
            _updateTimer.Start();
            // „--aktualisieren“: mit normalen Rechten neu gestartet, um das Update zu installieren (ohne neue Rückfrage) –
            // aber nur das Release, dem in der alten Instanz zugestimmt wurde (Version und signierte Prüfsumme aus dem
            // Auftrag). Ist inzwischen ein anderes Release veröffentlicht, erneut fragen (Rückfrage mit der neuen Version).
            // Wird der übernommene Auftrag nicht installiert (kein passendes Release, nicht installierbar, andere Version,
            // Fehler), endet der Auftrag: Merker zurücksetzen und die normale Update-Prüfung starten (ab 1.102, globale
            // Vorgabe vom 13.12.2026). Sonst bliebe „--aktualisieren“ für die ganze Laufzeit gesetzt und verhinderte z. B.
            // den Neustart mit normalen Rechten beim automatischen Update (TryAutoUpdate).
            if (Program.InstallNow && (Demo.Active || Autostart.IsElevated))
                EndInstallNow(Demo.Active ? "Screenshot-Modus" : "läuft mit Administratorrechten", false);
            if (Program.InstallNow)
                Updater.CheckAsync(_settings, _invoker, false, delegate
                {
                    ReleaseInfo found = Updater.Available;
                    if (found == null || !Updater.CanInstall())
                    {
                        EndInstallNow(found == null ? "kein Update gefunden" : "Update hier nicht installierbar", true);
                        return;
                    }
                    if (!string.Equals(found.Version, Program.ApprovedVersion, StringComparison.Ordinal) ||
                        !string.Equals(found.Sha256, Program.ApprovedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Write("Update", "Updateauftrag für Version " + Program.ApprovedVersion + ", gefunden wurde " +
                            found.Version + " (oder eine andere Prüfsumme) – nicht ohne neue Zustimmung installiert.");
                        Program.InstallNow = false;
                        Updater.InstallInteractive(VisibleForm, _invoker, null);
                        return;
                    }
                    Updater.InstallSilently(_invoker, trayOnly, delegate (string error)
                    {
                        EndInstallNow("Installation fehlgeschlagen", true);
                        MessageBox.Show(Ui.Get(TextId.UpdateNotInstalledError, error),
                            AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                });
            if (Program.OldInstanceUnclear && !Demo.Active)
                _invoker.BeginInvoke((MethodInvoker)delegate
                {
                    MessageBox.Show(Ui.Get(TextId.OldInstanceUnclear),
                        AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                });
            _autoRetry = new System.Windows.Forms.Timer();
            _autoRetry.Interval = 5 * 60 * 1000;
            _autoRetry.Tick += delegate { _autoRetry.Stop(); TryAutoUpdate(); };
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            CheckOldTask();
        }

        /// <summary>
        /// Übernommenen Updateauftrag beenden, ohne zu installieren: Merker zurücksetzen, Grund ins Fehlerprotokoll und
        /// (wenn gewünscht) die normale Update-Prüfung mit automatischem Aktualisieren starten.
        /// </summary>
        private void EndInstallNow(string reason, bool check)
        {
            if (!Program.InstallNow) return;
            Program.InstallNow = false;
            Log.Write("Update", "Updateauftrag übernommen, aber nicht installiert (" + reason + ") – normale Update-Prüfung.");
            if (check && !Demo.Active)
                Updater.CheckAsync(_settings, _invoker, false, delegate { TryAutoUpdate(); });
        }

        /// <summary>
        /// Frühere Versionen konnten Dock Pilot über eine Aufgabe mit Administratorrechten starten. Gibt es sie noch,
        /// Entfernen anbieten: Sonst liefe das Dock und alles, was daraus startet, als Administrator.
        /// </summary>
        private void CheckOldTask()
        {
            if (Demo.Active || _settings.KeepOldTask) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                OldTask task = Autostart.QueryOldTask();
                if (task == null) return; // keine alte Aufgabe
                if (task.Error != null)
                {
                    // Lesefehler gesondert protokollieren (nicht als „keine Aufgabe“ werten); beim nächsten Start erneut versuchen
                    Log.Write("Alte Aufgabe prüfen", "Aufgabenplanung nicht lesbar: " + task.Error);
                    return;
                }
                try { _invoker.BeginInvoke((MethodInvoker)delegate { AskOldTask(task); }); } catch { }
            });
        }

        private void AskOldTask(OldTask task)
        {
            bool ours = Autostart.IsOwnExe(task);
            string cmds = task.Commands.Count > 0 ? string.Join("\n", task.Commands.ToArray()) : Ui.Get(TextId.NoAction);
            string text = Ui.Get(TextId.OldTaskIntro) +
                          (task.Highest ? Ui.Get(TextId.OldTaskElevated) : "") + ":\n\n" + cmds +
                          (task.User.Length > 0 ? "\n" + Ui.Get(TextId.OldTaskUser, task.User) : "") + "\n\n" +
                          (ours ? Ui.Get(TextId.OldTaskOurs)
                                : Ui.Get(TextId.OldTaskForeign)) +
                          "\n\n" + Ui.Get(TextId.OldTaskRemove) +
                          (ours ? " " + Ui.Get(TextId.OldTaskAfter) : "");
            DialogResult answer = MessageBox.Show(text, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                ours ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                _settings.KeepOldTask = true; // nicht bei jedem Start erneut fragen
                _settings.Save();
                return;
            }
            if (!Autostart.RemoveOldTask(task))
            {
                MessageBox.Show(Ui.Get(TextId.OldTaskNotRemoved),
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (ours && !Autostart.IsEnabled && !Autostart.Set(true))
                MessageBox.Show(Ui.Get(TextId.OldTaskNoAutostart),
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ------------------------------------------------------------------ Weitere Docks und Profile

        private readonly DockWindow[] _extra = new DockWindow[Settings.ExtraDocks]; // Dock 2 und 3, null = aus

        /// <summary>
        /// Weitere Docks anlegen, anpassen oder schließen – nach den gespeicherten Einstellungen oder (source != null)
        /// nach der Vorschau aus dem Einstellungsfenster. Jedes hat eigene Einträge, Position und Symbolgröße.
        /// </summary>
        private void SyncDocks(Settings source)
        {
            Settings src = source ?? _settings;
            for (int i = 0; i < Settings.ExtraDocks; i++)
            {
                int number = i + 2;
                DockWindow d = _extra[i];
                if (!src.Extra[i].Enabled)
                {
                    if (d != null) { _extra[i] = null; d.Close(); d.Dispose(); }
                    continue;
                }
                Settings composed = src.ForDock(number);
                if (d != null)
                {
                    d.UpdateSettings(composed);
                    if (source != null) d.ShowNow(); // Vorschau: auch ein ausgeblendetes Dock kurz zeigen
                    continue;
                }
                d = new DockWindow(composed, LoadItems(number));
                d.Number = number;
                d.Shared = _settings;
                d.SharedChanged = delegate { _dock.ApplySettings(); SyncDocks(null); };
                d.OpenSettings = ShowSettings;
                d.ShowAbout = delegate { AboutDialog.ShowFor(VisibleForm); };
                d.ExitApp = ExitApp;
                _extra[i] = d;
                d.Show();
                if (source != null) d.ShowNow(); // gerade eingeschaltet: zeigen, auch bei „Automatisch ausblenden“
            }
        }

        /// <summary>Einträge eines Docks im aktiven Profil. Ein neues weiteres Dock bekommt einen ersten Eintrag – ein leeres wäre unsichtbar.</summary>
        private static List<DockItem> LoadItems(int number)
        {
            List<DockItem> items = DockStore.Load(number);
            if (items.Count == 0 && !DockStore.ExistsFor(number))
            {
                if (number == 1) items = DefaultItems();
                else items.Add(new DockItem { Title = "Explorer", Command = "explorer.exe", Icon = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\explorer.exe") });
                DockStore.Save(items, number);
            }
            return items;
        }

        /// <summary>Alle Docks zeigen die Einträge des aktiven Profils.</summary>
        private void ReloadAllItems()
        {
            _dock.SetItems(LoadItems(1));
            for (int i = 0; i < _extra.Length; i++)
                if (_extra[i] != null) _extra[i].SetItems(LoadItems(i + 2));
        }

        private static string ProfileLabel(string profile)
        {
            return string.IsNullOrEmpty(profile) ? Ui.Get(TextId.DefaultProfile) : profile;
        }

        /// <summary>Profil wechseln: wie ein anderer Desktop – andere Einträge in allen Docks, gleiche Einstellungen.</summary>
        private void SwitchProfile(string profile)
        {
            if (string.Equals(profile, _settings.Profile, StringComparison.OrdinalIgnoreCase)) return;
            _settings.Profile = profile;
            _settings.Save();
            DockStore.Profile = profile;
            ReloadAllItems();
        }

        /// <summary>Neues Profil: beginnt mit den Einträgen des aktuellen und wird gleich aktiv.</summary>
        private void NewProfile()
        {
            string name = InputDialog.Ask(Ui.Get(TextId.NewProfileTitle), Ui.Get(TextId.NewProfilePrompt), "", delegate (string text)
            {
                string clean = Settings.CleanProfile(text);
                if (clean.Length == 0 || clean != text) return Ui.Get(TextId.InvalidName);
                if (clean.Equals("Standard", StringComparison.OrdinalIgnoreCase) || clean.Equals(Ui.Get(TextId.DefaultProfile), StringComparison.OrdinalIgnoreCase) || Directory.Exists(DockStore.DirectoryOf(clean)))
                    return Ui.Get(TextId.ProfileExists);
                return null;
            });
            if (name == null) return;
            try
            {
                string dir = DockStore.DirectoryOf(name);
                Directory.CreateDirectory(dir);
                for (int n = 1; n <= Settings.ExtraDocks + 1; n++)
                {
                    string from = DockStore.FileFor(n);
                    if (File.Exists(from)) File.Copy(from, Path.Combine(dir, Path.GetFileName(from)), true);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(Ui.Get(TextId.ProfileCreateFailed, ex.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SwitchProfile(name);
        }

        /// <summary>Aktives Profil löschen (nicht das Standardprofil): Die Docks wechseln auf Standard, der Ordner kommt in den Papierkorb.</summary>
        private void DeleteProfile()
        {
            string profile = _settings.Profile;
            if (string.IsNullOrEmpty(profile)) return;
            if (MessageBox.Show(Ui.Get(TextId.DeleteProfileAsk, profile),
                    AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string dir = DockStore.DirectoryOf(profile);
            SwitchProfile("");
            if (Directory.Exists(dir) && !DockNative.Recycle(dir))
                MessageBox.Show(Ui.Get(TextId.ProfileDeleteFailed, dir), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>
        /// Automatisch aktualisieren (globale Vorgabe): neue Version ohne Rückfrage installieren, wenn der Schalter an ist,
        /// das Release ein ZIP hat und Dock Pilot nicht im Projektordner läuft. Beschäftigt (Menü offen, Symbol wird
        /// gezogen, ungespeicherte Einstellungen, ein Dialog offen) → in 5 Minuten erneut versuchen.
        /// </summary>
        private void TryAutoUpdate()
        {
            if (Demo.Active || !_settings.UpdateCheck || !_settings.AutoInstall) return;
            // läuft Dock Pilot mit Administratorrechten: mit normalen Rechten neu starten und dort installieren
            // (nie nach „--aktualisieren“, damit sich nichts im Kreis startet)
            bool restart = !Program.InstallNow && Updater.OnlyElevationBlocks();
            if (!restart && !Updater.CanInstall()) return;
            if (BusyForUpdate())
            {
                _autoRetry.Stop();
                _autoRetry.Start();
                return;
            }
            _autoRetry.Stop();
            if (restart)
            {
                if (Updater.RestartUnelevated(VisibleForm == null, Updater.Available)) ExitWhenIdle();
                return;
            }
            Updater.InstallSilently(_invoker, VisibleForm == null);
        }

        private bool BusyForUpdate()
        {
            if (Work.Running > 0) return true; // Papierkorb, Verknüpfungen, Sicherung, Import
            if (_dock.Busy) return true;
            foreach (DockWindow d in _extra) if (d != null && d.Busy) return true;
            if (_form != null && !_form.IsDisposed && _form.HasChanges()) return true;
            foreach (Form f in Application.OpenForms) if (f.Modal) return true; // Info-Fenster, Eigenschaften, Rückfragen …
            if (_trayMenu.Visible) return true;
            return false;
        }

        private Form VisibleForm
        {
            get { return _form != null && !_form.IsDisposed && _form.Visible ? _form : null; }
        }

        private static List<DockItem> DefaultItems()
        {
            List<DockItem> list = new List<DockItem>();
            list.Add(new DockItem { Title = "Explorer", Command = "explorer.exe", Icon = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\explorer.exe") });
            list.Add(new DockItem { Title = Ui.Get(TextId.Documents), Command = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) });
            list.Add(new DockItem { Kind = ItemKind.Trennlinie });
            list.Add(new DockItem { Title = Ui.Get(TextId.RecycleBin), Command = "::{645FF040-5081-101B-9F08-00AA002F954E}" });
            return list;
        }

        internal static Icon LoadIcon(int size)
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dock Pilot.ico"))
                {
                    if (s != null) return new Icon(s, size, size);
                }
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            return SystemIcons.Application;
        }

        // ------------------------------------------------------------------ RocketDock

        /// <summary>Import ausführen und Ergebnis melden. Rückgabe: neue Einträge oder null (abgebrochen/Fehler).</summary>
        private List<DockItem> RunImport(string path, IWin32Window owner)
        {
            // Arbeit, die ein Beenden für ein Update nicht unterbrechen darf (Work)
            if (!Work.Enter()) return null;
            try { return RunImportCore(path, owner); }
            finally { Work.Exit(); }
        }

        private List<DockItem> RunImportCore(string path, IWin32Window owner)
        {
            try
            {
                RocketDockImport.Result r = RocketDockImport.Import(path, _settings);
                _settings.Save();
                string msg = Ui.Get(TextId.ImportedCounts, r.Programs, r.Menus, r.Separators) +
                             (r.IconsCopied > 0 ? Ui.Get(TextId.ImportedIcons, r.IconsCopied) : "") + ".\n\n" +
                             Ui.Get(TextId.ImportedAlso);
                if (r.Notes.Count > 0) msg += "\n\n" + Ui.Get(TextId.NotesHeading) + "\n• " + string.Join("\n• ", r.Notes.ToArray());
                MessageBox.Show(owner, msg, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return r.Items;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, Ui.Get(TextId.RocketDockFailed, ex.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
        }

        /// <summary>Import von Hand (Einstellungen oder Tray-Menü): Datei wählen, bei vorhandenen Einträgen nachfragen.</summary>
        private bool ImportInteractive(Form owner)
        {
            string path = RocketDockImport.Ask(owner);
            if (path == null) return false;
            List<DockItem> current = _dock.Items;
            bool append = false;
            if (current.Count > 0)
            {
                DialogResult d = MessageBox.Show(owner,
                    Ui.Get(TextId.ReplaceItemsAsk, current.Count),
                    AppInfo.Name, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (d == DialogResult.Cancel) return false;
                append = d == DialogResult.No;
            }
            List<DockItem> items = RunImport(path, owner);
            if (items == null) return false;
            if (append)
            {
                List<DockItem> all = new List<DockItem>(current);
                all.Add(new DockItem { Kind = ItemKind.Trennlinie });
                all.AddRange(items);
                items = all;
            }
            DockStore.Save(items);
            _dock.SetItems(items);
            return true;
        }

        /// <summary>Sicherung auswählen und einspielen: ersetzt Einträge und Einstellungen und übernimmt sie sofort.</summary>
        private bool ImportBackup(Form owner)
        {
            // Arbeit, die ein Beenden für ein Update nicht unterbrechen darf (Work)
            if (!Work.Enter()) return false;
            try { return ImportBackupCore(owner); }
            finally { Work.Exit(); }
        }

        private bool ImportBackupCore(Form owner)
        {
            string file;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = Ui.Get(TextId.RestoreBackup);
                dlg.Filter = Backup.Filter;
                if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
                file = dlg.FileName;
            }
            // erst vollständig lesen und prüfen, dann die Einträge zeigen; „Als Administrator“ und Tastenkürzel
            // sowie Einträge mit Netzwerkpfaden nur auf ausdrücklichen Wunsch übernehmen
            BackupContent content;
            try { content = Backup.Open(file); }
            catch (Exception ex)
            {
                MessageBox.Show(owner, Ui.Get(TextId.BackupReadFailed, ex.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            bool withAdmin, withHotkeys, withNetwork;
            if (!BackupDialog.Ask(owner, file, content, out withAdmin, out withHotkeys, out withNetwork)) return false;
            string err = Backup.Import(content, withAdmin, withHotkeys, withNetwork, _settings);
            if (err != null)
            {
                MessageBox.Show(owner, Ui.Get(TextId.BackupRestoreFailed, err), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            // Die eingespielte Datei enthält schon die Zustände dieses PCs (Backup.ApplyLocal); zur Sicherheit noch einmal
            Settings loaded = Settings.Load();
            Backup.ApplyLocal(loaded, _settings, withHotkeys);
            _settings.CopyFrom(loaded);
            _settings.Save();
            _dock.ApplySettings();
            SyncDocks(null);
            ReloadAllItems();
            return true;
        }

        private void WarnIfRocketDockRunning()
        {
            try
            {
                if (Process.GetProcessesByName("RocketDock").Length > 0)
                    _tray.ShowBalloonTip(8000, Ui.Get(TextId.RocketDockRunningTitle),
                        Ui.Get(TextId.RocketDockRunningText), ToolTipIcon.Warning);
            }
            catch { }
        }

        // ------------------------------------------------------------------ Tray-Menü

        private void BuildTrayMenu()
        {
            MenuBuilder.DisposeDeep(_trayMenu.Items);
            _trayMenu.Items.Clear();
            MenuBuilder mb = new MenuBuilder(_trayMenu);
            ToolStripItemCollection items = mb.Menu.Items;

            // ---------- Kopf: Icon, Name, Version, Status (einheitlicher Aufbau, Referenz Wake on LAN 1.91) ----------
            Image icon = null;
            try { icon = Theme.IconToBitmap(_appIcon, (int)(64 * mb.Scale)); } catch { }
            MenuHeader header = new MenuHeader(mb.Colors, mb.Scale, icon);
            header.Title = AppInfo.Name;
            header.Badge = !Demo.Active && Autostart.IsElevated ? "ADMIN" : null;
            // neue Version auch im Kopf: "v1.93 → 1.94" in Akzentfarbe
            ReleaseInfo update = Demo.Active ? null : Updater.Available;
            header.VersionHighlight = update != null;
            header.Version = "v" + AppInfo.DisplayVersion + (update != null ? " \u2192 " + AppInfo.ShortVersion(update.Version) : "");
            SetHeaderStatus(header);
            items.Add(header);
            mb.Separator();

            // ---------- Einstellungen (kein Hauptfenster: fett wie ein Klick auf das Symbol) ----------
            GlyphMenuItem settings = mb.Item(Ui.Get(TextId.SettingsMenu), MenuHelper.Settings, ShowSettings);
            settings.Font = new Font(mb.Menu.Font, FontStyle.Bold);
            items.Add(settings);
            mb.Separator();

            // ---------- Funktionen ----------
            GlyphMenuItem hide = null;
            hide = mb.Item(Ui.Get(TextId.AutoHide), '\uE73F', delegate
            {
                _settings.AutoHide = !_settings.AutoHide;
                _settings.Save();
                _dock.ApplySettings();
                SyncDocks(null);
                // Menü bleibt offen: Schalter und Status sofort neu zeichnen
                hide.ToggleOn = _settings.AutoHide;
                SetHeaderStatus(header);
                _trayMenu.Invalidate();
            });
            MenuBuilder.MakeToggle(hide, _settings.AutoHide);
            items.Add(hide);

            GlyphMenuItem lockItem = null;
            lockItem = mb.Item(Ui.Get(TextId.LockItems), '\uE72E', delegate
            {
                _settings.Locked = !_settings.Locked;
                _settings.Save();
                SyncDocks(null);
                lockItem.ToggleOn = _settings.Locked;
                _trayMenu.Invalidate();
            });
            MenuBuilder.MakeToggle(lockItem, _settings.Locked);
            items.Add(lockItem);

            // Profile: andere Einträge in allen Docks, gleiche Einstellungen
            items.Add(mb.Submenu(Ui.Get(TextId.ProfileMenu, ProfileLabel(_settings.Profile).Replace("&", "&&")), '\uE77B', delegate (ToolStripItemCollection sub)
            {
                List<string> names = DockStore.Profiles();
                names.Insert(0, "");
                foreach (string n in names)
                {
                    string profile = n;
                    GlyphMenuItem entry = mb.Item(ProfileLabel(profile).Replace("&", "&&"), '\0', delegate { SwitchProfile(profile); });
                    MenuBuilder.MakeToggle(entry, string.Equals(profile, _settings.Profile, StringComparison.OrdinalIgnoreCase));
                    sub.Add(entry);
                }
                sub.Add(new ToolStripSeparator());
                sub.Add(mb.Item(Ui.Get(TextId.NewProfileMenu), '\uE710', delegate { NewProfile(); }));
                GlyphMenuItem del = mb.Item(Ui.Get(TextId.DeleteProfileMenu), '\uE74D', delegate { DeleteProfile(); });
                del.Enabled = _settings.Profile.Length > 0;
                sub.Add(del);
            }));
            items.Add(mb.Item(Ui.Get(TextId.ImportRocketDockMenu), '\uE8B5', delegate { ImportInteractive(VisibleForm); }));
            items.Add(mb.Item(Ui.Get(TextId.OpenDataFolder), MenuHelper.Folder, delegate { Shell.Open(Settings.DataDirectory, "", ""); }));
            mb.Separator();

            // ---------- Programm-Schalter ----------
            GlyphMenuItem auto = null;
            auto = mb.Item(Ui.Get(TextId.StartWithWindows), MenuHelper.Startup, delegate
            {
                if (Demo.Active) return;
                if (!Autostart.Set(!Autostart.IsEnabled))
                    MessageBox.Show(Ui.Get(TextId.AutostartFailed), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                auto.ToggleOn = Autostart.IsEnabled;
                _trayMenu.Invalidate();
            });
            MenuBuilder.MakeToggle(auto, Demo.Active || Autostart.IsEnabled);
            items.Add(auto);
            mb.Separator();

            // ---------- Update (nur bei neuer Version), Info, Beenden ----------
            if (update != null)
            {
                GlyphMenuItem upd = mb.Item(Ui.Get(TextId.InstallUpdateMenu, AppInfo.ShortVersion(update.Version)), MenuHelper.Download,
                    delegate { Updater.InstallInteractive(VisibleForm, _invoker, null); });
                upd.Font = new Font(mb.Menu.Font, FontStyle.Bold);
                items.Add(upd);
            }
            items.Add(mb.Item(Ui.Get(TextId.AboutMenu), MenuHelper.Info, delegate { AboutDialog.ShowFor(VisibleForm); }));
            items.Add(mb.Item(Ui.Get(TextId.Exit), MenuHelper.Power, ExitApp));
            mb.End();
        }

        /// <summary>Status im Kopf des Tray-Menüs (grün: Dock aktiv).</summary>
        private void SetHeaderStatus(MenuHeader header)
        {
            int count = 0;
            foreach (DockItem it in _dock.Items) if (!it.IsSeparator) count++;
            header.Status = (_settings.AutoHide ? Ui.Get(TextId.StatusAutoHide) : Ui.Get(TextId.StatusAlwaysVisible)) + " · " + Ui.Items(count);
            header.StatusColor = MenuHeader.StatusActive;
            header.Size = header.GetPreferredSize(Size.Empty);
        }

        /// <summary>Schalter im Tray-Menü lassen das Menü offen (globale Vorgabe).</summary>
        private static void KeepOpenForToggles(ContextMenuStrip menu)
        {
            menu.Closing += delegate (object sender, ToolStripDropDownClosingEventArgs e)
            {
                if (e.CloseReason != ToolStripDropDownCloseReason.ItemClicked) return;
                foreach (ToolStripItem i in menu.Items)
                {
                    GlyphMenuItem g = i as GlyphMenuItem;
                    if (g != null && g.IsToggle && g.Selected && g.Enabled) { e.Cancel = true; return; }
                }
            };
        }

        private void NotifyUpdate()
        {
            ReleaseInfo r = Updater.Available;
            if (r == null || r.Version == _notifiedVersion) return;
            _notifiedVersion = r.Version;
            _balloonIsUpdate = true;
            _tray.ShowBalloonTip(10000, Ui.Get(TextId.UpdateAvailableTitle, AppInfo.ShortVersion(r.Version)),
                Ui.Get(TextId.UpdateAvailableText, AppInfo.DisplayVersion), ToolTipIcon.Info);
        }

        private void ShowSettings()
        {
            if (_form == null || _form.IsDisposed)
            {
                _form = new SettingsForm(_settings, _appIcon);
                _form.TestHotkey = _dock.TestHotkey;
                _form.ImportRocketDock = ImportInteractive;
                _form.ImportBackup = ImportBackup;
                _form.ExitRequested += delegate { ExitApp(); };
                _form.Saved += delegate (object sender, EventArgs e)
                {
                    _dock.ApplySettings();
                    SyncDocks(null);
                    // Sprache geändert: Einstellungsfenster in der neuen Sprache neu öffnen (gleiche Seite und Lage)
                    UiLanguage language = Ui.ResolveLanguage(_settings.Language);
                    if (Ui.Language == language) return;
                    Ui.Language = language;
                    SettingsForm saved = (SettingsForm)sender;
                    int page = saved.CurrentPage;
                    Point position = saved.Location;
                    _invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        if (_form != saved || saved.IsDisposed) return;
                        saved.CloseWithoutAsking();
                        ShowSettings();
                        _form.StartPosition = FormStartPosition.Manual;
                        _form.Location = position;
                        _form.SelectPage(page);
                    });
                };
                // Änderungen wirken sofort an allen Docks, gespeichert wird erst mit „Speichern“
                _form.Live = delegate (Settings preview)
                {
                    _dock.UsePreview(preview);
                    if (preview != null) _dock.ShowNow(); // bei „Automatisch ausblenden“ die Änderung kurz zeigen
                    SyncDocks(preview);
                };
                _form.SetPreviewItems(_dock.Items);     // Beispiel-Dock auf der Seite „Effekte“
                _form.FormClosed += delegate { _form = null; };
                _form.Show();
            }
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.Activate();
            _form.BringToFront();
        }

        private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            Theme.Accent = Theme.SystemAccent;
        }

        /// <summary>
        /// Für ein Update beenden: unmittelbar vorher noch einmal prüfen, ob Arbeit läuft (Work, z. B. aus einer offenen
        /// Rückfrage heraus). Dann höchstens 45 s warten; läuft sie danach noch, nicht beenden und die Sperre wieder
        /// öffnen – das Update-Skript bricht dann nach seiner Wartezeit ohne Änderung ab.
        /// </summary>
        private void ExitWhenIdle()
        {
            if (Work.Running == 0) { ExitApp(); return; }
            DateTime until = DateTime.UtcNow.AddSeconds(45);
            System.Windows.Forms.Timer wait = new System.Windows.Forms.Timer();
            wait.Interval = 200;
            wait.Tick += delegate
            {
                if (Work.Running > 0 && DateTime.UtcNow < until) return;
                wait.Stop();
                wait.Dispose();
                if (Work.Running == 0) { ExitApp(); return; }
                Work.Open();
                Log.Write("Update", "Nicht beendet – Dock Pilot war noch beschäftigt. Das Update wird nicht installiert.");
            };
            wait.Start();
        }

        private void ExitApp()
        {
            if (_form != null && !_form.IsDisposed) _form.Close();
            if (_updateTimer != null) _updateTimer.Stop();
            if (_autoRetry != null) _autoRetry.Stop();
            _tray.Visible = false;
            _showWait.Unregister(null);
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            foreach (DockWindow d in _extra) if (d != null) { d.Close(); d.Dispose(); }
            _dock.Close();
            _dock.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tray.Dispose();
                _trayMenu.Dispose();
                _showEvent.Dispose();
                _invoker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
