// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DockPilot
{
    /// <summary>Einstellungsfenster: Aufbau der Oberfläche, je Seite eine Methode. Teil von SettingsForm (siehe SettingsForm.cs).</summary>
    internal sealed partial class SettingsForm
    {
        // ------------------------------------------------------------------ Aufbau

        private void BuildUi(Icon icon)
        {
            // Kopf: Icon, Programmname, Versions-Plakette, darunter kurze Erklärung
            _logo = new PictureBox();
            _logo.SizeMode = PictureBoxSizeMode.Zoom;
            _logo.Bounds = new Rectangle(S(24), S(20), S(44), S(44));
            try { _logo.Image = Theme.IconToBitmap(icon, S(48)); } catch { }
            Controls.Add(_logo);

            Label title = new NoPaddingLabel();
            title.Text = "Dock Pilot";
            title.AutoSize = true;
            title.Font = Theme.UiFont(22f * _sc, FontStyle.Bold);
            title.UseMnemonic = false;
            TextFormatFlags np = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            Size ts = TextRenderer.MeasureText(title.Text, title.Font, Size.Empty, np);
            int indent = (TextRenderer.MeasureText(title.Text, title.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width - ts.Width) / 2;
            title.Location = new Point(S(80) + indent, S(18));
            Controls.Add(title);

            Label subtitle = MakeLabel(L.T("Programmleiste am Bildschirmrand – Programme, Ordner und Menüs mit einem Klick"), 13.5f, true);
            subtitle.Location = new Point(S(82), S(48));
            Controls.Add(subtitle);

            VersionPill version = new VersionPill();
            version.Text = L.F("Version {0}", AppInfo.DisplayVersion);
            int vw;
            using (Font vf = Theme.UiFont(10.5f * _sc, FontStyle.Regular))
                vw = TextRenderer.MeasureText(version.Text, vf, Size.Empty, np).Width + S(16);
            int inkRight = NoPaddingLabel.InkRight(title);
            int textEnd = inkRight > 0 ? inkRight : ts.Width;
            version.Bounds = new Rectangle(title.Left + textEnd + S(13), title.Top + (ts.Height - S(21)) / 2, vw, S(21));
            version.Click += delegate { AboutDialog.ShowFor(this); };
            Controls.Add(version);

            _bar = new UpdateBar(_sc);
            _bar.Bounds = new Rectangle(S(24), S(84), ClientSize.Width - S(48), S(52));
            _bar.Visible = false;
            _bar.Install.Click += delegate
            {
                Updater.InstallInteractive(this, this, delegate (bool busy)
                {
                    _bar.Install.Enabled = _bar.Page.Enabled = _bar.Later.Enabled = !busy;
                    if (busy) _bar.Text = L.F("Lade Version {0} …", AppInfo.ShortVersion(Updater.Available.Version));
                    else ShowUpdateBar(true);
                    _bar.Invalidate();
                });
            };
            _bar.Page.Click += delegate { Updater.OpenPage(); };
            _bar.Later.Click += delegate { ShowUpdateBar(false); };
            Controls.Add(_bar);

            int top = S(88);
            // Navigation links (eine Seite je Bereich, Vorlage: Wake on LAN / Monitor Dimmer), Inhalt rechts daneben.
            // Angepinnt schiebt sie den Inhalt, sonst liegt sie ausgeklappt über dem Inhalt.
            int pageH = _pageH; // Höhe der Seiten (PageHeight); längere Seiten haben eine Bildlaufleiste
            int contentX = _navSpace + S(28);
            int colW = S(ContentW);
            _nav = new NavList(_sc);
            _nav.Pinned = _original.NavPinned;
            _nav.Bounds = new Rectangle(0, top, _navSpace, ClientSize.Height - S(64) - top);
            Controls.Add(_nav);

            // --- Seiten (je eine Methode weiter unten)
            _tip = new ModernToolTip();
            PageHost pos = PagePosition(contentX, top, colW, pageH);
            PageHost docks = PageDocks(contentX, top, colW, pageH);
            PageHost icons = PageSymbole(contentX, top, colW, pageH);
            PageHost zoomCard = PageZoom(contentX, top, colW, pageH);
            PageHost effects = PageEffekte(contentX, top, colW, pageH);
            PageHost label = PageBeschriftung(contentX, top, colW, pageH);
            PageHost menus = PageOrdnermenues(contentX, top, colW, pageH);
            PageHost behave = PageVerhalten(contentX, top, colW, pageH);
            PageHost general = PageAllgemein(contentX, top, colW, pageH);

            _pages = new PageHost[] { pos, docks, icons, zoomCard, effects, label, menus, behave, general };
            _nav.Add('\uE7F4', L.T("Position"));
            _nav.Add('\uE71D', L.T("Weitere Docks"));
            _nav.Add('\uE8A9', L.T("Symbole"));
            _nav.Add('\uE8A3', L.T("Zoom"));
            _nav.Add('\uE771', L.T("Effekte"));
            _nav.Add('\uE8D2', L.T("Beschriftung"));
            _nav.Add('\uE8B7', L.T("Ordnermenüs"));
            _nav.Add('\uE713', L.T("Verhalten"));
            _nav.Add('\uE80F', L.T("Allgemein"));
            _nav.SelectedChanged += delegate { ShowPage(_nav.SelectedIndex); CloseNav(); };
            _nav.MenuClicked += delegate
            {
                if (_original.NavPinned) SetNavPinned(false);
                else { _navOpen = !_navOpen; ApplyNav(); }
            };
            _nav.PinClicked += delegate { SetNavPinned(!_original.NavPinned); };
            _nav.ExtrasClicked += delegate { ShowExtrasMenu(); };
            _nav.ExitClicked += delegate { QuitProgram(); };
            _navTimer.Tick += delegate
            {
                // ausgeklappt, nicht angepinnt: wieder einklappen, sobald die Maus die Navigation verlässt
                if (!_navOpen || _original.NavPinned || !Visible) return;
                if (_extrasMenu != null && !_extrasMenu.IsDisposed && _extrasMenu.Visible) return; // Extras-Menü offen
                if (!_nav.RectangleToScreen(_nav.ClientRectangle).Contains(Cursor.Position)) { _navOpen = false; ApplyNav(); }
            };
            _navTimer.Start();
            // nicht angepinnt: verweilt die Maus kurz auf der eingeklappten Navigation, klappt sie aus (Namen sichtbar)
            // und beim Verlassen wieder ein – ☰ funktioniert weiterhin
            _nav.MouseEnter += delegate { if (!_original.NavPinned && !_navOpen) _navHover.Start(); };
            _nav.MouseLeave += delegate { _navHover.Stop(); };
            _navHover.Tick += delegate
            {
                _navHover.Stop();
                if (_original.NavPinned || _navOpen || !Visible) return;
                if (_extrasMenu != null && !_extrasMenu.IsDisposed && _extrasMenu.Visible) return;
                if (!_nav.RectangleToScreen(_nav.ClientRectangle).Contains(Cursor.Position)) return;
                _navOpen = true;
                ApplyNav();
            };
            ShowPage(0);

            // --- Schaltflächen
            int by = top + pageH + S(24);
            int right = contentX + colW;
            _btnCancel = MakeButton(L.T("Abbrechen"), false, new Rectangle(right - S(120) - S(10) - S(120), by, S(120), S(36)));
            _btnSave = MakeButton(L.T("Speichern"), true, new Rectangle(right - S(120), by, S(120), S(36)));
            _btnSave.Glyph = "\uE74E"; // Diskette
            _error = new StatusLine(_sc);
            _error.Bounds = new Rectangle(contentX, by, _btnCancel.Left - S(12) - contentX, S(36));
            Controls.Add(_error);
            _btnCancel.Click += delegate { _discard = true; Close(); }; // Abbrechen verwirft ohne Rückfrage
            _btnSave.Click += delegate { Save(); };

            // --- Fußzeile (einheitlich in allen Projekten)
            SignatureFooter footer = new SignatureFooter(_sc);
            footer.Dock = DockStyle.Bottom;
            footer.Height = S(64);
            Controls.Add(footer);
            _nav.BringToFront();

            _showDelay.ValueChanged += delegate { _showValue.Text = _showDelay.Value * 50 + " ms"; };
            _hideDelay.ValueChanged += delegate { _hideValue.Text = _hideDelay.Value * 50 + " ms"; };
            _autoHide.CheckedChanged += delegate { UpdateEnabled(); };
            _onTop.CheckedChanged += delegate { UpdateEnabled(); };
            _raise.CheckedChanged += delegate { UpdateEnabled(); };
            _iconSize.ValueChanged += delegate { if (_zoomSize.Value < _iconSize.Value) _zoomSize.Value = _iconSize.Value; };
            _zoomSize.ValueChanged += delegate { if (_zoomSize.Value < _iconSize.Value) _iconSize.Value = _zoomSize.Value; };
        }

        /// <summary>Seite: Position</summary>
        private PageHost PagePosition(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card pos = AddCard(page, L.T("Position"), 6);
            _monitor = MakeChoice(S(176));
            _monitor.Choices = MonitorNames();
            AddRow(pos, L.T("Bildschirm"), L.T("Bildschirm, an dem das Dock steht"), _monitor, Row(0));
            _edge = MakeChoice(S(132));
            _edge.Choices = new[] { L.T("Oben"), L.T("Unten"), L.T("Links"), L.T("Rechts") };
            AddRow(pos, L.T("Bildschirmrand"), L.T("Rand, an dem das Dock anliegt"), _edge, Row(1));
            _edgeDist = MakeStepper(0, 400, "px");
            AddRow(pos, L.T("Abstand zum Rand"), L.T("Abstand der Leiste zum Bildschirmrand"), _edgeDist, Row(2));
            _offset = MakeStepper(-100, 100, "%");
            Label offLabel = AddRow(pos, L.T("Zentrierung"), L.T("Lage entlang des Rands, 0 % = Mitte"), _offset, Row(3));
            _tip.SetToolTip(offLabel, L.T("Lage des Docks am Bildschirmrand: -100 % ganz links bzw. oben,\n0 % Mitte, 100 % ganz rechts bzw. unten."));
            _onTop = MakeToggle();
            Label topLabel = AddRow(pos, L.T("Immer im Vordergrund"), L.T("Fenster können das Dock nicht überdecken"), _onTop, Row(4));
            _tip.SetToolTip(topLabel, L.T("Aus: Fenster dürfen das Dock überdecken."));
            _raise = MakeToggle();
            Label raiseLabel = AddRow(pos, L.T("Maus holt Dock nach vorne"), L.T("Das Dock kommt nach vorne, wenn die Maus verweilt"), _raise, Row(5));
            _tip.SetToolTip(raiseLabel, L.T("Nur wenn „Immer im Vordergrund“ aus ist: Bleibt die Maus über dem Dock\nbzw. am Bildschirmrand davor, kommt es nach „Einblenden nach“ nach vorne."));
            return page;
        }

        /// <summary>Seite: Weitere Docks (Dock 2 und 3 mit eigenen Einträgen, eigener Position und Symbolgröße)</summary>
        private PageHost PageDocks(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card docks = AddCard(page, L.T("Weitere Docks"), 8);
            _dockPick = MakeChoice(S(132));
            _dockPick.Choices = new[] { "Dock 2", "Dock 3" };
            _dockPick.SelectedIndex = 0;
            Label pickLabel = AddRow(docks, L.T("Dock"), L.T("Welches weitere Dock hier eingestellt wird"), _dockPick, Row(0));
            _tip.SetToolTip(pickLabel, L.T("Neben dem ersten Dock gibt es bis zu zwei weitere – z. B. für einen anderen Bildschirm.\nJedes hat eigene Einträge, eine eigene Position und Symbolgröße.\nEffekte, Beschriftung und Verhalten gelten für alle Docks gemeinsam."));
            _dockPick.SelectionChanged += delegate
            {
                if (_extraLoading || _dockPick.SelectedIndex == _extraShown) return;
                StoreExtra();
                ShowExtra(_dockPick.SelectedIndex);
            };
            _xEnabled = MakeToggle();
            Label onLabel = AddRow(docks, L.T("Dieses Dock anzeigen"), L.T("Aus blendet das Dock aus, die Einträge bleiben"), _xEnabled, Row(1));
            _tip.SetToolTip(onLabel, L.T("Aus: Das Dock ist ausgeblendet, seine Einträge bleiben erhalten."));
            _xEnabled.CheckedChanged += delegate
            {
                // Läge das neue Dock genau auf einem anderen (gleicher Bildschirm, gleicher Rand), sähe man es nicht:
                // dann einen freien Rand vorschlagen
                if (!_extraLoading && _xEnabled.Checked) FreeEdgeForExtra();
                UpdateExtraEnabled();
            };
            _xMonitor = MakeChoice(S(176));
            _xMonitor.Choices = MonitorNames();
            AddRow(docks, L.T("Bildschirm"), L.T("Bildschirm, an dem das Dock steht"), _xMonitor, Row(2));
            _xEdge = MakeChoice(S(132));
            _xEdge.Choices = new[] { L.T("Oben"), L.T("Unten"), L.T("Links"), L.T("Rechts") };
            AddRow(docks, L.T("Bildschirmrand"), L.T("Rand, an dem das Dock anliegt"), _xEdge, Row(3));
            _xDist = MakeStepper(0, 400, "px");
            AddRow(docks, L.T("Abstand zum Rand"), L.T("Abstand der Leiste zum Bildschirmrand"), _xDist, Row(4));
            _xOffset = MakeStepper(-100, 100, "%");
            Label offLabel = AddRow(docks, L.T("Zentrierung"), L.T("Lage entlang des Rands, 0 % = Mitte"), _xOffset, Row(5));
            _tip.SetToolTip(offLabel, L.T("Lage des Docks am Bildschirmrand: -100 % ganz links bzw. oben,\n0 % Mitte, 100 % ganz rechts bzw. unten."));
            _xIcon = MakeStepper(16, 128, "px");
            AddRow(docks, L.T("Symbolgröße"), L.T("Größe der Symbole in diesem Dock"), _xIcon, Row(6));
            _xZoom = MakeStepper(16, 256, "px");
            Label zoomLabel = AddRow(docks, L.T("Größe unter der Maus"), L.T("Größe des Symbols direkt unter der Maus"), _xZoom, Row(7));
            _tip.SetToolTip(zoomLabel, L.T("Gilt bei den Zoom-Effekten Automatisch, Blase und Lupe."));
            _xIcon.ValueChanged += delegate { if (!_extraLoading && _xZoom.Value < _xIcon.Value) _xZoom.Value = _xIcon.Value; };
            _xZoom.ValueChanged += delegate { if (!_extraLoading && _xZoom.Value < _xIcon.Value) _xIcon.Value = _xZoom.Value; };
            return page;
        }

        /// <summary>Seite: Symbole (Symbole und Aussehen der Leiste, Ordner für eigene Symbole)</summary>
        private PageHost PageSymbole(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card icons = AddCard(page, L.T("Symbole"), 11);
            _iconPage = page;
            _iconSize = MakeStepper(16, 128, "px");
            AddRow(icons, L.T("Symbolgröße"), L.T("Größe der Symbole ohne Zoom"), _iconSize, Row(0));
            _spacing = MakeStepper(0, 30, "px");
            Label spLabel = AddRow(icons, L.T("Abstand zwischen Symbolen"), L.T("Platz zwischen zwei Symbolen"), _spacing, Row(1));
            _tip.SetToolTip(spLabel, L.T("Passen nicht alle Einträge auf den Bildschirm, verkleinert Dock Pilot die Symbole.\nEin kleiner Abstand lässt mehr Platz für die Symbole."));
            _running = MakeToggle();
            AddRow(icons, L.T("Laufende Programme markieren"), L.T("Programme, die gerade laufen, kennzeichnen"), _running, Row(2));
            _unpinned = MakeToggle();
            Label upLabel = AddRow(icons, L.T("Laufende ohne Eintrag anzeigen"), L.T("Laufende Programme ohne Eintrag am Ende zeigen"), _unpinned, Row(3));
            _tip.SetToolTip(upLabel, L.T("Wie in der Taskleiste: Laufende Programme, die keinen Eintrag im Dock haben,\nerscheinen vorübergehend am Ende. Rechtsklick > „Im Dock behalten“ macht daraus einen festen Eintrag."));
            _preview = MakeToggle();
            Label pvLabel = AddRow(icons, L.T("Fenstervorschau"), L.T("Vorschaubilder der Fenster, wenn die Maus verweilt"), _preview, Row(4));
            _tip.SetToolTip(pvLabel, L.T("Wie in der Taskleiste: Bleibt die Maus kurz auf einem laufenden Programm,\nerscheinen seine Fenster als Vorschaubilder. Klick holt ein Fenster nach vorne, × schließt es."));
            _reflection = MakeToggle();
            Label rfLabel = AddRow(icons, L.T("Spiegelung"), L.T("Dezente Spiegelung zum Bildschirmrand hin"), _reflection, Row(5));
            _tip.SetToolTip(rfLabel, L.T("Dezente Spiegelung der Symbole zum Bildschirmrand hin (wie bei RocketDock)."));
            _shelfVisible = MakeToggle();
            _shelfVisible.CheckedChanged += delegate { if (_raise != null) UpdateEnabled(); };
            Label svLabel = AddRow(icons, L.T("Leiste anzeigen"), L.T("Hintergrund hinter den Symbolen"), _shelfVisible, Row(6));
            _tip.SetToolTip(svLabel, L.T("Aus: kein Hintergrund, nur die Symbole."));
            _shelfOpacity = MakeStepper(10, 100, "%");
            _shelfOpacity.Step = 5;
            AddRow(icons, L.T("Deckkraft der Leiste"), L.T("Wie stark der Hintergrund deckt"), _shelfOpacity, Row(7));
            _shelfRadius = MakeStepper(0, 40, "px");
            Label srLabel = AddRow(icons, L.T("Eckenradius oben"), L.T("Rundung der oberen Ecken der Leiste, 0 = eckig"), _shelfRadius, Row(8));
            _tip.SetToolTip(srLabel, L.T("0 = eckig. Standard: 8 px wie Fenster und Menüs in Windows 11."));
            _shelfRadiusBottom = MakeStepper(0, 40, "px");
            Label sbLabel = AddRow(icons, L.T("Eckenradius unten"), L.T("Rundung der unteren Ecken der Leiste, 0 = eckig"), _shelfRadiusBottom, Row(9));
            _tip.SetToolTip(sbLabel, L.T("0 = eckig. Standard: 8 px wie Fenster und Menüs in Windows 11."));
            ModernButton pack = new ModernButton();
            pack.Text = L.T("Öffnen");
            RowButton(pack, "\uE838"); // Ordner öffnen
            Label packLabel = AddRow(icons, L.T("Eigene Symbole"), L.T("Ordner für Bilder, die Programmsymbole ersetzen"), pack, Row(10));
            _tip.SetToolTip(packLabel, L.T("Ordner „Symbole“: Ein Bild (PNG oder ICO), das wie der Eintrag oder wie sein Programm heißt\n(z. B. „Editor.png“ oder „notepad.ico“), ersetzt das Programmsymbol. Gilt nach einem Neustart von Dock Pilot.\nHier liegen auch die aus RocketDock übernommenen Symbole."));
            pack.Click += delegate
            {
                try { SafeFile.CreateFolder(Settings.IconDirectory); } catch { }
                Shell.Open(Settings.IconDirectory, "", "");
            };

            Card same = AddCard(page, L.T("Einheitliche Größe"), 3);
            _uniform = MakeToggle();
            Label unLabel = AddRow(same, L.T("Symbole angleichen"), L.T("Alle Symbole gleich groß zeichnen, Rand nicht mitzählen"), _uniform, Row(0));
            _tip.SetToolTip(unLabel, L.T("Viele Symbole haben einen durchsichtigen Rand und wirken dadurch kleiner als andere.\nDock Pilot misst den sichtbaren Teil und zeichnet alle Symbole gleich groß. Die Bilder selbst bleiben unverändert.\nIst das Ergebnis unsicher, hat das Symbol im Dock einen orangen Punkt, solange diese Seite offen ist."));
            _iconPick = MakeChoice(S(240));
            AddRow(same, L.T("Feineinstellung"), "", _iconPick, Row(1));
            _iconPickInfo = (Label)same.Controls[same.Controls.Count - 1];
            _iconPick.LineBefore = delegate (int i) { return i < _iconList.Count && _iconList[i].LineBefore; };
            _iconPick.SelectionChanged += delegate { if (!_iconLoading) { _iconChosen = true; ShowIconScale(); } };
            _iconScale = MakeStepper(IconLook.MinScale, IconLook.MaxScale, "%");
            _iconScale.Step = 5;
            _iconScale.Value = 100;
            AddRow(same, L.T("Größe dieses Symbols"), "", _iconScale, Row(2));
            _iconScaleInfo = (Label)same.Controls[same.Controls.Count - 1];
            _iconScale.ValueChanged += delegate
            {
                IconEntry e = CurrentIcon();
                if (_iconLoading || e == null) return;
                _iconChosen = true;
                e.Item.PreviewScale = _iconScale.Value;
                if (IconScaled != null) IconScaled(e.Item);
                RefreshIcons();
            };
            _iconPick.Enabled = _iconScale.Enabled = false; // bis die Einträge bekannt sind (RefreshIcons)
            return page;
        }

        // ------------------------------------------------------------------ Feineinstellung einzelner Symbole

        private PageHost _iconPage;
        private ToggleSwitch _uniform;
        private ChoiceBox _iconPick;
        private Stepper _iconScale;
        private Label _iconPickInfo, _iconScaleInfo;
        private List<IconEntry> _iconList = new List<IconEntry>();
        private string _iconState; // Stand, mit dem die Auswahl zuletzt gefüllt wurde
        private bool _iconLoading;
        private bool _iconChosen; // vom Benutzer gewählt: nicht mehr selbst auf ein unsicheres Symbol springen

        private static int ScaleOf(DockItem it)
        {
            return it.PreviewScale > 0 ? it.PreviewScale : it.IconScale;
        }

        private IconEntry CurrentIcon()
        {
            int i = _iconPick.SelectedIndex;
            return i >= 0 && i < _iconList.Count ? _iconList[i] : null;
        }

        /// <summary>Gibt es noch nicht gespeicherte Feineinstellungen?</summary>
        private bool IconsChanged()
        {
            if (Icons == null) return false;
            foreach (IconEntry e in Icons()) if (e.Item.PreviewScale > 0 && e.Item.PreviewScale != e.Item.IconScale) return true;
            return false;
        }

        /// <summary>
        /// Auswahl der Symbole auf dem Stand der Docks halten (Symbole laden im Hintergrund, Einträge können sich ändern) und die
        /// Markierungen im Dock zeigen, solange die Seite offen ist. Reihenfolge und Trennlinien wie im Dock (ab 1.116); beim
        /// Öffnen ist das erste unsichere Symbol gewählt.
        /// </summary>
        private void RefreshIcons()
        {
            if (Icons == null || _iconPage == null) return;
            bool open = _iconPage.Visible && WindowState != FormWindowState.Minimized;
            if (!open)
            {
                if (MarkIcons != null) MarkIcons(false, null);
                return;
            }
            List<IconEntry> list = Icons();
            bool several = list.Exists(delegate (IconEntry e) { return e.Dock > 1; });
            int check = 0;
            string[] names = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                DockItem it = list[i].Item;
                bool doubt = list[i].Doubt != IconDoubt.None && ScaleOf(it) == 100;
                if (doubt) check++;
                names[i] = (several ? "Dock " + list[i].Dock + " · " : "") + (it.Title.Length > 0 ? it.Title : L.T("(ohne Name)")) +
                           (doubt ? L.T(" – bitte prüfen") : ScaleOf(it) != 100 ? " – " + ScaleOf(it) + " %" : "");
            }
            string state = string.Join("\n", names);
            IconEntry current = CurrentIcon();
            bool same = state == _iconState && list.Count == _iconList.Count;
            for (int i = 0; same && i < list.Count; i++) same = list[i].Item == _iconList[i].Item && list[i].Doubt == _iconList[i].Doubt && list[i].LineBefore == _iconList[i].LineBefore;
            if (!same)
            {
                _iconState = state;
                int select = current == null || !_iconChosen ? -1 : list.FindIndex(delegate (IconEntry e) { return e.Item == current.Item; });
                if (select < 0) select = list.FindIndex(delegate (IconEntry e) { return e.Doubt != IconDoubt.None && ScaleOf(e.Item) == 100; });
                _iconLoading = true;
                _iconList = list;
                _iconPick.Choices = names;
                _iconPick.SelectedIndex = list.Count == 0 ? -1 : Math.Max(0, select);
                _iconPick.Enabled = _iconScale.Enabled = list.Count > 0;
                _iconLoading = false;
                SetInfo(_iconPickInfo, check == 0 ? L.T("Einzelnes Symbol größer oder kleiner")
                    : check == 1 ? L.T("1 Symbol bitte prüfen (orange markiert)")
                    : L.F("{0} Symbole bitte prüfen (orange markiert)", check));
                ShowIconScale();
            }
            IconEntry now = CurrentIcon();
            if (MarkIcons != null) MarkIcons(true, now == null ? null : now.Item);
        }

        private void ShowIconScale()
        {
            IconEntry e = CurrentIcon();
            if (e == null) return;
            _iconLoading = true;
            _iconScale.Value = ScaleOf(e.Item);
            _iconLoading = false;
            string reason = ScaleOf(e.Item) == 100 ? IconLook.Reason(e.Doubt, e.Suggestion) : null;
            SetInfo(_iconScaleInfo, reason ?? (ScaleOf(e.Item) != 100 ? L.T("Von Hand angepasst, 100 % = automatisch") : L.T("100 % = ohne Anpassung von Hand")));
            if (MarkIcons != null && _iconPage.Visible) MarkIcons(true, e.Item);
        }

        private void SetInfo(Label label, string text)
        {
            if (label.Text == text) return;
            label.Text = text;
            _tip.SetToolTip(label, text);
        }

        /// <summary>Seite: Zoom</summary>
        private PageHost PageZoom(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card zoomCard = AddCard(page, L.T("Zoom"), 8);
            _zoomMode = MakeChoice(S(150));
            _zoomMode.SelectionChanged += delegate { if (_raise != null) UpdateEnabled(); };
            _zoomMode.Choices = new[] { L.T("Automatisch"), L.T("Blase"), L.T("Weiche Blase"), L.T("Lupe"), L.T("Anheben"), L.T("Pulsieren"), L.T("Aus") };
            Label zmLabel = AddRow(zoomCard, L.T("Zoom-Effekt"), L.T("Wie die Symbole unter der Maus größer werden"), _zoomMode, Row(0));
            _tip.SetToolTip(zmLabel, L.T("Wie die Symbole unter der Maus größer werden.\nBlase: die Nachbarn rücken zur Seite.\nWeiche Blase: wie Blase, aber die Nachbarn wachsen kaum mit.\nLupe: vergrößert die Symbole unter der Maus, ohne die anderen zu verschieben.\nAutomatisch: Blase – oder Lupe, sobald das Dock mehr als zwei Drittel des Rands einnimmt.\nAnheben: nur das Symbol unter der Maus wird etwas größer.\nPulsieren: das Symbol wird sanft größer und kleiner.\nAus: keine Vergrößerung.\nDazu lässt sich auf der Seite „Effekte“ eine Hervorhebung wählen."));
            _zoomSize = MakeStepper(16, 256, "px");
            AddRow(zoomCard, L.T("Größe unter der Maus"), L.T("Größe des Symbols direkt unter der Maus"), _zoomSize, Row(1));
            _zoomWidth = MakeStepper(1, 6, null);
            Label zwLabel = AddRow(zoomCard, L.T("Vergrößerte Nachbarn"), L.T("Wie viele Nachbarn mitwachsen"), _zoomWidth, Row(2));
            _tip.SetToolTip(zwLabel, L.T("Wie viele Symbole links und rechts der Maus mitwachsen."));
            _keepWidth = MakeToggle();
            _keepWidth.CheckedChanged += delegate { if (_raise != null) UpdateEnabled(); };
            Label kwLabel = AddRow(zoomCard, L.T("Leiste bleibt gleich breit"), L.T("Die Leiste wird beim Zoomen nicht breiter"), _keepWidth, Row(3));
            _tip.SetToolTip(kwLabel, L.T("Nur bei Blase und Weiche Blase: Die Leiste wird nicht breiter.\nDie übrigen Symbole machen dafür Platz (wie unter einer Lupe)."));
            _keepMode = MakeChoice(S(150));
            _keepMode.Choices = new[] { L.T("Schrumpfen"), L.T("Überlappen") };
            Label kmLabel = AddRow(zoomCard, L.T("Platz schaffen durch"), L.T("Wie die übrigen Symbole Platz machen"), _keepMode, Row(4));
            _tip.SetToolTip(kmLabel, L.T("Schrumpfen: die übrigen Symbole werden kleiner.\nÜberlappen: sie bleiben gleich groß und schieben sich übereinander."));
            _minShrink = MakeStepper(50, 100, "%");
            _minShrink.Step = 5;
            Label msLabel = AddRow(zoomCard, L.T("Übrige Symbole mindestens"), L.T("So groß bleiben die übrigen Symbole mindestens"), _minShrink, Row(5));
            _tip.SetToolTip(msLabel, L.T("So groß (Schrumpfen) bzw. so weit sichtbar (Überlappen) bleiben die übrigen Symbole.\nBei 100 % wächst die Blase nur so weit, wie Platz ist (Reserve)."));
            _reserve = MakeStepper(0, 200, "px");
            _reserve.Step = 4;
            Label rsLabel = AddRow(zoomCard, L.T("Reserve an den Enden"), L.T("Zusätzlicher Platz an beiden Enden der Leiste"), _reserve, Row(6));
            _tip.SetToolTip(rsLabel, L.T("Die Leiste ist an beiden Enden um diesen Wert länger.\nDie Blase nutzt zuerst diesen Platz, erst danach geben die übrigen Symbole Platz her."));
            _edgeGrow = MakeToggle();
            Label egLabel = AddRow(zoomCard, L.T("Am Ende hinauswachsen"), L.T("Die Leiste wächst an den Enden über sich hinaus"), _edgeGrow, Row(7));
            _tip.SetToolTip(egLabel, L.T("Am ersten und letzten Symbol wächst die Leiste ein Stück über ihr Ende hinaus,\nstatt die Blase nach innen zu schieben."));
            return page;
        }

        /// <summary>Seite: Effekte (Hervorhebung zusätzlich zum Zoom-Effekt, mit Vorschau)</summary>
        private PageHost PageEffekte(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card effects = AddCard(page, L.T("Effekte"), 2);
            effects.Height = pageH; // die Vorschau füllt die Seite (LayoutContent passt die Höhe an das Fenster an)
            _effectsCard = effects;
            _highlight = MakeChoice(S(150));
            _highlight.SelectionChanged += delegate { if (_raise != null) UpdateEnabled(); };
            _highlight.Choices = new[] { L.T("Keine"), L.T("Leuchten"), L.T("Sockel"), L.T("Unterstrich"), L.T("Einfärben"), L.T("Kippen"), L.T("Wackeln"), L.T("Federn"), L.T("Fokus"), L.T("Entsättigen") };
            Label hlLabel = AddRow(effects, L.T("Hervorhebung"), L.T("Zusätzliche Hervorhebung unter der Maus"), _highlight, Row(0));
            _tip.SetToolTip(hlLabel, L.T("Hebt das Symbol unter der Maus hervor – zusätzlich zum Zoom-Effekt.\nLeuchten: weicher Schein in Akzentfarbe hinter dem Symbol.\nSockel: helle Fläche hinter dem Symbol, wie in der Taskleiste.\nUnterstrich: ein Strich in Akzentfarbe wächst unter dem Symbol.\nEinfärben: ein Hauch Akzentfarbe auf dem Symbol.\nKippen: das Symbol neigt sich zur Maus.\nWackeln: kurzes Schütteln beim Überfahren.\nFedern: das Symbol hüpft beim Überfahren kurz hoch.\nFokus: weiter entfernte Symbole werden nach kurzem Verweilen blasser.\nEntsättigen: wie Fokus, die entfernten Symbole werden grau statt blass."));
            _strength = MakeStepper(20, 200, "%");
            _strength.Step = 10;
            Label stLabel = AddRow(effects, L.T("Stärke"), L.T("Wie kräftig Hervorhebung und Pulsieren sind"), _strength, Row(1));
            _tip.SetToolTip(stLabel, L.T("Wie kräftig die Hervorhebung und das Pulsieren ausfallen. Standard: 100 %."));
            Label pvTitle = MakeLabel(L.T("Vorschau"), 13.5f, false);
            effects.Controls.Add(pvTitle);
            pvTitle.Location = new Point(S(18), Row(2) + S(8));
            _tip.SetToolTip(pvTitle, L.T("Zeigt Zoom-Effekt und Hervorhebung mit den ersten Einträgen des Docks –\nsofort, ohne zu speichern. Auch das echte Dock zeigt Änderungen sofort."));
            _effectPreview = new EffectPreview();
            _effectPreview.Font = Font;
            int py = Row(2) + S(36);
            _effectPreview.Bounds = new Rectangle(S(12), py, colW - S(24), pageH - S(12) - py);
            effects.Controls.Add(_effectPreview);
            _effectPreview.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            return page;
        }

        /// <summary>Seite: Beschriftung</summary>
        private PageHost PageBeschriftung(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card label = AddCard(page, L.T("Beschriftung"), 7);
            _labels = MakeToggle();
            AddRow(label, L.T("Beschriftung anzeigen"), L.T("Namen der Einträge anzeigen"), _labels, Row(0));
            _labelFont = MakeChoice(S(240));
            _fontNames = new List<string>();
            try
            {
                foreach (FontFamily fam in FontFamily.Families)
                    if (!fam.Name.StartsWith("@") && (fam.IsStyleAvailable(FontStyle.Regular) || fam.IsStyleAvailable(FontStyle.Bold)))
                        _fontNames.Add(fam.Name);
            }
            catch { }
            _fontNames.Sort(StringComparer.CurrentCultureIgnoreCase);
            List<string> fontChoices = new List<string>();
            fontChoices.Add(L.T("Windows-Standard"));
            fontChoices.AddRange(_fontNames);
            _labelFont.Choices = fontChoices.ToArray();
            Label lfLabel = AddRow(label, L.T("Schriftart"), L.T("Schriftart der Beschriftung"), _labelFont, Row(1), S(40));
            _tip.SetToolTip(lfLabel, L.F("Windows-Standard: {0} – die Schrift von Windows 11 (unter Windows 10 Segoe UI).", Theme.FontFamilyName));
            _labelSize = MakeStepper(9, 32, "px");
            AddRow(label, L.T("Schriftgröße"), L.T("Größe der Beschriftung"), _labelSize, Row(2));
            _labelBold = MakeToggle();
            AddRow(label, L.T("Fett"), L.T("Beschriftung fett darstellen"), _labelBold, Row(3));
            _labelColor = MakeChoice(S(150));
            _labelColor.Choices = new[] { L.T("Weiß"), L.T("Schwarz"), L.T("Wie Windows"), L.T("Akzentfarbe"), L.T("Eigene Farbe") };
            Label lcLabel = AddRow(label, L.T("Schriftfarbe"), L.T("Farbe der Beschriftung"), _labelColor, Row(4), S(40));
            _tip.SetToolTip(lcLabel, L.T("Wie Windows: im hellen Modus dunkel, im dunklen Modus hell."));
            _labelSwatch = new LabelSwatch(_sc);
            _labelSwatch.Size = new Size(S(32), S(32));
            _labelSwatch.Location = new Point(label.Width - S(18) - _labelSwatch.Width, _labelColor.Top);
            label.Controls.Add(_labelSwatch);
            _labelSwatch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _labelSwatch.Click += delegate { PickLabelColor(); };
            _labelColor.SelectionChanged += delegate
            {
                if (_labelColor.SelectedIndex == 4 && _labelCustom == Color.Empty && Visible) PickLabelColor();
                UpdateSwatch();
            };
            _labelShadow = MakeSlider();
            _labelShadow.Maximum = 10; // 0 – 100 % in Schritten von 10 %
            _labelShadowValue = MakeValueLabel();
            Label shLabel = AddRow(label, L.T("Schattenstärke"), L.T("Der Schatten hält die Schrift lesbar"), _labelShadow, Row(5), S(64));
            PlaceValue(label, _labelShadowValue, Row(5));
            _tip.SetToolTip(shLabel, L.T("Wie kräftig der weiche Schatten hinter der Schrift ist –\ner hält sie auf hellen und dunklen Hintergründen lesbar. 0 % = kein Schatten."));
            _labelShadowSize = MakeStepper(1, 8, "px");
            Label ssLabel = AddRow(label, L.T("Schattengröße"), L.T("Wie weit der Schatten reicht"), _labelShadowSize, Row(6));
            _tip.SetToolTip(ssLabel, L.T("Wie weit der Schatten um die Schrift herum reicht. Standard: 3 px."));
            _labelShadow.ValueChanged += delegate { _labelShadowValue.Text = _labelShadow.Value * 10 + " %"; if (_raise != null && _labelBold != null) _labelShadowSize.Enabled = _labels.Checked && _labelShadow.Value > 0; };
            _labels.CheckedChanged += delegate { UpdateEnabled(); };
            return page;
        }

        /// <summary>Seite: Ordnermenüs (Tray- und Rechtsklick-Menü bleiben nach den globalen Vorgaben einheitlich)</summary>
        private PageHost PageOrdnermenues(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card menus = AddCard(page, L.T("Ordnermenüs"), 9);
            string same = L.T("\nTray- und Rechtsklick-Menü bleiben in der Standardgröße.");
            _menuFont = MakeStepper(80, 160, "pt");
            _menuFont.Step = 5;       // in halben Punkten
            _menuFont.Divisor = 10;   // Wert in Zehntel-Punkt, Anzeige „9,5 pt“
            Label mfLabel = AddRow(menus, L.T("Schriftgröße"), L.T("Schriftgröße in den Ordnermenüs"), _menuFont, Row(0));
            _tip.SetToolTip(mfLabel, L.T("Schriftgröße in den Ordnermenüs (Standard 9,5 pt).") + same);
            _menuIcon = MakeStepper(16, 48, "px");
            _menuIcon.Step = 2;
            Label miLabel = AddRow(menus, L.T("Symbolgröße"), L.T("Größe der Datei- und Ordnersymbole"), _menuIcon, Row(1));
            _tip.SetToolTip(miLabel, L.T("Größe der Datei- und Ordnersymbole in den Ordnermenüs (Standard 16 px).") + same);
            _menuRows = MakeChoice(S(150));
            _menuRows.Choices = new[] { L.T("Kompakt"), L.T("Normal"), L.T("Luftig") };
            Label mrLabel = AddRow(menus, L.T("Zeilenabstand"), L.T("Abstand zwischen den Einträgen"), _menuRows, Row(2));
            _tip.SetToolTip(mrLabel, L.T("Kompakt passt mehr Einträge auf den Bildschirm, luftig liest sich leichter."));
            _menuWidth = MakeStepper(0, 1200, "px");
            _menuWidth.Step = 50;
            _menuWidth.OffText = L.T("unbegrenzt");
            _menuWidth.OffMin = 200;
            _menuWidth.Width = S(150);
            Label mwLabel = AddRow(menus, L.T("Höchstbreite"), L.T("Längere Namen werden gekürzt"), _menuWidth, Row(3));
            _tip.SetToolTip(mwLabel, L.T("Längere Namen werden mit „…“ gekürzt, der ganze Name steht im Tooltip."));
            _menuItems = MakeStepper(0, 100, "");
            _menuItems.Step = 5;
            _menuItems.OffText = L.T("unbegrenzt");
            _menuItems.OffMin = 5;
            _menuItems.Width = S(150);
            Label mnLabel = AddRow(menus, L.T("Höchstens Einträge"), L.T("Bei mehr Einträgen wird geblättert"), _menuItems, Row(4));
            _tip.SetToolTip(mnLabel, L.T("Bei mehr Einträgen wird im Menü geblättert (Mausrad oder Pfeile) –\nunbegrenzt: bis zum Bildschirmrand."));
            _menuExt = MakeToggle();
            Label meLabel = AddRow(menus, L.T("Dateiendungen anzeigen"), L.T("Z. B. „Bericht.docx“ statt „Bericht“"), _menuExt, Row(5));
            _tip.SetToolTip(meLabel, L.T("Z. B. „Bericht.docx“ statt „Bericht“. Verknüpfungen erscheinen immer ohne Endung."));
            _menuHidden = MakeToggle();
            Label mhLabel = AddRow(menus, L.T("Versteckte Dateien anzeigen"), L.T("Auch versteckte Dateien und Systemdateien"), _menuHidden, Row(6));
            _tip.SetToolTip(mhLabel, L.T("Auch versteckte Dateien und Systemdateien wie desktop.ini anzeigen."));
            _menuOpenTop = MakeToggle();
            Label moLabel = AddRow(menus, L.T("„Ordner öffnen“ oben"), L.T("Oben in jedem Menü den Ordner im Explorer öffnen"), _menuOpenTop, Row(7));
            _tip.SetToolTip(moLabel, L.T("Oben in jedem Ordnermenü und Untermenü: den Ordner im Explorer öffnen.\nSonst steht „Ordner öffnen“ nur im Rechtsklick-Menü des Symbols."));
            _menuDelay = MakeStepper(0, 2000, "ms");
            _menuDelay.Step = 50;
            Label mdLabel = AddRow(menus, L.T("Untermenüs öffnen nach"), L.T("Wartezeit, bis ein Unterordner aufklappt"), _menuDelay, Row(8));
            _tip.SetToolTip(mdLabel, L.T("Wie lange die Maus auf einem Unterordner verweilen muss, bis er aufklappt\n(Windows-Standard 400 ms). Etwas länger verhindert falsche Untermenüs beim schrägen Ziehen."));
            return page;
        }

        /// <summary>Seite: Verhalten</summary>
        private PageHost PageVerhalten(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);
            Card behave = AddCard(page, L.T("Verhalten"), 8);
            _autoHide = MakeToggle();
            AddRow(behave, L.T("Automatisch ausblenden"), L.T("Das Dock erscheint, wenn die Maus an den Rand kommt"), _autoHide, Row(0));
            _showDelay = MakeSlider();
            _showValue = MakeValueLabel();
            AddRow(behave, L.T("Einblenden nach"), L.T("Wartezeit bis zum Einblenden"), _showDelay, Row(1), S(64));
            PlaceValue(behave, _showValue, Row(1));
            _hideDelay = MakeSlider();
            _hideValue = MakeValueLabel();
            AddRow(behave, L.T("Ausblenden nach"), L.T("Wartezeit bis zum Ausblenden"), _hideDelay, Row(2), S(64));
            PlaceValue(behave, _hideValue, Row(2));
            _fullscreen = MakeToggle();
            Label fsLabel = AddRow(behave, L.T("Bei Vollbild ausblenden"), L.T("Bei Spielen und Videos im Vollbild verborgen"), _fullscreen, Row(3));
            _tip.SetToolTip(fsLabel, L.T("Läuft auf diesem Bildschirm ein Spiel oder Video im Vollbild,\nbleibt das Dock verborgen (Tastenkürzel holt es trotzdem)."));
            _activate = MakeToggle();
            Label actLabel = AddRow(behave, L.T("Laufende nach vorne holen"), L.T("Ein Klick holt ein laufendes Programm nach vorne"), _activate, Row(4));
            _tip.SetToolTip(actLabel, L.T("Läuft ein Programm schon, holt ein Klick sein Fenster nach vorne\n(wie in der Taskleiste). Umschalt + Klick startet es trotzdem neu."));
            _locked = MakeToggle();
            AddRow(behave, L.T("Einträge sperren"), L.T("Einträge lassen sich nicht versehentlich verschieben"), _locked, Row(5));
            _anim = MakeChoice(S(132));
            _anim.Choices = new[] { L.T("Aus"), L.T("Schnell"), L.T("Normal"), L.T("Langsam") };
            Label animLabel = AddRow(behave, L.T("Animationen"), L.T("Tempo von Zoom, Ein- und Ausblenden"), _anim, Row(6));
            _tip.SetToolTip(animLabel, L.T("Tempo von Vergrößerung, Ein- und Ausblenden und Hüpfen."));
            _hotkey = new ComboHotkeyBox();
            _hotkey.Size = new Size(S(176), S(32));
            Label hkLabel = AddRow(behave, L.T("Tastenkürzel"), L.T("Tastenkürzel zum Ein- und Ausblenden"), _hotkey, Row(7));
            _tip.SetToolTip(hkLabel, L.T("Blendet das Dock ein und aus. Feld anklicken und Tasten drücken,\nEntf löscht das Tastenkürzel."));
            return page;
        }

        /// <summary>Sprachmenü: „Automatisch (<erkannte Sprache>)“, dann die vorhandenen Sprachen mit ihren eigenen
        /// Namen in der festen Reihenfolge (L.Languages).</summary>
        private static string[] LanguageChoices()
        {
            L.Language[] languages = L.Languages;
            string[] choices = new string[languages.Length + 1];
            choices[0] = L.F("Automatisch ({0})", L.AutoLanguage.NativeName);
            for (int i = 0; i < languages.Length; i++) choices[i + 1] = languages[i].NativeName;
            return choices;
        }

        /// <summary>Eintrag im Sprachmenü zur Einstellung (0 = Automatisch).</summary>
        private static int LanguageIndex(string setting)
        {
            if (string.Equals(setting, L.AutoSetting, StringComparison.OrdinalIgnoreCase)) return 0;
            L.Language found = L.Find(setting);
            L.Language[] languages = L.Languages;
            for (int i = 0; i < languages.Length; i++)
                if (languages[i] == found) return i + 1;
            return 0;
        }

        /// <summary>Einstellung zum Eintrag im Sprachmenü; gespeichert wird der Code, sonst „Auto“.</summary>
        private static string LanguageSetting(int index)
        {
            L.Language[] languages = L.Languages;
            return index >= 1 && index <= languages.Length ? languages[index - 1].Code : L.AutoSetting;
        }

        /// <summary>
        /// Seite: Allgemein – Karten in der festen Reihenfolge der globalen Vorgabe: Allgemein, Start und Hintergrund,
        /// Updates, Sichern und Wiederherstellen.
        /// </summary>
        private PageHost PageAllgemein(int contentX, int top, int colW, int pageH)
        {
            PageHost page = NewPage(contentX, top, colW, pageH);

            Card general = AddCard(page, L.T("Allgemein"), 1);
            _language = MakeChoice(S(200));
            _language.Choices = LanguageChoices();
            Label langLabel = AddRow(general, L.T("Sprache"), L.T("Sprache von Einstellungen, Menüs und Meldungen"), _language, Row(0));
            _tip.SetToolTip(langLabel, L.T("Automatisch: nach der Anzeigesprache von Windows. Gibt es sie in Dock Pilot nicht, gilt Englisch."));

            Card start = AddCard(page, L.T("Start und Hintergrund"), 1);
            _autostart = MakeToggle();
            AddRow(start, L.T("Mit Windows starten"), L.T("Dock Pilot nach der Anmeldung starten"), _autostart, Row(0));

            // Karte „Fenster“ (feste Reihenfolge: nach den Fachkarten, vor „Updates“); wirkt sofort, nur auf diesem PC
            Card window = AddCard(page, L.T("Fenster"), 2);
            _rememberPos = MakeToggle();
            Label rpLabel = AddRow(window, L.T("Fensterposition merken"), L.T("Das Einstellungsfenster öffnet an der letzten Stelle"), _rememberPos, Row(0));
            _tip.SetToolTip(rpLabel, L.T("Aus: Das Einstellungsfenster öffnet mittig auf dem Bildschirm, auf dem es zuletzt war.\nDie Größe merkt sich Dock Pilot immer."));
            _rememberPos.CheckedChanged += delegate { SetRememberPosition(_rememberPos.Checked); };
            ModernButton defSize = new ModernButton();
            defSize.Text = L.T("Wiederherstellen");
            RowButton(defSize, "\uE7A7"); // Standard wiederherstellen
            AddRow(window, L.T("Standardgröße wiederherstellen"), L.T("Einstellungsfenster wieder in der Ausgangsgröße, mittig"), defSize, Row(1));
            defSize.Click += delegate { RestoreDefaultSize(); };
            if (Demo.Active) _rememberPos.Enabled = false;

            Card updates = AddCard(page, L.T("Updates"), 2);
            _updateCheck = MakeToggle();
            AddRow(updates, L.T("Automatisch prüfen"), L.T("Kurz nach dem Start und alle 6 Stunden auf GitHub"), _updateCheck, Row(0));
            _autoInstall = MakeToggle();
            _autoInstallLabel = AddRow(updates, L.T("Automatisch aktualisieren"), L.T("Neue Version ohne Rückfrage installieren"), _autoInstall, Row(1));
            _tip.SetToolTip(_autoInstallLabel, L.T("Eine neue Version ohne Rückfrage installieren, sobald Dock Pilot nicht beschäftigt ist. Dock Pilot startet danach von selbst neu (im Infobereich, wenn das Fenster vorher zu war)."));
            _tip.SetToolTip(_autoInstall, L.T("Eine neue Version ohne Rückfrage installieren, sobald Dock Pilot nicht beschäftigt ist. Dock Pilot startet danach von selbst neu (im Infobereich, wenn das Fenster vorher zu war)."));
            _updateCheck.CheckedChanged += delegate { SyncAutoInstall(); };
            _autoInstall.CheckedChanged += delegate { if (_autoInstall.Checked) _autoInstallTurnedOn = true; };
            if (Demo.Active) _autoInstall.Enabled = false;

            Card backup = AddCard(page, L.T("Sichern und Wiederherstellen"), 5);
            ModernButton save = new ModernButton();
            save.Text = L.T("Sichern …");
            RowButton(save, "\uE898"); // Sichern
            AddRow(backup, L.T("Dock und Einstellungen sichern"), L.T("Einträge, Einstellungen und eigene Symbole in eine Datei"), save, Row(0));
            save.Click += delegate { ExportBackup(); };
            ModernButton restore = new ModernButton();
            restore.Text = L.T("Wiederherstellen …");
            RowButton(restore, "\uE7A7"); // Sicherung wiederherstellen
            AddRow(backup, L.T("Sicherung wiederherstellen"), L.T("Ersetzt Dock und Einstellungen aus einer Sicherung"), restore, Row(1));
            restore.Click += delegate { RestoreBackup(); };
            ModernButton import = new ModernButton();
            import.Text = L.T("Importieren …");
            RowButton(import, "\uE896"); // Importieren
            Label impLabel = AddRow(backup, L.T("RocketDock übernehmen"), L.T("Einträge und Einstellungen aus RocketDock"), import, Row(2));
            _tip.SetToolTip(impLabel, L.T("Einträge, Ordnermenüs und Einstellungen aus der Settings.ini\nvon RocketDock übernehmen."));
            import.Click += delegate
            {
                if (ImportRocketDock != null && ImportRocketDock(this))
                {
                    // Import übernimmt auch Größen und Verhalten – Anzeige auf den neuen Stand bringen
                    _edit.CopyFrom(_original);
                    LoadValues(false);
                    _baseline = Snapshot();
                }
            };
            ModernButton links = new ModernButton();
            links.Text = L.T("Prüfen …");
            RowButton(links, "\uE73E"); // Häkchen
            Label linkLabel = AddRow(backup, L.T("Verknüpfungen prüfen"), L.T("Fehlende Symbole übernommener Verknüpfungen suchen"), links, Row(3));
            _tip.SetToolTip(linkLabel, L.T("Prüft die Verknüpfungen im Ordner „Verknüpfungen“ des Datenordners: Gibt es ein Symbol am alten Ort nicht mehr,\nsucht Dock Pilot ein Bild mit gleichem Namen im Ordner „Symbole“ und trägt es ein. Was fehlt, steht danach in einer Liste."));
            links.Click += delegate { if (!Demo.Active) LinkDialog.Show(this, null); };
            ModernButton data = new ModernButton();
            data.Text = L.T("Öffnen");
            RowButton(data, "\uE838"); // Ordner öffnen
            Label dataLabel = AddRow(backup, L.T("Datenordner"), L.T("Einstellungen, Einträge und eigene Symbole"), data, Row(4));
            _tip.SetToolTip(dataLabel, L.T("Einstellungen, Einträge (Dock.ini) und eigene Symbole."));
            data.Click += delegate { Shell.Open(Settings.DataDirectory, "", ""); };
            return page;
        }

        private static string[] MonitorNames()
        {
            Screen[] all = Screen.AllScreens;
            string[] names = new string[all.Length + 1];
            names[0] = L.T("Hauptbildschirm");
            for (int i = 0; i < all.Length; i++)
                names[i + 1] = L.F("Bildschirm {0} · {1} × {2}", i + 1, all[i].Bounds.Width, all[i].Bounds.Height) + (all[i].Primary ? L.T(" (Haupt)") : "");
            return names;
        }

        /// <summary>
        /// Senkrechte Lage einer Zeile (Entwurfswerte bei 42er Raster ab 54): mit _rowF gestreckt, damit die Zeilen
        /// mehr Luft haben, soweit der Bildschirm das Fenster in voller Höhe zeigen kann.
        /// </summary>
        private int RY(int y)
        {
            return S((int)Math.Round(54 + (y - 54) * _rowF));
        }

        /// <summary>Neue Seite: Bildlauf-Fläche rechts neben der Navigation, die Bildlaufleiste liegt im rechten Rand.</summary>
        private PageHost NewPage(int contentX, int top, int colW, int pageH)
        {
            PageHost page = new PageHost();
            page.Bounds = new Rectangle(contentX, top, colW + Math.Max(S(24), SystemInformation.VerticalScrollBarWidth + S(4)), pageH);
            Controls.Add(page);
            _pageY = 0;
            _pageW = colW;
            return page;
        }

        /// <summary>Karte unter die vorige der Seite setzen, Höhe für die angegebene Zahl von Zeilen.</summary>
        private Card AddCard(PageHost page, string title, int rows)
        {
            Card c = new Card();
            c.Title = title;
            c.UiScale = _sc;
            c.Bounds = new Rectangle(0, _pageY, _pageW, Row(rows) + S(10));
            page.Controls.Add(c);
            _pageY = c.Bottom + S(16);
            return c;
        }

        /// <summary>Oberkante der Zeile i einer Karte (die erste beginnt unter dem Kartentitel).</summary>
        private int Row(int i)
        {
            return S(48) + i * S(RowH);
        }

        private Label MakeLabel(string text, float size, bool sub)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Font = Theme.UiFont(size * _sc, FontStyle.Regular);
            l.Tag = sub ? "sub" : null;
            l.UseMnemonic = false;
            return l;
        }

        private Label MakeValueLabel()
        {
            Label l = MakeLabel("0 ms", 13f, true);
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleRight;
            l.Size = new Size(S(64), S(24));
            return l;
        }

        private void PlaceValue(Card card, Label value, int y)
        {
            value.Location = new Point(card.Width - S(18) - value.Width, y + (S(RowH) - value.Height) / 2);
            card.Controls.Add(value);
            value.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        }

        private ChoiceBox MakeChoice(int width)
        {
            ChoiceBox c = new ChoiceBox();
            c.Size = new Size(width, S(32));
            return c;
        }

        private Stepper MakeStepper(int min, int max, string suffix)
        {
            Stepper s = new Stepper();
            s.Minimum = min;
            s.Maximum = max;
            s.Suffix = suffix;
            s.Size = new Size(S(132), S(32));
            return s;
        }

        private Slider MakeSlider()
        {
            Slider s = new Slider();
            s.Minimum = 0;
            s.Maximum = 40; // in Schritten von 50 ms: 0 – 2000 ms
            s.Size = new Size(S(120), S(24));
            return s;
        }

        private ToggleSwitch MakeToggle()
        {
            ToggleSwitch t = new ToggleSwitch();
            t.Size = new Size(S(44), S(22));
            return t;
        }

        /// <summary>Knopf in einer Kartenzeile: 32 hoch, Breite nach Text (mindestens 96, 12 Rand), Symbol links.</summary>
        private void RowButton(ModernButton b, string glyph)
        {
            b.Kind = ButtonKind.Row;
            b.Glyph = glyph;
            b.Height = S(32);
            b.FitWidth(_sc);
        }

        private ModernButton MakeButton(string text, bool primary, Rectangle bounds)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Primary = primary;
            b.Bounds = bounds;
            Controls.Add(b);
            return b;
        }

        private Label AddRow(Card card, string text, string info, Control control, int y)
        {
            return AddRow(card, text, info, control, y, 0);
        }

        /// <summary>
        /// Zeile nach der einheitlichen Anordnung (globale Vorgabe): Titel, darunter grau die Erklärung, rechts das
        /// Bedienelement, senkrecht mittig in der Zeile (RowH hoch). Zu lange Erklärungen enden mit „…“, ganzer Text im Tooltip.
        /// </summary>
        private Label AddRow(Card card, string text, string info, Control control, int y, int rightReserve)
        {
            int rowH = S(RowH);
            Label l = MakeLabel(text, 13.5f, false);
            card.Controls.Add(l);
            l.Location = new Point(S(18), y + S(8));
            control.Location = new Point(card.Width - S(18) - rightReserve - control.Width, y + (rowH - control.Height) / 2);
            card.Controls.Add(control);
            control.Anchor = AnchorStyles.Top | AnchorStyles.Right; // breitere Karte: Bedienelement bleibt rechts
            Label e = MakeLabel(info, 12.5f, true);
            e.AutoSize = false;
            e.AutoEllipsis = true;
            e.Bounds = new Rectangle(S(18), y + S(30), Math.Max(S(40), control.Left - S(16) - S(18)), S(20));
            _tip.SetToolTip(e, info);
            card.Controls.Add(e);
            e.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; // Erklärung nutzt die zusätzliche Breite
            EventHandler toggle = delegate
            {
                ToggleSwitch t = control as ToggleSwitch;
                if (t != null && t.Enabled) t.Checked = !t.Checked;
                else control.Focus();
            };
            l.Click += toggle;
            e.Click += toggle;
            return l;
        }
    }
}
