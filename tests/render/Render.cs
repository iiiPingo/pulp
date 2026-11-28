using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using Pulp;

// Theme checks + offscreen pictures. The App is made without its constructor, so no store, tray,
// hotkey or settings file is touched.
static class PulpRender
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    static int Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : "render";
        Directory.CreateDirectory(dir);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // ---- logic
        Check(Theme.ParseMode("oled") == ThemeMode.Oled && Theme.ParseMode(" Light ") == ThemeMode.Light, "theme= values read");
        Check(Theme.ParseMode("") == ThemeMode.Dark && Theme.ParseMode("purple") == ThemeMode.Dark && Theme.ParseMode(null) == ThemeMode.Dark, "missing or unknown theme = dark");
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode))) Check(Theme.ParseMode(Theme.ModeName(m)) == m, "round trip " + m);
        var d = Palette.Dark;
        Func<Color, int, bool> g = (c, v) => c.R == v && c.G == v && c.B == v;
        Check(g(d.Bg, 32) && g(d.Card, 46) && g(d.CardSoft, 39) && g(d.CardHover, 58) && g(d.Field, 44) && g(d.IconBg, 44) && g(d.IconBgSel, 58)
            && g(d.ThumbBg, 24) && g(d.Border, 62) && g(d.Text, 242) && g(d.Sub, 165) && g(d.Dim, 118) && g(d.Nav, 27) && g(d.NavHover, 36)
            && g(d.CardHi, 52) && g(d.FieldReadOnly, 38) && g(d.ThumbEdge, 56) && g(d.MenuBack, 40) && g(d.MenuHi, 60) && g(d.MenuSep, 64)
            && d.Hairline == Color.Empty, "Dark is the old look, value for value");
        Theme.SetMode(ThemeMode.Dark);
        Check(Theme.AccentText.ToArgb() == Theme.Accent.ToArgb(), "accent text unchanged on Dark");
        Theme.SetMode(ThemeMode.Light);
        Check(Theme.AccentText.ToArgb() != Theme.Accent.ToArgb() && Theme.AccentText.R < 160, "accent text darker on Light");
        foreach (var p in new[] { Palette.Dark, Palette.Oled, Palette.Light })
            foreach (var fld in typeof(Palette).GetFields())
                if (fld.FieldType == typeof(Color) && fld.Name != "Hairline")
                    Check(!((Color)fld.GetValue(p)).IsEmpty, p.Mode + "." + fld.Name + " set");

        // ---- pictures
        var app = (App)FormatterServices.GetUninitializedObject(typeof(App));
        typeof(App).GetField("S", F).SetValue(app, new Settings());
        var shots = new Dictionary<string, Bitmap>();
        foreach (ThemeMode m in Enum.GetValues(typeof(ThemeMode)))
        {
            Theme.SetMode(m);
            string n = Theme.ModeName(m);
            shots["panel-" + n] = Save(Panel(app), dir, n + "-1-history");
            using (var sf = new SettingsForm(app, "General")) { sf.CreateControl(); shots["general-" + n] = Save(Snap(sf), dir, n + "-2-general"); }
            using (var sf = new SettingsForm(app, "Link cleaner")) { sf.CreateControl(); Save(Snap(sf), dir, n + "-3-links"); }
        }

        // live switch: a window made in Dark then switched must look like one made in that theme.
        // Compared with a fresh one drawn right after (relative times like "1 min ago" move on), up to 3 tries:
        // Windows now and then hands back an off-screen window before its paint has finished.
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

        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }

    static PulpPanel MakePanel(App app)
    {
        var p = new PulpPanel(app);
        p.CreateControl();
        long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var rows = new List<Item>
        {
            new Item { Id = 1, Kind = Kind.Text, Ts = now - 20000, Preview = "Meeting moved to 4pm, same room", App = "Discord", Lines = 1, Len = 31 },
            new Item { Id = 2, Kind = Kind.Link, Ts = now - 600000, Preview = "https://www.amazon.ae/dp/B0C1234567", App = "Chrome", Original = "https://www.amazon.ae/dp/B0C1234567?tag=x&ref=y", Pinned = true },
            new Item { Id = 3, Kind = Kind.Image, Ts = now - 3600000, W = 1920, H = 1080, Bytes = 412000, App = "Snipping Tool" },
            new Item { Id = 4, Kind = Kind.Text, Ts = now - 7200000, Preview = "مرحبا، شلونك؟", App = "WhatsApp", Lines = 1, Len = 13 },
            new Item { Id = 5, Kind = Kind.Files, Ts = now - 90000000, Preview = @"C:\Users\me\Documents\report.pdf", Lines = 2, App = "Explorer" },
            new Item { Id = 6, Kind = Kind.Text, Ts = now - 190000000, Preview = "git push origin main", App = "Windows Terminal", Lines = 1, Len = 20 },
        };
        typeof(PulpPanel).GetField("rows", F).SetValue(p, rows);
        typeof(PulpPanel).GetField("count", F).SetValue(p, 1234L);
        typeof(PulpPanel).GetField("hover", F).SetValue(p, "row:4");
        typeof(PulpPanel).GetMethod("LayoutRows", F).Invoke(p, null);
        return p;
    }

    static Bitmap Panel(App app) { var p = MakePanel(app); var b = Snap(p); p.Dispose(); return b; }

    static Bitmap Snap(Form c)
    {
        // shown far off screen so child controls draw too
        c.StartPosition = FormStartPosition.Manual;
        c.ShowInTaskbar = false;
        c.Location = new Point(-4000, -4000);
        if (!c.Visible) c.Show();
        Application.DoEvents();
        c.ActiveControl = null;   // focus decides the search box outline; keep every picture unfocused
        c.Refresh();
        var b = new Bitmap(c.ClientSize.Width, c.ClientSize.Height);
        // client area only (the title bar is drawn by Windows)
        var full = new Bitmap(c.Width, c.Height);
        c.DrawToBitmap(full, new Rectangle(0, 0, c.Width, c.Height));
        var off = c.PointToScreen(Point.Empty);
        int ox = off.X - c.Bounds.X, oy = off.Y - c.Bounds.Y;
        using (var g = Graphics.FromImage(b)) g.DrawImage(full, new Rectangle(0, 0, b.Width, b.Height), new Rectangle(ox, oy, b.Width, b.Height), GraphicsUnit.Pixel);
        full.Dispose();
        return b;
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
}
