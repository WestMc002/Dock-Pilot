// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
// Einheitliche Größe: sichtbare Größe eines Symbols messen und angleichen

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DockPilot
{
    /// <summary>
    /// Sichtbare Größe eines Symbols (ab 1.115). Gemessen wird nur, was kräftig sichtbar ist: Durchsichtiger Rand, Schatten und
    /// Spiegelungen zählen nicht, werden aber mitgezeichnet. Volle Quadrate werden etwas kleiner gezeichnet, weil sie neben
    /// runden Symbolen größer wirken. Ist das Ergebnis unsicher, steht der Grund in Doubt.
    /// </summary>
    internal sealed class IconLook
    {
        private const float MaxFactor = 1.35f;   // höchstens so viel größer als ohne Angleichen (sonst unscharf)
        internal const int MinScale = 70, MaxScale = 130; // Feineinstellung in Prozent
        /// <summary>Platz um das Feld des Symbols für Schatten und größer gestellte Symbole, als Anteil der Feldgröße.</summary>
        internal const float Margin = 0.25f;

        public static readonly IconLook None = new IconLook();

        /// <summary>Faktor gegenüber der bisherigen Größe; Mitte des sichtbaren Teils (0 … 1).</summary>
        public float Factor = 1f, CenterX = 0.5f, CenterY = 0.5f;
        public IconDoubt Doubt = IconDoubt.None;
        /// <summary>Vorschlag für die Feineinstellung in Prozent, 0 = keiner (ab 1.116).</summary>
        public int Suggestion = 0;

        public static IconLook Measure(Bitmap image)
        {
            IconLook look = new IconLook();
            int w = image.Width, h = image.Height;
            if (w < 8 || h < 8) return look;
            byte[] px = Pixels(image);
            int x0 = w, y0 = h, x1 = -1, y1 = -1, strong = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (px[(y * w + x) * 4 + 3] < 128) continue;
                    strong++;
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
            int full = Math.Max(w, h);
            if (strong < full * full / 200) { look.Doubt = IconDoubt.Faint; return look; } // kaum etwas kräftig sichtbar: lassen, wie es ist
            int bw = x1 - x0 + 1, bh = y1 - y0 + 1, size = Math.Max(bw, bh);
            float fill = strong / (float)(bw * bh);
            bool white = fill > 0.9f && WhiteEdge(px, w, x0, y0, bw, bh);
            // volle Quadrate bis 8 % kleiner; mit weißem Hintergrund nicht: auf dem hellen Dock sieht man nur, was darauf steht
            float optical = white ? 1f : 1f - 0.08f * Math.Max(0f, Math.Min(1f, (fill - 0.8f) / 0.15f));
            float factor = optical * full / size;
            look.Factor = Math.Min(MaxFactor, factor);
            look.CenterX = (x0 + bw / 2f) / w;
            look.CenterY = (y0 + bh / 2f) / h;
            if (white)
            {
                look.Doubt = IconDoubt.White;
                look.Suggestion = Suggest(size / (float)Content(px, w, x0, y0, bw, bh));
            }
            else if (factor > MaxFactor + 0.01f)
            {
                look.Doubt = IconDoubt.Empty;
                look.Suggestion = Suggest(factor / MaxFactor);
            }
            else if (Math.Min(bw, bh) < size * 0.5f) look.Doubt = IconDoubt.Narrow;
            return look;
        }

        /// <summary>Auf 5 % gerundet und begrenzt; 0, wenn sich der Unterschied nicht lohnt.</summary>
        private static int Suggest(float factor)
        {
            int percent = Math.Min(MaxScale, (int)Math.Round(factor * 20f) * 5);
            return percent > 100 ? percent : 0;
        }

        /// <summary>Längere Seite dessen, was auf dem weißen Hintergrund steht.</summary>
        private static int Content(byte[] px, int w, int x0, int y0, int bw, int bh)
        {
            // nur innen messen: der Rand der weißen Fläche ist oft leicht grau
            int inset = Math.Max(1, (int)Math.Round(Math.Min(bw, bh) * 0.04f));
            int cx0 = bw, cy0 = bh, cx1 = -1, cy1 = -1;
            for (int y = inset; y < bh - inset; y++)
                for (int x = inset; x < bw - inset; x++)
                {
                    int i = ((y0 + y) * w + x0 + x) * 4;
                    if (px[i + 3] < 128 || (px[i] > 232 && px[i + 1] > 232 && px[i + 2] > 232)) continue;
                    if (x < cx0) cx0 = x;
                    if (x > cx1) cx1 = x;
                    if (y < cy0) cy0 = y;
                    if (y > cy1) cy1 = y;
                }
            return cx1 < 0 ? Math.Max(bw, bh) : Math.Max(cx1 - cx0, cy1 - cy0) + 1;
        }

        /// <summary>Ist der Rand des sichtbaren Teils überwiegend weiß und deckend (Symbol auf weißem Hintergrund)?</summary>
        private static bool WhiteEdge(byte[] px, int w, int x0, int y0, int bw, int bh)
        {
            // etwas innerhalb messen: runde Ecken und weiche Kanten stören dann nicht
            int inset = Math.Max(1, (int)Math.Round(Math.Min(bw, bh) * 0.05f)), cx = bw / 5, cy = bh / 5, all = 0, hits = 0;
            for (int x = cx; x < bw - cx; x++) { Count(px, w, x0 + x, y0 + inset, ref all, ref hits); Count(px, w, x0 + x, y0 + bh - 1 - inset, ref all, ref hits); }
            for (int y = cy; y < bh - cy; y++) { Count(px, w, x0 + inset, y0 + y, ref all, ref hits); Count(px, w, x0 + bw - 1 - inset, y0 + y, ref all, ref hits); }
            return all > 0 && hits >= all * 0.7f;
        }

        private static void Count(byte[] px, int w, int x, int y, ref int all, ref int hits)
        {
            int i = (y * w + x) * 4;
            all++;
            if (px[i + 3] > 200 && px[i] > 232 && px[i + 1] > 232 && px[i + 2] > 232) hits++;
        }

        /// <summary>Bildpunkte als BGRA ohne Zeilenfüllung.</summary>
        private static byte[] Pixels(Bitmap image)
        {
            int w = image.Width, h = image.Height;
            byte[] px = new byte[w * h * 4];
            BitmapData bd = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < h; y++) Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), px, y * w * 4, w * 4); }
            finally { image.UnlockBits(bd); }
            return px;
        }

        /// <summary>Platz um ein Feld mit size Bildpunkten.</summary>
        public static int PadFor(int size)
        {
            return (int)Math.Ceiling(size * Margin);
        }

        /// <summary>
        /// Symbol für ein Feld mit size Bildpunkten zeichnen, ringsum mit PadFor(size) Platz. scale = Feineinstellung in Prozent.
        /// </summary>
        public Bitmap Render(Image src, int size, int scale)
        {
            size = Math.Max(1, size);
            int side = size + 2 * PadFor(size);
            Bitmap dst = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
            float k = size / (float)Math.Max(src.Width, src.Height) * Factor * scale / 100f;
            float w = src.Width * k, h = src.Height * k;
            using (Graphics g = Graphics.FromImage(dst))
            using (ImageAttributes ia = new ImageAttributes())
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY); // keine hellen Ränder beim Verkleinern
                g.DrawImage(src, new Rectangle((int)Math.Round(side / 2f - w * CenterX), (int)Math.Round(side / 2f - h * CenterY), Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h))),
                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return dst;
        }

        /// <summary>Kurzer Grund für „Bitte prüfen“; null, wenn nichts unsicher ist.</summary>
        public static string Reason(IconDoubt doubt, int suggestion)
        {
            if (suggestion > 0 && doubt == IconDoubt.White) return L.F("Weißer Hintergrund, Vorschlag: {0} %", suggestion);
            if (suggestion > 0 && doubt == IconDoubt.Empty) return L.F("Sehr viel Rand, Vorschlag: {0} %", suggestion);
            switch (doubt)
            {
                case IconDoubt.White: return L.T("Bitte prüfen: weißer Hintergrund");
                case IconDoubt.Empty: return L.T("Bitte prüfen: sehr viel Rand");
                case IconDoubt.Narrow: return L.T("Bitte prüfen: sehr schmal oder flach");
                case IconDoubt.Faint: return L.T("Bitte prüfen: fast durchsichtig");
                default: return null;
            }
        }
    }

    /// <summary>Warum sich die Größe eines Symbols nicht sicher angleichen lässt.</summary>
    internal enum IconDoubt { None, White, Empty, Narrow, Faint }

    /// <summary>Symbol für die Feineinstellung im Einstellungsfenster.</summary>
    internal sealed class IconEntry
    {
        public DockItem Item;
        public int Dock;
        public IconDoubt Doubt;
        public int Suggestion;    // Vorschlag in Prozent, 0 = keiner
        public bool LineBefore;   // im Dock steht davor eine Trennlinie (oder ein anderes Dock)
    }
}
