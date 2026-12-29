using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SchoolShield
{
    /// <summary>A rounded card in the right column of the home screen: title, optional badge, body text and an action button.</summary>
    internal sealed class RailCard : Panel
    {
        public readonly string Title;
        public readonly string Badge;
        public readonly Label Body = new Label();
        public MotionButton Action;
        private readonly AnimValue hover;

        public RailCard(string title, string badge)
        {
            Title = title ?? "";
            Badge = badge ?? "";
            hover = new AnimValue(this, 0);
            BackColor = Theme.Card;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Body.BackColor = Theme.Card;
            Body.ForeColor = Theme.Text;
            Body.Font = Theme.UiFont(10.5f);
            Body.AutoSize = false;
            Body.UseMnemonic = false;
            Controls.Add(Body);
            Height = Metrics.S(118);
            Layout += delegate { Place(); };
        }

        private int Head { get { return Metrics.S(42); } }

        private void Place()
        {
            int pad = Metrics.S(16);
            int bottom = Action != null ? Metrics.S(50) : Metrics.S(12);
            Body.SetBounds(pad, Head, Math.Max(10, Width - pad * 2), Math.Max(10, Height - Head - bottom));
            if (Action != null) Action.SetBounds(pad, Height - Metrics.S(46), Math.Max(80, Width - pad * 2), Metrics.S(36));
        }

        protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover.To(0); base.OnMouseLeave(e); }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Fx.Quality(g);
            g.Clear(Parent != null ? Parent.BackColor : Theme.Background);
            double h = Math.Max(0, Math.Min(1, hover.Value));
            RectangleF r = new RectangleF(Metrics.S(1), Metrics.S(2), Width - Metrics.S(2), Height - Metrics.S(4));
            if (!Motion.Lite) Fx.Shadow(g, new RectangleF(r.X, r.Y + Metrics.S(2), r.Width, r.Height), Metrics.S(16), Metrics.S(8), (int)(Theme.Dark ? 90 : 26), Theme.Dark ? Color.Black : Color.FromArgb(76, 29, 149));
            using (GraphicsPath path = Fx.Round(r, Metrics.S(18)))
            {
                using (SolidBrush b = new SolidBrush(Fx.Blend(Theme.Card, Theme.CardHover, h * 0.5))) g.FillPath(b, path);
                using (Pen pen = new Pen(Fx.Blend(Theme.Line, Theme.Accent, h * 0.6), 1.2f)) g.DrawPath(pen, path);
            }
            int pad = Metrics.S(16);
            Fx.Text(g, Title, Fx.Ui(Metrics.Fz(9.5f), FontStyle.Bold), Theme.Muted, new RectangleF(pad, Metrics.S(10), Width - pad * 2 - (Badge.Length > 0 ? Metrics.S(64) : 0), Metrics.S(22)), StringAlignment.Near, StringAlignment.Center, true);
            if (Badge.Length > 0)
            {
                float bw = Metrics.S(Math.Max(48, Badge.Length * 10 + 18));
                RectangleF br = new RectangleF(Width - pad - bw, Metrics.S(9), bw, Metrics.S(22));
                using (GraphicsPath bp = Fx.Round(br, br.Height / 2f))
                using (LinearGradientBrush b = Fx.Gradient(br, Theme.BrandA, Theme.BrandB, 0f)) g.FillPath(b, bp);
                Fx.Text(g, Badge, Fx.Ui(Metrics.Fz(8.5f), FontStyle.Bold), Theme.OnAccent, br, StringAlignment.Center, StringAlignment.Center, false);
            }
        }
    }
}
