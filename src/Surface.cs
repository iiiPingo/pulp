using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Pulp
{
    // Machined surface drawing helpers tuned for Dark, OLED, and Light themes (zero GDI leaks, zero banding).
    static class Surface
    {
        public static void FillSheen(Graphics g, RectangleF r, float rad, Color top, Color bot)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (var path = Theme.Round(r, rad))
            using (var br = new LinearGradientBrush(new PointF(r.X, r.Y), new PointF(r.X, r.Bottom), top, bot))
            {
                br.WrapMode = WrapMode.TileFlipXY;
                g.FillPath(br, path);
            }
        }

        // Directional 1px specular rim: subtle top catch-light tapering softly down on Dark/OLED; crisp soft hairline on Light.
        public static void DrawSpecularRim(Graphics g, RectangleF r, float rad, float scale, Color? topOverride = null, Color? botOverride = null)
        {
            if (r.Width < 2 || r.Height < 2) return;
            var inset = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
            Color top = topOverride ?? Theme.RimTop;
            Color bot = botOverride ?? Theme.RimBot;
            if (top.A == 0 && bot.A == 0) return;
            float w = Math.Max(1f, scale >= 1.75f ? 1.25f : 1f);
            using (var path = Theme.Round(inset, Math.Max(0f, rad - 0.5f)))
            using (var br = new LinearGradientBrush(new PointF(inset.X, inset.Y), new PointF(inset.X, inset.Bottom), top, bot))
            using (var pen = new Pen(br, w))
            {
                br.WrapMode = WrapMode.TileFlipXY;
                g.DrawPath(pen, path);
            }
        }

        // Card surface with subtle vertical sheen, optional accent-tinted glass wash for selected state, and directional rim.
        public static void FillCard(Graphics g, RectangleF r, float rad, float scale, bool selected = false, bool hovered = false)
        {
            if (r.Width < 1 || r.Height < 1) return;
            if (selected)
            {
                FillSheen(g, r, rad, Theme.CardTop, Theme.CardBot);
                if (Theme.SelTint.A > 0)
                    Theme.Fill(g, r, Theme.SelTint, rad);
                DrawSpecularRim(g, r, rad, scale, Theme.SelRimTop, Theme.SelRimBot);
            }
            else if (hovered)
            {
                FillSheen(g, r, rad, Theme.CardSoftTop, Theme.CardSoftBot);
                DrawSpecularRim(g, r, rad, scale, Theme.HoverRimTop, Theme.HoverRimBot);
            }
            else
            {
                FillSheen(g, r, rad, Theme.CardTop, Theme.CardBot);
                DrawSpecularRim(g, r, rad, scale);
            }
        }

        // Floating smoked-glass popup surface (menus, image hover preview, tooltips).
        public static void FillPopup(Graphics g, RectangleF r, float rad, float scale)
        {
            if (r.Width < 1 || r.Height < 1) return;
            FillSheen(g, r, rad, Theme.PopupTop, Theme.PopupBot);
            DrawSpecularRim(g, r, rad, scale, Theme.PopupRimTop, Theme.PopupRimBot);
        }

        // Luminous accent pill / primary button / active toggle derived from Theme.Accent with 1px top highlight.
        public static void FillAccentPill(Graphics g, RectangleF r, float rad, float scale, bool hovered = false)
        {
            if (r.Width < 1 || r.Height < 1) return;
            Color baseC = hovered ? Theme.AccentHover : Theme.Accent;
            Color top = Theme.Mix(baseC, Color.White, 0.14f);
            Color bot = Theme.Mix(baseC, Color.Black, 0.10f);
            FillSheen(g, r, rad, top, bot);
            DrawSpecularRim(g, r, rad, scale, Color.FromArgb(95, 255, 255, 255), Color.FromArgb(20, 0, 0, 0));
        }

        // Subtle recessed field surface (search bar, text boxes) with optional smooth-fading accent focus ring.
        public static void FillRecessed(Graphics g, RectangleF r, float rad, float scale, float focusAlpha = 0f, bool readOnly = false)
        {
            if (r.Width < 1 || r.Height < 1) return;
            if (readOnly)
                Theme.Fill(g, r, Theme.FieldReadOnly, rad);
            else
                FillSheen(g, r, rad, Theme.FieldTop, Theme.FieldBot);

            DrawSpecularRim(g, r, rad, scale, Theme.FieldRimTop, Theme.FieldRimBot);

            if (focusAlpha > 0.01f)
            {
                float a = Math.Max(0f, Math.Min(1f, focusAlpha));
                // Soft outer halo + crisp accent ring
                var haloC = Color.FromArgb((int)Math.Round(a * (Theme.IsLight ? 42 : 55)), Theme.Accent);
                var ringC = Color.FromArgb((int)Math.Round(a * (Theme.IsLight ? 190 : 215)), Theme.Accent);
                var inset = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                Theme.Stroke(g, RectangleF.Inflate(inset, 1f, 1f), haloC, rad + 1f, Math.Max(1.5f, 2f * scale));
                Theme.Stroke(g, inset, ringC, rad, Math.Max(1f, 1.25f * scale));
            }
        }

        // Translucent gliding hover pill (menus, rows, filter tabs).
        public static void FillHoverPill(Graphics g, RectangleF r, float rad, float alpha = 1f)
        {
            if (r.Width < 1 || r.Height < 1 || alpha <= 0.01f) return;
            var baseC = Theme.HoverPill;
            int a = Math.Max(0, Math.Min(255, (int)Math.Round(baseC.A * alpha)));
            if (a == 0) return;
            Theme.Fill(g, r, Color.FromArgb(a, baseC.R, baseC.G, baseC.B), rad);
        }

        // The same pill in a soft wash of the accent, for things under the mouse.
        public static void FillAccentHover(Graphics g, RectangleF r, float rad, float alpha = 1f)
        {
            if (r.Width < 1 || r.Height < 1 || alpha <= 0.01f) return;
            int a = Math.Max(0, Math.Min(255, (int)Math.Round(Theme.HoverWash.A * alpha)));
            if (a > 0) Theme.Fill(g, r, Color.FromArgb(a, Theme.Accent), rad);
        }

        // Subtle checkerboard behind transparent PNGs.
        public static void DrawCheckerboard(Graphics g, Rectangle r, int cellPx)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            int cell = Math.Max(4, cellPx);
            using (var bA = new SolidBrush(Theme.CheckerA))
            using (var bB = new SolidBrush(Theme.CheckerB))
            {
                g.FillRectangle(bA, r);
                for (int y = r.Y, row = 0; y < r.Bottom; y += cell, row++)
                {
                    int h = Math.Min(cell, r.Bottom - y);
                    for (int x = r.X + ((row & 1) * cell); x < r.Right; x += cell * 2)
                    {
                        int w = Math.Min(cell, r.Right - x);
                        g.FillRectangle(bB, x, y, w, h);
                    }
                }
            }
        }

        // Multi-pass feathered drop shadow for 32-bit premultiplied alpha layered popups.
        public static void DrawFeatheredShadow(Graphics g, RectangleF contentRect, float rad, int layers, float spread, float offsetY, int maxAlpha)
        {
            if (layers <= 0 || maxAlpha <= 0 || contentRect.Width < 1 || contentRect.Height < 1) return;
            for (int i = layers; i >= 1; i--)
            {
                float t = i / (float)layers;   // 1 = outermost, 1/layers = innermost
                float grow = spread * t;
                float dy = offsetY * t;
                // Quadratic falloff so the outer edge feathers cleanly to zero
                int a = Math.Max(1, (int)Math.Round(maxAlpha * (1f - t) * (1f - t) * 0.55f + maxAlpha * (1f - t) * 0.15f));
                var sr = new RectangleF(contentRect.X - grow, contentRect.Y - grow * 0.45f + dy, contentRect.Width + grow * 2f, contentRect.Height + grow * 1.6f);
                Theme.Fill(g, sr, Color.FromArgb(a, 0, 0, 0), rad + grow * 0.65f);
            }
        }
    }
}
