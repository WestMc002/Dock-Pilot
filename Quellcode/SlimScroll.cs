// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DockPilot
{
    /// <summary>
    /// Liste in einer Karte nach „Listen in Karten“ (globale Vorgabe vom 08.12.2026, Vorbild Sync Pilot 1.140 und
    /// Wake on LAN 1.124): Rahmen mit runden Ecken (8 × Skalierung), je 4 × Skalierung Luft oben und unter der letzten
    /// Zeile, schmale Bildlaufleiste wie in Windows 11. Die ListBox ist um die Breite der Windows-Leiste breiter als ihr
    /// Ausschnitt; deren Leiste liegt also außerhalb des sichtbaren Bereichs (ScrollAlwaysVisible, damit die Zeilenbreite
    /// mit und ohne Bildlauf gleich bleibt).
    /// </summary>
    internal sealed class ListCard : Panel
    {
        private readonly float _k;
        private readonly Palette _p;
        private readonly Panel _clip;
        public readonly ScrollListBox List;
        public readonly SlimScrollBar Bar;

        public ListCard(Palette p, float scale)
        {
            _p = p;
            _k = scale;
            BackColor = p.Back;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            // seitlich 2 × Skalierung, damit Zeilen und Bildlaufleiste die runden Ecken des Rahmens nicht überdecken
            Padding = new Padding(S(2), S(4), S(2), S(4));
            List = new ScrollListBox();
            List.BorderStyle = BorderStyle.None;
            List.BackColor = p.Card;
            List.ForeColor = p.Text;
            List.IntegralHeight = false;
            List.ScrollAlwaysVisible = true;
            _clip = new Panel { Dock = DockStyle.Fill, BackColor = p.Card };
            _clip.Controls.Add(List);
            _clip.Resize += delegate { PlaceList(); };
            Bar = new SlimScrollBar(List, p, scale) { Dock = DockStyle.Right, Width = S(14) };
            List.Scrolled += delegate { Bar.Sync(); };
            Controls.Add(_clip);
            Controls.Add(Bar);
        }

        private int S(float v) { return (int)Math.Round(v * _k); }

        /// <summary>Höhe für eine ganze Zahl von Zeilen samt Luft oben und unten und Rahmen.</summary>
        public int HeightFor(int rows) { return Padding.Vertical + rows * List.ItemHeight; }

        private void PlaceList()
        {
            List.Bounds = new Rectangle(0, 0, _clip.ClientSize.Width + SystemInformation.VerticalScrollBarWidth, _clip.ClientSize.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 8 * _k))
            {
                using (SolidBrush b = new SolidBrush(_p.Card)) g.FillPath(b, path);
                using (Pen pen = new Pen(_p.CardBorder)) g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>ListBox, die nach Bildlauf, Größenänderung und jedem Neuzeichnen Bescheid gibt (für die eigene Leiste).</summary>
    internal sealed class ScrollListBox : ListBox
    {
        public event EventHandler Scrolled;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // WM_VSCROLL, WM_MOUSEWHEEL, WM_PAINT, WM_SIZE
            if (m.Msg == 0x115 || m.Msg == 0x20A || m.Msg == 0x0F || m.Msg == 0x05)
            {
                EventHandler h = Scrolled;
                if (h != null) h(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Schmale Bildlaufleiste wie in Windows 11: nur der abgerundete Schieber (3 × Skalierung, beim Überfahren 6), ohne
    /// Bahn und Pfeile. Liest Stand und Seitengröße der ListBox (GetScrollInfo, Einheit Zeilen) und scrollt über TopIndex.
    /// Ziehen, Klick neben den Schieber (seitenweise) und Mausrad.
    /// </summary>
    internal sealed class SlimScrollBar : Control
    {
        private readonly ListBox _list;
        private readonly Palette _p;
        private readonly float _k;
        private int _min, _max, _page, _pos;
        private bool _hover, _drag;
        private int _dragY, _dragPos;

        public SlimScrollBar(ListBox list, Palette p, float scale)
        {
            _list = list;
            _p = p;
            _k = scale;
            BackColor = p.Card;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        private int S(float v) { return (int)Math.Round(v * _k); }

        private bool Active { get { return _page > 0 && _max - _min + 1 > _page; } }

        /// <summary>Stand der ListBox übernehmen; nur bei Änderung neu zeichnen.</summary>
        public void Sync()
        {
            int min = 0, max = 0, page = 0, pos = 0;
            if (_list.IsHandleCreated)
            {
                SCROLLINFO si = new SCROLLINFO();
                si.cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO));
                si.fMask = 0x17; // SIF_ALL
                if (GetScrollInfo(_list.Handle, 1, ref si)) { min = si.nMin; max = si.nMax; page = (int)si.nPage; pos = si.nPos; }
            }
            if (min == _min && max == _max && page == _page && pos == _pos) return;
            _min = min; _max = max; _page = page; _pos = pos;
            Invalidate();
        }

        private Rectangle Track { get { return new Rectangle(0, 0, Width, Height); } }

        private Rectangle Thumb
        {
            get
            {
                Rectangle t = Track;
                int total = _max - _min + 1;
                int h = Math.Max(S(24), (int)((long)t.Height * _page / Math.Max(1, total)));
                h = Math.Min(h, t.Height);
                int range = Math.Max(1, total - _page);
                int y = t.Y + (int)((long)(t.Height - h) * (_pos - _min) / range);
                int w = _hover || _drag ? S(6) : S(3);
                return new Rectangle(Width - S(4) - w, y, w, h);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!Active) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = Thumb;
            using (GraphicsPath path = Theme.RoundRect(new RectangleF(r.X, r.Y, r.Width, r.Height), r.Width / 2f))
            using (SolidBrush b = new SolidBrush(_hover || _drag ? _p.SubText : Color.FromArgb(160, _p.SubText)))
                g.FillPath(b, path);
        }

        private void ScrollTo(int target)
        {
            if (!Active || !_list.IsHandleCreated || _list.Items.Count == 0) return;
            target = Math.Max(_min, Math.Min(target, _max - _page + 1));
            if (target == _pos) return;
            _list.TopIndex = target;
            Sync();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Active) return;
            Rectangle t = Thumb;
            if (e.Y >= t.Top && e.Y < t.Bottom) { _drag = true; _dragY = e.Y; _dragPos = _pos; Capture = true; Invalidate(); }
            else ScrollTo(_pos + (e.Y < t.Top ? -_page : _page));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_drag) return;
            int free = Track.Height - Thumb.Height;
            if (free <= 0) return;
            int total = _max - _min + 1;
            ScrollTo(_dragPos + (int)Math.Round((double)(e.Y - _dragY) * (total - _page) / free));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_drag) return;
            _drag = false;
            Capture = false;
            _hover = ClientRectangle.Contains(e.Location);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            ScrollTo(_pos - Math.Sign(e.Delta) * lines);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SCROLLINFO
        {
            public uint cbSize, fMask;
            public int nMin, nMax;
            public uint nPage;
            public int nPos, nTrackPos;
        }

        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref SCROLLINFO info);
    }
}
