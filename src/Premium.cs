using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Pulp
{
    // The premium look (the family's, from Refill 2.0): a window's page is one deep gradient, lit by the accent in the top
    // right corner and by a partner colour in the bottom left, with a fine grain so the dark tones don't band. Cards, rows,
    // buttons and pills are glass laid over it. The picture is made once per window size, theme and accent and then only
    // copied, so nothing runs while Pulp sits in the tray.
    static partial class Theme
    {
        // a see-through fill for a surface stand-in (Card, CardSoft, CardHi, CardHover, ChipHover, NavHover); any other colour
        // is returned as it is. The stand-ins stay solid so a native control's BackColor is a real colour and says which
        // surface it sits on.
        public static Color Glass(Color c)
        {
            if (c.A != 255) return c;
            int v = c.ToArgb();
            if (v == P.Card.ToArgb()) return P.GCard;
            if (v == P.CardSoft.ToArgb()) return P.GCardSoft;
            if (v == P.CardHi.ToArgb()) return P.GCardHi;
            if (v == P.CardHover.ToArgb()) return P.GCardHover;
            if (v == P.ChipHover.ToArgb()) return P.GChipHover;
            if (v == P.NavHover.ToArgb()) return P.GNavHover;
            return c;
        }

        // the page itself or one of the glass surfaces (a control on it paints the gradient behind itself)
        public static bool IsSurface(Color c) => c.A == 255 && (c.ToArgb() == P.Bg.ToArgb() || Glass(c) != c);

        // mixes two colours including how see-through they are
        public static Color MixA(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)Math.Round(a.A + (b.A - a.A) * t), (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        // the accent's partner for the second glow: the accent turned 50 degrees back round the colour wheel, a little softer
        public static Color Partner
        {
            get
            {
                float h = Accent.GetHue(), sat = Accent.GetSaturation(), l = Accent.GetBrightness();
                if (sat < 0.12f) return Color.FromArgb(150, 140, 200);   // silver: a cool lilac
                return FromHsl((h + 310f) % 360f, Math.Min(1f, sat * 0.9f), Math.Max(0.45f, Math.Min(0.62f, l)));
            }
        }

        public static Color FromHsl(float h, float s, float l)
        {
            float c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60f % 2 - 1)), m = l - c / 2;
            float r, g, b;
            if (h < 60) { r = c; g = x; b = 0; } else if (h < 120) { r = x; g = c; b = 0; } else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; } else if (h < 300) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return Color.FromArgb(255, (int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
        }

        // ------------------------------------------------------------ the page picture, per window size (a few kept, the oldest dropped)
        static readonly List<KeyValuePair<long, Bitmap>> canvases = new List<KeyValuePair<long, Bitmap>>();
        static readonly object canvasLock = new object();
        public static int CanvasBuildsForTest;

        static long CanvasKey(Size z) => ((long)z.Width << 40) ^ ((long)z.Height << 20) ^ ((long)Mode << 60) ^ (uint)Accent.ToArgb();

        // paints the page picture of a window this size into r (window coordinates)
        public static void Canvas(Graphics g, Size window, Rectangle r) => DrawCanvas(g, window, r, Point.Empty);

        // r is in the control's coordinates; origin is where the control's (0,0) falls on its window
        public static void DrawCanvas(Graphics g, Size window, Rectangle r, Point origin, float alpha = 1f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            window = new Size(Math.Max(1, window.Width), Math.Max(1, window.Height));
            try
            {
                // only the part that can show: a control far taller than its window (a label measured huge) stays cheap and valid
                var vis = Rectangle.Round(g.VisibleClipBounds);
                r = Rectangle.Intersect(r, vis);
                if (r.Width <= 0 || r.Height <= 0) return;
                lock (canvasLock)
                {
                    var bmp = CanvasFor(window);
                    var src = new Rectangle(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height);
                    var inside = Rectangle.Intersect(src, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    if (inside != src && alpha >= 1f)   // scrolled past the window's own height: the bottom of the gradient carries on
                        using (var b = new SolidBrush(P.CanvasBottom)) g.FillRectangle(b, r);
                    if (inside.Width <= 0 || inside.Height <= 0) return;
                    var dst = new Rectangle(inside.X - origin.X, inside.Y - origin.Y, inside.Width, inside.Height);
                    // the picture is opaque, so a plain copy is exact; the modes are put back by hand
                    var im = g.InterpolationMode; var po = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    if (alpha >= 1f) g.DrawImage(bmp, dst, inside, GraphicsUnit.Pixel);
                    else if (alpha > 0.004f)
                        using (var ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                            g.DrawImage(bmp, dst, inside.X, inside.Y, inside.Width, inside.Height, GraphicsUnit.Pixel, ia);
                        }
                    g.InterpolationMode = im; g.PixelOffsetMode = po;
                }
            }
            catch (Exception ex) { if (Environment.GetEnvironmentVariable("PULP_PAINT_DEBUG") == "1") Console.Error.WriteLine("canvas: " + r + " " + origin + " " + ex.Message); try { if (alpha >= 1f) using (var b = new SolidBrush(P.Bg)) g.FillRectangle(b, r); } catch { } }
        }

        // the page fading in from nothing at the top of r to solid at the bottom (content scrolling under a footer)
        public static void CanvasFade(Graphics g, Size window, Rectangle r)
        {
            int rows = Math.Max(1, r.Height);
            int step = Math.Max(1, rows / 16);   // at most 16 bands, so a tall fade stays cheap
            for (int y = 0; y < rows; y += step)
            {
                int h = Math.Min(step, rows - y);
                float t = (y + h * 0.5f) / rows;
                DrawCanvas(g, window, new Rectangle(r.X, r.Y + y, r.Width, h), Point.Empty, t * t * (3 - 2 * t));
            }
        }

        static Bitmap CanvasFor(Size window)
        {
            long key = CanvasKey(window);
            foreach (var kv in canvases) if (kv.Key == key) return kv.Value;
            var bmp = BuildCanvas(window);
            canvases.Add(new KeyValuePair<long, Bitmap>(key, bmp));
            while (canvases.Count > 6) { canvases[0].Value.Dispose(); canvases.RemoveAt(0); }
            return bmp;
        }

        static Bitmap BuildCanvas(Size z)
        {
            CanvasBuildsForTest++;
            int w = z.Width, h = z.Height;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                using (var b = new LinearGradientBrush(new Rectangle(0, -1, w, h + 2), P.CanvasTop, P.CanvasBottom, 90f))
                    g.FillRectangle(b, 0, 0, w, h);
                float big = Math.Max(w, h);
                if (P.GlowA > 0) Glow(g, new PointF(w * 0.86f, -h * 0.10f), big * 0.62f, big * 0.46f, Color.FromArgb(P.GlowA, Accent));
                if (P.GlowB > 0) Glow(g, new PointF(w * 0.04f, h * 1.06f), big * 0.52f, big * 0.38f, Color.FromArgb(P.GlowB, Partner));
                if (P.Grain > 0)
                    using (var tb = new TextureBrush(GrainTile()) { WrapMode = WrapMode.Tile })
                        g.FillRectangle(tb, 0, 0, w, h);
            }
            return bmp;
        }

        // a soft round light: strong in the middle, fading smoothly to nothing at its edge
        static void Glow(Graphics g, PointF c, float rx, float ry, Color col)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(c.X - rx, c.Y - ry, rx * 2, ry * 2);
                using (var pb = new PathGradientBrush(path))
                {
                    pb.CenterPoint = c;
                    pb.CenterColor = col;
                    pb.SurroundColors = new[] { Color.FromArgb(0, col) };
                    pb.Blend = new Blend { Factors = new[] { 0f, 0.08f, 0.3f, 0.62f, 0.88f, 1f }, Positions = new[] { 0f, 0.2f, 0.45f, 0.7f, 0.9f, 1f } };
                    g.FillPath(pb, path);
                }
            }
        }

        static Bitmap grain;
        static int grainFor = -1;
        // a 96 px tile of faint light and dark specks (the same every time, so the page never shimmers)
        static Bitmap GrainTile()
        {
            if (grain != null && grainFor == P.Grain) return grain;
            grain?.Dispose();
            var rnd = new Random(1407);
            var t = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 96; y++)
                for (int x = 0; x < 96; x++)
                {
                    int v = rnd.Next(-P.Grain, P.Grain + 1);
                    t.SetPixel(x, y, v >= 0 ? Color.FromArgb(v, 255, 255, 255) : Color.FromArgb(-v, 0, 0, 0));
                }
            grainFor = P.Grain;
            return grain = t;
        }

        // ------------------------------------------------------------ painting behind a control
        // where a control's (0,0) falls on its window's page picture, and the window itself. A scrolled panel carries the
        // picture with its content, so scrolling copies pixels that still line up.
        public static Point Origin(Control c, out Control top)
        {
            int x = 0, y = 0;
            Control k = c;
            while (true)
            {
                if (k is ScrollableControl sc && sc.AutoScroll && !(k is Form)) { x -= sc.AutoScrollPosition.X; y -= sc.AutoScrollPosition.Y; }
                if (k is Form || k.Parent == null) break;
                x += k.Left; y += k.Top;
                k = k.Parent;
            }
            top = k;
            return new Point(x, y);
        }

        // paints what lies behind a control: the page's gradient, plus a card's glass when the control sits on a card.
        // false when the key is a plain colour (the caller paints that as before).
        public static bool Backdrop(Graphics g, Control c, Color key, Rectangle area)
        {
            if (!IsSurface(key)) return false;
            if (area.Width <= 0 || area.Height <= 0) return true;
            try
            {
                var o = Origin(c, out var top);
                var size = top is Form f ? f.ClientSize : top.Size;
                DrawCanvas(g, size, area, o);
                var glass = Glass(key);
                if (glass != key) using (var b = new SolidBrush(glass)) g.FillRectangle(b, area);
            }
            catch { try { using (var b = new SolidBrush(key)) g.FillRectangle(b, area); } catch { } }   // painting never throws
            return true;
        }

        // the whole background of an owner-drawn control: its surface, or its plain colour
        public static void Back(Graphics g, Control c) => Back(g, c, c.BackColor);
        public static void Back(Graphics g, Control c, Color key)
        {
            var r = new Rectangle(0, 0, c.Width, c.Height);
            if (!Backdrop(g, c, key, r)) using (var b = new SolidBrush(key)) g.FillRectangle(b, r);
        }

        // ------------------------------------------------------------ glass, light and the juice
        // a card: a pane of tinted glass over the page's gradient, with a lit top edge
        public static void Tile(Graphics g, RectangleF r, Color c, float rad, float scale)
        {
            Fill(g, r, c, rad);
            Lit(g, r, rad, scale);
        }

        // the edge round a raised surface: brighter along the top, as if lit from above
        public static void Lit(Graphics g, RectangleF r, float rad, float scale) => Lit(g, r, rad, scale, P.EdgeTop, P.EdgeBottom);
        public static void Lit(Graphics g, RectangleF r, float rad, float scale, Color top, Color bottom)
        {
            if (r.Width < 2 || r.Height < 2 || (top.A == 0 && bottom.A == 0)) return;
            var e = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var p = Round(e, Math.Max(0, rad - 0.5f)))
            using (var b = new LinearGradientBrush(new RectangleF(e.X, e.Y - 1, e.Width, e.Height + 2), top, bottom, 90f))
            using (var pen = new Pen(b, Math.Max(1, scale >= 1.75f ? 1.25f : 1f)))
                g.DrawPath(pen, p);
        }

        // a primary button, an on switch, the chosen filter: the accent as a gradient, brighter at the top, with a lit rim
        public static void AccentFill(Graphics g, RectangleF r, float rad, double hover = 0, int alpha = 255, Color? accent = null)
        {
            if (r.Width < 1 || r.Height < 1) return;
            var a = accent ?? Accent;
            var top = Mix(a, Color.White, (float)(0.20 + 0.10 * hover));
            var bottom = Mix(a, Color.Black, (float)(0.06 - 0.04 * hover));
            using (var p = Round(r, rad))
            using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(alpha, top), Color.FromArgb(alpha, bottom), 90f))
                g.FillPath(b, p);
            if (r.Height >= 6 && alpha > 200)
            {
                var e = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
                using (var p = Round(e, Math.Max(0, rad - 0.5f)))
                using (var b = new LinearGradientBrush(new RectangleF(e.X, e.Y - 1, e.Width, e.Height + 2), Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                using (var pen = new Pen(b, 1f))
                    g.DrawPath(pen, p);
            }
        }

        // a soft light round a shape, drawn behind it (the chosen page's pill, hovered primaries, a focused field)
        public static void Halo(Graphics g, RectangleF r, float rad, Color c, float spread, int alpha)
        {
            for (int i = 3; i >= 1; i--)
            {
                float d = spread * i / 3f;
                var e = RectangleF.Inflate(r, d, d);
                Fill(g, e, Color.FromArgb(Math.Max(0, Math.Min(255, alpha / (i + 1))), c), rad + d);
            }
        }

        // a sunken well: switch tracks, the theme picker's groove, the scroll bar's track
        public static void Well(Graphics g, RectangleF r, float rad, float scale)
        {
            Fill(g, r, P.Well, rad);
            if (r.Width < 2 || r.Height < 2) return;
            var e = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var p = Round(e, Math.Max(0, rad - 0.5f)))
            using (var b = new LinearGradientBrush(new RectangleF(e.X, e.Y - 1, e.Width, e.Height + 2), IsLight ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(70, 0, 0, 0), IsLight ? Color.FromArgb(150, 255, 255, 255) : Color.FromArgb(22, 255, 255, 255), 90f))
            using (var pen = new Pen(b, Math.Max(1, scale)))
                g.DrawPath(pen, p);
        }
    }

    // a panel on the page's gradient (the settings pages scroll it with their content)
    class SPanel : Panel
    {
        public SPanel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, BackColor, ClientRectangle)) base.OnPaintBackground(e); }
    }
}
