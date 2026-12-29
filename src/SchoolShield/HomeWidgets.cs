using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace SchoolShield
{
    /// <summary>Карточка быстрого запуска раздела: иконка, название и короткая подпись (как в утверждённом макете).</summary>
    internal sealed class QuickCard : Control, IEnterAnimated
    {
        public readonly string Caption;
        public readonly string Note;
        public readonly string Glyph;
        private readonly AnimValue hover;
        private double enter = 1;
        private Tween enterTween;

        public QuickCard(string caption, string note, string glyph)
        {
            Caption = caption;
            Note = note ?? "";
            Glyph = glyph ?? "";
            hover = new AnimValue(this, 0);
            Cursor = Cursors.Hand;
            Height = Metrics.U(Metrics.Compact ? 72 : 84);
            Width = Metrics.U(320);
            Margin = new Padding(0, 2, Metrics.U(10), 2);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public event EventHandler Activated;

        public void PlayEnter(int index)
        {
            if (enterTween != null) enterTween.Cancel();
            if (!Motion.Enabled) { enter = 1; Invalidate(); return; }
            enter = 0;
            enterTween = Tween.Run(420, Easing.OutBack, delegate (double t) { enter = Math.Max(0, t); Invalidate(); }, delegate { enter = 1; Invalidate(); }, Math.Min(index, 12) * 40);
        }

        protected override void OnMouseEnter(EventArgs e) { hover.To(1); Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && Activated != null) Activated(this, EventArgs.Empty);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Fx.Quality(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Background);
            double h = Math.Max(0, Math.Min(1, hover.Value));
            double en = Math.Max(0, Math.Min(1, enter));
            float dy = (float)((1 - en) * Metrics.U(10) - h * Metrics.U(1));
            RectangleF r = new RectangleF(1, 1 + dy, Width - 3, Height - 3);
            float rad = Metrics.U(18);
            if (h > 0.01) Fx.Shadow(g, new RectangleF(r.X, r.Y + Metrics.U(2), r.Width, r.Height), rad, Metrics.U(12), (int)(36 * h), Theme.Accent);
            using (GraphicsPath p = Fx.Round(r, rad))
            {
                using (SolidBrush b = new SolidBrush(Fx.Blend(Theme.Card, Theme.CardHover, h))) g.FillPath(b, p);
                using (Pen pen = new Pen(Fx.Blend(Theme.Line, Theme.Accent, h * 0.9), 1.3f)) g.DrawPath(pen, p);
            }
            int box = Metrics.U(Metrics.Compact ? 38 : 44);
            RectangleF ib = new RectangleF(r.X + Metrics.U(14), r.Y + (r.Height - box) / 2f, box, box);
            using (GraphicsPath ip = Fx.Round(ib, Metrics.U(13)))
            using (SolidBrush b = new SolidBrush(Fx.Alpha(Theme.Accent, 0.14 + 0.10 * h))) g.FillPath(b, ip);
            Font gf = Fx.Icons(Metrics.Fz(Metrics.Compact ? 12 : 14));
            SizeF gs = g.MeasureString(Glyph, gf);
            using (SolidBrush b = new SolidBrush(Theme.Accent)) g.DrawString(Glyph, gf, b, ib.X + (ib.Width - gs.Width) / 2, ib.Y + (ib.Height - gs.Height) / 2);

            float tx = ib.Right + Metrics.U(12);
            float tw = r.Right - tx - Metrics.U(26);
            bool twoLines = Note.Length > 0;
            Fx.Text(g, Caption, Fx.Ui(Metrics.Fz(Metrics.Compact ? 10.5f : 11.5f), FontStyle.Bold), Theme.Text,
                new RectangleF(tx, twoLines ? r.Y + Metrics.U(12) : r.Y, tw, twoLines ? Metrics.U(26) : r.Height), StringAlignment.Near, twoLines ? StringAlignment.Near : StringAlignment.Center, true);
            if (twoLines)
                Fx.Text(g, Note, Fx.Ui(Metrics.Fz(9.5f)), Theme.Muted,
                    new RectangleF(tx, r.Y + r.Height / 2f - Metrics.U(2), tw, Metrics.U(24)), StringAlignment.Near, StringAlignment.Near, true);
            Fx.Text(g, "\u203a", Fx.Ui(Metrics.Fz(15f), FontStyle.Bold), Fx.Blend(Theme.Muted, Theme.Accent, h),
                new RectangleF(r.Right - Metrics.U(26), r.Y, Metrics.U(20), r.Height), StringAlignment.Center, StringAlignment.Center, false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && enterTween != null) enterTween.Cancel();
            base.Dispose(disposing);
        }
    }

    /// <summary>Строка недавнего документа на главной: значок типа, имя и папка с датой и размером.</summary>
    internal sealed class RecentDocRow : Control, IEnterAnimated
    {
        public readonly string Full;
        private readonly string fileName, folder, dateText, sizeText, ext;
        private readonly AnimValue hover;
        private double enter = 1;
        private Tween tween;

        public RecentDocRow(string path)
        {
            Full = path;
            fileName = Path.GetFileName(path);
            folder = Path.GetDirectoryName(path) ?? "";
            try { dateText = File.GetLastWriteTime(path).ToString("dd.MM.yyyy"); } catch { dateText = ""; }
            try { sizeText = FileIndex.Size(new FileInfo(path).Length); } catch { sizeText = ""; }
            ext = (Path.GetExtension(fileName) ?? "").TrimStart('.').ToUpperInvariant();
            if (ext.Length > 4) ext = ext.Substring(0, 4);
            hover = new AnimValue(this, 0);
            Height = Metrics.U(Metrics.Compact ? 48 : 54);
            Width = Metrics.U(700);
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 1, 0, 1);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public event EventHandler Activated;

        public void PlayEnter(int index)
        {
            if (tween != null) tween.Cancel();
            if (!Motion.Enabled) { enter = 1; Invalidate(); return; }
            enter = 0;
            tween = Tween.Run(380, Easing.OutCubic, delegate (double t) { enter = t; Invalidate(); }, null, Math.Min(index, 10) * 35);
        }

        protected override void OnMouseEnter(EventArgs e) { hover.To(1); Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && Activated != null) Activated(this, EventArgs.Empty);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Fx.Quality(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Background);
            double h = Math.Max(0, Math.Min(1, hover.Value));
            double en = Math.Max(0, Math.Min(1, enter));
            RectangleF r = new RectangleF(1 + (float)((1 - en) * Metrics.U(14)), 1, Width - 3, Height - 3);
            using (GraphicsPath p = Fx.Round(r, Metrics.U(14)))
            {
                if (h > 0.01)
                {
                    using (SolidBrush b = new SolidBrush(Fx.Alpha(Theme.CardHover, h))) g.FillPath(b, p);
                    using (Pen pen = new Pen(Fx.Alpha(Theme.Accent, h * 0.8), 1.2f)) g.DrawPath(pen, p);
                }
            }
            float box = Metrics.U(Metrics.Compact ? 32 : 36);
            RectangleF ib = new RectangleF(r.X + Metrics.U(10), r.Y + (r.Height - box) / 2f, box, box);
            using (GraphicsPath ip = Fx.Round(ib, Metrics.U(10)))
            using (LinearGradientBrush b = Fx.Gradient(ib, Theme.BrandA, Theme.BrandB, 45f)) g.FillPath(b, ip);
            Fx.Text(g, ext.Length > 0 ? ext : "\uE8A5", ext.Length > 0 ? Fx.Ui(Metrics.Fz(ext.Length > 3 ? 6.5f : 8f), FontStyle.Bold) : Fx.Icons(10),
                Theme.OnAccent, ib, StringAlignment.Center, StringAlignment.Center, false);

            float tx = ib.Right + Metrics.U(12);
            float tw = r.Right - tx - Metrics.U(12);
            Fx.Text(g, fileName, Fx.Ui(Metrics.Fz(10.5f), h > 0.5 ? FontStyle.Bold : FontStyle.Regular), Theme.Text,
                new RectangleF(tx, r.Y + Metrics.U(5), tw, Metrics.U(24)), StringAlignment.Near, StringAlignment.Near, true);
            string sub = folder + (dateText.Length > 0 ? "  \u00b7  " + dateText : "") + (sizeText.Length > 0 ? "  \u00b7  " + sizeText : "");
            Fx.Text(g, sub, Fx.Ui(Metrics.Fz(9f)), Theme.Muted,
                new RectangleF(tx, r.Y + r.Height / 2f + Metrics.U(1), tw, Metrics.U(22)), StringAlignment.Near, StringAlignment.Near, true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tween != null) tween.Cancel();
            base.Dispose(disposing);
        }
    }
}
