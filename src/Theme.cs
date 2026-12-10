using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pulp
{
    static class Theme
    {
        // ---------------------------------------------------------------- palettes: Dark (default), OLED, Light (theme= in settings.ini)
        public static Palette P { get; private set; } = Palette.Dark;
        public static ThemeMode Mode => P.Mode;
        public static bool IsLight => P.Mode == ThemeMode.Light;

        public static Color Bg => P.Bg;               // window canvas
        public static Color Nav => P.Nav;             // settings side menu
        public static Color NavHover => P.NavHover;
        public static Color Card => P.Card;           // selected row, buttons, active nav item
        public static Color CardSoft => P.CardSoft;   // row hover
        public static Color CardHi => P.CardHi;       // button hover
        public static Color CardHover => P.CardHover; // icon button hover, pressed / selected button
        public static Color ChipHover => P.ChipHover; // soft fill behind a filter or the Keep on top button under the mouse
        public static Color Field => P.Field;         // search box, text boxes
        public static Color FieldReadOnly => P.FieldReadOnly;
        public static Color ThumbBg => P.ThumbBg;     // behind image thumbnails
        public static Color Border => P.Border;
        public static Color FocusEdge => P.FocusEdge; // search box outline while typing
        public static Color Hairline => P.Hairline;   // 1px edge round cards and buttons (OLED, Light); empty = none (Dark)
        public static Color ScrollThumb => P.ScrollThumb;
        public static Color Text => P.Text;
        public static Color Sub => P.Sub;
        public static Color Dim => P.Dim;
        public static Color Red => P.Red;
        public static Color DangerText => P.DangerText;
        public static Color MenuBack => P.MenuBack;
        public static Color MenuHi => P.MenuHi;
        public static Color MenuSep => P.MenuSep;
        public static Color CardTop => P.CardTop;
        public static Color CardBot => P.CardBot;
        public static Color CardSoftTop => P.CardSoftTop;
        public static Color CardSoftBot => P.CardSoftBot;
        public static Color PopupTop => P.PopupTop;
        public static Color PopupBot => P.PopupBot;
        public static Color RimTop => P.RimTop;
        public static Color RimBot => P.RimBot;
        public static Color HoverRimTop => P.HoverRimTop;
        public static Color HoverRimBot => P.HoverRimBot;
        public static Color PopupRimTop => P.PopupRimTop;
        public static Color PopupRimBot => P.PopupRimBot;
        public static Color FieldTop => P.FieldTop;
        public static Color FieldBot => P.FieldBot;
        public static Color FieldRimTop => P.FieldRimTop;
        public static Color FieldRimBot => P.FieldRimBot;
        public static Color HoverPill => P.HoverPill;
        // everything below follows the accent the user picked, so it is worked out on every use, never stored
        public static Color SelTint => Color.FromArgb(IsLight ? 18 : Mode == ThemeMode.Oled ? 24 : 20, Accent);   // wash over a selected row
        public static Color SelRimTop => Color.FromArgb(IsLight ? 125 : Mode == ThemeMode.Oled ? 125 : 110, AccentText);   // its rim
        public static Color SelRimBot => Color.FromArgb(IsLight ? 60 : 38, AccentText);
        public static Color HoverWash => Color.FromArgb(IsLight ? 32 : 36, Accent);   // under the mouse: filters, buttons, menus
        public static Color CheckerA => P.CheckerA;
        public static Color CheckerB => P.CheckerB;
        // text and knobs drawn on an accent fill: dynamically chosen for maximum WCAG contrast
        public static Color Ink { get; private set; } = ContrastInk(DefaultAccent);
        public static Color KnobOn => Ink;

        // brand: option A "Slice" (tangerine) is the default accent; users can pick any preset or custom colour.
        public static readonly Color DefaultAccent = Color.FromArgb(255, 138, 61);   // #FF8A3D
        public static Color Accent { get; private set; } = DefaultAccent;
        public static Color AccentHover { get; private set; } = Mix(DefaultAccent, Color.White, 0.22f);
        public static Color AccentSoft { get; private set; } = Color.FromArgb(40, DefaultAccent);
        public static bool IsDefaultAccent => Accent.ToArgb() == DefaultAccent.ToArgb();

        // the logo gradient: tangerine keeps the original colours, any other accent makes them from that colour
        static readonly Color SliceLogoA = Color.FromArgb(224, 72, 11);              // #E0480B
        static readonly Color SliceLogoB = Color.FromArgb(255, 174, 69);             // #FFAE45
        public static Color LogoA => IsDefaultAccent ? SliceLogoA : Mix(Accent, Color.Black, 0.55f);
        public static Color LogoB => IsDefaultAccent ? SliceLogoB : Mix(Accent, Color.White, 0.08f);

        public static readonly Color[] Presets =
        {
            DefaultAccent,                      // tangerine (Pulp default)
            Color.FromArgb(217, 154, 98),       // cocoa
            Color.FromArgb(76, 168, 255),       // blue
            Color.FromArgb(61, 219, 176),       // mint
            Color.FromArgb(95, 208, 104),       // green
            Color.FromArgb(242, 193, 78),       // honey
            Color.FromArgb(208, 100, 74),       // terracotta
            Color.FromArgb(242, 95, 92),        // cherry
            Color.FromArgb(255, 92, 158),       // pink
            Color.FromArgb(176, 124, 255),      // ube
            Color.FromArgb(200, 200, 200),      // silver
        };

        // accent used as text or a thin glyph: adapted so it stays readable on Light and Dark/OLED surfaces
        public static Color AccentText
        {
            get
            {
                double lum = RelativeLuminance(Accent);
                if (IsLight) return lum > 0.25 ? Mix(Accent, Color.Black, 0.45f) : Mix(Accent, Color.Black, 0.22f);
                return lum < 0.08 ? Mix(Accent, Color.White, 0.35f) : Accent;
            }
        }

        public static double RelativeLuminance(Color c)
        {
            double Lin(int ch)
            {
                double v = ch / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }

        // Picks dark or light ink with the highest WCAG contrast ratio on top of bg
        public static Color ContrastInk(Color bg) =>
            RelativeLuminance(bg) > 0.179 ? Color.FromArgb(22, 22, 22) : Color.FromArgb(245, 245, 245);

        public static void SetAccent(Color c)
        {
            c = Color.FromArgb(255, c.R, c.G, c.B);
            Accent = c;
            AccentHover = Mix(c, Color.White, 0.22f);
            AccentSoft = Color.FromArgb(40, c);
            Ink = ContrastInk(c);
        }

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        public static bool TryHex(string s, out Color c)
        {
            c = DefaultAccent;
            s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
            c = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
            return true;
        }

        public static void Disc(Graphics g, PointF center, float radius, Color c)
        {
            if (radius <= 0.2f) return;
            using (var b = new SolidBrush(c))
                g.FillEllipse(b, center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
        }

        public static Color Mix(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public static ThemeMode ParseMode(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "oled": return ThemeMode.Oled;
                case "light": return ThemeMode.Light;
                default: return ThemeMode.Dark;
            }
        }

        public static string ModeName(ThemeMode m) => m == ThemeMode.Oled ? "oled" : m == ThemeMode.Light ? "light" : "dark";

        public static void SetMode(ThemeMode m) => P = Palette.For(m);

        // a native control's colour under the old palette -> the same role under the current one (live switching)
        public static Color Remap(Color c, Palette from, Color accentTextBefore)
        {
            if (c.IsEmpty || c.A < 255) return c;
            int v = c.ToArgb();
            if (v == from.Bg.ToArgb()) return Bg;
            if (v == from.Card.ToArgb()) return Card;
            if (v == from.CardSoft.ToArgb()) return CardSoft;
            if (v == from.Text.ToArgb()) return Text;
            if (v == from.Sub.ToArgb()) return Sub;
            if (v == from.Dim.ToArgb()) return Dim;
            if (v == from.Field.ToArgb()) return Field;
            if (v == from.FieldReadOnly.ToArgb()) return FieldReadOnly;
            if (v == from.Red.ToArgb()) return Red;
            if (v == accentTextBefore.ToArgb()) return AccentText;
            return c;
        }

        public static void Recolour(Control c, Palette from, Color accentTextBefore)
        {
            c.BackColor = Remap(c.BackColor, from, accentTextBefore);
            c.ForeColor = Remap(c.ForeColor, from, accentTextBefore);
            foreach (Control k in c.Controls) Recolour(k, from, accentTextBefore);
        }

        // Windows 11 title bar. Dark keeps each window's old look: the history window sets its caption
        // and border (darkCaption / darkBorder), the settings window leaves them to Windows.
        public static void ApplyTitleBar(IntPtr h, Color? darkCaption = null, Color? darkBorder = null)
        {
            if (h == IntPtr.Zero) return;
            try
            {
                const int Default = unchecked((int)0xFFFFFFFF);   // DWMWA_COLOR_DEFAULT
                int dark = IsLight ? 0 : 1;
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                int cap, border;
                switch (Mode)
                {
                    case ThemeMode.Oled: cap = 0x000000; border = ColorRef(Hairline); break;   // black caption, #1F1F24 outline
                    case ThemeMode.Light: cap = 0x00F3F3F3; border = 0x00E0E0E0; break;
                    default:
                        cap = darkCaption.HasValue ? ColorRef(darkCaption.Value) : Default;
                        border = darkBorder.HasValue ? ColorRef(darkBorder.Value) : Default;
                        break;
                }
                Native.DwmSetWindowAttribute(h, 35, ref cap, 4);               // DWMWA_CAPTION_COLOR
                Native.DwmSetWindowAttribute(h, 34, ref border, 4);            // DWMWA_BORDER_COLOR
                int text = IsLight ? 0x001B1B1B : Default;                     // DWMWA_TEXT_COLOR
                Native.DwmSetWindowAttribute(h, 36, ref text, 4);
            }
            catch { }
        }

        public static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

        // OLED / Light: the title bar is the window's own colour, so a hairline marks where it ends
        public static void DrawTopLine(Graphics g, int width, float scale)
        {
            if (Hairline == Color.Empty) return;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;   // a crisp 1px line, not two half-tone rows
            using (var b = new SolidBrush(Hairline)) g.FillRectangle(b, 0, 0, width, Math.Max(1, (int)Math.Round(scale)));
            g.SmoothingMode = old;
        }

        // 1px edge inside r on OLED / Light (nothing on Dark)
        public static void Edge(Graphics g, RectangleF r, float rad, float scale)
        {
            if (Hairline == Color.Empty) return;
            Stroke(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Hairline, rad, Math.Max(1, scale));
        }

        public static readonly string IconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

        // Two kinds of text, all fonts bundled inside Pulp (Fonts.cs):
        //   clipboard content (rows, previews, their grey detail lines) = Ui / UiArabic: Inter + Noto Sans Arabic
        //   the app's own words (search box, filters, footer, menus, Settings) = Lexend
        // Sizes are in points at a scale (1 = 96 dpi, times zoom in the history window); fonts are cached and shared.
        public static Font Ui(Weight w, float pt, float scale) => Fonts.Get(w, pt, scale);
        public static Font UiArabic(Weight w, float pt, float scale) => Fonts.Get(w, pt, scale, true);
        public static Font Lexend(Weight w, float pt, float scale) => Fonts.GetLexend(w, pt, scale);
        public static Font Icon(float pt, float scale) => Fonts.Plain(IconFont, pt, scale);
        public const float MenuPt = 10f;   // menus and tooltips: Lexend 10pt

        // grayscale antialiasing with grid fitting: no blue/orange ClearType fringes. TextRenderer (GDI)
        // follows this hint when it is handed this Graphics, so set it before drawing any text.
        public static void Crisp(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        }

        // Keep on top: two stacked windows, the front one solid. Deliberately unlike the pin used for clips.
        public static void DrawOnTopIcon(Graphics g, RectangleF box, Color c, float scale)
        {
            float u = Math.Min(box.Width, box.Height) / 16f;   // drawn on a 16-unit grid
            float x = box.X + (box.Width - 16 * u) / 2, y = box.Y + (box.Height - 16 * u) / 2;
            float w = Math.Max(1f, 1.4f * scale);
            Stroke(g, new RectangleF(x + 5.5f * u, y + 1.5f * u, 9 * u, 9 * u), c, 2 * u, w);
            Fill(g, new RectangleF(x + 1.5f * u, y + 5.5f * u, 9 * u, 9 * u), c, 2 * u);
        }

        // Segoe Fluent Icons / MDL2 glyphs
        public const string GSearch = "", GLink = "", GText = "", GFolder = "", GImage = "",
            GPin = "", GUnpin = "", GPinned = "", GDelete = "", GSave = "", GCopy = "",
            GMore = "", GPause = "", GUndo = "", GClear = "", GCheck = "";

        static bool FontExists(string name)
        {
            try { using (var f = new Font(name, 10)) return f.Name == name; } catch { return false; }
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width < 1 || r.Height < 1) return;
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, RectangleF r, Color c, float rad, float w = 1)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        // citrus wheel: rind ring + segments between spokes (R = outer radius)
        public static void DrawSlice(Graphics g, PointF c, float R, Color rind, Color seg, int spokes, float spokeW, float hole, float rotDeg = 22.5f)
        {
            float R2 = R * 0.8576f, R3 = R * 0.7636f, d = R * spokeW / 2f, rh = R * hole;
            using (var path = new GraphicsPath(FillMode.Alternate))
            {
                path.AddEllipse(c.X - R, c.Y - R, 2 * R, 2 * R);
                path.AddEllipse(c.X - R2, c.Y - R2, 2 * R2, 2 * R2);
                using (var b = new SolidBrush(rind)) g.FillPath(b, path);
            }
            using (var b = new SolidBrush(seg))
                for (int k = 0; k < spokes; k++)
                {
                    double a0 = (rotDeg + k * 360.0 / spokes) * Math.PI / 180, a1 = a0 + 2 * Math.PI / spokes;
                    var pts = new List<PointF>();
                    double o = Math.Asin(Math.Min(1, d / R3)), s0 = a0 + o, s1 = a1 - o;
                    const int N = 12;
                    for (int i = 0; i <= N; i++)
                    {
                        double t = s0 + (s1 - s0) * i / N;
                        pts.Add(new PointF(c.X + (float)(Math.Cos(t) * R3), c.Y + (float)(Math.Sin(t) * R3)));
                    }
                    double half = (a1 - a0) / 2, apex = d / Math.Sin(half);
                    if (rh <= apex) pts.Add(new PointF(c.X + (float)(Math.Cos(a0 + half) * apex), c.Y + (float)(Math.Sin(a0 + half) * apex)));
                    else
                    {
                        double oi = Math.Asin(Math.Min(1, d / rh)), i0 = a1 - oi, i1 = a0 + oi;
                        for (int i = 0; i <= N / 2; i++)
                        {
                            double t = i0 + (i1 - i0) * i / (N / 2);
                            pts.Add(new PointF(c.X + (float)(Math.Cos(t) * rh), c.Y + (float)(Math.Sin(t) * rh)));
                        }
                    }
                    g.FillPolygon(b, pts.ToArray());
                }
        }

        // app logo: squircle with a white citrus wheel. Tangerine is drawn exactly as it always was;
        // other accents are drawn 4x bigger and scaled down.
        public static void DrawLogo(Graphics g, RectangleF r)
        {
            if (IsDefaultAccent) { PaintLogo(g, r, r.Width < 40); return; }
            int px = Math.Max(8, (int)Math.Round(r.Width));
            if (logo == null || logo.Width != px || logoFor != Accent.ToArgb())
            {
                logo?.Dispose();
                logo = RenderLogo(px);
                logoFor = Accent.ToArgb();
            }
            g.DrawImage(logo, r.X, r.Y, r.Width, r.Height);
        }
        static Bitmap logo;
        static int logoFor;

        static void PaintLogo(Graphics g, RectangleF r, bool small)
        {
            using (var path = Round(r, r.Width * 0.24f))
            using (var b = new LinearGradientBrush(new PointF(r.X, r.Y), new PointF(r.Right, r.Bottom), LogoA, LogoB))
                g.FillPath(b, path);
            var c = new PointF(r.X + r.Width / 2, r.Y + r.Height / 2);
            DrawSlice(g, c, r.Width * 0.33f, Color.White, Color.White, small ? 6 : 8, small ? 0.16f : 0.103f, small ? 0f : 0.136f);
        }

        // the logo in the current accent at px by px, drawn at 4x for smooth edges. The caller disposes it.
        public static Bitmap RenderLogo(int px)
        {
            using (var big = new Bitmap(px * 4, px * 4))
            {
                using (var g = Graphics.FromImage(big))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    PaintLogo(g, new RectangleF(0, 0, px * 4, px * 4), px < 40);
                }
                var small = new Bitmap(px, px);
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(big, new Rectangle(0, 0, px, px));
                }
                return small;
            }
        }

        // a new window icon in the current accent, or null for tangerine (windows then use the exe's own icon).
        // Whoever asks owns it and disposes it.
        public static System.Drawing.Icon NewAccentIcon(int px = 64)
        {
            if (IsDefaultAccent) return null;
            using (var bmp = RenderLogo(px))
            {
                IntPtr h = bmp.GetHicon();
                try { using (var tmp = System.Drawing.Icon.FromHandle(h)) return (System.Drawing.Icon)tmp.Clone(); }
                finally { Native.DestroyIcon(h); }
            }
        }
    }

    // keeps one window's title bar, taskbar and Alt+Tab icon in the accent colour.
    // Each window owns its copies, so closing one never takes another's icon with it.
    sealed class WindowIcon : IDisposable
    {
        const int WM_SETICON = 0x0080;
        Icon own, small;

        public void Apply(Form f, Icon original)
        {
            Icon next = null, nextSmall = null;
            try
            {
                next = Theme.NewAccentIcon();
                if (next != null) nextSmall = Theme.NewAccentIcon(Math.Max(16, SystemInformation.SmallIconSize.Width));
                else next = (Icon)original.Clone();   // tangerine: this window's copy of the exe's own icon
            }
            catch (Exception ex) { Log.Crash(ex); }   // the original icon is a fine fallback
            Icon oldOwn = own, oldSmall = small;
            own = next;
            small = nextSmall;
            f.Icon = next ?? original;
            Push(f);
            oldOwn?.Dispose();   // only after the window has let go of them
            oldSmall?.Dispose();
        }

        // tells Windows directly, so the taskbar button changes at once. Also needed when the window handle is made.
        public void Push(Form f)
        {
            if (!f.IsHandleCreated || f.Icon == null) return;
            Native.SendMessage(f.Handle, WM_SETICON, (IntPtr)1 /* ICON_BIG */, f.Icon.Handle);
            Native.SendMessage(f.Handle, WM_SETICON, IntPtr.Zero /* ICON_SMALL */, (small ?? f.Icon).Handle);
        }

        public void Dispose() { own?.Dispose(); small?.Dispose(); own = small = null; }
    }

    enum ThemeMode { Dark, Oled, Light }

    // every colour the UI draws with, per theme (1.5.0 look: deeper Dark, one secondary text colour)
    sealed class Palette
    {
        public ThemeMode Mode;
        public Color Bg, Nav, NavHover, Card, CardSoft, CardHi, CardHover, ChipHover, Field, FieldReadOnly, ThumbBg,
            Border, FocusEdge, Hairline, ScrollThumb, Text, Sub, Dim, Red, DangerText, MenuBack, MenuHi, MenuSep,
            CardTop, CardBot, CardSoftTop, CardSoftBot, PopupTop, PopupBot,
            RimTop, RimBot, HoverRimTop, HoverRimBot, PopupRimTop, PopupRimBot,
            FieldTop, FieldBot, FieldRimTop, FieldRimBot, HoverPill, CheckerA, CheckerB;

        static Color H(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static readonly Palette Dark = new Palette
        {
            Mode = ThemeMode.Dark,
            Bg = H(0x181818), Nav = H(0x141414), NavHover = H(0x1E1E1E), Card = H(0x282828), CardSoft = H(0x202020), CardHi = H(0x323232), CardHover = H(0x383838),
            ChipHover = H(0x262626), Field = H(0x262626), FieldReadOnly = H(0x1F1F1F), ThumbBg = H(0x0E0E0E),
            Border = H(0x3A3A3A), FocusEdge = H(0x4A4A4A), Hairline = Color.Empty, ScrollThumb = H(0x3C3C3C),
            Text = H(0xE6E6E6), Sub = H(0xA8A8A8), Dim = H(0xA8A8A8), Red = Color.FromArgb(240, 96, 96), DangerText = Color.FromArgb(255, 140, 140),
            MenuBack = H(0x232323), MenuHi = H(0x343434), MenuSep = H(0x3A3A3A),
            CardTop = H(0x2D2D2D), CardBot = H(0x242424), CardSoftTop = H(0x242424), CardSoftBot = H(0x1E1E1E),
            PopupTop = Color.FromArgb(246, 39, 39, 41), PopupBot = Color.FromArgb(246, 28, 28, 30),
            RimTop = Color.FromArgb(30, 255, 255, 255), RimBot = Color.FromArgb(8, 255, 255, 255),
            HoverRimTop = Color.FromArgb(18, 255, 255, 255), HoverRimBot = Color.FromArgb(4, 255, 255, 255),
            PopupRimTop = Color.FromArgb(48, 255, 255, 255), PopupRimBot = Color.FromArgb(14, 255, 255, 255),
            FieldTop = H(0x222222), FieldBot = H(0x282828), FieldRimTop = Color.FromArgb(16, 255, 255, 255), FieldRimBot = Color.FromArgb(26, 255, 255, 255),
            HoverPill = Color.FromArgb(22, 255, 255, 255),
            CheckerA = H(0x1A1A1A), CheckerB = H(0x242424),
        };

        // Discord Onyx style (same as Minibar): pure black canvas, near-black raised surfaces, #1F1F24 hairlines
        public static readonly Palette Oled = new Palette
        {
            Mode = ThemeMode.Oled,
            Bg = H(0x000000), Nav = H(0x000000), NavHover = H(0x0D0D10), Card = H(0x131316), CardSoft = H(0x0B0B0D), CardHi = H(0x1A1A1E), CardHover = H(0x222228),
            ChipHover = H(0x131316), Field = H(0x131316), FieldReadOnly = H(0x0D0D10), ThumbBg = H(0x0D0D10),
            Border = H(0x26262C), FocusEdge = H(0x3A3A42), Hairline = H(0x1F1F24), ScrollThumb = H(0x2C2C33),
            Text = H(0xE6E6E6), Sub = H(0xA8A8A8), Dim = H(0xA8A8A8), Red = Color.FromArgb(240, 96, 96), DangerText = Color.FromArgb(255, 140, 140),
            MenuBack = H(0x0D0D10), MenuHi = H(0x1C1C21), MenuSep = H(0x1F1F24),
            CardTop = H(0x17171B), CardBot = H(0x101013), CardSoftTop = H(0x101013), CardSoftBot = H(0x09090B),
            PopupTop = Color.FromArgb(248, 20, 20, 24), PopupBot = Color.FromArgb(248, 11, 11, 14),
            RimTop = Color.FromArgb(36, 255, 255, 255), RimBot = Color.FromArgb(12, 255, 255, 255),
            HoverRimTop = Color.FromArgb(22, 255, 255, 255), HoverRimBot = Color.FromArgb(8, 255, 255, 255),
            PopupRimTop = Color.FromArgb(54, 255, 255, 255), PopupRimBot = Color.FromArgb(18, 255, 255, 255),
            FieldTop = H(0x101013), FieldBot = H(0x151519), FieldRimTop = Color.FromArgb(22, 255, 255, 255), FieldRimBot = Color.FromArgb(32, 255, 255, 255),
            HoverPill = Color.FromArgb(24, 255, 255, 255),
            CheckerA = H(0x0E0E11), CheckerB = H(0x18181D),
        };

        // Windows 11 Fluent light (same as Minibar): #F3F3F3 canvas, white raised surfaces, #E0E0E0 hairlines
        public static readonly Palette Light = new Palette
        {
            Mode = ThemeMode.Light,
            Bg = H(0xF3F3F3), Nav = H(0xEDEDED), NavHover = H(0xE4E4E4), Card = H(0xFFFFFF), CardSoft = H(0xF9F9F9), CardHi = H(0xF9F9F9), CardHover = H(0xEDEDED),
            ChipHover = H(0xE6E6E6), Field = H(0xFFFFFF), FieldReadOnly = H(0xF9F9F9), ThumbBg = H(0xE4E4E4),
            Border = H(0xD6D6D6), FocusEdge = H(0xA0A0A0), Hairline = H(0xE0E0E0), ScrollThumb = H(0xC0C0C0),
            Text = H(0x1B1B1B), Sub = H(0x4A4A4A), Dim = H(0x4A4A4A), Red = H(0xC42B1C), DangerText = H(0xC42B1C),
            MenuBack = H(0xFFFFFF), MenuHi = H(0xEDEDED), MenuSep = H(0xE0E0E0),
            CardTop = H(0xFFFFFF), CardBot = H(0xF8F8F8), CardSoftTop = H(0xFAFAFA), CardSoftBot = H(0xF4F4F4),
            PopupTop = Color.FromArgb(250, 255, 255, 255), PopupBot = Color.FromArgb(250, 246, 246, 248),
            RimTop = Color.FromArgb(26, 0, 0, 0), RimBot = Color.FromArgb(34, 0, 0, 0),
            HoverRimTop = Color.FromArgb(20, 0, 0, 0), HoverRimBot = Color.FromArgb(24, 0, 0, 0),
            PopupRimTop = Color.FromArgb(34, 0, 0, 0), PopupRimBot = Color.FromArgb(46, 0, 0, 0),
            FieldTop = H(0xFCFCFC), FieldBot = H(0xFFFFFF), FieldRimTop = Color.FromArgb(36, 0, 0, 0), FieldRimBot = Color.FromArgb(24, 0, 0, 0),
            HoverPill = Color.FromArgb(16, 0, 0, 0),
            CheckerA = H(0xE6E6E6), CheckerB = H(0xF5F5F5),
        };

        public static Palette For(ThemeMode m) => m == ThemeMode.Oled ? Oled : m == ThemeMode.Light ? Light : Dark;
    }

    static class TrayArt
    {
        // accent rind + white segments; grey rind while paused
        public static Icon Render(bool paused)
        {
            int sz = SystemInformation.SmallIconSize.Width;
            if (sz < 16) sz = 16;
            int big = sz * 4;
            using (var hi = new Bitmap(big, big))
            using (var bmp = new Bitmap(sz, sz))
            {
                using (var g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    Color rind = paused ? Color.FromArgb(150, 150, 150) : Theme.Accent;
                    Color seg = paused ? Color.FromArgb(200, 200, 200) : Color.White;
                    Theme.DrawSlice(g, new PointF(big / 2f, big / 2f), big * 0.48f, rind, seg, 6, 0.182f, 0f);
                }
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(hi, new Rectangle(0, 0, sz, sz));
                }
                IntPtr h = bmp.GetHicon();
                using (var tmp = Icon.FromHandle(h))
                {
                    var ico = (Icon)tmp.Clone();
                    Native.DestroyIcon(h);
                    return ico;
                }
            }
        }
    }

    // ---------------------------------------------------------------- dark menu
    class DarkColors : ProfessionalColorTable
    {
        static Color Back => Theme.MenuBack;
        static Color Hi => Theme.MenuHi;
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Hi;
        public override Color MenuItemSelected => Hi;
        public override Color MenuItemSelectedGradientBegin => Hi;
        public override Color MenuItemSelectedGradientEnd => Hi;
        public override Color MenuItemPressedGradientBegin => Hi;
        public override Color MenuItemPressedGradientEnd => Hi;
        public override Color SeparatorDark => Theme.MenuSep;
        public override Color SeparatorLight => Back;
        public override Color CheckBackground => Back;
        public override Color CheckSelectedBackground => Hi;
        public override Color CheckPressedBackground => Hi;
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            e.TextColor = e.Item.Enabled ? (e.Item is ToolStripMenuItem mi && mi.ShortcutKeyDisplayString == e.Text ? Theme.Dim : Theme.Text) : Theme.Dim;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Sub;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float scale = e.Item.Font.Size / Fonts.Px(Theme.MenuPt, 1f);   // menu fonts are made in pixels at the window's scale
            TextRenderer.DrawText(e.Graphics, Theme.GCheck, Theme.Icon(9f, scale), e.ImageRectangle, Theme.AccentText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
