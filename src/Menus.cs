using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pulp
{
    // Pure layout math for custom rounded menus (unit-tested).
    static class MenuLayout
    {
        public static RectangleF PillRect(Rectangle itemBounds, int padX, int insetY)
        {
            float x = Math.Max(padX, itemBounds.X + padX);
            float y = itemBounds.Y + insetY;
            float w = Math.Max(4f, itemBounds.Width - padX * 2f);
            float h = Math.Max(4f, itemBounds.Height - insetY * 2f);
            return new RectangleF(x, y, w, h);
        }

        public static float ScaleFromFontPx(float fontPx)
        {
            float basePx = Fonts.Px(Theme.MenuPt, 1f);
            return basePx > 0.1f ? Math.Max(0.75f, fontPx / basePx) : 1f;
        }
    }

    // De-boxified dropdown & context menu: Win11 DWM rounded corners, smoked-glass surface,
    // directional 1px specular rim, single spring-gliding hover pill, and fast open fade/glide.
    class PulpContextMenu : ContextMenuStrip
    {
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        const int DWMWCP_ROUND = 2;

        float hoverY, hoverH, hoverAlpha;
        bool hasHoverTarget;
        int openTargetTop;

        public float HoverPillY => hoverY;
        public float HoverPillH => hoverH;
        public float HoverPillAlpha => hoverAlpha;
        public bool HasHoverPill => hasHoverTarget && hoverAlpha > 0.01f && hoverH > 2f;

        public PulpContextMenu()
        {
            Renderer = new RoundMenuRenderer(this);
            DoubleBuffered = true;
            DropShadowEnabled = true;
            AutoClose = true;
            BackColor = Theme.MenuBack;
            ForeColor = Theme.Text;
            ApplyScalePadding();
        }

        public float ScaleFactor => MenuLayout.ScaleFromFontPx(Font != null ? Font.Size : Fonts.Px(Theme.MenuPt, 1f));
        int S(float v) => (int)Math.Round(v * ScaleFactor);

        public void ApplyScalePadding()
        {
            int px = S(4), py = S(6);
            Padding = new Padding(px, py, px, py);
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            ApplyScalePadding();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmChrome();
        }

        public void ApplyDwmChrome()
        {
            if (!IsHandleCreated) return;
            try
            {
                int pref = DWMWCP_ROUND;
                Native.DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                int dark = Theme.IsLight ? 0 : 1;
                Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                // Solid low-contrast smoked-glass edge (never pass an ARGB white with alpha: ColorRef drops alpha!)
                Color edge = Theme.IsLight ? Theme.Border : Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border;
                int border = Theme.ColorRef(edge);
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            BackColor = Theme.MenuBack;
            ForeColor = Theme.Text;
            ApplyDwmChrome();
            hasHoverTarget = false;
            hoverAlpha = 0f;
            Motion.Snap(this, "hoverA", 0f);
            if (!Motion.EffectiveEnabled)
            {
                Opacity = 1.0;
                return;
            }
            openTargetTop = Top;
            int offset = S(6);
            Opacity = 0.0;
            Top = openTargetTop - offset;
            Motion.Snap(this, "open", 0f);
            Motion.To(this, "open", 1f, 155.0, v =>
            {
                if (IsDisposed || !Visible) return;
                Opacity = Math.Max(0.0, Math.Min(1.0, v));
                Top = openTargetTop - (int)Math.Round(offset * (1f - v));
            }, () =>
            {
                if (!IsDisposed && Visible) { Opacity = 1.0; Top = openTargetTop; }
            });
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            base.OnClosed(e);
            hasHoverTarget = false;
            hoverAlpha = 0f;
            Motion.CancelOwner(this);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SyncSelectedPill();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            SyncSelectedPill();
            base.OnPaint(e);
        }

        public void SyncSelectedPill()
        {
            ToolStripItem active = null;
            foreach (ToolStripItem it in Items)
            {
                if (it.Available && it.Enabled && it.Selected && !(it is ToolStripSeparator))
                {
                    active = it;
                    break;
                }
            }
            if (active != null)
            {
                var r = MenuLayout.PillRect(active.Bounds, S(4), S(1));
                if (!hasHoverTarget)
                {
                    hasHoverTarget = true;
                    hoverY = r.Y;
                    hoverH = r.Height;
                    Motion.Snap(this, "hoverY", r.Y);
                    Motion.Snap(this, "hoverH", r.Height);
                }
                else
                {
                    Motion.SpringTo(this, "hoverY", r.Y, 28f, v => { hoverY = v; if (!IsDisposed && Visible) Invalidate(); });
                    Motion.SpringTo(this, "hoverH", r.Height, 28f, v => { hoverH = v; if (!IsDisposed && Visible) Invalidate(); });
                }
                Motion.To(this, "hoverA", 1f, 110.0, v => { hoverAlpha = v; if (!IsDisposed && Visible) Invalidate(); });
            }
            else if (hasHoverTarget)
            {
                Motion.To(this, "hoverA", 0f, 110.0, v => { hoverAlpha = v; if (!IsDisposed && Visible) Invalidate(); }, () => { hasHoverTarget = false; });
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Motion.CancelOwner(this);
            base.Dispose(disposing);
        }
    }

    sealed class RoundMenuRenderer : ToolStripProfessionalRenderer
    {
        readonly PulpContextMenu owner;
        public RoundMenuRenderer(PulpContextMenu menu) : base(new DarkColors())
        {
            owner = menu;
            RoundedEdges = false;
        }

        float Scale(ToolStrip ts) => MenuLayout.ScaleFromFontPx(ts?.Font?.Size ?? Fonts.Px(Theme.MenuPt, 1f));

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            float sc = Scale(e.ToolStrip);
            float rad = 10f * sc;
            var r = new RectangleF(0, 0, e.AffectedBounds.Width, e.AffectedBounds.Height);
            using (var bg = new SolidBrush(Theme.MenuBack)) g.FillRectangle(bg, e.AffectedBounds);
            Surface.FillSheen(g, r, rad, Theme.PopupTop, Theme.PopupBot);

            if (owner != null && owner.HasHoverPill)
            {
                int padX = (int)Math.Round(6 * sc);
                var pill = new RectangleF(padX, owner.HoverPillY, Math.Max(4f, e.AffectedBounds.Width - padX * 2f), owner.HoverPillH);
                Surface.FillAccentHover(g, pill, 7f * sc, owner.HoverPillAlpha * 1.15f);
            }
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // Smoked-glass background already covers the whole menu; skip flat image margin fill.
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            float sc = Scale(e.ToolStrip);
            var r = new RectangleF(0, 0, e.AffectedBounds.Width, e.AffectedBounds.Height);
            Color topRim = Theme.IsLight ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(26, 255, 255, 255);
            Color botRim = Theme.IsLight ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(10, 255, 255, 255);
            Surface.DrawSpecularRim(g, r, 10f * sc, sc, topRim, botRim);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // Single gliding hover pill is drawn in OnRenderToolStripBackground; keep item background transparent.
            owner?.SyncSelectedPill();
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var g = e.Graphics;
            float sc = Scale(e.ToolStrip);
            int pad = (int)Math.Round(12 * sc);
            int y = e.Item.Height / 2;
            var c = Color.FromArgb(Theme.IsLight ? 24 : 26, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255);
            using (var p = new Pen(c, Math.Max(1f, sc >= 1.75f ? 1.25f : 1f)))
                g.DrawLine(p, pad, y, e.Item.Width - pad, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            float sc = Scale(e.ToolStrip);
            bool isShortcut = e.Item is ToolStripMenuItem mi && mi.ShortcutKeyDisplayString == e.Text;
            Color fg = !e.Item.Enabled ? Theme.Dim : isShortcut ? Theme.Dim : Theme.Text;
            bool semi = !isShortcut && e.Item.Font != null && (e.Item.Font.Bold || e.Item.Font.Name == Fonts.Lexend);
            Font font = Theme.Lexend(semi ? Weight.Bold : Weight.Medium, isShortcut ? Theme.MenuPt - 0.5f : Theme.MenuPt, sc);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                | (isShortcut ? TextFormatFlags.Right : TextFormatFlags.Left);
            // centred in the whole row (and so in the hover pill): TextRectangle itself sits high
            var row = new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height);
            TextRenderer.DrawText(g, e.Text ?? "", font, row, fg, flags);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Sub;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            float sc = Scale(e.ToolStrip);
            var r = e.ImageRectangle;
            float cx = r.X + r.Width / 2f;
            float cy = e.Item.Height / 2f;
            float u = 4.5f * sc;
            using (var pen = new Pen(Theme.AccentText, Math.Max(1.6f, 1.8f * sc)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - u, cy + u * 0.05f),
                    new PointF(cx - u * 0.25f, cy + u * 0.78f),
                    new PointF(cx + u * 1.05f, cy - u * 0.72f),
                });
            }
        }
    }
}
