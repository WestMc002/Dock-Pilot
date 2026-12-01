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

            Label subtitle = MakeLabel(Ui.Get(TextId.AppDescription), 13.5f, true);
            subtitle.Location = new Point(S(82), S(48));
            Controls.Add(subtitle);

            VersionPill version = new VersionPill();
            version.Text = Ui.Get(TextId.VersionX, AppInfo.Version);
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
                    if (busy) _bar.Text = Ui.Get(TextId.LoadingVersion, Updater.Available.Version);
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
            int pageH = RY(432); // höchste Seite (Symbole) + Rand; mit _rowF etwas mehr Luft zwischen den Zeilen
            int contentX = _navSpace + S(28);
            int colW = S(ContentW);
            _nav = new NavList(_sc);
            _nav.Pinned = _original.NavPinned;
            _nav.Bounds = new Rectangle(0, top, _navSpace, ClientSize.Height - S(64) - top);
            Controls.Add(_nav);

            // --- Seiten (je eine Methode weiter unten)
            ToolTip tip = new ModernToolTip();
            Card pos = PagePosition(tip, contentX, top, colW, pageH);
            Card docks = PageDocks(tip, contentX, top, colW, pageH);
            Card icons = PageSymbole(tip, contentX, top, colW, pageH);
            Card zoomCard = PageZoom(tip, contentX, top, colW, pageH);
            Card effects = PageEffekte(tip, contentX, top, colW, pageH);
            Card label = PageBeschriftung(tip, contentX, top, colW, pageH);
            Card menus = PageOrdnermenues(tip, contentX, top, colW, pageH);
            Card behave = PageVerhalten(tip, contentX, top, colW, pageH);
            Card general = PageAllgemein(tip, contentX, top, colW, pageH);

            _pages = new Card[] { pos, docks, icons, zoomCard, effects, label, menus, behave, general };
            _nav.Add('\uE7F4', Ui.Get(TextId.PagePosition));
            _nav.Add('\uE71D', Ui.Get(TextId.PageMoreDocks));
            _nav.Add('\uE8A9', Ui.Get(TextId.PageIcons));
            _nav.Add('\uE8A3', Ui.Get(TextId.PageZoom));
            _nav.Add('\uE771', Ui.Get(TextId.PageEffects));
            _nav.Add('\uE8D2', Ui.Get(TextId.PageLabels));
            _nav.Add('\uE8B7', Ui.Get(TextId.PageFolderMenus));
            _nav.Add('\uE713', Ui.Get(TextId.PageBehavior));
            _nav.Add('\uE80F', Ui.Get(TextId.PageGeneral));
            _nav.SelectedChanged += delegate { ShowPage(_nav.SelectedIndex); CloseNav(); };
            _nav.MenuClicked += delegate
            {
                if (_original.NavPinned) SetNavPinned(false);
                else { _navOpen = !_navOpen; ApplyNav(); }
            };
            _nav.PinClicked += delegate { SetNavPinned(!_original.NavPinned); };
            _nav.ExtrasClicked += delegate { ShowExtrasMenu(); };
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
            _btnCancel = MakeButton(Ui.Get(TextId.Cancel), false, new Rectangle(right - S(120) - S(10) - S(120), by, S(120), S(34)));
            _btnSave = MakeButton(Ui.Get(TextId.Save), true, new Rectangle(right - S(120), by, S(120), S(34)));
            _error = MakeLabel("", 12.5f, false);
            _error.AutoSize = false;
            _error.AutoEllipsis = true;
            _error.TextAlign = ContentAlignment.MiddleLeft;
            _error.Tag = "error";
            _error.Bounds = new Rectangle(contentX, by, _btnCancel.Left - S(12) - contentX, S(34));
            Controls.Add(_error);
            _content = new Control[] { pos, docks, icons, zoomCard, effects, label, behave, general, _btnCancel, _btnSave, _error };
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
        private Card PagePosition(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card pos = MakeCard(Ui.Get(TextId.PagePosition), new Rectangle(contentX, top, colW, RY(300)));
            _monitor = MakeChoice(S(176));
            _monitor.Choices = MonitorNames();
            AddRow(pos, Ui.Get(TextId.Screen), _monitor, RY(54));
            _edge = MakeChoice(S(132));
            _edge.Choices = new[] { Ui.Get(TextId.EdgeTop), Ui.Get(TextId.EdgeBottom), Ui.Get(TextId.EdgeLeft), Ui.Get(TextId.EdgeRight) };
            AddRow(pos, Ui.Get(TextId.ScreenEdge), _edge, RY(96));
            _edgeDist = MakeStepper(0, 400, "px");
            AddRow(pos, Ui.Get(TextId.EdgeDistance), _edgeDist, RY(138));
            _offset = MakeStepper(-100, 100, "%");
            Label offLabel = AddRow(pos, Ui.Get(TextId.Centering), _offset, RY(180));
            tip.SetToolTip(offLabel, Ui.Get(TextId.TipCentering));
            _onTop = MakeToggle();
            Label topLabel = AddRow(pos, Ui.Get(TextId.AlwaysOnTop), _onTop, RY(226));
            tip.SetToolTip(topLabel, Ui.Get(TextId.TipAlwaysOnTop));
            _raise = MakeToggle();
            Label raiseLabel = AddRow(pos, Ui.Get(TextId.MouseRaises), _raise, RY(262));
            tip.SetToolTip(raiseLabel, Ui.Get(TextId.TipMouseRaises));
            return pos;
        }

        /// <summary>Seite: Weitere Docks (Dock 2 und 3 mit eigenen Einträgen, eigener Position und Symbolgröße)</summary>
        private Card PageDocks(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card docks = MakeCard(Ui.Get(TextId.PageMoreDocks), new Rectangle(contentX, top, colW, RY(388)));
            _dockPick = MakeChoice(S(132));
            _dockPick.Choices = new[] { "Dock 2", "Dock 3" };
            _dockPick.SelectedIndex = 0;
            Label pickLabel = AddRow(docks, Ui.Get(TextId.DockLabel), _dockPick, RY(54));
            tip.SetToolTip(pickLabel, Ui.Get(TextId.TipMoreDocks));
            _dockPick.SelectionChanged += delegate
            {
                if (_extraLoading || _dockPick.SelectedIndex == _extraShown) return;
                StoreExtra();
                ShowExtra(_dockPick.SelectedIndex);
            };
            _xEnabled = MakeToggle();
            Label onLabel = AddRow(docks, Ui.Get(TextId.ShowThisDock), _xEnabled, RY(96));
            tip.SetToolTip(onLabel, Ui.Get(TextId.TipShowThisDock));
            _xEnabled.CheckedChanged += delegate
            {
                // Läge das neue Dock genau auf einem anderen (gleicher Bildschirm, gleicher Rand), sähe man es nicht:
                // dann einen freien Rand vorschlagen
                if (!_extraLoading && _xEnabled.Checked) FreeEdgeForExtra();
                UpdateExtraEnabled();
            };
            _xMonitor = MakeChoice(S(176));
            _xMonitor.Choices = MonitorNames();
            AddRow(docks, Ui.Get(TextId.Screen), _xMonitor, RY(138));
            _xEdge = MakeChoice(S(132));
            _xEdge.Choices = new[] { Ui.Get(TextId.EdgeTop), Ui.Get(TextId.EdgeBottom), Ui.Get(TextId.EdgeLeft), Ui.Get(TextId.EdgeRight) };
            AddRow(docks, Ui.Get(TextId.ScreenEdge), _xEdge, RY(180));
            _xDist = MakeStepper(0, 400, "px");
            AddRow(docks, Ui.Get(TextId.EdgeDistance), _xDist, RY(222));
            _xOffset = MakeStepper(-100, 100, "%");
            Label offLabel = AddRow(docks, Ui.Get(TextId.Centering), _xOffset, RY(264));
            tip.SetToolTip(offLabel, Ui.Get(TextId.TipCentering));
            _xIcon = MakeStepper(16, 128, "px");
            AddRow(docks, Ui.Get(TextId.IconSize), _xIcon, RY(306));
            _xZoom = MakeStepper(16, 256, "px");
            Label zoomLabel = AddRow(docks, Ui.Get(TextId.ZoomSize), _xZoom, RY(348));
            tip.SetToolTip(zoomLabel, Ui.Get(TextId.TipZoomSizeX));
            _xIcon.ValueChanged += delegate { if (!_extraLoading && _xZoom.Value < _xIcon.Value) _xZoom.Value = _xIcon.Value; };
            _xZoom.ValueChanged += delegate { if (!_extraLoading && _xZoom.Value < _xIcon.Value) _xIcon.Value = _xZoom.Value; };
            return docks;
        }

        /// <summary>Seite: Symbole (Symbole und Aussehen der Leiste)</summary>
        private Card PageSymbole(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card icons = MakeCard(Ui.Get(TextId.PageIcons), new Rectangle(contentX, top, colW, RY(430)));
            _iconSize = MakeStepper(16, 128, "px");
            AddRow(icons, Ui.Get(TextId.IconSize), _iconSize, RY(54));
            _spacing = MakeStepper(0, 30, "px");
            Label spLabel = AddRow(icons, Ui.Get(TextId.IconSpacing), _spacing, RY(96));
            tip.SetToolTip(spLabel, Ui.Get(TextId.TipIconSpacing));
            _running = MakeToggle();
            AddRow(icons, Ui.Get(TextId.MarkRunning), _running, RY(138));
            _unpinned = MakeToggle();
            Label upLabel = AddRow(icons, Ui.Get(TextId.ShowUnpinned), _unpinned, RY(180));
            tip.SetToolTip(upLabel, Ui.Get(TextId.TipShowUnpinned));
            _preview = MakeToggle();
            Label pvLabel = AddRow(icons, Ui.Get(TextId.WindowPreview), _preview, RY(222));
            tip.SetToolTip(pvLabel, Ui.Get(TextId.TipWindowPreview));
            _reflection = MakeToggle();
            Label rfLabel = AddRow(icons, Ui.Get(TextId.Reflection), _reflection, RY(264));
            tip.SetToolTip(rfLabel, Ui.Get(TextId.TipReflection));
            _shelfVisible = MakeToggle();
            _shelfVisible.CheckedChanged += delegate { if (_raise != null) UpdateEnabled(); };
            Label svLabel = AddRow(icons, Ui.Get(TextId.ShowShelf), _shelfVisible, RY(306));
            tip.SetToolTip(svLabel, Ui.Get(TextId.TipShowShelf));
            _shelfOpacity = MakeStepper(10, 100, "%");
            _shelfOpacity.Step = 5;
            AddRow(icons, Ui.Get(TextId.ShelfOpacity), _shelfOpacity, RY(348));
            _shelfRadius = MakeStepper(0, 40, "px");
            Label srLabel = AddRow(icons, Ui.Get(TextId.ShelfRadius), _shelfRadius, RY(390));
            tip.SetToolTip(srLabel, Ui.Get(TextId.TipShelfRadius));
            return icons;
        }

        /// <summary>Seite: Zoom</summary>
        private Card PageZoom(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card zoomCard = MakeCard(Ui.Get(TextId.PageZoom), new Rectangle(contentX, top, colW, RY(388)));
            _zoomMode = MakeChoice(S(150));
            _zoomMode.SelectionChanged += delegate { if (_raise != null) UpdateEnabled(); };
            _zoomMode.Choices = new[] { Ui.Get(TextId.ZoomAuto), Ui.Get(TextId.ZoomBubble), Ui.Get(TextId.ZoomSoftBubble), Ui.Get(TextId.ZoomMagnifier), Ui.Get(TextId.ZoomLift), Ui.Get(TextId.ZoomPulse), Ui.Get(TextId.Off) };
            Label zmLabel = AddRow(zoomCard, Ui.Get(TextId.ZoomEffect), _zoomMode, RY(54));
            tip.SetToolTip(zmLabel, Ui.Get(TextId.TipZoomEffect));
            _zoomSize = MakeStepper(16, 256, "px");
            AddRow(zoomCard, Ui.Get(TextId.ZoomSize), _zoomSize, RY(96));
            _zoomWidth = MakeStepper(1, 6, null);
            Label zwLabel = AddRow(zoomCard, Ui.Get(TextId.ZoomNeighbors), _zoomWidth, RY(138));
            tip.SetToolTip(zwLabel, Ui.Get(TextId.TipZoomNeighbors));
            _keepWidth = MakeToggle();
            _keepWidth.CheckedChanged += delegate { if (_raise != null) UpdateEnabled(); };
            Label kwLabel = AddRow(zoomCard, Ui.Get(TextId.KeepWidth), _keepWidth, RY(180));
            tip.SetToolTip(kwLabel, Ui.Get(TextId.TipKeepWidth));
            _keepMode = MakeChoice(S(150));
            _keepMode.Choices = new[] { Ui.Get(TextId.KeepShrink), Ui.Get(TextId.KeepOverlap) };
            Label kmLabel = AddRow(zoomCard, Ui.Get(TextId.KeepMode), _keepMode, RY(222));
            tip.SetToolTip(kmLabel, Ui.Get(TextId.TipKeepMode));
            _minShrink = MakeStepper(50, 100, "%");
            _minShrink.Step = 5;
            Label msLabel = AddRow(zoomCard, Ui.Get(TextId.MinShrink), _minShrink, RY(264));
            tip.SetToolTip(msLabel, Ui.Get(TextId.TipMinShrink));
            _reserve = MakeStepper(0, 200, "px");
            _reserve.Step = 4;
            Label rsLabel = AddRow(zoomCard, Ui.Get(TextId.Reserve), _reserve, RY(306));
            tip.SetToolTip(rsLabel, Ui.Get(TextId.TipReserve));
            _edgeGrow = MakeToggle();
            Label egLabel = AddRow(zoomCard, Ui.Get(TextId.EdgeGrow), _edgeGrow, RY(348));
            tip.SetToolTip(egLabel, Ui.Get(TextId.TipEdgeGrow));
            return zoomCard;
        }

        /// <summary>Seite: Effekte (Hervorhebung zusätzlich zum Zoom-Effekt, mit Vorschau)</summary>
        private Card PageEffekte(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card effects = MakeCard(Ui.Get(TextId.PageEffects), new Rectangle(contentX, top, colW, RY(388)));
            _highlight = MakeChoice(S(150));
            _highlight.SelectionChanged += delegate { if (_raise != null) UpdateEnabled(); };
            _highlight.Choices = new[] { Ui.Get(TextId.HlNone), Ui.Get(TextId.HlGlow), Ui.Get(TextId.HlBase), Ui.Get(TextId.HlUnderline), Ui.Get(TextId.HlTint), Ui.Get(TextId.HlTilt), Ui.Get(TextId.HlWobble), Ui.Get(TextId.HlBounce), Ui.Get(TextId.HlFocus), Ui.Get(TextId.HlDesaturate) };
            Label hlLabel = AddRow(effects, Ui.Get(TextId.Highlight), _highlight, RY(54));
            tip.SetToolTip(hlLabel, Ui.Get(TextId.TipHighlight));
            _strength = MakeStepper(20, 200, "%");
            _strength.Step = 10;
            Label stLabel = AddRow(effects, Ui.Get(TextId.Strength), _strength, RY(96));
            tip.SetToolTip(stLabel, Ui.Get(TextId.TipStrength));
            Label pvTitle = MakeLabel(Ui.Get(TextId.PreviewTitle), 13.5f, false);
            effects.Controls.Add(pvTitle);
            pvTitle.Location = new Point(S(18), RY(142));
            tip.SetToolTip(pvTitle, Ui.Get(TextId.TipPreview));
            _effectPreview = new EffectPreview();
            _effectPreview.Font = Font;
            _effectPreview.Bounds = new Rectangle(S(12), RY(170), colW - S(24), RY(388) - S(12) - RY(170));
            effects.Controls.Add(_effectPreview);
            return effects;
        }

        /// <summary>Seite: Beschriftung</summary>
        private Card PageBeschriftung(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card label = MakeCard(Ui.Get(TextId.PageLabels), new Rectangle(contentX, top, colW, RY(380)));
            _labels = MakeToggle();
            AddRow(label, Ui.Get(TextId.ShowLabels), _labels, RY(54));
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
            fontChoices.Add(Ui.Get(TextId.WindowsDefault));
            fontChoices.AddRange(_fontNames);
            _labelFont.Choices = fontChoices.ToArray();
            Label lfLabel = AddRow(label, Ui.Get(TextId.Font), _labelFont, RY(92), S(40));
            tip.SetToolTip(lfLabel, "Windows-Standard: " + Theme.FontFamilyName + " – die Schrift von Windows 11 (unter Windows 10 Segoe UI).");
            _labelSize = MakeStepper(9, 32, "px");
            AddRow(label, Ui.Get(TextId.FontSize), _labelSize, RY(134));
            _labelBold = MakeToggle();
            AddRow(label, Ui.Get(TextId.Bold), _labelBold, RY(178));
            _labelColor = MakeChoice(S(150));
            _labelColor.Choices = new[] { Ui.Get(TextId.ColWhite), Ui.Get(TextId.ColBlack), Ui.Get(TextId.ColWindows), Ui.Get(TextId.ColAccent), Ui.Get(TextId.ColCustom) };
            Label lcLabel = AddRow(label, Ui.Get(TextId.FontColor), _labelColor, RY(216), S(40));
            tip.SetToolTip(lcLabel, Ui.Get(TextId.TipFontColor));
            _labelSwatch = new LabelSwatch(_sc);
            _labelSwatch.Size = new Size(S(32), S(32));
            _labelSwatch.Location = new Point(label.Width - S(18) - _labelSwatch.Width, _labelColor.Top);
            label.Controls.Add(_labelSwatch);
            _labelSwatch.Click += delegate { PickLabelColor(); };
            _labelColor.SelectionChanged += delegate
            {
                if (_labelColor.SelectedIndex == 4 && _labelCustom == Color.Empty && Visible) PickLabelColor();
                UpdateSwatch();
            };
            _labelShadow = MakeSlider();
            _labelShadow.Maximum = 10; // 0 – 100 % in Schritten von 10 %
            _labelShadowValue = MakeValueLabel();
            Label shLabel = AddRow(label, Ui.Get(TextId.ShadowStrength), _labelShadow, RY(266), S(64));
            PlaceValue(label, _labelShadowValue, RY(266));
            tip.SetToolTip(shLabel, Ui.Get(TextId.TipShadowStrength));
            _labelShadowSize = MakeStepper(1, 8, "px");
            Label ssLabel = AddRow(label, Ui.Get(TextId.ShadowSize), _labelShadowSize, RY(306));
            tip.SetToolTip(ssLabel, Ui.Get(TextId.TipShadowSize));
            _labelShadow.ValueChanged += delegate { _labelShadowValue.Text = _labelShadow.Value * 10 + " %"; if (_raise != null && _labelBold != null) _labelShadowSize.Enabled = _labels.Checked && _labelShadow.Value > 0; };
            _labels.CheckedChanged += delegate { UpdateEnabled(); };
            return label;
        }

        /// <summary>Seite: Ordnermenüs (Tray- und Rechtsklick-Menü bleiben nach den globalen Vorgaben einheitlich)</summary>
        private Card PageOrdnermenues(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card menus = MakeCard(Ui.Get(TextId.PageFolderMenus), new Rectangle(contentX, top, colW, pageH));
            string same = Ui.Get(TextId.MenuSameSize);
            _menuFont = MakeStepper(80, 160, "pt");
            _menuFont.Step = 5;       // in halben Punkten
            _menuFont.Divisor = 10;   // Wert in Zehntel-Punkt, Anzeige „9,5 pt“
            Label mfLabel = AddRow(menus, Ui.Get(TextId.FontSize), _menuFont, RY(54));
            tip.SetToolTip(mfLabel, Ui.Get(TextId.TipMenuFont) + same);
            _menuIcon = MakeStepper(16, 48, "px");
            _menuIcon.Step = 2;
            Label miLabel = AddRow(menus, Ui.Get(TextId.IconSize), _menuIcon, RY(96));
            tip.SetToolTip(miLabel, Ui.Get(TextId.TipMenuIcon) + same);
            _menuRows = MakeChoice(S(150));
            _menuRows.Choices = new[] { Ui.Get(TextId.RowsCompact), Ui.Get(TextId.RowsNormal), Ui.Get(TextId.RowsAiry) };
            Label mrLabel = AddRow(menus, Ui.Get(TextId.RowSpacing), _menuRows, RY(138));
            tip.SetToolTip(mrLabel, Ui.Get(TextId.TipRowSpacing));
            _menuWidth = MakeStepper(0, 1200, "px");
            _menuWidth.Step = 50;
            _menuWidth.OffText = Ui.Get(TextId.Unlimited);
            _menuWidth.OffMin = 200;
            _menuWidth.Width = S(150);
            Label mwLabel = AddRow(menus, Ui.Get(TextId.MaxWidth), _menuWidth, RY(180));
            tip.SetToolTip(mwLabel, Ui.Get(TextId.TipMaxWidth));
            _menuItems = MakeStepper(0, 100, "");
            _menuItems.Step = 5;
            _menuItems.OffText = Ui.Get(TextId.Unlimited);
            _menuItems.OffMin = 5;
            _menuItems.Width = S(150);
            Label mnLabel = AddRow(menus, Ui.Get(TextId.MaxItems), _menuItems, RY(222));
            tip.SetToolTip(mnLabel, Ui.Get(TextId.TipMaxItems));
            _menuExt = MakeToggle();
            Label meLabel = AddRow(menus, Ui.Get(TextId.ShowExtensions), _menuExt, RY(264));
            tip.SetToolTip(meLabel, Ui.Get(TextId.TipShowExtensions));
            _menuHidden = MakeToggle();
            Label mhLabel = AddRow(menus, Ui.Get(TextId.ShowHidden), _menuHidden, RY(306));
            tip.SetToolTip(mhLabel, Ui.Get(TextId.TipShowHidden));
            _menuOpenTop = MakeToggle();
            Label moLabel = AddRow(menus, Ui.Get(TextId.OpenFolderTop), _menuOpenTop, RY(348));
            tip.SetToolTip(moLabel, Ui.Get(TextId.TipOpenFolderTop));
            _menuDelay = MakeStepper(0, 2000, "ms");
            _menuDelay.Step = 50;
            Label mdLabel = AddRow(menus, Ui.Get(TextId.SubmenuDelay), _menuDelay, RY(390));
            tip.SetToolTip(mdLabel, Ui.Get(TextId.TipSubmenuDelay));
            return menus;
        }

        /// <summary>Seite: Verhalten</summary>
        private Card PageVerhalten(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card behave = MakeCard(Ui.Get(TextId.PageBehavior), new Rectangle(contentX, top, colW, pageH));
            _autoHide = MakeToggle();
            AddRow(behave, Ui.Get(TextId.AutoHide), _autoHide, RY(54));
            _showDelay = MakeSlider();
            _showValue = MakeValueLabel();
            AddRow(behave, Ui.Get(TextId.ShowAfter), _showDelay, RY(98), S(64));
            PlaceValue(behave, _showValue, RY(98));
            _hideDelay = MakeSlider();
            _hideValue = MakeValueLabel();
            AddRow(behave, Ui.Get(TextId.HideAfter), _hideDelay, RY(140), S(64));
            PlaceValue(behave, _hideValue, RY(140));
            _fullscreen = MakeToggle();
            Label fsLabel = AddRow(behave, Ui.Get(TextId.HideFullscreen), _fullscreen, RY(184));
            tip.SetToolTip(fsLabel, Ui.Get(TextId.TipHideFullscreen));
            _activate = MakeToggle();
            Label actLabel = AddRow(behave, Ui.Get(TextId.ActivateRunning), _activate, RY(226));
            tip.SetToolTip(actLabel, Ui.Get(TextId.TipActivateRunning));
            _locked = MakeToggle();
            AddRow(behave, Ui.Get(TextId.LockItems), _locked, RY(268));
            _anim = MakeChoice(S(132));
            _anim.Choices = new[] { Ui.Get(TextId.Off), Ui.Get(TextId.AnimFast), Ui.Get(TextId.RowsNormal), Ui.Get(TextId.AnimSlow) };
            Label animLabel = AddRow(behave, Ui.Get(TextId.Animations), _anim, RY(312));
            tip.SetToolTip(animLabel, Ui.Get(TextId.TipAnimations));
            _hotkey = new ComboHotkeyBox();
            _hotkey.Size = new Size(S(176), S(32));
            Label hkLabel = AddRow(behave, Ui.Get(TextId.Hotkey), _hotkey, RY(362));
            tip.SetToolTip(hkLabel, Ui.Get(TextId.TipHotkey));
            return behave;
        }

        /// <summary>Seite: Allgemein</summary>
        private Card PageAllgemein(ToolTip tip, int contentX, int top, int colW, int pageH)
        {
            Card general = MakeCard(Ui.Get(TextId.PageGeneral), new Rectangle(contentX, top, colW, RY(298)));
            _autostart = MakeToggle();
            AddRow(general, Ui.Get(TextId.StartWithWindows), _autostart, RY(54));
            ModernButton import = new ModernButton();
            import.Text = Ui.Get(TextId.ImportDots);
            import.Size = new Size(S(130), S(30));
            Label impLabel = AddRow(general, Ui.Get(TextId.ImportRocketDock), import, RY(96));
            ModernButton data = new ModernButton();
            data.Text = Ui.Get(TextId.Open);
            data.Size = new Size(S(130), S(30));
            Label dataLabel = AddRow(general, Ui.Get(TextId.DataFolder), data, RY(146));
            tip.SetToolTip(dataLabel, Ui.Get(TextId.TipDataFolder));
            data.Click += delegate { Shell.Open(Settings.DataDirectory, "", ""); };
            ModernButton pack = new ModernButton();
            pack.Text = Ui.Get(TextId.Open);
            pack.Size = new Size(S(130), S(30));
            Label packLabel = AddRow(general, Ui.Get(TextId.CustomIcons), pack, RY(196));
            tip.SetToolTip(packLabel, Ui.Get(TextId.TipCustomIcons));
            pack.Click += delegate
            {
                try { Directory.CreateDirectory(Settings.IconDirectory); } catch { }
                Shell.Open(Settings.IconDirectory, "", "");
            };
            _language = MakeChoice(S(200));
            _language.Choices = new[] { Ui.Get(TextId.LanguageAuto, Ui.LanguageName(Ui.ResolveLanguage(UiLanguage.Auto))), "Deutsch", "English" };
            Label langLabel = AddRow(general, Ui.Get(TextId.Language), _language, RY(246));
            tip.SetToolTip(langLabel, Ui.Get(TextId.TipLanguage));
            tip.SetToolTip(impLabel, Ui.Get(TextId.TipImportRocketDock));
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
            return general;
        }

        private static string[] MonitorNames()
        {
            Screen[] all = Screen.AllScreens;
            string[] names = new string[all.Length + 1];
            names[0] = Ui.Get(TextId.PrimaryScreen);
            for (int i = 0; i < all.Length; i++)
                names[i + 1] = Ui.Get(TextId.MonitorName, i + 1, all[i].Bounds.Width, all[i].Bounds.Height) + (all[i].Primary ? Ui.Get(TextId.PrimaryMark) : "");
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

        private Card MakeCard(string title, Rectangle bounds)
        {
            Card c = new Card();
            c.Title = title;
            c.UiScale = _sc;
            c.Bounds = bounds;
            Controls.Add(c);
            return c;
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
            value.Location = new Point(card.Width - S(18) - value.Width, y);
            card.Controls.Add(value);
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

        private ModernButton MakeButton(string text, bool primary, Rectangle bounds)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Primary = primary;
            b.Bounds = bounds;
            Controls.Add(b);
            return b;
        }

        private Label AddRow(Card card, string text, Control control, int y)
        {
            return AddRow(card, text, control, y, 0);
        }

        private Label AddRow(Card card, string text, Control control, int y, int rightReserve)
        {
            int rowH = Math.Max(control.Height, S(24));
            Label l = MakeLabel(text, 13.5f, false);
            card.Controls.Add(l);
            l.Location = new Point(S(18), y + (rowH - l.PreferredHeight) / 2);
            control.Location = new Point(card.Width - S(18) - rightReserve - control.Width, y + (rowH - control.Height) / 2);
            card.Controls.Add(control);
            l.Click += delegate
            {
                ToggleSwitch t = control as ToggleSwitch;
                if (t != null && t.Enabled) t.Checked = !t.Checked;
                else control.Focus();
            };
            return l;
        }
    }
}
