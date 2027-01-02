// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2027 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Ergebnis der Prüfung von Verknüpfungen: fehlende Symbole mit Dateinamen, Reste im alten Ordner

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DockPilot
{
    /// <summary>
    /// Verknüpfungen prüfen (ab 1.116): nach der Übernahme der Ordner, wenn etwas offen bleibt, und über Einstellungen ›
    /// Allgemein. Fehlende Symbole stehen mit ihrem Dateinamen in der Liste, dahinter alle Verknüpfungen, die es brauchen. Nach
    /// dem Ablegen der Bilder in „Symbole“ trägt „Erneut prüfen“ sie ein.
    /// </summary>
    internal sealed class LinkDialog : Form
    {
        private readonly float _sc;
        private readonly Palette _p;
        private readonly Font _small, _badge;
        private readonly Label _head, _hint;
        private readonly ListBox _list;
        private readonly ModernButton _again;
        private readonly ToolTip _tip = new ModernToolTip();
        private bool _running;
        private int _tipRow = -1;

        private sealed class Row
        {
            public string Title, Detail = "", Badge, Tip;
        }

        private int S(float v) { return (int)Math.Round(v * _sc); }

        /// <param name="fix">Ergebnis der Übernahme; null = jetzt prüfen</param>
        private LinkDialog(LinkFix fix)
        {
            _p = Theme.Current; // vor CreateGraphics (wie BackupDialog)
            using (Graphics g = CreateGraphics()) _sc = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            Text = L.T("Verknüpfungen prüfen");
            FormBorderStyle = FormBorderStyle.Sizable;
            SizeGripStyle = SizeGripStyle.Hide;
            MaximizeBox = true;  // Dialog mit Liste: veränderbar, öffnet immer in der Standardgröße
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = Theme.UiFont(13.5f * _sc, FontStyle.Regular);
            _small = Theme.UiFont(12f * _sc, FontStyle.Regular);
            _badge = Theme.UiFont(11.5f * _sc, FontStyle.Regular);
            BackColor = _p.Back;
            ForeColor = _p.Text;
            try { Icon = TrayContext.LoadIcon(32); } catch { }

            int w = S(600), x = S(24), inner = w - 2 * x, y = S(20);
            _head = MakeLabel(Font, _p.Text);
            _head.Bounds = new Rectangle(x, y, inner, S(44));
            y += S(54);

            ListCard card = new ListCard(_p, _sc);
            _list = card.List;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = Math.Min(255, S(44));
            _list.SelectionMode = SelectionMode.None;
            card.Bounds = new Rectangle(x, y, inner, card.HeightFor(7));
            _list.DrawItem += DrawRow;
            _list.HandleCreated += delegate { if (_p.Dark) try { SetWindowTheme(_list.Handle, "DarkMode_Explorer", null); } catch { } };
            _list.Resize += delegate { _list.Invalidate(); };
            _list.MouseMove += delegate (object sender, MouseEventArgs e) { ShowTip(_list.IndexFromPoint(e.Location)); };
            _list.MouseLeave += delegate { ShowTip(-1); };
            Controls.Add(card);
            y += card.Height + S(12);

            _hint = MakeLabel(_small, _p.SubText);
            _hint.Bounds = new Rectangle(x, y, inner, S(54));
            y += S(54) + S(12);

            ModernButton close = new ModernButton();
            close.Text = L.T("Schließen");
            close.Primary = true;
            _again = new ModernButton();
            _again.Text = L.T("Erneut prüfen");
            _again.Glyph = "\uE72C"; // Aktualisieren
            ModernButton folder = new ModernButton();
            folder.Text = L.T("Ordner „Symbole“");
            folder.Glyph = "\uE838"; // Ordner öffnen
            int bw = Math.Max(ModernButton.PreferredWidth(_again.Text, _again.Glyph, ButtonKind.Footer, _sc),
                              ModernButton.PreferredWidth(close.Text, null, ButtonKind.Footer, _sc));
            close.Bounds = new Rectangle(x + inner - bw, y, bw, S(36));
            _again.Bounds = new Rectangle(close.Left - S(10) - bw, y, bw, S(36));
            folder.Bounds = new Rectangle(x, y, ModernButton.PreferredWidth(folder.Text, folder.Glyph, ButtonKind.Footer, _sc), S(36));
            close.Click += delegate { Close(); };
            _again.Click += delegate { Check(); };
            folder.Click += delegate
            {
                try { SafeFile.CreateFolder(Settings.IconDirectory); } catch { }
                Shell.Open(Settings.IconDirectory, "", "");
            };
            Controls.Add(folder);
            Controls.Add(_again);
            Controls.Add(close);
            ActiveControl = close;
            ClientSize = new Size(w, y + S(36) + S(22));
            KeyPreview = true;

            _head.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            card.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            folder.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _again.Anchor = close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;

            if (fix != null) ShowResult(fix, L.T("Die Ordner sind übernommen und die Einträge im Dock umgestellt.") + " " + FixedText(fix));
            else Shown += delegate { Check(); };
        }

        private Label MakeLabel(Font font, Color color)
        {
            Label l = new Label { Font = font, ForeColor = color, BackColor = _p.Back, UseMnemonic = false, AutoSize = false };
            Controls.Add(l);
            return l;
        }

        private static string FixedText(LinkFix fix)
        {
            return fix.Fixed == 0 ? "" : fix.Fixed == 1 ? L.T("1 Verknüpfung ist angepasst.") : L.F("{0} Verknüpfungen sind angepasst.", fix.Fixed);
        }

        /// <summary>Im Hintergrund prüfen und anpassen; das Fenster bleibt bedienbar.</summary>
        private void Check()
        {
            if (_running) return;
            if (Shell.MustDropRights)
            {
                _head.Text = L.T("Dock Pilot läuft gerade mit Administratorrechten. Bitte Dock Pilot normal starten und dann prüfen.");
                return;
            }
            if (!Work.Enter()) return; // ein Update wartet auf das Beenden
            _running = true;
            _again.Enabled = false;
            _head.Text = L.T("Die Verknüpfungen werden geprüft …");
            Thread t = new Thread(delegate ()
            {
                LinkFix fix = null;
                string error = null;
                try { fix = LinkFolders.Check(); }
                catch (Exception ex) { error = ex.Message; DockPilot.Log.Write("Verknüpfungen prüfen", ex); }
                finally { Work.Exit(); }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _running = false;
                        _again.Enabled = true;
                        if (error != null) { _head.Text = L.F("Die Prüfung wurde abgebrochen: {0}", error); return; }
                        MenuBuilder.ForgetIcons();
                        Log(fix);
                        ShowResult(fix, (fix.Checked == 1 ? L.T("1 Verknüpfung geprüft.") : L.F("{0} Verknüpfungen geprüft.", fix.Checked)) + " " + FixedText(fix));
                    });
                }
                catch { } // Fenster inzwischen geschlossen
            });
            t.SetApartmentState(ApartmentState.STA); // Verknüpfungen lesen und ändern (LinkFix)
            t.IsBackground = true;
            t.Start();
        }

        private void ShowResult(LinkFix fix, string head)
        {
            ShowTip(-1);
            bool missing = false, old = false;
            List<Row> rows = new List<Row>();
            // fehlende Symbole zusammenfassen: ein Bild, dahinter alle Verknüpfungen, die es brauchen
            SortedDictionary<string, List<string>> icons = new SortedDictionary<string, List<string>>(StringComparer.CurrentCultureIgnoreCase);
            foreach (LinkIssue i in fix.Left)
            {
                if (i.Trouble != LinkTrouble.MissingIcon) continue;
                missing = true;
                List<string> names;
                if (!icons.TryGetValue(i.Detail, out names)) icons[i.Detail] = names = new List<string>();
                if (!names.Contains(i.Name)) names.Add(i.Name);
            }
            foreach (KeyValuePair<string, List<string>> i in icons)
                rows.Add(new Row { Title = i.Key, Detail = L.F("Symbol für: {0}", string.Join(", ", i.Value.ToArray())), Badge = L.T("Bild fehlt"), Tip = string.Join("\n", i.Value.ToArray()) });
            foreach (LinkIssue i in fix.Left)
            {
                if (i.Trouble == LinkTrouble.MissingIcon) continue;
                old |= i.Trouble == LinkTrouble.OldPath;
                rows.Add(new Row { Title = i.Name, Detail = i.Detail, Tip = i.Detail, Badge = i.Trouble == LinkTrouble.OldPath ? L.T("Alter Ordner") : L.T("Nicht lesbar") });
            }
            if (rows.Count == 0) rows.Add(new Row { Title = L.T("Alles in Ordnung, es fehlt kein Symbol.") });
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (Row r in rows) _list.Items.Add(r);
            _list.EndUpdate();
            _head.Text = head.Trim();
            string hint = "";
            if (missing) hint = L.T("Bilder mit genau diesen Namen in den Ordner „Symbole“ kopieren, dann „Erneut prüfen“. Die Verknüpfungen funktionieren auch ohne Bild.");
            if (old) hint += (hint.Length > 0 ? " " : "") + L.T("„Alter Ordner“: Die Verknüpfung zeigt noch dorthin, bitte von Hand ändern.");
            _hint.Text = hint;
        }

        /// <summary>Offene Punkte ins Protokoll.</summary>
        public static void Log(LinkFix fix)
        {
            if (fix.Left.Count == 0) return;
            List<string> parts = new List<string>();
            foreach (LinkIssue i in fix.Left)
                parts.Add(i.Name + " (" + (i.Trouble == LinkTrouble.MissingIcon ? "Bild fehlt: " : i.Trouble == LinkTrouble.OldPath ? "alter Ordner: " : "nicht lesbar: ") + i.Detail + ")");
            DockPilot.Log.Write("Verknüpfungen prüfen", string.Join(", ", parts.ToArray()));
        }

        private void ShowTip(int index)
        {
            if (index == _tipRow) return;
            _tipRow = index;
            Row r = index >= 0 && index < _list.Items.Count ? (Row)_list.Items[index] : null;
            _tip.SetToolTip(_list, r == null ? null : r.Tip);
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Row r = (Row)_list.Items[e.Index];
            Graphics g = e.Graphics;
            using (SolidBrush back = new SolidBrush(_p.Card)) g.FillRectangle(back, e.Bounds);
            if (e.Index > 0)
                using (Pen line = new Pen(_p.CardBorder)) g.DrawLine(line, e.Bounds.Left + S(12), e.Bounds.Top, e.Bounds.Right - S(12), e.Bounds.Top);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int left = e.Bounds.Left + S(14), right = e.Bounds.Right - S(14);
            if (!string.IsNullOrEmpty(r.Badge))
            {
                Color orange = _p.Dark ? Color.FromArgb(255, 185, 90) : Color.FromArgb(180, 90, 0);
                Size sz = TextRenderer.MeasureText(g, r.Badge, _badge, new Size(int.MaxValue, int.MaxValue), flags);
                Rectangle box = new Rectangle(right - sz.Width - S(18), e.Bounds.Top + (e.Bounds.Height - S(22)) / 2, sz.Width + S(18), S(22));
                using (SolidBrush fill = new SolidBrush(Theme.Blend(_p.Card, orange, 0.14f))) g.FillRectangle(fill, box);
                TextRenderer.DrawText(g, r.Badge, _badge, new Rectangle(box.X + S(8), box.Y + (box.Height - sz.Height) / 2, sz.Width + S(2), sz.Height), orange, flags);
                right = box.Left - S(8);
            }
            flags |= TextFormatFlags.EndEllipsis;
            int width = Math.Max(S(40), right - left);
            int h1 = TextRenderer.MeasureText(g, "Ag", Font, Size.Empty, flags).Height;
            int h2 = r.Detail.Length == 0 ? 0 : TextRenderer.MeasureText(g, "Ag", _small, Size.Empty, flags).Height + S(2);
            int top = e.Bounds.Top + (e.Bounds.Height - h1 - h2) / 2;
            TextRenderer.DrawText(g, r.Title, Font, new Rectangle(left, top, width, h1), _p.Text, flags);
            if (h2 > 0) TextRenderer.DrawText(g, r.Detail, _small, new Rectangle(left, top + h1 + S(2), width, h2), _p.SubText, flags);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); return; }
            base.OnKeyDown(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.UseDarkTitleBar(Handle, Theme.IsDark); // bei jedem HandleCreated (globale Vorgabe)
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            MinimumSize = Size;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _small.Dispose(); _badge.Dispose(); _tip.Dispose(); }
            base.Dispose(disposing);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        /// <summary>Anzeigen. fix = Ergebnis der Übernahme; null = prüfen, sobald das Fenster offen ist.</summary>
        public static void Show(IWin32Window owner, LinkFix fix)
        {
            using (LinkDialog d = new LinkDialog(fix))
                if (owner != null) d.ShowDialog(owner); else d.ShowDialog();
            MenuBuilder.ForgetIcons(); // auch, wenn das Fenster vor dem Ende der Prüfung geschlossen wurde
        }
    }
}
