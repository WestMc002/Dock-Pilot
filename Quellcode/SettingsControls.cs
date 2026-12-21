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
    /// Seite des Einstellungsfensters: Karten untereinander, bei Bedarf mit Bildlaufleiste (im dunklen Modus dunkel).
    /// Das Mausrad blättert auch über Beschriftungen und nicht ausgewählten Reglern.
    /// </summary>
    internal sealed class PageHost : Panel
    {
        private bool _dark;

        public PageHost()
        {
            AutoScroll = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        /// <summary>Bildlaufleiste hell bzw. dunkel (Windows-Design „DarkMode_Explorer“).</summary>
        public void ApplyScrollTheme(bool dark)
        {
            _dark = dark;
            if (!IsHandleCreated) return;
            try { SetWindowTheme(Handle, dark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyScrollTheme(_dark);
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);
    }


    /// <summary>Label, das seinen Text ohne Innenabstand zeichnet und misst (TextRenderer mit NoPadding).</summary>
    internal sealed class NoPaddingLabel : Label
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        public NoPaddingLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            return TextRenderer.MeasureText(Text, Font, Size.Empty, Flags);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Text, Font, Point.Empty, ForeColor, BackColor, Flags);
        }

        /// <summary>Rechter Rand der tatsächlich gezeichneten Schrift (Pixel ab links, 0 = nicht ermittelbar).</summary>
        public static int InkRight(Label label)
        {
            Size size = TextRenderer.MeasureText(label.Text, label.Font, Size.Empty, Flags);
            int w = size.Width + size.Height, h = size.Height; // mit Reserve, falls die Messung zu knapp ist
            if (w <= 0 || h <= 0) return 0;
            try
            {
                using (Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        TextRenderer.DrawText(g, label.Text, label.Font, Point.Empty, Color.Black, Color.White, Flags);
                    }
                    for (int x = w - 1; x >= 0; x--)
                        for (int y = 0; y < h; y++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            if (c.R < 160 || c.G < 160 || c.B < 160) return x + 1;
                        }
                }
            }
            catch { }
            return 0;
        }
    }

    /// <summary>
    /// Hinweisleiste "Neue Version verfügbar" mit "Jetzt aktualisieren", "Release-Seite" und "Später"
    /// (Vorlage: Fensterpositionen wiederherstellen).
    /// </summary>
    internal sealed class UpdateBar : Control
    {
        public readonly ModernButton Install = new ModernButton();
        public readonly ModernButton Page = new ModernButton();
        public readonly ModernButton Later = new ModernButton();
        private readonly float _sc;

        public UpdateBar(float scale)
        {
            _sc = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Install.Text = L.T("Jetzt aktualisieren");
            Install.Primary = true;
            Page.Text = L.T("Release-Seite");
            Later.Text = L.T("Später");
            // Knöpfe wie in einer Kartenzeile („Knopfgröße und Aussehen“ 6.): 32 hoch, mindestens 96, Symbol links
            Install.Glyph = "\uE896";  // Update installieren
            Page.Glyph = "\uE774";     // Release-Seite: Globus
            Later.Glyph = "\uE823";    // Später: Uhr (feste Liste seit 22.12.2026)
            foreach (ModernButton b in new[] { Install, Page, Later })
            {
                b.Kind = ButtonKind.Row;
                b.Height = S(32);
                b.FitWidth(_sc);
            }
            Controls.Add(Install);
            Controls.Add(Page);
            Controls.Add(Later);
        }

        private int S(float v) { return (int)Math.Round(v * _sc); }

        /// <summary>Zweite Zeile, grau (z. B. „Installiert ist 1.58 …“).</summary>
        public string Detail { get { return _detail; } set { _detail = value; Invalidate(); } }
        private string _detail;

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int x = Width - S(10);
            foreach (ModernButton b in new[] { Later, Page, Install })
            {
                x -= b.Width;
                b.Location = new Point(x, (Height - b.Height) / 2);
                x -= S(10);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.Current;
            g.Clear(p.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill = Theme.Blend(p.Back, Theme.Accent, 0.14f);
            // Die Knöpfe füllen ihre Ecken mit ihrer Hintergrundfarbe: an die Leiste anpassen, sonst bleiben helle Ecken
            foreach (ModernButton b in new[] { Install, Page, Later })
                if (b.BackColor != fill) b.BackColor = fill;
            using (GraphicsPath path = Theme.RoundRect(r, 8f * _sc))
            using (SolidBrush brush = new SolidBrush(fill))
            using (Pen pen = new Pen(Theme.Blend(p.Back, Theme.Accent, 0.45f)))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
            int x = S(16);
            if (Theme.IconFontName != null)
            {
                using (Font icon = new Font(Theme.IconFontName, 14f * _sc, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, MenuHelper.Download.ToString(), icon, new Rectangle(x, 0, S(20), Height), Theme.Accent,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                x += S(34);
            }
            int right = Install.Left - S(12);
            // zwei Zeilen, weil neben den drei Knöpfen nur wenig Platz bleibt: oben fett die neue Version, darunter grau die installierte
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int w = Math.Max(10, right - x);
            using (Font f = Theme.UiFont(13.5f * _sc, FontStyle.Bold))
            using (Font f2 = Theme.UiFont(12f * _sc, FontStyle.Regular))
            {
                bool two = !string.IsNullOrEmpty(_detail);
                int h1 = TextRenderer.MeasureText(g, "Ag", f, Size.Empty, flags).Height;
                int h2 = two ? TextRenderer.MeasureText(g, "Ag", f2, Size.Empty, flags).Height : 0;
                int top = (Height - h1 - h2) / 2;
                TextRenderer.DrawText(g, Text, f, new Rectangle(x, top, w, h1), p.Text, fill, flags);
                if (two) TextRenderer.DrawText(g, _detail, f2, new Rectangle(x, top + h1, w, h2), p.SubText, fill, flags);
            }
        }
    }

    /// <summary>Art einer Meldung in der Statuszeile.</summary>
    internal enum StatusKind { Info, Success, Warning, Error }

    /// <summary>
    /// Info- und Statuszeile („Design › Info- und Statuszeilen“, Referenz RDP Pilot 1.79, InfoBar): eine Zeile mit
    /// runden Ecken (4 × Skalierung), Fläche 8 % und Rand 28 % der Statusfarbe auf der Fensterfarbe, links das Symbol
    /// aus Segoe Fluent Icons (Erfolg Haken grün, Hinweis Info in Akzentfarbe, Warnung orange, Fehler rot), Text in
    /// der Oberflächenschrift 10,5 pt, senkrecht mittig. Ohne Text unsichtbar. Das Ausblenden von Erfolgsmeldungen
    /// nach 5 s regelt das Fenster.
    /// </summary>
    internal sealed class StatusLine : Control
    {
        private readonly float _sc;
        private StatusKind _kind = StatusKind.Info;
        private Font _font;

        public StatusLine(float scale)
        {
            _sc = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            _font = Theme.UiFont(14f * scale, FontStyle.Regular); // 10,5 pt
            Visible = false;
        }

        public StatusKind Kind
        {
            get { return _kind; }
        }

        /// <summary>Bis zu zwei Zeilen (Eingabehinweis in kleinen Dialogen, „Ausnahme Eingabehinweise“).</summary>
        public bool Multiline { get; set; }

        public void SetMessage(string text, StatusKind kind)
        {
            _kind = kind;
            Text = text ?? "";
            Visible = Text.Length > 0;
            Invalidate();
        }

        public static Color KindColor(StatusKind kind, bool dark)
        {
            switch (kind)
            {
                case StatusKind.Success: return dark ? Color.FromArgb(108, 203, 95) : Color.FromArgb(15, 123, 15);
                case StatusKind.Warning: return Color.FromArgb(230, 140, 20);
                case StatusKind.Error: return dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
                default: return Theme.Accent;
            }
        }

        private static string KindGlyph(StatusKind kind)
        {
            switch (kind)
            {
                case StatusKind.Success: return "\uE930"; // Haken im Kreis
                case StatusKind.Warning: return "\uE7BA"; // Warnung
                case StatusKind.Error: return "\uEA39";   // Fehler
                default: return "\uE946";                 // Info
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.Current;
            Color back = Parent != null ? Parent.BackColor : p.Back;
            g.Clear(back);
            if (Text.Length == 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color color = KindColor(_kind, p.Dark);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.RoundRect(r, 4f * _sc))
            using (SolidBrush brush = new SolidBrush(Theme.Blend(back, color, 0.08f)))
            using (Pen pen = new Pen(Theme.Blend(back, color, 0.28f)))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
            int x = (int)Math.Round(12 * _sc);
            if (Theme.IconFontName != null)
            {
                using (Font icon = new Font(Theme.IconFontName, 14f * _sc, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, KindGlyph(_kind), icon, new Rectangle(x, 0, (int)Math.Round(20 * _sc), Height), color,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                x += (int)Math.Round(30 * _sc);
            }
            Rectangle area = new Rectangle(x, 0, Math.Max(10, Width - x - (int)Math.Round(12 * _sc)), Height);
            if (Multiline)
            {
                TextFormatFlags wrap = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                                       TextFormatFlags.TextBoxControl;
                int pad = (int)Math.Round(4 * _sc);
                int h = Math.Min(area.Height - 2 * pad, TextRenderer.MeasureText(g, Text, _font, new Size(area.Width, int.MaxValue), wrap).Height);
                TextRenderer.DrawText(g, Text, _font, new Rectangle(area.X, (Height - h) / 2, area.Width, h), p.Text, wrap);
                return;
            }
            TextRenderer.DrawText(g, Text, _font, area, p.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _font != null) { _font.Dispose(); _font = null; }
            base.Dispose(disposing);
        }
    }
}
