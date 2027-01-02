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
    /// <summary>
    /// Einstellungsfenster (Aufbau wie WindowGrid): Karten Position, Symbole, Verhalten und Allgemein.
    /// Änderungen werden erst mit "Speichern" übernommen, "Abbrechen" verwirft sie.
    /// Aufgeteilt: SettingsForm.cs (Felder, Werte laden/lesen/speichern, Live-Vorschau), SettingsPages.cs (Aufbau, je Seite
    /// eine Methode), SettingsExtras.cs (Design, Navigation, Extras-Menü, Schließen), SettingsControls.cs (eigene Steuerelemente).
    /// </summary>
    internal sealed partial class SettingsForm : Form
    {
        private readonly Settings _original;
        private readonly Settings _edit;
        private readonly float _sc;
        public event EventHandler Saved;

        /// <summary>Prüft, ob ein Tastenkürzel frei ist (vom Dock gesetzt).</summary>
        public Func<int, int, bool> TestHotkey;
        /// <summary>RocketDock importieren (vom Tray gesetzt). Rückgabe true = importiert.</summary>
        public Func<Form, bool> ImportRocketDock;

        private ChoiceBox _monitor, _edge;
        private Stepper _edgeDist, _offset, _iconSize, _zoomSize, _zoomWidth, _spacing;
        private ChoiceBox _language;
        private ToggleSwitch _labels, _running, _autoHide, _fullscreen, _activate, _locked, _onTop, _raise, _autostart;
        private ToggleSwitch _updateCheck, _autoInstall;
        private bool _autoInstallTurnedOn; // seit dem Öffnen bzw. Speichern vom Benutzer eingeschaltet
        private Label _autoInstallLabel;
        private ToolTip _tip;
        private const int RowH = 56;              // Höhe einer Zeile mit Titel und Erklärung (einheitliche Anordnung)
        private int _pageY, _pageW;               // beim Aufbau: nächste freie Höhe und Breite der Karten der aktuellen Seite
        private ChoiceBox _anim, _zoomMode, _labelColor;
        private ToggleSwitch _reflection, _keepWidth, _edgeGrow, _shelfVisible, _preview, _unpinned;
        private Stepper _minShrink, _reserve, _shelfOpacity, _shelfRadius, _shelfRadiusBottom;
        private ChoiceBox _keepMode, _labelFont;
        private List<string> _fontNames;          // installierte Schriften (Index + 1 in _labelFont, 0 = Windows-Standard)
        /// <summary>Sicherung einspielen (vom Tray gesetzt). Rückgabe true = eingespielt.</summary>
        public Func<Form, bool> ImportBackup;
        /// <summary>Reihenfolge der Zoom-Effekte in der Auswahl (Werte wie Settings.ZoomMode).</summary>
        private static readonly int[] ZoomModes = { 0, 1, 5, 2, 3, 10, 4 };
        /// <summary>Reihenfolge der Hervorhebungen in der Auswahl (Werte wie Settings.Highlight).</summary>
        private static readonly int[] HighlightModes = { 0, 6, 12, 13, 15, 9, 11, 8, 7, 14 };
        // Seite „Weitere Docks“: Die Felder zeigen das gewählte Dock (2 oder 3), _extraEdit hält beide
        private ChoiceBox _dockPick, _xMonitor, _xEdge;
        private ToggleSwitch _xEnabled;
        private Stepper _xDist, _xOffset, _xIcon, _xZoom;
        private readonly DockPlace[] _extraEdit = new DockPlace[Settings.ExtraDocks];
        private int _extraShown = -1;
        private bool _extraLoading;
        private ChoiceBox _highlight;
        private Stepper _menuFont, _menuIcon;     // Ordnermenüs: Schrift (Zehntel-Punkt) und Symbolgröße (px)
        private Stepper _menuWidth, _menuItems, _menuDelay;
        private ChoiceBox _menuRows;
        private double _rowF = 1.0;               // Streckung der Zeilenabstände (1 = 42er Raster, bis 47/42)

        /// <summary>
        /// Zeilenabstand 47 statt 42 (Einstellungen bekommen mehr Luft), aber nur so weit, wie das Fenster samt Titelleiste
        /// auf den Bildschirm passt – z. B. bei 1080p und 150 % bleibt es beim alten Raster.
        /// </summary>
        private int _pageH;                       // Höhe der Seiten (längere Seiten haben eine Bildlaufleiste)
        private const int PageBase = 488;         // Wunschhöhe der Seiten; seit „Beenden“ in der Navigation 56 höher, damit zwischen
                                                  // den Seiten und „Extras“ wieder Luft bleibt (früher 432)

        /// <summary>
        /// Höhe der Seiten: PageBase (mit _rowF gestreckt), auf kleinen Bildschirmen so weit kleiner, dass das Fenster in den
        /// Arbeitsbereich passt, aber nie unter die frühere Höhe 432 (darunter würde die Navigation eng).
        /// </summary>
        private int PageHeight()
        {
            int want = RY(PageBase);
            try
            {
                int avail = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
                int frame = SystemInformation.CaptionHeight + 2 * SystemInformation.FrameBorderSize.Height + S(16);
                want = Math.Min(want, avail - frame - S(234));
            }
            catch { }
            return Math.Max(S(432), want);
        }

        private double RowFactor()
        {
            try
            {
                int avail = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
                int frame = SystemInformation.CaptionHeight + 2 * SystemInformation.FrameBorderSize.Height + S(16);
                int baseH = S(234) + S(PageBase);               // Fenster mit dem alten Raster
                int room = avail - frame - baseH;               // Platz für mehr Luft
                int want = S(45);                               // 47er Raster: Seite (378 Einheiten ab 54) wird 45 Einheiten höher
                if (room <= 0) return 1.0;
                return 1.0 + Math.Min(want, room) / (double)want * (5.0 / 42.0);
            }
            catch { return 1.0; }
        }
        private ToggleSwitch _menuExt, _menuHidden, _menuOpenTop;
        private Stepper _strength;
        private EffectPreview _effectPreview;
        /// <summary>Live-Vorschau: bekommt die noch nicht gespeicherten Einstellungen (null = wieder die gespeicherten). Vom Tray gesetzt.</summary>
        public Action<Settings> Live;

        // Feineinstellung einzelner Symbole auf der Seite „Symbole“ (vom Tray gesetzt, im Screenshot-Modus null)
        public Func<List<IconEntry>> Icons;
        public Action<bool, DockItem> MarkIcons;
        public Action<DockItem> IconScaled;
        public Action<bool> FinishIcons;
        private readonly Timer _liveTimer = new Timer { Interval = 250 };
        private string _liveSnap;
        private NavList _nav;
        private bool _navOpen;                    // nicht angepinnt, aber ausgeklappt (liegt über dem Inhalt)
        private int _navSpace;                    // Platz, den die Navigation links belegt (230 bzw. 68 × Skalierung)
        private readonly Timer _navTimer = new Timer { Interval = 400 };
        private readonly Timer _navHover = new Timer { Interval = 400 }; // nicht angepinnt: Maus kurz auf der Navigation → ausklappen
        private PageHost[] _pages;
        private Stepper _labelSize;
        private ToggleSwitch _labelBold;
        private Slider _labelShadow;
        private Label _labelShadowValue;
        private Stepper _labelShadowSize;
        private LabelSwatch _labelSwatch;
        private Color _labelCustom = Color.Empty;
        private bool _autostartLoaded;            // Stand des Autostart-Schalters beim Laden bzw. Speichern
        private bool _autoHideLoaded, _lockedLoaded; // ebenso für die beiden Schalter, die auch das Tray-Menü sofort umstellt
        private string _baseline;                 // Stand der Felder nach dem Laden bzw. Speichern
        private bool _discard;                    // „Abbrechen“: ohne Rückfrage schließen
        private Slider _showDelay, _hideDelay;
        private Label _showValue, _hideValue;
        private ComboHotkeyBox _hotkey;
        private ModernButton _btnSave, _btnCancel;
        private ContextMenuStrip _extrasMenu;
        private StatusLine _error;                // Statuszeile links neben den Knöpfen
        private readonly Timer _statusTimer = new Timer { Interval = 5000 };
        private string _plainText = "";           // letzte Meldung, die keine Erfolgsmeldung war
        private StatusKind _plainKind = StatusKind.Info;
        private PictureBox _logo;
        private UpdateBar _bar;
        private bool _barShown;
        private Size _nc;                         // Rahmen und Titelleiste (Size − ClientSize im normalen Zustand)
        private WindowMemory _memory;             // gemerkte Größe und Bildschirm (null im Screenshot-Modus)
        private bool _memoryReady;                // erst nach dem Anzeigen speichern
        private bool _lastMaximized;              // Zustand vor dem Minimieren
        private readonly Timer _memoryTimer = new Timer { Interval = 1000 };
        private Card _effectsCard;                // füllt die Seite „Effekte“ (wächst mit dem Fenster)
        private ToggleSwitch _rememberPos;
        private readonly EventHandler _onUpdateChanged;

        public SettingsForm(Settings settings, Icon icon)
        {
            _original = settings;
            _edit = settings.Clone();
            using (Graphics g = CreateGraphics()) _sc = g.DpiX / 96f;

            AutoScaleMode = AutoScaleMode.None;
            Text = L.T("Dock Pilot – Einstellungen");
            Icon = icon;
            FormBorderStyle = FormBorderStyle.Sizable;
            SizeGripStyle = SizeGripStyle.Hide;
            MaximizeBox = true;                   // veränderbar („Design › Veränderbare Fenster“), Größe in Fenster.ini
            StartPosition = FormStartPosition.CenterScreen;
            _navSpace = settings.NavPinned ? S(NavFull) : S(NavCompact);
            _rowF = RowFactor();
            _pageH = PageHeight();
            // Standardgröße: Kopf, Seite und Knopf-/Fußbereich
            ClientSize = DefaultClient();
            _nc = Size - ClientSize;
            Font = Theme.UiFont(13.5f * _sc, FontStyle.Regular);
            KeyPreview = true;
            DoubleBuffered = true;

            BuildUi(icon);
            UpdateMinimumSize();
            _memoryTimer.Tick += delegate { _memoryTimer.Stop(); SaveMemory(); };
            _statusTimer.Tick += delegate { StatusTimerTick(); };
            LoadValues(true);
            _baseline = Snapshot();
            _liveSnap = _baseline;
            _liveTimer.Tick += delegate { LiveTick(); };
            _liveTimer.Start();
            ApplyTheme();

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _onUpdateChanged = delegate { if (!IsDisposed) ShowUpdateBar(Updater.Available != null); };
            Updater.AvailableChanged += _onUpdateChanged;
            ShowUpdateBar(Updater.Available != null);
        }

        private int S(float v) { return (int)Math.Round(v * _sc); }

        /// <summary>Seite „Weitere Docks“: die Felder mit den Werten von Dock 2 (index 0) oder Dock 3 (index 1) füllen.</summary>
        private void ShowExtra(int index)
        {
            if (index < 0 || index >= Settings.ExtraDocks || _extraEdit[index] == null) return;
            _extraLoading = true;
            try
            {
                DockPlace p = _extraEdit[index];
                _extraShown = index;
                if (_dockPick.SelectedIndex != index) _dockPick.SelectedIndex = index;
                _xEnabled.Checked = p.Enabled;
                _xMonitor.SelectedIndex = p.Monitor >= 0 && p.Monitor < Screen.AllScreens.Length ? p.Monitor + 1 : 0;
                _xEdge.SelectedIndex = (int)p.Edge;
                _xDist.Value = p.EdgeDistance;
                _xOffset.Value = p.CenterPercent;
                _xIcon.Value = p.IconSize;
                _xZoom.Value = Math.Max(p.IconSize, p.ZoomSize);
            }
            finally { _extraLoading = false; }
            UpdateExtraEnabled();
        }

        /// <summary>Die Felder der Seite „Weitere Docks“ in das gerade gezeigte Dock zurückschreiben.</summary>
        private void StoreExtra()
        {
            if (_extraLoading || _extraShown < 0 || _extraEdit[_extraShown] == null) return;
            DockPlace p = _extraEdit[_extraShown];
            p.Enabled = _xEnabled.Checked;
            p.Monitor = _xMonitor.SelectedIndex - 1;
            p.Edge = (DockEdge)Math.Max(0, _xEdge.SelectedIndex);
            p.EdgeDistance = _xDist.Value;
            p.CenterPercent = _xOffset.Value;
            p.IconSize = _xIcon.Value;
            p.ZoomSize = Math.Max(_xIcon.Value, _xZoom.Value);
        }

        /// <summary>
        /// Das gerade gezeigte weitere Dock auf einen Rand legen, an dem auf seinem Bildschirm noch kein anderes
        /// eingeschaltetes Dock sitzt (zuerst gegenüber von Dock 1).
        /// </summary>
        private void FreeEdgeForExtra()
        {
            int monitor = _xMonitor.SelectedIndex;
            List<int> taken = new List<int>();
            if (_monitor.SelectedIndex == monitor) taken.Add(Math.Max(0, _edge.SelectedIndex));
            for (int i = 0; i < Settings.ExtraDocks; i++)
            {
                DockPlace p = _extraEdit[i];
                if (i == _extraShown || p == null || !p.Enabled || p.Monitor + 1 != monitor) continue;
                taken.Add((int)p.Edge);
            }
            if (!taken.Contains(Math.Max(0, _xEdge.SelectedIndex))) return;
            int main = Math.Max(0, _edge.SelectedIndex);
            foreach (int edge in new[] { main ^ 1, 2, 3, 0, 1 }) // gegenüber, dann links, rechts, oben, unten
            {
                if (taken.Contains(edge)) continue;
                _xEdge.SelectedIndex = edge;
                return;
            }
        }

        private void UpdateExtraEnabled()
        {
            bool on = _xEnabled.Checked;
            _xMonitor.Enabled = _xEdge.Enabled = _xDist.Enabled = _xOffset.Enabled = _xIcon.Enabled = _xZoom.Enabled = on;
        }

        /// <summary>Einträge für die Effekt-Vorschau (vom Tray gesetzt, nach dem Erzeugen des Fensters).</summary>
        public void SetPreviewItems(List<DockItem> items)
        {
            if (_effectPreview != null) _effectPreview.Setup(_edit, items, _sc);
        }

        /// <summary>
        /// Live-Vorschau: Sobald sich ein Feld ändert, zeigen das Beispiel-Dock und das echte Dock den neuen Stand.
        /// Gespeichert wird erst mit „Speichern“; Schließen oder Abbrechen stellt den gespeicherten Stand wieder her.
        /// </summary>
        private void LiveTick()
        {
            if (!Visible || IsDisposed || _baseline == null || _raise == null) return;
            RefreshIcons();
            string snap = Snapshot();
            if (snap == _liveSnap) return;
            _liveSnap = snap;
            if (_effectPreview != null) _effectPreview.Apply(_edit);
            if (Live == null) return;
            if (snap == _baseline) { Live(null); return; }
            Settings p = _edit.Clone();
            // das Tastenkürzel wird erst mit dem Speichern umgestellt (und dabei geprüft)
            p.HotkeyModifiers = _original.HotkeyModifiers;
            p.HotkeyKey = _original.HotkeyKey;
            KeepTrayValues(p);
            Live(p);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _liveTimer.Stop();
            _memoryTimer.Stop();
            _statusTimer.Stop();
            if (MarkIcons != null) MarkIcons(false, null);
            if (FinishIcons != null) FinishIcons(false);
            if (Live != null) Live(null); // nicht Gespeichertes verwerfen
            base.OnFormClosed(e);
        }

        private const int NavFull = 230, NavCompact = 68, ContentW = 580;

        private void ShowUpdateBar(bool show)
        {
            ReleaseInfo r = Updater.Available;
            show = show && r != null;
            if (show)
            {
                _bar.Text = L.F("Neue Version {0}", AppInfo.ShortVersion(r.Version));
                _bar.Detail = L.F("Installiert ist {0}", AppInfo.DisplayVersion);
                _bar.Invalidate();
            }
            if (show == _barShown) return;
            // Das Fenster wird um die Leiste größer bzw. wieder kleiner (maximiert: die Seiten werden kürzer);
            // gemerkt wird die Größe ohne Leiste
            int d = S(64) * (show ? 1 : -1);
            _barShown = show;
            _bar.Visible = show;
            MinimumSize = Size.Empty;
            if (WindowState == FormWindowState.Normal)
            {
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + d);
                if (IsHandleCreated)
                {
                    Rectangle work = Screen.FromControl(this).WorkingArea;
                    if (Bottom > work.Bottom) Top = Math.Max(work.Top, work.Bottom - Height);
                }
            }
            UpdateMinimumSize();
            LayoutContent();
        }

        // ------------------------------------------------------------------ Fenstergröße

        /// <summary>Standardgröße (Innenmaß) bei der aktuellen Navigation, ohne Hinweisleiste.</summary>
        private Size DefaultClient()
        {
            return new Size(_navSpace + S(28) + S(ContentW) + S(28), S(234) + _pageH);
        }

        /// <summary>Mindestgröße: Karten in der Ausgangsbreite, Seiten mindestens 432 hoch (sonst wird die Navigation eng).</summary>
        private void UpdateMinimumSize()
        {
            Size min = new Size(_navSpace + S(28) + S(ContentW) + S(28), S(234) + S(432) + (_barShown ? S(64) : 0)) + _nc;
            try
            {
                Rectangle work = Screen.FromPoint(IsHandleCreated ? Location : Cursor.Position).WorkingArea;
                min = new Size(Math.Min(min.Width, work.Width), Math.Min(min.Height, work.Height));
            }
            catch { }
            MinimumSize = min;
        }

        /// <summary>
        /// Inhalt an die Fenstergröße anpassen: Seiten füllen die Höhe (längere Seiten mit Bildlaufleiste), die Karten
        /// wachsen ohne Höchstbreite mit der Fensterbreite (Bedienelemente bleiben rechtsbündig; Regel vom 21.12.2026).
        /// </summary>
        private void LayoutContent()
        {
            if (_pages == null || _nav == null || _btnSave == null || WindowState == FormWindowState.Minimized) return;
            int barH = _barShown ? S(64) : 0;
            int top = S(88) + barH;
            int pageH = Math.Max(S(120), ClientSize.Height - S(234) - barH);
            int avail = ClientSize.Width - _navSpace - 2 * S(28);
            int colW = Math.Max(S(ContentW), avail);
            int x = _navSpace + S(28);
            int margin = Math.Max(S(24), SystemInformation.VerticalScrollBarWidth + S(4));
            SuspendLayout();
            foreach (PageHost page in _pages)
            {
                page.SuspendLayout();
                page.Bounds = new Rectangle(x, top, colW + margin, pageH);
                foreach (Control c in page.Controls)
                    if (c is Card) c.Width = colW;
                if (_effectsCard != null && _effectsCard.Parent == page) _effectsCard.Height = pageH;
                page.ResumeLayout();
            }
            int by = top + pageH + S(24);
            int right = x + colW;
            // beide Fußknöpfe gleich groß: 120 × 36, bei längerem Text beide breiter
            int bw = Math.Max(ModernButton.PreferredWidth(_btnSave.Text, _btnSave.Glyph, ButtonKind.Footer, _sc),
                              ModernButton.PreferredWidth(_btnCancel.Text, null, ButtonKind.Footer, _sc));
            _btnSave.Bounds = new Rectangle(right - bw, by, bw, S(36));
            _btnCancel.Bounds = new Rectangle(_btnSave.Left - S(10) - bw, by, bw, S(36));
            _error.Bounds = new Rectangle(x, by, Math.Max(S(40), _btnCancel.Left - S(12) - x), S(36));
            _bar.Bounds = new Rectangle(S(24), S(84), ClientSize.Width - S(48), S(52));
            bool open = _original.NavPinned || _navOpen;
            _nav.SetBounds(0, top, open ? S(NavFull) : S(NavCompact), ClientSize.Height - S(64) - top);
            ResumeLayout();
        }

        /// <summary>
        /// Gemerkte Größe anwenden (vor dem Anzeigen): mittig auf dem Bildschirm vom letzten Schließen, sonst auf dem
        /// Bildschirm mit dem Mauszeiger; mit „Fensterposition merken“ an der gemerkten Stelle. Immer auf den
        /// Arbeitsbereich und die Mindestgröße begrenzt. Der Screenshot-Modus nimmt die Standardgröße.
        /// </summary>
        private void ApplyMemory()
        {
            if (Demo.Active) return;
            _memory = WindowMemory.Load();
            if (_rememberPos != null) _rememberPos.Checked = _memory.RememberPosition;
            Screen target = null;
            foreach (Screen s in Screen.AllScreens)
                if (_memory.Screen.Length > 0 && string.Equals(s.DeviceName, _memory.Screen, StringComparison.OrdinalIgnoreCase)) target = s;
            if (target == null) target = Screen.FromPoint(Cursor.Position);
            Rectangle work = target.WorkingArea;
            Size client = _memory.Width > 0 && _memory.Height > 0 ? new Size(S(_memory.Width), S(_memory.Height)) : DefaultClient();
            client.Height += _barShown ? S(64) : 0;
            int w = Math.Min(Math.Max(client.Width + _nc.Width, MinimumSize.Width), work.Width);
            int h = Math.Min(Math.Max(client.Height + _nc.Height, MinimumSize.Height), work.Height);
            Point loc = new Point(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2);
            if (_memory.RememberPosition && _memory.HasPosition)
            {
                Rectangle wanted = new Rectangle(_memory.X, _memory.Y, w, h);
                foreach (Screen s in Screen.AllScreens)
                {
                    Rectangle a = s.WorkingArea;
                    if (!a.IntersectsWith(wanted)) continue;
                    loc = new Point(Math.Max(a.Left, Math.Min(_memory.X, a.Right - w)), Math.Max(a.Top, Math.Min(_memory.Y, a.Bottom - h)));
                    break;
                }
            }
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(loc, new Size(w, h));
            if (_memory.Maximized) WindowState = FormWindowState.Maximized;
            _lastMaximized = _memory.Maximized;
        }

        /// <summary>Größe (ohne Skalierung und ohne Hinweisleiste), Maximiert und Bildschirm in Fenster.ini schreiben.</summary>
        private void SaveMemory()
        {
            if (_memory == null || !_memoryReady || !IsHandleCreated) return;
            try
            {
                bool normal = WindowState == FormWindowState.Normal;
                Rectangle r = normal ? Bounds : RestoreBounds;
                int barH = _barShown ? S(64) : 0;
                _memory.Width = (int)Math.Round((r.Width - _nc.Width) / _sc);
                _memory.Height = (int)Math.Round((r.Height - _nc.Height - barH) / _sc);
                _memory.Maximized = WindowState == FormWindowState.Maximized || (WindowState == FormWindowState.Minimized && _lastMaximized);
                _memory.Screen = (normal ? Screen.FromRectangle(r) : Screen.FromControl(this)).DeviceName;
                if (_memory.RememberPosition)
                {
                    _memory.X = r.X;
                    _memory.Y = r.Y;
                    _memory.HasPosition = true;
                }
                _memory.Save();
            }
            catch { }
        }

        /// <summary>Karte „Fenster“: wieder Standardgröße, mittig auf dem aktuellen Bildschirm (sofort gespeichert).</summary>
        private void RestoreDefaultSize()
        {
            WindowState = FormWindowState.Normal;
            Rectangle work = Screen.FromControl(this).WorkingArea;
            Size client = DefaultClient();
            client.Height += _barShown ? S(64) : 0;
            int w = Math.Min(client.Width + _nc.Width, work.Width);
            int h = Math.Min(client.Height + _nc.Height, work.Height);
            Bounds = new Rectangle(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h);
            SaveMemory();
        }

        /// <summary>Karte „Fenster“: Schalter „Fensterposition merken“ (sofort gespeichert, keine ungespeicherte Änderung).</summary>
        private void SetRememberPosition(bool on)
        {
            if (_memory == null || _memory.RememberPosition == on) return;
            _memory.RememberPosition = on;
            if (!on) _memory.HasPosition = false;
            SaveMemory();
        }

        private void RestartMemoryTimer()
        {
            if (!_memoryReady) return;
            _memoryTimer.Stop();
            _memoryTimer.Start();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized) _lastMaximized = WindowState == FormWindowState.Maximized;
            LayoutContent();
            RestartMemoryTimer();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            RestartMemoryTimer();
        }

        // ------------------------------------------------------------------ Werte

        private void LoadValues(bool includeAutostart)
        {
            int mon = _edit.Monitor >= 0 && _edit.Monitor < Screen.AllScreens.Length ? _edit.Monitor + 1 : 0;
            _monitor.SelectedIndex = mon;
            _edge.SelectedIndex = (int)_edit.Edge;
            _edgeDist.Value = _edit.EdgeDistance;
            _offset.Value = _edit.CenterPercent;
            _iconSize.Value = _edit.IconSize;
            _zoomSize.Value = _edit.ZoomSize;
            _zoomWidth.Value = _edit.ZoomWidth;
            for (int i = 0; i < Settings.ExtraDocks; i++) _extraEdit[i] = _edit.Extra[i].Clone();
            _extraShown = -1;
            ShowExtra(Math.Max(0, _dockPick.SelectedIndex));
            _zoomMode.SelectedIndex = Math.Max(0, Array.IndexOf(ZoomModes, _edit.ZoomMode));
            _highlight.SelectedIndex = Math.Max(0, Array.IndexOf(HighlightModes, _edit.Highlight));
            _strength.Value = _edit.EffectStrength;
            _reflection.Checked = _edit.Reflection;
            _uniform.Checked = _edit.UniformIcons;
            _preview.Checked = _edit.Preview;
            _unpinned.Checked = _edit.ShowUnpinned;
            _keepWidth.Checked = _edit.KeepWidth;
            _keepMode.SelectedIndex = _edit.KeepMode;
            _minShrink.Value = _edit.MinShrink;
            _reserve.Value = _edit.Reserve;
            _edgeGrow.Checked = _edit.EdgeGrow;
            _shelfVisible.Checked = _edit.ShelfVisible;
            _shelfOpacity.Value = _edit.ShelfOpacity;
            _shelfRadius.Value = _edit.ShelfRadius;
            _shelfRadiusBottom.Value = _edit.ShelfRadiusBottom;
            _spacing.Value = _edit.Spacing;
            _labelSize.Value = _edit.LabelSize;
            _labelBold.Checked = _edit.LabelBold;
            _labelCustom = _edit.LabelCustomColor == 0 ? Color.Empty : Color.FromArgb(_edit.LabelCustomColor);
            _labelColor.SelectedIndex = _edit.LabelColorMode;
            _labelShadow.Value = _edit.LabelShadow;
            int fontIndex = string.IsNullOrEmpty(_edit.LabelFont) ? -1 : _fontNames.FindIndex(n => string.Equals(n, _edit.LabelFont, StringComparison.OrdinalIgnoreCase));
            _labelFont.SelectedIndex = fontIndex + 1; // nicht installiert: Windows-Standard
            _labelShadowSize.Value = _edit.LabelShadowSize;
            _labelShadowValue.Text = _labelShadow.Value * 10 + " %";
            UpdateSwatch();
            _labels.Checked = _edit.Labels;
            _running.Checked = _edit.ShowRunning;
            _autoHide.Checked = _edit.AutoHide;
            _showDelay.Value = (int)Math.Round(_edit.ShowDelay / 50.0);
            _hideDelay.Value = (int)Math.Round(_edit.HideDelay / 50.0);
            _showValue.Text = _showDelay.Value * 50 + " ms";
            _hideValue.Text = _hideDelay.Value * 50 + " ms";
            _onTop.Checked = _edit.AlwaysOnTop;
            _raise.Checked = _edit.RaiseOnHover;
            UpdateEnabled();
            _fullscreen.Checked = _edit.HideOnFullscreen;
            _activate.Checked = _edit.ActivateRunning;
            _locked.Checked = _edit.Locked;
            _autoHideLoaded = _autoHide.Checked;
            _lockedLoaded = _locked.Checked;
            _updateCheck.Checked = _edit.UpdateCheck;
            bool turnedOn = _autoInstallTurnedOn; // Laden zählt nicht als Einschalten durch den Benutzer
            _autoInstall.Checked = !Demo.Active && _edit.AutoInstall;
            _autoInstallTurnedOn = turnedOn;
            SyncAutoInstall();
            _anim.SelectedIndex = _edit.Animate ? 1 + Math.Max(0, Math.Min(2, _edit.AnimSpeed)) : 0;
            _language.SelectedIndex = LanguageIndex(_edit.Language);
            _menuFont.Value = _edit.MenuFontSize;
            _menuIcon.Value = _edit.MenuIconSize;
            _menuRows.SelectedIndex = Math.Max(0, Math.Min(2, _edit.MenuRowSpacing));
            _menuWidth.Value = _edit.MenuMaxWidth;
            _menuItems.Value = _edit.MenuMaxItems;
            _menuExt.Checked = _edit.MenuExtensions;
            _menuHidden.Checked = _edit.MenuHidden;
            _menuOpenTop.Checked = _edit.MenuOpenEntry;
            _menuDelay.Value = _edit.MenuSubDelay;
            _hotkey.SetHotkey(_edit.HotkeyModifiers, _edit.HotkeyKey);
            if (includeAutostart)
            {
                _autostart.Checked = !Demo.Active && Autostart.IsEnabled;
                _autostartLoaded = _autostart.Checked;
            }
        }

        /// <summary>Abhängige Regler: Verzögerungen nur bei automatischem Ausblenden bzw. „Maus holt Dock nach vorne“.</summary>
        /// <summary>Aktuelle Seite (für das Neuöffnen nach einem Sprachwechsel).</summary>
        internal int CurrentPage { get { return Math.Max(0, _nav.SelectedIndex); } }

        /// <summary>Seite wählen (nach einem Sprachwechsel).</summary>
        internal void SelectPage(int index)
        {
            if (index >= 0 && index < _pages.Length) _nav.SelectedIndex = index;
        }

        /// <summary>Schließen ohne Rückfrage (nach dem Speichern, für den Sprachwechsel).</summary>
        internal void CloseWithoutAsking()
        {
            _discard = true;
            Close();
        }

        private void ShowPage(int index)
        {
            for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = i == index;
        }

        /// <summary>Ausgeklappte (nicht angepinnte) Navigation nach einer Auswahl wieder einklappen.</summary>
        private void CloseNav()
        {
            if (!_original.NavPinned && _navOpen) { _navOpen = false; ApplyNav(); }
        }

        /// <summary>Anpinnen bzw. lösen; der Zustand wird sofort gespeichert (nicht erst mit „Speichern“).</summary>
        private void SetNavPinned(bool pinned)
        {
            _original.NavPinned = pinned;
            _edit.NavPinned = pinned;
            try { _original.Save(); } catch { }
            _navOpen = false;
            ApplyNav();
        }

        /// <summary>
        /// Breite der Navigation: angepinnt 230 und schiebt den Inhalt (das Fenster wird breiter), sonst 68 (nur Symbole);
        /// ausgeklappt, aber nicht angepinnt, liegt sie mit 230 über dem Inhalt.
        /// </summary>
        private void ApplyNav()
        {
            bool pinned = _original.NavPinned;
            bool open = pinned || _navOpen;
            int space = pinned ? S(NavFull) : S(NavCompact);
            if (space != _navSpace)
            {
                // angepinnt wird das Fenster um die Navigation breiter (maximiert: der Inhalt wird schmaler)
                int d = space - _navSpace;
                _navSpace = space;
                MinimumSize = Size.Empty;
                if (WindowState == FormWindowState.Normal)
                {
                    ClientSize = new Size(ClientSize.Width + d, ClientSize.Height);
                    if (IsHandleCreated)
                    {
                        Rectangle work = Screen.FromControl(this).WorkingArea;
                        if (Right > work.Right) Left = Math.Max(work.Left, work.Right - Width);
                    }
                }
                UpdateMinimumSize();
            }
            LayoutContent(); // auch Breite der Navigation (ausgeklappt bzw. eingeklappt)
            _nav.Pinned = pinned;
            _nav.Overlay = open && !pinned;
            _nav.BringToFront();
        }

        /// <summary>Eigene Schriftfarbe mit dem Windows-Farbdialog wählen.</summary>
        private void PickLabelColor()
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = _labelCustom == Color.Empty ? Color.White : _labelCustom;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _labelCustom = Color.FromArgb(255, dlg.Color);
                    _labelColor.SelectedIndex = 4;
                }
                else if (_labelCustom == Color.Empty) _labelColor.SelectedIndex = 0;
            }
            UpdateSwatch();
        }

        private void UpdateSwatch()
        {
            _labelSwatch.Color = Settings.LabelColorFor(_labelColor.SelectedIndex, _labelCustom.ToArgb(), Theme.IsDark, Theme.SystemAccent);
            _labelSwatch.Invalidate();
        }

        private void UpdateEnabled()
        {
            bool lab = _labels.Checked;
            _labelFont.Enabled = _labelSize.Enabled = _labelBold.Enabled = _labelColor.Enabled = _labelSwatch.Enabled = _labelShadow.Enabled = lab;
            _labelShadowSize.Enabled = lab && _labelShadow.Value > 0;
            // Größe unter der Maus und Nachbarn gelten nur für die Zoom-Effekte Automatisch, Blase und Lupe
            int zm = ZoomModes[Math.Max(0, _zoomMode.SelectedIndex)];
            bool zoom = zm <= 2 || zm == 5; // nur Effekte mit Vergrößerung
            _strength.Enabled = _highlight.SelectedIndex > 0 || zm == 10;
            _zoomSize.Enabled = zoom;
            _zoomWidth.Enabled = zoom;
            bool bubble = zm == 0 || zm == 1 || zm == 5; // Blase (auch Automatisch, wenn es Blase wählt)
            _keepWidth.Enabled = bubble;
            _keepMode.Enabled = _minShrink.Enabled = _reserve.Enabled = _edgeGrow.Enabled = bubble && _keepWidth.Checked;
            _shelfOpacity.Enabled = _shelfRadius.Enabled = _shelfRadiusBottom.Enabled = _shelfVisible.Checked;
            _raise.Enabled = !_onTop.Checked;
            _showDelay.Enabled = _autoHide.Checked || (!_onTop.Checked && _raise.Checked);
            _hideDelay.Enabled = _autoHide.Checked;
        }

        private void ReadValues()
        {
            _edit.Monitor = _monitor.SelectedIndex - 1;
            _edit.Edge = (DockEdge)Math.Max(0, _edge.SelectedIndex);
            _edit.EdgeDistance = _edgeDist.Value;
            _edit.CenterPercent = _offset.Value;
            _edit.AlwaysOnTop = _onTop.Checked;
            _edit.RaiseOnHover = _raise.Checked;
            _edit.IconSize = _iconSize.Value;
            _edit.ZoomSize = Math.Max(_iconSize.Value, _zoomSize.Value);
            _edit.ZoomWidth = _zoomWidth.Value;
            StoreExtra();
            for (int i = 0; i < Settings.ExtraDocks; i++) _edit.Extra[i] = _extraEdit[i].Clone();
            _edit.ZoomMode = ZoomModes[Math.Max(0, _zoomMode.SelectedIndex)];
            _edit.Highlight = HighlightModes[Math.Max(0, _highlight.SelectedIndex)];
            _edit.EffectStrength = _strength.Value;
            _edit.Reflection = _reflection.Checked;
            _edit.UniformIcons = _uniform.Checked;
            _edit.Preview = _preview.Checked;
            _edit.ShowUnpinned = _unpinned.Checked;
            _edit.KeepWidth = _keepWidth.Checked;
            _edit.KeepMode = Math.Max(0, _keepMode.SelectedIndex);
            _edit.MinShrink = _minShrink.Value;
            _edit.Reserve = _reserve.Value;
            _edit.EdgeGrow = _edgeGrow.Checked;
            _edit.ShelfVisible = _shelfVisible.Checked;
            _edit.ShelfOpacity = _shelfOpacity.Value;
            _edit.ShelfRadius = _shelfRadius.Value;
            _edit.ShelfRadiusBottom = _shelfRadiusBottom.Value;
            _edit.Spacing = _spacing.Value;
            _edit.LabelSize = _labelSize.Value;
            _edit.LabelBold = _labelBold.Checked;
            _edit.LabelColorMode = Math.Max(0, _labelColor.SelectedIndex);
            _edit.LabelCustomColor = _labelCustom == Color.Empty ? 0 : _labelCustom.ToArgb();
            _edit.LabelShadow = _labelShadow.Value;
            _edit.LabelFont = _labelFont.SelectedIndex > 0 ? _fontNames[_labelFont.SelectedIndex - 1] : "";
            _edit.LabelShadowSize = _labelShadowSize.Value;
            _edit.Labels = _labels.Checked;
            _edit.ShowRunning = _running.Checked;
            _edit.AutoHide = _autoHide.Checked;
            _edit.ShowDelay = _showDelay.Value * 50;
            _edit.HideDelay = _hideDelay.Value * 50;
            _edit.HideOnFullscreen = _fullscreen.Checked;
            _edit.ActivateRunning = _activate.Checked;
            _edit.Locked = _locked.Checked;
            _edit.Animate = _anim.SelectedIndex > 0;
            _edit.UpdateCheck = _updateCheck.Checked;
            _edit.AutoInstall = _autoInstall.Checked;
            _edit.Language = LanguageSetting(_language.SelectedIndex);
            if (_anim.SelectedIndex > 0) _edit.AnimSpeed = _anim.SelectedIndex - 1;
            _edit.MenuFontSize = _menuFont.Value;
            _edit.MenuIconSize = _menuIcon.Value;
            _edit.MenuRowSpacing = Math.Max(0, _menuRows.SelectedIndex);
            _edit.MenuMaxWidth = _menuWidth.Value;
            _edit.MenuMaxItems = _menuItems.Value;
            _edit.MenuExtensions = _menuExt.Checked;
            _edit.MenuHidden = _menuHidden.Checked;
            _edit.MenuOpenEntry = _menuOpenTop.Checked;
            _edit.MenuSubDelay = _menuDelay.Value;
            _edit.HotkeyModifiers = _hotkey.Modifiers;
            _edit.HotkeyKey = _hotkey.Key;
        }

        /// <summary>
        /// „Automatisch ausblenden“ und „Einträge sperren“ stellt auch das Tray-Menü sofort um. Ein späteres „Speichern“
        /// übernimmt sie deshalb nur, wenn sie auf der Seite selbst umgeschaltet wurden (globale Vorgabe).
        /// </summary>
        private void KeepTrayValues(Settings s)
        {
            if (_autoHide.Checked == _autoHideLoaded) s.AutoHide = _original.AutoHide;
            if (_locked.Checked == _lockedLoaded) s.Locked = _original.Locked;
        }

        /// <summary>„Automatisch aktualisieren“ nur bedienbar, wenn „Automatisch prüfen“ an ist.</summary>
        private void SyncAutoInstall()
        {
            if (_autoInstall == null) return;
            _autoInstall.Enabled = _updateCheck.Checked && !Demo.Active;
            if (_autoInstallLabel != null) _autoInstallLabel.ForeColor = _autoInstall.Enabled ? Theme.Current.Text : Theme.Current.SubText;
        }

        /// <summary>
        /// Meldung in der Statuszeile links neben den Knöpfen („Design › Info- und Statuszeilen“): Erfolgsmeldungen
        /// verschwinden nach 5 s, danach steht wieder die Meldung davor (oder nichts); kommt vorher eine neue Meldung,
        /// bleibt diese. Hinweise, Warnungen und Fehler bleiben stehen.
        /// </summary>
        private void ShowStatus(string text, StatusKind kind)
        {
            _statusTimer.Stop();
            _error.SetMessage(text, kind);
            _tip.SetToolTip(_error, string.IsNullOrEmpty(text) ? null : text); // ganzer Text, falls gekürzt
            if (kind != StatusKind.Success)
            {
                _plainText = text ?? "";
                _plainKind = kind;
                return;
            }
            _statusTimer.Start();
        }

        private void StatusTimerTick()
        {
            _statusTimer.Stop();
            if (IsDisposed || _error.Kind != StatusKind.Success) return;
            _error.SetMessage(_plainText, _plainKind);
            _tip.SetToolTip(_error, _plainText.Length == 0 ? null : _plainText);
        }

        private static Color StatusColor(bool ok, bool dark)
        {
            if (ok) return dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);
            return dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
        }

        private void Save()
        {
            ShowStatus("", StatusKind.Info);
            // erst prüfen, dann speichern – bei einem Fehler bleibt das Fenster offen
            if (_hotkey.Key > 0 && TestHotkey != null && !TestHotkey(_hotkey.Modifiers, _hotkey.Key))
            {
                ShowStatus(L.T("Das Tastenkürzel nutzt schon ein anderes Programm."), StatusKind.Error);
                return;
            }
            ReadValues();
            _edit.FirstRun = _original.FirstRun;
            _edit.LastUpdateCheck = _original.LastUpdateCheck;
            _edit.UpdateDeclined = _original.UpdateDeclined;
            _edit.KeepOldTask = _original.KeepOldTask;
            _edit.KeepFolders = _original.KeepFolders;
            _edit.Profile = _original.Profile;         // wird im Tray-Menü umgeschaltet
            KeepTrayValues(_edit);
            if (Demo.Active) _edit.AutoInstall = _original.AutoInstall;
            bool turnedOn = _edit.AutoInstall && _autoInstallTurnedOn;
            // bewusst wieder eingeschaltet: eine abgelehnte Version darf wieder von selbst installiert werden
            if (turnedOn) _edit.UpdateDeclined = "";
            bool autoInstallOn = _edit.UpdateCheck && _edit.AutoInstall && (turnedOn || !(_original.UpdateCheck && _original.AutoInstall));
            // „Mit Windows starten“ nur übernehmen, wenn es auf der Seite umgeschaltet wurde (das Tray-Menü stellt es sofort um)
            bool autoChanged = _autostart.Checked != _autostartLoaded;
            bool autoWanted = _autostart.Checked;
            // erst schreiben: Bei einem Fehler bleibt alles beim Alten und das Fenster offen
            try { _edit.SaveOrThrow(); }
            catch (Exception ex)
            {
                Log.Write("Einstellungen speichern", ex);
                ShowStatus(L.F("Nicht gespeichert: {0}", ex.Message), StatusKind.Error);
                return;
            }
            if (FinishIcons != null) FinishIcons(true);
            _original.CopyFrom(_edit);
            _autoInstallTurnedOn = false;
            // gespeichert: Das Dock nimmt wieder die gespeicherten Einstellungen (gleicher Stand wie die Vorschau)
            _liveSnap = null;
            if (Live != null) Live(null);
            if (autoInstallOn && AboutDialog.AutoInstallChanged != null) AboutDialog.AutoInstallChanged(); // gleich versuchen, wenn eine neue Version bekannt ist
            if (autoChanged && autoWanted != Autostart.IsEnabled && !Autostart.Set(autoWanted))
            {
                if (Saved != null) Saved(this, EventArgs.Empty);
                ShowStatus(L.T("Der Autostart konnte nicht geändert werden."), StatusKind.Error);
                return;
            }
            // Seite auf den gespeicherten Stand bringen (auch Schalter, die inzwischen im Tray-Menü umgestellt wurden)
            if (!Demo.Active) _autostart.Checked = Autostart.IsEnabled;
            _autostartLoaded = _autostart.Checked;
            _autoHide.Checked = _original.AutoHide;
            _locked.Checked = _original.Locked;
            _autoHideLoaded = _autoHide.Checked;
            _lockedLoaded = _locked.Checked;
            _baseline = Snapshot();
            if (Saved != null) Saved(this, EventArgs.Empty);
            // Fenster bleibt offen (wie Monitor Dimmer), kurze Bestätigung in Grün
            ShowStatus(L.T("Einstellungen gespeichert."), StatusKind.Success);
        }
    }
}
