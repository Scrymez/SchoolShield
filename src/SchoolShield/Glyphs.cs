using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SchoolShield
{
    /// <summary>
    /// Vector icons drawn with GDI+ instead of the "Segoe MDL2 Assets" font. On school Windows builds the icon font is often
    /// missing or reduced, and font glyphs came out as empty squares; these paths need no font and look the same everywhere.
    /// Every icon is drawn on a 24x24 grid and scaled to the target rectangle.
    /// </summary>
    internal static class Glyphs
    {
        private const float Grid = 24f;

        private static readonly Dictionary<char, Action<Graphics, Pen, Brush>> Paths = Build();

        public static bool Is(string text)
        {
            return text != null && text.Length == 1 && Paths.ContainsKey(text[0]);
        }

        /// <summary>Draws an icon into rect if text is one icon character. Returns false for ordinary text.</summary>
        public static bool TryDraw(Graphics g, string text, RectangleF r, Color color, StringAlignment hAlign, StringAlignment vAlign)
        {
            if (!Is(text)) return false;
            float side = Math.Min(r.Width, r.Height);
            if (side < 4) side = Math.Max(r.Width, r.Height);
            float x = r.X, y = r.Y;
            if (hAlign == StringAlignment.Center) x = r.X + (r.Width - side) / 2f;
            else if (hAlign == StringAlignment.Far) x = r.Right - side;
            if (vAlign == StringAlignment.Center) y = r.Y + (r.Height - side) / 2f;
            else if (vAlign == StringAlignment.Far) y = r.Bottom - side;
            Draw(g, text, new RectangleF(x, y, side, side), color);
            return true;
        }

        public static float Measure(string text, float height)
        {
            return Is(text) ? height : 0f;
        }

        public static void Draw(Graphics g, string text, RectangleF rect, Color color)
        {
            if (text == null || text.Length == 0) return;
            Action<Graphics, Pen, Brush> painter;
            if (!Paths.TryGetValue(text[0], out painter))
            {
                // unknown glyph: a plain dot instead of an empty square
                float d = Math.Min(rect.Width, rect.Height) * 0.28f;
                using (SolidBrush b = new SolidBrush(color))
                    g.FillEllipse(b, rect.X + (rect.Width - d) / 2f, rect.Y + (rect.Height - d) / 2f, d, d);
                return;
            }
            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = Math.Min(rect.Width, rect.Height) / Grid;
            g.TranslateTransform(rect.X, rect.Y);
            g.ScaleTransform(k, k);
            using (Pen pen = new Pen(color, 1.9f))
            using (SolidBrush brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                painter(g, pen, brush);
            }
            g.Restore(st);
        }

        // ------------------------------------------------------------------ drawing helpers (24x24 grid)

        private static Pen P(Pen pen, float width) { pen.Width = width; return pen; }

        private static void L(Graphics g, Pen pen, params float[] xy)
        {
            if (xy.Length < 4) return;
            PointF[] pts = new PointF[xy.Length / 2];
            for (int i = 0; i + 1 < xy.Length; i += 2) pts[i / 2] = new PointF(xy[i], xy[i + 1]);
            g.DrawLines(pen, pts);
        }

        private static void C(Graphics g, Pen pen, float cx, float cy, float r) { g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2); }

        private static void R(Graphics g, Pen pen, float x, float y, float w, float h)
        {
            using (GraphicsPath p = Round(new RectangleF(x, y, w, h), 3f)) g.DrawPath(pen, p);
        }

        private static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void Folder(Graphics g, Pen pen, float x, float y, float w, float h)
        {
            L(g, pen, x, y + h * 0.25f, x, y + h, x + w, y + h, x + w, y + h * 0.3f, x + w * 0.45f, y + h * 0.3f, x + w * 0.35f, y, x, y, x, y + h * 0.25f);
        }

        private static void Doc(Graphics g, Pen pen, float x, float y, float w, float h)
        {
            L(g, pen, x, y, x + w * 0.62f, y, x + w, y + h * 0.3f, x + w, y + h, x, y + h, x, y);
            L(g, pen, x + w * 0.62f, y, x + w * 0.62f, y + h * 0.3f, x + w, y + h * 0.3f);
        }

        private static void Shield(Graphics g, Pen pen, Brush fill, float x, float y, float w, float h)
        {
            g.DrawLines(pen, new PointF[] {
                new PointF(x + w * 0.5f, y), new PointF(x + w, y + h * 0.2f), new PointF(x + w, y + h * 0.55f),
                new PointF(x + w * 0.5f, y + h), new PointF(x, y + h * 0.55f), new PointF(x, y + h * 0.2f), new PointF(x + w * 0.5f, y) });
        }

        private static void Star(Graphics g, Pen pen, Brush fill, float cx, float cy, float r, bool filled)
        {
            PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rr = i % 2 == 0 ? r : r * 0.45f;
                pts[i] = new PointF(cx + (float)(Math.Cos(a) * rr), cy + (float)(Math.Sin(a) * rr));
            }
            if (filled) g.FillPolygon(fill, pts); else g.DrawPolygon(pen, pts);
        }

        // ------------------------------------------------------------------ the set

        private static Dictionary<char, Action<Graphics, Pen, Brush>> Build()
        {
            Dictionary<char, Action<Graphics, Pen, Brush>> d = new Dictionary<char, Action<Graphics, Pen, Brush>>();

            // navigation and shell
            d['\uE80F'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 3, 11, 12, 3, 21, 11); L(g, pen, 5.5f, 10, 5.5f, 20.5f, 9.5f, 20.5f, 9.5f, 14.5f, 14.5f, 14.5f, 14.5f, 20.5f, 18.5f, 20.5f, 18.5f, 10); };
            d['\uE774'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 3, 12, 21, 12); L(g, pen, 12, 3, 9.5f, 12, 12, 21); L(g, pen, 12, 3, 14.5f, 12, 12, 21); };
            d['\uE71D'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3.5f, 3.5f, 7, 7); R(g, pen, 13.5f, 3.5f, 7, 7); R(g, pen, 3.5f, 13.5f, 7, 7); R(g, pen, 13.5f, 13.5f, 7, 7); };
            d['\uE8A5'] = delegate (Graphics g, Pen pen, Brush fill) { Doc(g, pen, 5.5f, 3, 13, 18); L(g, pen, 8.5f, 11.5f, 15, 11.5f); L(g, pen, 8.5f, 15.5f, 15, 15.5f); };
            d['\uE8B7'] = delegate (Graphics g, Pen pen, Brush fill) { Folder(g, pen, 3, 5.5f, 18, 13.5f); };
            d['\uE714'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 5, 18, 14); C(g, pen, 8.5f, 10.5f, 1.7f); L(g, pen, 4, 18, 10, 13, 13.5f, 15.5f, 16.5f, 13, 20, 17); };
            d['\uE88E'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 3, 12, 17); L(g, pen, 8, 6.5f, 12, 3, 16, 6.5f); L(g, pen, 12, 17, 9, 20.5f, 15, 20.5f, 12, 17); C(g, pen, 12, 21.3f, 1.2f); };
            d['\uE770'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 4.5f, 18, 11.5f); L(g, pen, 8.5f, 20, 15.5f, 20); L(g, pen, 12, 16, 12, 20); };
            d['\uE701'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 3, 9, 12, 3.5f, 21, 9); L(g, pen, 6, 12.5f, 12, 8.5f, 18, 12.5f); L(g, pen, 9, 16, 12, 13.5f, 15, 16); g.FillEllipse(fill, 11, 18, 2, 2); };
            d['\uE767'] = delegate (Graphics g, Pen pen, Brush fill) { g.FillPolygon(fill, new PointF[] { new PointF(4, 9.5f), new PointF(8, 9.5f), new PointF(13, 5.5f), new PointF(13, 18.5f), new PointF(8, 14.5f), new PointF(4, 14.5f) }); L(g, pen, 16, 9, 18.5f, 12, 16, 15); L(g, pen, 18, 6, 21, 12, 18, 18); };
            d['\uE74F'] = delegate (Graphics g, Pen pen, Brush fill) { g.FillPolygon(fill, new PointF[] { new PointF(4, 9.5f), new PointF(8, 9.5f), new PointF(13, 5.5f), new PointF(13, 18.5f), new PointF(8, 14.5f), new PointF(4, 14.5f) }); L(g, pen, 16, 9, 21, 15); L(g, pen, 21, 9, 16, 15); };
            d['\uE72B'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 19, 12, 5, 12); L(g, pen, 11, 6, 5, 12, 11, 18); };
            d['\uE72A'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 5, 12, 19, 12); L(g, pen, 13, 6, 19, 12, 13, 18); };
            d['\uE72C'] = delegate (Graphics g, Pen pen, Brush fill) { g.DrawArc(pen, 4, 4, 16, 16, -40, 290); L(g, pen, 20, 3, 20, 8.5f, 14.5f, 8.5f); };
            d['\uE74A'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 19, 12, 5); L(g, pen, 6, 11, 12, 5, 18, 11); };
            d['\uE74B'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 5, 12, 19); L(g, pen, 6, 13, 12, 19, 18, 13); };
            d['\uE740'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 4, 9, 4, 4, 9, 4); L(g, pen, 15, 4, 20, 4, 20, 9); L(g, pen, 20, 15, 20, 20, 15, 20); L(g, pen, 9, 20, 4, 20, 4, 15); };
            d['\uE73F'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 9, 4, 4, 4, 4, 9); L(g, pen, 20, 4, 15, 4, 15, 9); L(g, pen, 20, 15, 20, 20, 15, 20); L(g, pen, 4, 15, 4, 20, 9, 20); };
            d['\u26F6'] = d['\uE740'];
            d['\uE72E'] = delegate (Graphics g, Pen pen, Brush fill) { Shield(g, pen, fill, 5, 3, 14, 18); L(g, pen, 9, 12, 11.5f, 14.5f, 15.5f, 9.5f); };
            d['\uE735'] = delegate (Graphics g, Pen pen, Brush fill) { Star(g, pen, fill, 12, 12.5f, 9, false); };
            d['\uE734'] = delegate (Graphics g, Pen pen, Brush fill) { Star(g, pen, fill, 12, 12.5f, 9, true); };
            d['\uE7B3'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 12, 7.5f, 12, 13); g.FillEllipse(fill, 11, 15.5f, 2, 2); };
            d['\uE946'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 12, 11, 12, 17); g.FillEllipse(fill, 11, 6.5f, 2, 2); };
            d['\uE897'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); g.DrawArc(pen, 8.5f, 6.5f, 7, 6, 160, 220); L(g, pen, 12, 12.5f, 12, 16); g.FillEllipse(fill, 11, 17.3f, 2, 2); };
            d['\uE70F'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 18, 4, 20, 6, 9, 17, 5, 19, 7, 15, 18, 4); L(g, pen, 15.5f, 6.5f, 17.5f, 8.5f); };
            d['\uE70D'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 6, 10, 12, 16, 18, 10); };
            d['\uE70E'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 6, 14, 12, 8, 18, 14); };
            d['\uE711'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 6, 6, 18, 18); L(g, pen, 18, 6, 6, 18); };
            d['\uE710'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 5, 12, 19, 12); L(g, pen, 12, 5, 12, 19); };
            d['\uE738'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 5, 12, 19, 12); };

            // files and tools
            d['\uE8F4'] = delegate (Graphics g, Pen pen, Brush fill) { Folder(g, pen, 3, 6, 18, 13); L(g, pen, 12, 10, 12, 16); L(g, pen, 9, 13, 15, 13); };
            d['\uE8C8'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3.5f, 3.5f, 11, 13); R(g, pen, 9.5f, 7.5f, 11, 13); };
            d['\uE8C6'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 7, 18.5f, 2.2f); C(g, pen, 17.5f, 18.5f, 2.2f); L(g, pen, 8.5f, 16.5f, 16, 5, 20, 7, 17, 9.5f); L(g, pen, 7.5f, 16.5f, 5, 6); };
            d['\uE77F'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 4, 4, 15, 12); R(g, pen, 7, 9, 13, 12); };
            d['\uE8AC'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 4, 19, 15, 8, 18, 11, 7, 22, 4, 19); L(g, pen, 13.5f, 6.5f, 17.5f, 10.5f); L(g, pen, 18.5f, 4.5f, 21, 7); };
            d['\uE74D'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 4, 6.5f, 20, 6.5f); L(g, pen, 9.5f, 6.5f, 10, 3.5f, 14, 3.5f, 14.5f, 6.5f); L(g, pen, 6.5f, 6.5f, 7.5f, 20.5f, 16.5f, 20.5f, 17.5f, 6.5f); L(g, pen, 10.5f, 10, 10.5f, 17); L(g, pen, 13.5f, 10, 13.5f, 17); };
            d['\uE896'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 3.5f, 12, 14.5f); L(g, pen, 7.5f, 10.5f, 12, 15, 16.5f, 10.5f); L(g, pen, 4, 16, 4, 20.5f, 20, 20.5f, 20, 16); };
            d['\uE78C'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 20, 12, 9); L(g, pen, 7.5f, 13.5f, 12, 9, 16.5f, 13.5f); L(g, pen, 4, 20.5f, 20, 20.5f); L(g, pen, 4, 6, 20, 6); };
            d['\uE8D6'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 9, 17.5f, 9, 5.5f, 19, 3.5f, 19, 15); C(g, pen, 6.5f, 17.5f, 2.5f); C(g, pen, 16.5f, 15, 2.5f); };
            d['\uE958'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); C(g, pen, 12, 12, 2); };
            d['\uEDA2'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); C(g, pen, 12, 12, 2.2f); L(g, pen, 12, 3, 16, 8); };

            // settings, status and power
            d['\uE713'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 3.2f); C(g, pen, 12, 12, 7.5f); L(g, pen, 12, 2.5f, 12, 4.5f); L(g, pen, 12, 19.5f, 12, 21.5f); L(g, pen, 2.5f, 12, 4.5f, 12); L(g, pen, 19.5f, 12, 21.5f, 12); L(g, pen, 5.2f, 5.2f, 6.7f, 6.7f); L(g, pen, 17.3f, 17.3f, 18.8f, 18.8f); L(g, pen, 18.8f, 5.2f, 17.3f, 6.7f); L(g, pen, 6.7f, 17.3f, 5.2f, 18.8f); };
            d['\uE71C'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 4, 4, 16, 16); L(g, pen, 8.5f, 9, 15.5f, 9); L(g, pen, 8.5f, 12, 15.5f, 12); L(g, pen, 8.5f, 15, 15.5f, 15); };
            d['\uE895'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 12, 7.5f, 12, 12.5f, 15.5f, 14.5f); };
            d['\uE968'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 4, 7.5f, 6.5f); R(g, pen, 13.5f, 4, 7.5f, 6.5f); L(g, pen, 6.7f, 10.5f, 6.7f, 15); L(g, pen, 17.2f, 10.5f, 17.2f, 15); L(g, pen, 6.7f, 15, 17.2f, 15); L(g, pen, 12, 15, 12, 20); };
            d['\uE7F4'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 5, 18, 11); L(g, pen, 12, 11, 12, 14); C(g, pen, 12, 15, 2); L(g, pen, 8, 20, 16, 20); };
            d['\uE706'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 5); L(g, pen, 12, 3, 12, 5.5f); L(g, pen, 12, 18.5f, 12, 21); L(g, pen, 3, 12, 5.5f, 12); L(g, pen, 18.5f, 12, 21, 12); L(g, pen, 5.8f, 5.8f, 7.6f, 7.6f); L(g, pen, 16.4f, 16.4f, 18.2f, 18.2f); L(g, pen, 18.2f, 5.8f, 16.4f, 7.6f); L(g, pen, 7.6f, 16.4f, 5.8f, 18.2f); };
            d['\uE708'] = delegate (Graphics g, Pen pen, Brush fill) { g.DrawArc(pen, 9, 3, 12, 15, 50, 220); L(g, pen, 9.5f, 6, 14.5f, 16.5f); };
            d['\uE749'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 6, 8, 12, 9); R(g, pen, 4, 15.5f, 16, 4.5f); C(g, pen, 12, 10, 1); };
            d['\uE702'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 12, 4, 8, 10, 12, 10, 8, 16, 12, 14); L(g, pen, 12, 4, 16, 10, 12, 10, 16, 16, 12, 14); };
            d['\uE765'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 7, 3, 10, 18); L(g, pen, 7, 7.5f, 17, 7.5f); L(g, pen, 12, 3, 12, 7.5f); };
            d['\uE121'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 12, 7, 12, 12.5f, 16, 14.5f); };
            d['\uE7E8'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 13, 7.5f); L(g, pen, 12, 4, 17, 6.5f); };
            d['\uE777'] = delegate (Graphics g, Pen pen, Brush fill) { g.DrawArc(pen, 5, 4, 14, 16, -60, 300); L(g, pen, 18, 2.5f, 20.5f, 7, 15.5f, 8); };

            // categories and misc
            d['\uE91B'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 5, 18, 14); g.FillPolygon(fill, new PointF[] { new PointF(10, 8.5f), new PointF(15.5f, 12), new PointF(10, 15.5f) }); };
            d['\uE8F1'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 3, 8, 8, 4, 16, 4, 21, 8); L(g, pen, 5, 8, 10, 20, 12, 12); L(g, pen, 19, 8, 14, 20, 12, 12); };
            d['\uE782'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 3, 8, 8); R(g, pen, 13, 3, 8, 8); R(g, pen, 3, 13, 8, 8); R(g, pen, 13, 13, 8, 8); };
            d['\uEB9F'] = delegate (Graphics g, Pen pen, Brush fill) { R(g, pen, 3, 5, 18, 14); C(g, pen, 8.5f, 10, 1.7f); L(g, pen, 4, 18, 10, 12, 14, 15.5f, 16.5f, 13.5f, 20, 17); };
            d['\uE839'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 4, 12, 20, 12); L(g, pen, 6.5f, 8, 4, 12, 6.5f, 16); L(g, pen, 17.5f, 8, 20, 12, 17.5f, 16); };
            d['\uEB55'] = delegate (Graphics g, Pen pen, Brush fill) { C(g, pen, 12, 12, 9); L(g, pen, 5, 5, 19, 19); };
            d['\uE703'] = delegate (Graphics g, Pen pen, Brush fill) { L(g, pen, 6, 17, 6, 11); L(g, pen, 12, 17, 12, 7); L(g, pen, 18, 17, 18, 4); };

            return d;
        }
    }
}
