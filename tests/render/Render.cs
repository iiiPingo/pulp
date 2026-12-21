using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using Pulp;

// Windows checks + pictures. The App is made without its constructor, so no history, tray, hotkey or
// settings.ini is touched; the sample picture lives in a temporary folder.
//   PulpRender.exe <out dir>
// Writes <theme>-1-history.png, -2-general.png, -3-links.png for Dark / OLED / Light, plus:
//   screen-dark.png / screen-dark-zoom.png   a real screenshot (on screen) and a zoomed crop to check for colour fringes
//   dpi-200-*.png                             after a simulated move to a 200% monitor
//   narrow-zoom150.png                        minimum width at 150% zoom (filters wrap, nothing hidden)
static class PulpRender
{
    static int fails;
    // --pictures: only the window pictures (off Windows, under Mono + Xvfb: GDI face names, real screenshots and
    // DPI messages need Windows, so those checks are skipped)
    static bool pictures;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static string tmp;

    [STAThread]
    static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : "render";
        Directory.CreateDirectory(dir);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        pictures = args.Contains("--pictures");
        try { return Run(dir); }
        finally { try { if (tmp != null) Directory.Delete(tmp, true); } catch { } }
    }

    static int Run(string dir)
    {
        // ---- logic
        Check(Theme.ParseMode("oled") == ThemeMode.Oled && Theme.ParseMode(" Light ") == ThemeMode.Light, "theme= values read");
        Check(Theme.ParseMode("") == ThemeMode.Dark && Theme.ParseMode("purple") == ThemeMode.Dark && Theme.ParseMode(null) == ThemeMode.Dark, "missing or unknown theme = dark");
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode))) Check(Theme.ParseMode(Theme.ModeName(m)) == m, "round trip " + m);
        Func<Color, int, bool> hex = (c, v) => (c.ToArgb() & 0xFFFFFF) == v;
        var d = Palette.Dark;
        Check(hex(d.CanvasTop, 0x1E1C27) && hex(d.CanvasBottom, 0x0E0D13) && hex(d.Text, 0xF5F4F8) && hex(d.Field, 0x121118), "Dark: the premium gradient page (#1E1C27 to #0E0D13)");
        var o = Palette.Oled;
        Check(hex(o.CanvasTop, 0) && hex(o.CanvasBottom, 0) && o.Grain == 0, "OLED: pure black page, no grain");
        var l = Palette.Light;
        Check(hex(l.Text, 0x18181D) && hex(l.Sub, 0x4A4954), "Light: dark text #18181D, secondary #4A4954");
        foreach (var p in new[] { d, o, l })
            foreach (var bg in new[] { p.CanvasTop, p.CanvasBottom, p.Bg })
                Check(Contrast(p.Sub, bg) >= 4.5 && Contrast(p.Text, bg) >= 7, p.Mode + ": text and secondary text are readable on the page (" + Contrast(p.Sub, bg).ToString("0.0") + ":1)");
        Theme.SetMode(ThemeMode.Dark);
        Check(Theme.AccentText.ToArgb() == Theme.Accent.ToArgb(), "accent text unchanged on Dark");
        Theme.SetMode(ThemeMode.Light);
        Check(Theme.AccentText.ToArgb() != Theme.Accent.ToArgb() && Theme.AccentText.R < 160, "accent text darker on Light");
        foreach (var p in new[] { Palette.Dark, Palette.Oled, Palette.Light })
            foreach (var fld in typeof(Palette).GetFields())
                if (fld.FieldType == typeof(Color) && fld.Name != "Hairline")
                    Check(!((Color)fld.GetValue(p)).IsEmpty, p.Mode + "." + fld.Name + " set");
        Check(Fonts.Family(Fonts.SansMedium) != null && Fonts.Family(Fonts.SansSemi) != null && Fonts.Family(Fonts.Sans) != null
            && Fonts.Family(Fonts.ArabicMedium) != null && Fonts.Family(Fonts.ArabicSemi) != null && Fonts.Family(Fonts.Arabic) != null, "all six bundled faces load by name on Windows");
        if (!pictures)
        foreach (Weight w in Enum.GetValues(typeof(Weight)))
            foreach (bool ar in new[] { false, true })
            {
                string face = GdiFace(Fonts.Get(w, 12f, 1f, ar));
                Check(face == Fonts.FamilyFor(w, ar), "GDI (TextRenderer, text boxes) uses the bundled " + Fonts.FamilyFor(w, ar) + " (got " + face + ")");
            }

        // ---- pictures
        var app = MakeApp();
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
        {
            Theme.SetMode(m);
            string n = Theme.ModeName(m);
            Save(Panel(app), dir, n + "-1-history");
            using (var sf = new SettingsForm(app, "General")) { sf.CreateControl(); Save(Snap(sf), dir, n + "-2-general"); }
            using (var sf = new SettingsForm(app, "Link cleaner")) { sf.CreateControl(); Save(Snap(sf), dir, n + "-3-links"); }
            using (var sf = new SettingsForm(app, "History")) { sf.CreateControl(); Save(Snap(sf), dir, n + "-4-historypage"); }
        }

        // the Fizz / Echoa style pickers, and every zoom step
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
        {
            Theme.SetMode(m);
            using (var cp = new ColorPickerForm(1f, Theme.Accent)) { cp.CreateControl(); Save(Snap(cp), dir, Theme.ModeName(m) + "-5-colourpicker"); }
        }
        Theme.SetMode(ThemeMode.Dark);
        foreach (int z in new[] { 80, 150 })
        {
            app.S.Zoom = z;
            Save(Panel(app), dir, "dark-zoom" + z + "-history");
            using (var sf = new SettingsForm(app, "General")) { sf.CreateControl(); Save(Snap(sf), dir, "dark-zoom" + z + "-general"); }
        }
        app.S.Zoom = 100;
        Centring(app);

        // Keep on top: accent button + window above others
        Theme.SetMode(ThemeMode.Dark);
        app.S.KeepOnTop = true;
        {
            var p = MakePanel(app);
            Check(p.TopMost, "Keep on top on: the window is topmost");
            p.SetKeepOnTop(false);
            Check(!p.TopMost, "Keep on top off: not topmost");
            p.SetKeepOnTop(true);
            Save(Snap(p), dir, "dark-ontop");
            p.Dispose();
        }
        app.S.KeepOnTop = false;

        if (pictures) { Console.WriteLine("pictures only"); return 0; }
        LiveSwitch(app, dir);
        Fringes(app, dir);
        DpiChange(app, dir);
        Narrow(app, dir);
        SharpThumbs(app);
        SearchFontChecks(app, dir);

        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetTextFace(IntPtr dc, int n, System.Text.StringBuilder sb);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    // the face GDI actually picks for this Font (what TextRenderer and native text boxes draw with)
    static string GdiFace(Font f)
    {
        using (var b = new Bitmap(4, 4)) using (var g = Graphics.FromImage(b))
        {
            IntPtr dc = g.GetHdc(), hf = f.ToHfont();
            try
            {
                IntPtr old = SelectObject(dc, hf);
                var sb = new System.Text.StringBuilder(64);
                GetTextFace(dc, 64, sb);
                SelectObject(dc, old);
                return sb.ToString();
            }
            finally { DeleteObject(hf); g.ReleaseHdc(dc); }
        }
    }

    // ------------------------------------------------------------ a fake app with a sample picture
    static App MakeApp()
    {
        var app = (App)FormatterServices.GetUninitializedObject(typeof(App));
        typeof(App).GetField("S", F).SetValue(app, new Settings());
        tmp = Path.Combine(Path.GetTempPath(), "PulpRender-" + Guid.NewGuid().ToString("N"));
        var store = (Store)FormatterServices.GetUninitializedObject(typeof(Store));
        string img = Path.Combine(tmp, "images"), th = Path.Combine(tmp, "thumbs");
        Directory.CreateDirectory(img); Directory.CreateDirectory(th);
        typeof(Store).GetField("Dir", F).SetValue(store, tmp);
        typeof(Store).GetField("ImgDir", F).SetValue(store, img);
        typeof(Store).GetField("ThumbDir", F).SetValue(store, th);
        using (var b = Landscape(1920, 1080))
        {
            b.Save(Path.Combine(img, "sample.png"), ImageFormat.Png);
            using (var t = ImageTools.Thumb(b, 256, 160)) t.Save(Path.Combine(th, "sample.png"), ImageFormat.Png);
        }
        typeof(App).GetProperty("Store", F).SetValue(app, store);
        return app;
    }

    static Bitmap Landscape(int w, int h)
    {
        var b = new Bitmap(w, h);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(70, 104, 150));
            using (var br = new SolidBrush(Color.FromArgb(52, 122, 82)))
                g.FillPolygon(br, new[] { new PointF(0, h), new PointF(w * 0.36f, h * 0.38f), new PointF(w * 0.72f, h) });
            using (var br = new SolidBrush(Color.FromArgb(250, 190, 80))) g.FillEllipse(br, w * 0.70f, h * 0.12f, h * 0.22f, h * 0.22f);
        }
        return b;
    }

    static PulpPanel MakePanel(App app, Size? client = null)
    {
        var p = new PulpPanel(app);
        if (client.HasValue) { p.MinimumSize = Size.Empty; p.ClientSize = client.Value; }
        p.CreateControl();
        long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        long today = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var rows = new List<Item>
        {
            new Item { Id = 1, Kind = Kind.Text, Ts = now - 20000, Preview = "Meeting moved to Sunday at 6:30 PM", App = "Discord", Lines = 1, Len = 34 },
            new Item { Id = 2, Kind = Kind.Link, Ts = now - 180000, Preview = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", App = "Chrome", Original = "https://www.youtube.com/watch?v=dQw4w9WgXcQ&si=abc" },
            new Item { Id = 3, Kind = Kind.Text, Ts = now - 720000, Preview = "هلا والله، متى تبي نلعب اليوم؟", App = "Discord", Lines = 1, Len = 30 },
            new Item { Id = 4, Kind = Kind.Image, Ts = now - 2 * 3600000, W = 1920, H = 1080, Bytes = 412000, App = "Snipping Tool", Img = "sample.png" },
            new Item { Id = 5, Kind = Kind.Text, Ts = now - 3 * 3600000, Preview = "public static void Main(string[] args)", App = "Code", Lines = 14, Len = 400 },
            new Item { Id = 6, Kind = Kind.Files, Ts = now - 4 * 3600000, Preview = "C:\\Users\\me\\Documents\\Assignment 3 - Final.pdf\nb\nc", Lines = 3, App = "Explorer" },
            new Item { Id = 7, Kind = Kind.Text, Ts = today - 3 * 3600000, Preview = "محاضرة الذكاء الاصطناعي الساعة ١٠", App = "Chrome", Lines = 1, Len = 33, Pinned = true },
            new Item { Id = 8, Kind = Kind.Text, Ts = today - 30 * 3600000, Preview = "اجتماع Zoom الساعة 10:30 مع فريق المشروع النهائي وبعدين نكمل الشغل على التصميم", App = "WhatsApp", Lines = 1, Len = 80 },
            new Item { Id = 9, Kind = Kind.Text, Ts = today - 50 * 3600000, Preview = "Send the slides to أحمد before the lecture", App = "Outlook", Lines = 1, Len = 42 },
        };
        typeof(PulpPanel).GetField("rows", F).SetValue(p, rows);
        typeof(PulpPanel).GetField("count", F).SetValue(p, 1248L);
        typeof(PulpPanel).GetMethod("LayoutRows", F).Invoke(p, null);
        return p;
    }

    static Bitmap Panel(App app, string hover = "row:3") { var p = MakePanel(app); Hover(p, hover); var b = Snap(p); p.Dispose(); return b; }
    static void Hover(PulpPanel p, string key) => typeof(PulpPanel).GetField("hover", F).SetValue(p, key);

    static Bitmap Snap(Form c)
    {
        // shown far off screen so child controls draw too
        c.StartPosition = FormStartPosition.Manual;
        c.ShowInTaskbar = false;
        bool linux = Environment.OSVersion.Platform != PlatformID.Win32NT;
        c.Location = linux ? new Point(0, 0) : new Point(-6000, -6000);
        if (!c.Visible) c.Show();
        Application.DoEvents();
        c.ActiveControl = null;   // focus decides the search box outline; keep every picture unfocused
        c.Refresh();
        if (linux)
        {
            // Mono's DrawToBitmap skips child controls: copy the (virtual) screen instead
            c.Activate(); c.ActiveControl = null; c.Refresh();
            for (int i = 0; i < 6; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            var shot = new Bitmap(c.ClientSize.Width, c.ClientSize.Height);
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(c.PointToScreen(Point.Empty), Point.Empty, shot.Size);
            return shot;
        }
        var b = new Bitmap(c.ClientSize.Width, c.ClientSize.Height);
        var full = new Bitmap(c.Width, c.Height);
        c.DrawToBitmap(full, new Rectangle(0, 0, c.Width, c.Height));
        var off = c.PointToScreen(Point.Empty);
        int ox = off.X - c.Bounds.X, oy = off.Y - c.Bounds.Y;
        using (var g = Graphics.FromImage(b)) g.DrawImage(full, new Rectangle(0, 0, b.Width, b.Height), new Rectangle(ox, oy, b.Width, b.Height), GraphicsUnit.Pixel);
        full.Dispose();
        return b;
    }

    // "centre text everywhere": at every zoom step, every settings row ends the same 16 px from its card's right edge,
    // a row's label and its controls share one centre line, the zoom buttons' icons are drawn (not typed), and the
    // colour picker has the same margin on the left and the right
    static void Centring(App app)
    {
        var bad = new List<string>();
        for (int z = Zoom.Min; z <= Zoom.Max; z += Zoom.StepSize)
        {
            app.S.Zoom = z;
            using (var sf = new SettingsForm(app, "General"))
            {
                sf.CreateControl();
                Snap(sf);
                float s = (float)typeof(SettingsForm).GetField("s", F).GetValue(sf);
                int inset = (int)Math.Round(16 * s);
                foreach (var card in All(sf).OfType<SettingsCard>())
                {
                    if (!card.Visible && !card.Parent.Visible) { }
                    foreach (Control c in card.Controls)
                    {
                        bool fills = (c.Anchor & AnchorStyles.Right) != 0;
                        if (fills && Math.Abs(card.Width - c.Right - inset) > 1)
                            bad.Add(z + "%: " + c.GetType().Name + " '" + c.Text + "' ends " + (card.Width - c.Right) + " px from the card edge, not " + inset);
                        if (c.Right > card.Width - inset + 1 && !(c is Label))
                            bad.Add(z + "%: " + c.GetType().Name + " '" + c.Text + "' runs past the right inset");
                    }
                    // rows: a label as tall as its row shares its centre with the controls beside it
                    foreach (Control l in card.Controls)
                    {
                        if (!(l is CrispLabel) || l.Height < (int)Math.Round(30 * s) || ((Label)l).TextAlign != System.Drawing.ContentAlignment.MiddleLeft) continue;
                        float mid = l.Top + l.Height / 2f;
                        foreach (Control c in card.Controls)
                            if (c != l && c.Left > l.Left && c.Top < l.Bottom && c.Bottom > l.Top && Math.Abs(c.Top + c.Height / 2f - mid) > 1)
                                bad.Add(z + "%: " + c.GetType().Name + " beside '" + l.Text + "' is " + (c.Top + c.Height / 2f - mid) + " px off the row's centre");
                    }
                }
                foreach (Control page in sf.Controls)
                {
                    if (!(page is SPanel)) continue;
                    page.Visible = true;
                    typeof(SettingsForm).GetMethod("LayoutSidebarDependent", F).Invoke(sf, null);
                    foreach (Control c in page.Controls)
                        if (c.Right > page.ClientSize.Width + 1) bad.Add(z + "%: '" + c.Text + "' on a settings page is wider than the page, so it would scroll sideways");
                }
                foreach (var rb in All(sf).OfType<RoundBtn>())
                {
                    var r = (RectangleF)typeof(RoundBtn).GetProperty("Circle", F).GetValue(rb);
                    if (Math.Abs(r.X + r.Width / 2f - rb.Width / 2f) > 0.6f || Math.Abs(r.Y + r.Height / 2f - rb.Height / 2f) > 0.6f || !Icons.Has(rb.Glyph))
                        bad.Add(z + "%: round button '" + rb.Glyph + "' not centred or not drawn");
                }
                var tcs = All(sf).OfType<ThemeCard>().ToList();
                if (tcs.Count == 3 && (tcs.Select(t => t.Top).Distinct().Count() != 1 || tcs.Select(t => t.Height).Distinct().Count() != 1))
                    bad.Add(z + "%: theme cards are not one even row");
                var acc = All(sf).OfType<AccentPicker>().FirstOrDefault();
                if (acc != null)
                    for (int i = 0; i <= Theme.Presets.Length; i++)
                    {
                        var b = (Rectangle)typeof(AccentPicker).GetMethod("SwatchBox", F).Invoke(acc, new object[] { i });
                        if (b.Height != acc.Height || b.Y != 0) bad.Add(z + "%: accent circle " + i + " is not on the row's centre line");
                    }
            }
        }
        app.S.Zoom = 100;
        foreach (float sc in new[] { 1f, 1.25f, 1.5f, 2f })
            using (var cp = new ColorPickerForm(sc, Theme.Accent))
            {
                var sv = (Rectangle)typeof(ColorPickerForm).GetProperty("SvRect", F).GetValue(cp);
                var hue = (Rectangle)typeof(ColorPickerForm).GetProperty("HueRect", F).GetValue(cp);
                var ap = (Rectangle)typeof(ColorPickerForm).GetProperty("ApplyRect", F).GetValue(cp);
                var sw = (Rectangle)typeof(ColorPickerForm).GetProperty("SwRect", F).GetValue(cp);
                int left = sv.X, right = cp.ClientSize.Width - hue.Right, rightB = cp.ClientSize.Width - ap.Right, rightS = cp.ClientSize.Width - sw.Right, bottom = cp.ClientSize.Height - ap.Bottom;
                if (Math.Abs(left - right) > 1 || Math.Abs(left - rightB) > 1 || Math.Abs(left - rightS) > 1 || Math.Abs(left - bottom) > 1 || Math.Abs(left - sv.Y) > 1)
                    bad.Add("colour picker at " + sc + "x: margins " + left + "/" + sv.Y + "/" + right + "/" + rightB + "/" + bottom + " are not even");
            }
        foreach (var b in bad.Distinct().Take(20)) Console.WriteLine("      " + b);
        Check(bad.Count == 0, "Settings rows and the colour picker are evenly inset and centred at every zoom from 80% to 150%");
    }

    static IEnumerable<Control> All(Control c) { foreach (Control k in c.Controls) { yield return k; foreach (var d in All(k)) yield return d; } }

    static double Contrast(Color a, Color b)
    {
        double la = Theme.RelativeLuminance(a), lb = Theme.RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    static Bitmap Save(Bitmap b, string dir, string name) { b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); return b; }

    static bool Same(Bitmap a, Bitmap b, bool report = true)
    {
        if (a.Size != b.Size) return false;
        int diff = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < a.Height; y += 2) for (int x = 0; x < a.Width; x += 2)
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb()) { diff++; x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
        if (diff > 0 && report) Console.WriteLine("      " + diff + " sampled pixels differ in " + x0 + "," + y0 + " to " + x1 + "," + y1);
        return diff == 0;
    }

    // live switch: a window made in Dark then switched must look like one made in that theme
    static void LiveSwitch(App app, string dir)
    {
        foreach (var to in new[] { ThemeMode.Oled, ThemeMode.Light })
        {
            bool sOk = false, pOk = false;
            for (int t = 0; t < 3 && !(sOk && pOk); t++)
            {
                bool last = t == 2;
                if (!sOk)
                {
                    Theme.SetMode(ThemeMode.Dark);
                    using (var sf = new SettingsForm(app, "General"))
                    {
                        sf.CreateControl();
                        var before = Theme.P; var acc = Theme.AccentText;
                        Theme.SetMode(to);
                        sf.ApplyTheme(before, acc);
                        var live = Save(Snap(sf), dir, "live-dark-to-" + Theme.ModeName(to));
                        using (var fresh = new SettingsForm(app, "General")) { fresh.CreateControl(); sOk = Same(live, Snap(fresh), last); }
                    }
                }
                if (!pOk)
                {
                    Theme.SetMode(ThemeMode.Dark);
                    var pn = MakePanel(app);
                    Hover(pn, "row:3");
                    var pb = Theme.P; var pa = Theme.AccentText;
                    Theme.SetMode(to);
                    pn.ApplyTheme(pb, pa);
                    var plive = Snap(pn); pn.Dispose();
                    pOk = Same(plive, Panel(app), last);
                }
            }
            Check(sOk, "settings window switched live from Dark to " + to + " matches a fresh one");
            Check(pOk, "history window switched live from Dark to " + to + " matches a fresh one");
        }
    }

    // a REAL screenshot from the screen: grey text must have no blue/orange ClearType fringes
    static bool HasDisplay()
    {
        try
        {
            using (var b = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(b)) g.CopyFromScreen(0, 0, 0, 0, b.Size);
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    static void Fringes(App app, string dir)
    {
        if (!HasDisplay()) { Console.WriteLine("SKIP  screen capture text checks (no display)"); return; }
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
        {
            Theme.SetMode(m);
            var p = MakePanel(app);
            Hover(p, null);
            p.StartPosition = FormStartPosition.Manual;
            p.ShowInTaskbar = false;
            p.TopMost = true;
            p.Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - p.Width - 60, Screen.PrimaryScreen.WorkingArea.Top + 40);   // away from the top-left corner (overlays)
            p.Show();
            p.Activate();
            for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
            p.ActiveControl = null;
            p.Refresh();
            Application.DoEvents();
            System.Threading.Thread.Sleep(250);   // let the compositor show the frame
            var origin = p.PointToScreen(Point.Empty);
            var shot = new Bitmap(p.ClientSize.Width, p.ClientSize.Height);
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(origin, Point.Empty, shot.Size);
            string n = Theme.ModeName(m);
            Save(shot, dir, "screen-" + n);

            // text areas only: rows' titles and grey lines, the filters (not the accent "All"), the search box and footer
            float s = (float)typeof(PulpPanel).GetField("s", F).GetValue(p);
            int S(float v) => (int)Math.Round(v * s);
            var chips = (FilterLayout.Result)typeof(PulpPanel).GetField("chips", F).GetValue(p);
            int listTop = (int)typeof(PulpPanel).GetField("listTop", F).GetValue(p);
            var zones = new List<Rectangle>
            {
                Rectangle.FromLTRB(S(78), listTop + S(2), shot.Width - S(40), listTop + S(80) * 3),   // three text rows (incl. Arabic), skipping the link icon column
                Rectangle.FromLTRB(chips.Chips[1].X, chips.Chips[1].Y, chips.Chips[5].Right, chips.Chips[5].Bottom),
                Rectangle.FromLTRB(S(60), S(20), S(300), S(50)),
                Rectangle.FromLTRB(S(16), shot.Height - S(34), S(200), shot.Height - S(4)),
            };
            // ClearType leaves blue/cyan edges on one side of every stroke (and orange on the other).
            // The UI's only coloured text is orange (accent), so any blue-leaning pixel in a text area is a fringe.
            int text = 0, coloured = 0;
            foreach (var z in zones)
                for (int y = Math.Max(0, z.Top); y < Math.Min(shot.Height, z.Bottom); y++)
                    for (int x = Math.Max(0, z.Left); x < Math.Min(shot.Width, z.Right); x++)
                    {
                        var c = shot.GetPixel(x, y);
                        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                        if (max - min <= 6 && Math.Abs(max - Theme.Bg.R) > 20) text++;
                        if (c.B - c.R > 16 || c.G - c.R > 16) coloured++;
                    }
            Check(text > 500, n + ": the screenshot has text in it (" + text + " grey text pixels)");
            Check(coloured < Math.Max(3, text / 400), n + ": no ClearType colour fringes in a real screenshot (" + coloured + " coloured pixels)");
            if (m == ThemeMode.Dark)
            {
                // zoomed crop for a person to look at: the first title, 8x, no smoothing
                var crop = new Rectangle(S(78), listTop + S(12), S(150), S(28));
                var zoom = new Bitmap(crop.Width * 8, crop.Height * 8);
                using (var g = Graphics.FromImage(zoom))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(shot, new Rectangle(0, 0, zoom.Width, zoom.Height), crop, GraphicsUnit.Pixel);
                }
                Save(zoom, dir, "screen-dark-zoom");
            }
            p.Dispose();
        }
    }

    // a move to a 200% monitor: fonts, sizes, minimum size and layout follow without a restart
    static void DpiChange(App app, string dir)
    {
        Theme.SetMode(ThemeMode.Dark);
        var p = MakePanel(app);
        Hover(p, null);
        Snap(p);
        float d0 = (float)typeof(PulpPanel).GetField("dpi", F).GetValue(p);
        var title0 = (Font)typeof(PulpPanel).GetField("fTitle", F).GetValue(p);
        var apply = typeof(PulpPanel).GetMethod("ApplyDpi", F);
        var suggested = new Rectangle(p.Left, p.Top, (int)(p.Width * 2f / d0), (int)(p.Height * 2f / d0));
        apply.Invoke(p, new object[] { 2f, (Rectangle?)suggested });
        var title1 = (Font)typeof(PulpPanel).GetField("fTitle", F).GetValue(p);
        Check(Math.Abs(title1.Size - Fonts.Px(12f, 2f)) < 0.3f && Math.Abs(title1.Size / title0.Size - 2f / d0) < 0.05f, "200%: title font remade at 32px (was " + title0.Size + ")");
        Check(p.MinimumSize == new Size(PulpPanel.BaseMinW * 2, PulpPanel.BaseMinH * 2), "200%: minimum size follows (" + p.MinimumSize + ")");
        if (suggested.Height > Screen.PrimaryScreen.Bounds.Height && Environment.GetEnvironmentVariable("CI") != null) Console.WriteLine("SKIP  200%: takes the size Windows suggests (the runner screen is shorter than that)");
        else Check(p.Bounds.Size == suggested.Size, "200%: takes the size Windows suggests");
        int listTop = (int)typeof(PulpPanel).GetField("listTop", F).GetValue(p);
        Check(listTop == 224, "200%: list starts at 224 (" + listTop + ")");
        var b = Snap(p);
        Save(b, dir, "dpi-200-history");
        apply.Invoke(p, new object[] { d0, (Rectangle?)null });
        Check((float)typeof(PulpPanel).GetField("dpi", F).GetValue(p) == d0 && p.MinimumSize.Width == (int)Math.Round(PulpPanel.BaseMinW * d0), "back to the first monitor");
        p.Dispose();

        using (var sf = new SettingsForm(app, "Link cleaner"))
        {
            sf.CreateControl();
            Snap(sf);
            var box = (DarkBox)typeof(SettingsForm).GetField("tryLink", F).GetValue(sf);
            box.Box.Text = "https://example.com/?utm_source=x";
            var tog = (Toggle)typeof(SettingsForm).GetField("tClean", F).GetValue(sf);
            tog.On = !tog.On;
            sf.Rescale(2f, null);
            box = (DarkBox)typeof(SettingsForm).GetField("tryLink", F).GetValue(sf);
            tog = (Toggle)typeof(SettingsForm).GetField("tClean", F).GetValue(sf);
            Check(box.Box.Text == "https://example.com/?utm_source=x" && tog.On != app.S.CleanLinks, "settings rebuilt at 200% keeps unsaved edits");
            // 720 x 620 at 100% (the old 700 x 590 here predates the wider window); at 200% it is twice that,
            // unless the screen is too short, where it stops 112 px (56 at 100%) short of the work area
            int workH = Screen.FromControl(sf).WorkingArea.Height;
            var want = new Size(1440, Math.Min(1240, Math.Max(720, workH - 112)));
            Check(SettingsForm.BaseW == 720 && SettingsForm.BaseH == 620 && sf.ClientSize == want,
                "settings window 720x620 at 200%, or as tall as the screen allows (want " + want + ", got " + sf.ClientSize + ")");
            Save(Snap(sf), dir, "dpi-200-settings");
        }
    }

    // minimum width at 150% zoom: filters wrap to a second line and the list moves down
    static void Narrow(App app, string dir)
    {
        Theme.SetMode(ThemeMode.Dark);
        app.S.Zoom = 150;
        var p = MakePanel(app);
        float dpi = (float)typeof(PulpPanel).GetField("dpi", F).GetValue(p);
        p.ClientSize = new Size((int)((PulpPanel.BaseMinW - 16) * dpi), p.ClientSize.Height);
        typeof(PulpPanel).GetMethod("Relayout", F).Invoke(p, null);
        var chips = (FilterLayout.Result)typeof(PulpPanel).GetField("chips", F).GetValue(p);
        var top = (Rectangle)typeof(PulpPanel).GetProperty("OnTopButton", F).GetValue(p);
        int W = p.ClientSize.Width;
        bool ok = chips.Chips.All(c => c.X >= 0 && c.Right <= W && !c.IntersectsWith(top))
            && chips.Chips.Select((c, i) => chips.Chips.Skip(i + 1).All(o => !o.IntersectsWith(c))).All(x => x);
        Check(ok, "narrowest window at 150% zoom: all six filters and Keep on top visible, no overlap (" + chips.Lines + " lines)");
        Hover(p, "chip:5");
        Save(Snap(p), dir, "narrow-zoom150");
        p.Dispose();
        app.S.Zoom = 100;
    }

    // a box bigger than the saved 256px thumbnail: a sharp copy is made from the full picture, never a stretched one
    static void SharpThumbs(App app)
    {
        var p = MakePanel(app);
        var cache = (ThumbCache)typeof(PulpPanel).GetField("thumbs", F).GetValue(p);
        var small = cache.Get("sample.png", new Size(200, 112), 1920, 1080);
        Check(small != null && small.Width == 256, "small box: the saved thumbnail, scaled down");
        var want = new Size(480, 270);
        var first = cache.Get("sample.png", want, 1920, 1080);
        Bitmap got = first;
        for (int i = 0; i < 200 && (got == null || got.Width < want.Width); i++)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
            got = cache.Get("sample.png", want, 1920, 1080);
        }
        Check(first.Width == 256, "until it is ready, the 256px thumbnail is used (drawn at its own size)");
        Check(got != null && got.Width == want.Width && got.Height == want.Height, "big box: a sharp 480x270 copy from the full picture (" + (got == null ? "none" : got.Width + "x" + got.Height) + ")");
        p.Dispose();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    // search bar: switches cleanly between Lexend Medium and Noto Sans Arabic Med with zero ClearType fringes
    static void SearchFontChecks(App app, string dir)
    {
        Theme.SetMode(ThemeMode.Dark);
        var p = MakePanel(app);
        var search = (TextBox)typeof(PulpPanel).GetField("search", F).GetValue(p);
        Func<Rectangle> field = () => (Rectangle)typeof(PulpPanel).GetProperty("SearchField", F).GetValue(p);

        Check(search.Font.Name == Fonts.LexendMedium, "search starts with Lexend Medium");
        search.Text = "Meeting moved";
        Check(search.Font.Name == Fonts.LexendMedium && GdiFace(search.Font) == Fonts.LexendMedium, "English search uses bundled Lexend Medium");

        search.Text = "بسيليبسليبلبي";
        var sf = field();
        int margins = (int)SendMessage(search.Handle, 0x00D4 /* EM_GETMARGINS */, IntPtr.Zero, IntPtr.Zero);
        Check(search.Font.Name == Fonts.ArabicMedium && GdiFace(search.Font) == Fonts.ArabicMedium, "Arabic search uses bundled Noto Sans Arabic Med");
        Check(search.Top >= sf.Top && search.Bottom <= sf.Bottom, "Arabic search fits vertically inside search box");
        Check((margins & 0xFFFF) > 0 && ((margins >> 16) & 0xFFFF) > 0, "search box keeps horizontal margins for glyph overhang");

        search.Text = "Zoom اجتماع";
        Check(search.Font.Name == Fonts.ArabicMedium, "mixed search with Arabic uses Noto Sans Arabic Med");

        // typing Arabic inside English text keeps the caret in the right spot
        search.Text = "ab";
        search.SelectionStart = 1;
        SendMessage(search.Handle, 0x0102 /* WM_CHAR */, (IntPtr)'ب', IntPtr.Zero);
        Check(search.Text == "aبb" && search.SelectionStart == 2 && search.Font.Name == Fonts.ArabicMedium, "typing Arabic preserves caret position");

        // DPI change keeps Noto Sans Arabic Med and scales it
        float d0 = (float)typeof(PulpPanel).GetField("dpi", F).GetValue(p);
        var apply = typeof(PulpPanel).GetMethod("ApplyDpi", F);
        apply.Invoke(p, new object[] { 2f, (Rectangle?)null });
        var sf2 = field();
        Check(search.Font.Name == Fonts.ArabicMedium && Math.Abs(search.Font.Size - Fonts.Px(PulpPanel.SearchPt, 2f)) < 0.3f, "200% DPI keeps and scales Noto Sans Arabic Med");
        Check(search.Top >= sf2.Top && search.Bottom <= sf2.Bottom, "200% DPI Arabic search fits inside search box");
        apply.Invoke(p, new object[] { d0, (Rectangle?)null });

        search.Text = "";
        Check(search.Font.Name == Fonts.LexendMedium, "clearing search switches back to Lexend Medium");

        if (!HasDisplay()) { Console.WriteLine("SKIP  Arabic search screen capture (no display)"); p.Dispose(); return; }
        // real screen capture with Arabic search text: verify text draws and has zero ClearType fringes
        p.StartPosition = FormStartPosition.Manual;
        p.ShowInTaskbar = false;
        p.TopMost = true;
        p.Location = new Point(Screen.PrimaryScreen.WorkingArea.Right - p.Width - 60, Screen.PrimaryScreen.WorkingArea.Top + 40);
        p.Show();
        p.Activate();
        search.Text = "بسيليبسليبلبي";
        for (int i = 0; i < 8; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(25); }
        p.ActiveControl = null;
        p.Refresh();
        Application.DoEvents();
        System.Threading.Thread.Sleep(200);
        var origin = p.PointToScreen(Point.Empty);
        using (var shot = new Bitmap(p.ClientSize.Width, p.ClientSize.Height))
        {
            using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(origin, Point.Empty, shot.Size);
            Save(shot, dir, "search-arabic");
            var z = field();
            int pxText = 0, coloured = 0;
            for (int y = z.Top + 4; y < z.Bottom - 4; y++)
                for (int x = z.Left + (int)Math.Round(40 * d0); x < z.Right - 10; x++)
                {
                    var c = shot.GetPixel(x, y);
                    int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (max - min <= 6 && c.R > Theme.Field.R + 20) pxText++;
                    if (c.B - c.R > 16 || c.G - c.R > 16 || c.R - c.B > 16) coloured++;
                }
            Check(pxText > 80 && coloured == 0, "Arabic search draws cleanly with zero ClearType fringes (" + pxText + " text px, " + coloured + " coloured)");
        }
        p.Dispose();
    }
}
