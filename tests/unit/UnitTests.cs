// Checks that need no real Windows. Windows: dotnet build tests/unit -c Release && tests/unit/bin/Release/net48/PulpTests.exe
// Linux/macOS: tests/run.sh (Mono). Settings use a temporary file, never %APPDATA%\Pulp.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Pulp;

static class UnitTests
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) fails++; }

    static int Main()
    {
        FontChecks();
        SettingsChecks();
        FilterChecks();
        BidiChecks();
        ZoomChecks();
        Console.WriteLine(fails == 0 ? "All tests passed" : fails + " failed");
        return fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------ bundled fonts
    static void FontChecks()
    {
        var asm = typeof(Fonts).Assembly;
        Check(Fonts.Files.Length == 6, "six font files: Inter + Noto Sans Arabic in Medium, SemiBold, Bold");
        foreach (var f in Fonts.Files)
        {
            Check(asm.GetManifestResourceStream("Pulp.Fonts." + f) != null, "embedded: " + f);
            Check(!f.Contains("Plex") && !f.ToLowerInvariant().Contains("variable"), "static, not Plex or variable: " + f);
        }
        Check(!asm.GetManifestResourceNames().Any(n => n.Contains("Plex")), "no IBM Plex left in the exe");

        // static hinted TTFs: a 'fpgm' table (hinting program) and no 'fvar' (variable axes)
        foreach (var f in Fonts.Files)
        {
            using (var st = asm.GetManifestResourceStream("Pulp.Fonts." + f))
            {
                var tables = Tables(st);
                Check(tables.Contains("fpgm") && tables.Contains("prep"), "hinted: " + f);
                Check(!tables.Contains("fvar"), "not a variable font: " + f);
            }
        }

        // Mono's fontconfig may fold the weights into one family; Windows keeps "Inter Medium" etc. apart.
        // Either way the plain families must load and every weight must give a usable font in pixels.
        Check(Fonts.Family(Fonts.Sans) != null || Fonts.Family(Fonts.SansMedium) != null, "Inter loads");
        Check(Fonts.Family(Fonts.Arabic) != null || Fonts.Family(Fonts.ArabicMedium) != null, "Noto Sans Arabic loads");
        foreach (Weight w in Enum.GetValues(typeof(Weight)))
            foreach (bool ar in new[] { false, true })
            {
                var f = Fonts.Get(w, 12f, 1.5f, ar);
                Check(f.Unit == GraphicsUnit.Pixel && Math.Abs(f.Size - 24f) < 0.01f, w + (ar ? " Arabic" : " Inter") + " 12pt at 150% is 24px (got " + f.Name + " " + f.Size + ")");
                Check(f.Name.StartsWith(ar ? "Noto Sans Arabic" : "Inter"), w + (ar ? " Arabic" : " Inter") + " is the bundled family (got " + f.Name + ")");
            }
        Check(Fonts.Get(Weight.Bold, 10f, 1f).Bold, "Bold is the Bold style of Inter");
        Check(ReferenceEquals(Fonts.Get(Weight.SemiBold, 12f, 1f), Fonts.Get(Weight.SemiBold, 12f, 1f)), "fonts are cached and shared");
        Check(Math.Abs(Fonts.Px(12f, 1f) - 16f) < 0.01f && Math.Abs(Fonts.Px(10f, 2f) - 26.67f) < 0.01f, "points to pixels");
        using (var f = Fonts.Make(Weight.Medium, 13f, false)) Check(f.Size > 12.9f, "Make() works on its own");
        Check(Fonts.FamilyFor(Weight.Medium, false) == "Inter Medium" && Fonts.FamilyFor(Weight.SemiBold, true) == "Noto Sans Arabic SemBd"
            && Fonts.FamilyFor(Weight.Bold, true) == "Noto Sans Arabic", "family names match the font files");
    }

    // TrueType table tags from the file's table directory
    static HashSet<string> Tables(Stream st)
    {
        var r = new BinaryReader(st);
        r.ReadBytes(4);
        int n = (r.ReadByte() << 8) | r.ReadByte();
        r.ReadBytes(6);
        var set = new HashSet<string>();
        for (int i = 0; i < n; i++) { set.Add(System.Text.Encoding.ASCII.GetString(r.ReadBytes(4))); r.ReadBytes(12); }
        return set;
    }

    // ------------------------------------------------------------ settings.ini
    static void SettingsChecks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "PulpTests-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "settings.ini");
        try
        {
            var fresh = Settings.Load(file);
            Check(fresh.FirstRun && !fresh.KeepOnTop, "no settings file: first run, Keep on top off");

            var a = new Settings { KeepOnTop = true, HideAfterPaste = true, Zoom = 130, Theme = ThemeMode.Oled, MaxItems = 5000, WinX = 10, WinY = 20, WinW = 500, WinH = 700 };
            a.Save(file);
            var b = Settings.Load(file);
            Check(b.KeepOnTop && b.HideAfterPaste && b.Zoom == 130 && b.Theme == ThemeMode.Oled && b.MaxItems == 5000
                && b.WinX == 10 && b.WinY == 20 && b.WinW == 500 && b.WinH == 700, "round trip keeps Keep on top and the rest");
            Check(File.ReadAllText(file).Contains("keepontop=1"), "saved as keepontop=1");

            b.KeepOnTop = false; b.Save(file);
            Check(!Settings.Load(file).KeepOnTop, "round trip with Keep on top off");

            foreach (var bad in new[] { "keepontop=", "keepontop=yes", "keepontop=2", "keepontop=true", "keepontop = on" })
            {
                File.WriteAllText(file, "theme=dark\r\n" + bad + "\r\n");
                Check(!Settings.Load(file).KeepOnTop, "bad value means off: " + bad);
            }
            File.WriteAllText(file, "theme=light\r\n");
            Check(!Settings.Load(file).KeepOnTop, "missing value means off");
            File.WriteAllText(file, " keepontop = 1 \r\n");
            Check(Settings.Load(file).KeepOnTop, "keepontop=1 with spaces is on");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ------------------------------------------------------------ filters always fit
    static void FilterChecks()
    {
        // made-up widths: a roomy window keeps one line at full padding
        var w = new[] { 18, 30, 34, 48, 30, 46 };
        var r = FilterLayout.Fit(w, 16, 70, 900, 960, 30, 4, 6, 14, 6);
        Check(r.Lines == 1 && r.Pad == 14, "wide window: one line, full padding");
        Check(r.Chips.Zip(r.Chips.Skip(1), (p, q) => q.X - p.Right).All(g => g == 4), "filters are 4 apart");
        // narrower: padding shrinks before anything wraps
        int need = w.Sum() + 6 * 2 * 8 + 5 * 4;
        r = FilterLayout.Fit(w, 16, 70, 16 + need, 960, 30, 4, 6, 14, 6);
        Check(r.Lines == 1 && r.Pad == 8, "a little narrower: tighter padding, still one line (pad " + r.Pad + ")");
        // too narrow even at the tightest padding: a second line, nothing lost
        r = FilterLayout.Fit(w, 16, 70, 200, 260, 30, 4, 6, 14, 6);
        Check(r.Lines == 2, "too narrow: wraps to a second line");
        Check(Valid(r, 16, 200, 260, null), "wrapped filters stay inside, no overlap");

        // the real window: bundled Bold font, minimum width, every zoom level, at 100% to 250% display scale
        foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f, 2.5f })
        {
            int clientW = (int)Math.Round((PulpPanel.BaseMinW - 20) * dpi);   // narrower than the real minimum client area
            foreach (int zoom in new[] { 80, 90, 100, 110, 120, 130, 140, 150 })
            {
                float s = dpi * zoom / 100f;
                var tw = PulpPanel.FilterTextWidths(Fonts.Get(Weight.Bold, PulpPanel.ChipPt, s));
                var lay = PulpPanel.LayoutFilters(tw, clientW, s);
                var ontop = PulpPanel.OnTopRect(clientW, s);
                bool ok = Valid(lay, (int)Math.Round(16 * s), clientW - (int)Math.Round(16 * s), clientW - (int)Math.Round(16 * s), ontop)
                    && lay.Chips.Select((c, i) => c.Width >= tw[i]).All(x => x);
                Check(ok && lay.Lines <= 2, "all six filters + Keep on top fit, min width, display " + (int)(dpi * 100) + "%, zoom " + zoom + "% (" + lay.Lines + " line" + (lay.Lines > 1 ? "s" : "") + ", pad " + lay.Pad + ")");
            }
        }
        // at 100% the minimum window keeps them on one line
        {
            int clientW = PulpPanel.BaseMinW - 16;
            var lay = PulpPanel.LayoutFilters(PulpPanel.FilterTextWidths(Fonts.Get(Weight.Bold, PulpPanel.ChipPt, 1f)), clientW, 1f);
            Check(lay.Lines <= 2, "100%, minimum width: at most two lines (" + lay.Lines + ", pad " + lay.Pad + ")");
            lay = PulpPanel.LayoutFilters(PulpPanel.FilterTextWidths(Fonts.Get(Weight.Bold, PulpPanel.ChipPt, 1f)), PulpPanel.BaseW - 16, 1f);
            Check(lay.Lines == 1 && lay.Pad >= 10, "100%, normal width: one line, roomy padding (pad " + lay.Pad + ")");
            Check(lay.Bottom + 12 == 112, "list starts at 112 at 100%");
        }
    }

    static bool Valid(FilterLayout.Result r, int left, int right, int fullRight, Rectangle? keepOnTop)
    {
        if (r.Chips.Length != 6) return false;
        for (int i = 0; i < r.Chips.Length; i++)
        {
            var c = r.Chips[i];
            if (c.Width <= 0 || c.X < left || c.Right > fullRight) return false;
            if (keepOnTop.HasValue && c.IntersectsWith(keepOnTop.Value)) return false;
            for (int j = i + 1; j < r.Chips.Length; j++) if (c.IntersectsWith(r.Chips[j])) return false;
        }
        return true;
    }

    // ------------------------------------------------------------ Arabic / English runs
    static void BidiChecks()
    {
        string Show(string t)
        {
            var runs = Bidi.VisualOrder(Bidi.Runs(t, out bool rtl), rtl);
            return (rtl ? "RTL " : "LTR ") + string.Join("|", runs.Select(x => (x.Arabic ? "A" : "L") + (x.Rtl ? "<" : ">") + x.Of(t)));
        }

        Check(!Bidi.RtlParagraph("Meeting moved to Sunday at 6:30 PM") && Show("Meeting moved to Sunday at 6:30 PM") == "LTR L>Meeting moved to Sunday at 6:30 PM", "English: one Inter run, left to right");
        Check(Show("هلا والله، متى تبي نلعب اليوم؟") == "RTL A<هلا والله، متى تبي نلعب اليوم؟", "Arabic with Arabic comma and question mark: one Arabic run, right to left");
        Check(Show("محاضرة الذكاء الاصطناعي الساعة ١٠") == "RTL A<محاضرة الذكاء الاصطناعي الساعة ١٠", "Arabic with Arabic-Indic digits: one run");
        // Arabic sentence with an English word and Western digits: reads right to left,
        // so on screen (left to right) the time comes first and the first Arabic word is last
        Check(Show("اجتماع Zoom الساعة 10:30") == "RTL L>10:30|A< الساعة |L>Zoom|A<اجتماع ", "mixed, Arabic first: " + Show("اجتماع Zoom الساعة 10:30"));
        // English sentence with an Arabic word: left to right, the Arabic word in Noto
        Check(Show("Send it to أحمد today") == "LTR L>Send it to |A<أحمد|L> today", "mixed, English first: " + Show("Send it to أحمد today"));
        Check(Show("مرحبا!") == "RTL L<!|A<مرحبا", "an ASCII ! after Arabic sits at the left end, in Inter: " + Show("مرحبا!"));
        Check(Bidi.RtlParagraph("  123 مرحبا") && !Bidi.RtlParagraph("123"), "the first letter decides the direction, digits and spaces don't");
        Check(Bidi.HasRtl("abc د") && !Bidi.HasRtl("abc def"), "finds Arabic anywhere");
        Check(Bidi.HasArabic("بسيليبسليبلبي") && Bidi.HasArabic("Zoom اجتماع") && !Bidi.HasArabic("Search your clipboard") && !Bidi.HasArabic("123 !?") && !Bidi.HasArabic(""), "HasArabic detects Arabic script for search font switching");
        Check(Bidi.Prefix("ab😀cd", 3) == "ab", "never cuts an emoji in half");
        var all = Bidi.Runs("x مرحبا y 12 مع السلامة!", out _);
        Check(all.Sum(x => x.Length) == "x مرحبا y 12 مع السلامة!".Length && all.All(x => x.Length > 0), "runs cover every character exactly once");
    }

    // ------------------------------------------------------------ zoom steps (Zoom.cs)
    static void ZoomChecks()
    {
        Check(Zoom.Step(100, 1) == 110 && Zoom.Step(100, -1) == 90, "zoom steps 10% in and out");
        Check(Zoom.Step(150, 1) == 150 && Zoom.Step(80, -1) == 80, "zoom stops at 80% and 150%");
        Check(Zoom.Step(103, 1) == 110 && Zoom.Step(500, -1) == 140, "odd values snap back onto the steps");
        Check(Zoom.Step(100, 240) == 110 && Zoom.Step(100, -360) == 90, "a big wheel turn is still one step");
        Check(Zoom.Parse("120") == 120 && Zoom.Parse("999") == 150 && Zoom.Parse("10") == 80, "settings value is kept in range");
        Check(Zoom.Parse("") == 100 && Zoom.Parse("abc") == 100, "missing or broken value means 100%");
    }
}
