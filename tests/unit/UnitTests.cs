// Checks that need no real Windows. Windows: dotnet build tests/unit -c Release && tests/unit/bin/Release/net48/PulpTests.exe
// Linux/macOS: tests/run.sh (Mono). Everything runs in temporary folders, never %APPDATA%\Pulp.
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

    [STAThread]
    static int Main()
    {
        // nothing here may touch the real %APPDATA%\Pulp
        string appDir = Path.Combine(Path.GetTempPath(), "PulpTests-appdata-" + Guid.NewGuid().ToString("N"));
        DataDir.AppDirOverride = appDir;
        FontChecks();
        SettingsChecks();
        FilterChecks();
        BidiChecks();
        ZoomChecks();
        TextInputChecks();
        MotionChecks();
        ImagePreviewChecks();
        MenuAndPillChecks();
        AccentAndHsvChecks();
        DataDirChecks();
        WindowLayoutChecks();
        FontScopeChecks();
        AccentChecks();
        RecoveryChecks();
        FilterAndHealthChecks();
        FilterPanelChecks();
        RestoreButtonChecks();
        MenuCentreChecks();
        HardeningChecks();
        FeatureChecks();
        if (Environment.OSVersion.Platform == PlatformID.Win32NT) WindowIconChecks();   // reads the icons back from Windows itself
        else Console.WriteLine("SKIP  window icon checks (Windows only)");
        try { if (Directory.Exists(appDir)) Directory.Delete(appDir, true); } catch { }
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
        foreach (var uf in Fonts.UiFiles)
            Check(asm.GetManifestResourceStream("Pulp.Fonts." + uf) != null, "embedded UI font: " + uf);
        var lm = Fonts.GetLexend(Weight.Medium, 10f, 1f);
        var lb = Fonts.GetLexend(Weight.Bold, 10f, 1f);
        Check(lm.Name.StartsWith("Lexend") && lb.Name.StartsWith("Lexend") && lb.Bold, "Lexend Medium + Bold load from bundled TTFs");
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
            Check(fresh.FirstRun && !fresh.KeepOnTop && fresh.SmoothUi, "no settings file: first run, Keep on top off, SmoothUi on");

            var a = new Settings { KeepOnTop = true, SmoothUi = false, SidebarCollapsed = true, HideAfterPaste = true, Zoom = 130, Theme = ThemeMode.Oled, MaxItems = 5000, WinX = 10, WinY = 20, WinW = 500, WinH = 700 };
            a.Save(file);
            var b = Settings.Load(file);
            Check(b.KeepOnTop && !b.SmoothUi && b.SidebarCollapsed && b.HideAfterPaste && b.Zoom == 130 && b.Theme == ThemeMode.Oled && b.MaxItems == 5000
                && b.WinX == 10 && b.WinY == 20 && b.WinW == 500 && b.WinH == 700, "round trip keeps Keep on top, SmoothUi, SidebarCollapsed, and the rest");
            Check(File.ReadAllText(file).Contains("keepontop=1") && File.ReadAllText(file).Contains("smoothui=0") && File.ReadAllText(file).Contains("sidebarcollapsed=1"), "saved as keepontop=1, smoothui=0, sidebarcollapsed=1");

            b.KeepOnTop = false; b.SmoothUi = true; b.Save(file);
            var c = Settings.Load(file);
            Check(!c.KeepOnTop && c.SmoothUi && File.ReadAllText(file).Contains("smoothui=1"), "round trip with Keep on top off and SmoothUi on");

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

    // ------------------------------------------------------------ Ctrl+Backspace / Ctrl+Delete word math
    static void TextInputChecks()
    {
        // Basic spaces & words
        var r = TextInputs.DeletePrevWord("hello world", 11, 0);
        Check(r.Text == "hello " && r.Caret == 6, "DeletePrevWord: deletes last word");
        r = TextInputs.DeletePrevWord("hello   ", 8, 0);
        Check(r.Text == "" && r.Caret == 0, "DeletePrevWord: skips trailing spaces and deletes word");
        r = TextInputs.DeletePrevWord("hello world", 8, 0);
        Check(r.Text == "hello rld" && r.Caret == 6, "DeletePrevWord: mid-word deletes to start of word");
        r = TextInputs.DeletePrevWord("hello world", 2, 5);
        Check(r.Text == "heorld" && r.Caret == 2, "DeletePrevWord: active selection deletes selection only");
        r = TextInputs.DeletePrevWord("hello", 0, 0);
        Check(r.Text == "hello" && r.Caret == 0, "DeletePrevWord: start of string is a no-op");

        // Punctuation & URLs
        r = TextInputs.DeletePrevWord("https://example.com/foo/bar?a=1", 31, 0);
        Check(r.Text == "https://example.com/foo/bar?a=" && r.Caret == 30, "DeletePrevWord: URL trailing value");
        r = TextInputs.DeletePrevWord("https://example.com/foo/", 24, 0);
        Check(r.Text == "https://example.com/foo" && r.Caret == 23, "DeletePrevWord: URL trailing slash punctuation");
        r = TextInputs.DeletePrevWord("foo---bar", 6, 0);
        Check(r.Text == "foobar" && r.Caret == 3, "DeletePrevWord: punctuation run");

        // Arabic & mixed text
        r = TextInputs.DeletePrevWord("اجتماع Zoom اليوم", 17, 0);
        Check(r.Text == "اجتماع Zoom " && r.Caret == 12, "DeletePrevWord: Arabic word at end");
        r = TextInputs.DeletePrevWord("اجتماع Zoom ", 12, 0);
        Check(r.Text == "اجتماع " && r.Caret == 7, "DeletePrevWord: English word after Arabic");

        // DeleteNextWord
        r = TextInputs.DeleteNextWord("hello world", 0, 0);
        Check(r.Text == "world" && r.Caret == 0, "DeleteNextWord: deletes word and trailing space");
        r = TextInputs.DeleteNextWord("hello   world", 5, 0);
        Check(r.Text == "helloworld" && r.Caret == 5, "DeleteNextWord: deletes contiguous spaces");
        r = TextInputs.DeleteNextWord("hello world", 2, 0);
        Check(r.Text == "heworld" && r.Caret == 2, "DeleteNextWord: mid-word deletes rest of word + space");
        r = TextInputs.DeleteNextWord("hello world", 2, 4);
        Check(r.Text == "heworld" && r.Caret == 2, "DeleteNextWord: active selection deletes selection only");
        r = TextInputs.DeleteNextWord("https://example.com", 5, 0);
        Check(r.Text == "httpsexample.com" && r.Caret == 5, "DeleteNextWord: URL punctuation run");
        r = TextInputs.DeleteNextWord("hello", 5, 0);
        Check(r.Text == "hello" && r.Caret == 5, "DeleteNextWord: end of string is a no-op");
        r = TextInputs.DeleteNextWord("مرحبا بالعالم", 0, 0);
        Check(r.Text == "بالعالم" && r.Caret == 0, "DeleteNextWord: Arabic word + space");
    }

    // ------------------------------------------------------------ Motion engine (120fps spring + quintic + SmoothUi)
    static void MotionChecks()
    {
        Motion.Headless = true;
        Motion.SystemAnimationsOverride = true;
        Motion.SmoothUiEnabled = true;
        Motion.ClearForTest();

        // 1. SpringFloat convergence & mid-flight retargeting
        var sp = new SpringFloat(0f, 24f) { Target = 100f };
        for (int i = 0; i < 6; i++) sp.Step(1f / 120f);
        float midVal = sp.Value, midVel = sp.Velocity;
        Check(midVal > 0f && midVal < 100f && midVel > 0f, "SpringFloat moves smoothly toward target");
        sp.Target = 50f; // retarget mid-flight
        Check(Math.Abs(sp.Velocity - midVel) < 0.001f, "SpringFloat retargeting preserves velocity");
        for (int i = 0; i < 240; i++) sp.Step(1f / 120f);
        Check(sp.IsSettled() && Math.Abs(sp.Value - 50f) < 0.01f, "SpringFloat converges to retargeted value");

        // 2. Motion.To non-reset when called repeatedly with the same target (safe inside OnPaint)
        var owner = new object();
        Motion.Snap(owner, "x", 0f);
        Motion.To(owner, "x", 100f, 200.0);
        Check(Motion.ActiveCount == 1 && Motion.TimerPeriodActive, "Motion.To activates track and acquires timeBeginPeriod(1)");
        Motion.StepForTest(50.0);
        float at50 = Motion.Get(owner, "x");
        Check(at50 > 50f && at50 < 100f, "Quintic ease-out progresses rapidly at 50ms");
        // Calling To with the same target must NOT reset progress
        Motion.To(owner, "x", 100f, 200.0);
        Motion.StepForTest(50.0);
        float at100 = Motion.Get(owner, "x");
        Check(at100 > at50 && at100 < 100f, "Motion.To with same target does not reset running tween");

        // 3. Completion stops timer and releases timeEndPeriod(1)
        Motion.StepForTest(150.0);
        Check(Math.Abs(Motion.Get(owner, "x") - 100f) < 0.001f, "Motion.To settles cleanly at target");
        Check(Motion.ActiveCount == 0 && !Motion.TimerPeriodActive, "Timer period released cleanly at rest");

        // 4. Toggling SmoothUi off flushes active animations and releases timer period
        Motion.SpringTo(owner, "y", 200f, 22f, initial: 0f);
        Check(Motion.ActiveCount == 1 && Motion.TimerPeriodActive, "SpringTo activates track and timer period");
        Motion.SmoothUiEnabled = false;
        Check(Math.Abs(Motion.Get(owner, "y") - 200f) < 0.001f, "SmoothUi=false immediately snaps active tracks to target");
        Check(Motion.ActiveCount == 0 && !Motion.TimerPeriodActive, "SmoothUi=false stops timer and releases timer period");

        // 5. SPI_GETCLIENTAREAANIMATION = false causes instant snap even when SmoothUi is true
        Motion.SmoothUiEnabled = true;
        Motion.SystemAnimationsOverride = false;
        Motion.Snap(owner, "z", 0f);
        float z = Motion.To(owner, "z", 80f, 200.0);
        Check(Math.Abs(z - 80f) < 0.001f && Motion.ActiveCount == 0 && !Motion.TimerPeriodActive, "SPI_GETCLIENTAREAANIMATION=false snaps instantly");

        Motion.SystemAnimationsOverride = null;
        Motion.ClearForTest();
        Motion.Headless = false;
    }

    // ------------------------------------------------------------ ImagePreviewPopup placement & aspect-fit math
    static void ImagePreviewChecks()
    {
        // Aspect fit: tiny image must never upscale
        var tiny = ImagePreviewLayout.FitImage(48, 32, 420, 340);
        Check(tiny.Width == 48 && tiny.Height == 32, "FitImage: tiny image does not upscale");

        // Wide image clamped by maxW preserving aspect ratio
        var wide = ImagePreviewLayout.FitImage(1920, 1080, 420, 340);
        Check(wide.Width == 420 && wide.Height == 236, "FitImage: wide 16:9 image clamps to maxW (" + wide.Width + "x" + wide.Height + ")");

        // Tall image clamped by maxH preserving aspect ratio
        var tall = ImagePreviewLayout.FitImage(800, 2000, 420, 340);
        Check(tall.Width == 136 && tall.Height == 340, "FitImage: tall image clamps to maxH (" + tall.Width + "x" + tall.Height + ")");

        // Placement: opens to the right when room exists
        var wa = new Rectangle(0, 0, 1920, 1040);
        var ownerLeft = new Rectangle(100, 150, 500, 680);
        var row = new Rectangle(110, 300, 480, 100);
        var ptRight = ImagePreviewLayout.Place(row, ownerLeft, new Size(440, 320), wa, 12, out bool right1);
        Check(right1 && ptRight.X == ownerLeft.Right + 12 && ptRight.Y >= wa.Top && ptRight.Y + 320 <= wa.Bottom, "Place: opens right when room exists");

        // Placement: flips to the left near right screen edge
        var ownerNearRight = new Rectangle(1380, 150, 500, 680);
        var rowRight = new Rectangle(1390, 300, 480, 100);
        var ptLeft = ImagePreviewLayout.Place(rowRight, ownerNearRight, new Size(440, 320), wa, 12, out bool right2);
        Check(!right2 && ptLeft.X == ownerNearRight.Left - 12 - 440, "Place: flips left near right screen edge");

        // Placement: multi-monitor negative coordinates (left monitor at -1920..0)
        var negWa = new Rectangle(-1920, 0, 1920, 1040);
        var negOwner = new Rectangle(-560, 100, 500, 680);
        var negRow = new Rectangle(-550, 700, 480, 100);
        var ptNeg = ImagePreviewLayout.Place(negRow, negOwner, new Size(440, 320), negWa, 12, out bool right3);
        Check(!right3 && ptNeg.X >= negWa.Left && ptNeg.X + 440 <= negWa.Right && ptNeg.Y + 320 <= negWa.Bottom, "Place: multi-monitor negative coordinates flip & clamp cleanly");

        // Placement: vertical clamp near bottom edge
        var bottomRow = new Rectangle(110, 960, 480, 100);
        var ptBottom = ImagePreviewLayout.Place(bottomRow, ownerLeft, new Size(440, 320), wa, 12, out _);
        Check(ptBottom.Y + 320 == wa.Bottom, "Place: clamps vertically inside bottom working area");
    }

    // ------------------------------------------------------------ Menu & filter pill layout math
    static void MenuAndPillChecks()
    {
        var pill = MenuLayout.PillRect(new Rectangle(0, 34, 220, 30), 6, 1);
        Check(Math.Abs(pill.X - 6f) < 0.01f && Math.Abs(pill.Y - 35f) < 0.01f && Math.Abs(pill.Width - 208f) < 0.01f && Math.Abs(pill.Height - 28f) < 0.01f, "MenuLayout.PillRect insets cleanly");
        Check(Math.Abs(MenuLayout.ScaleFromFontPx(Fonts.Px(Theme.MenuPt, 1.5f)) - 1.5f) < 0.02f, "MenuLayout.ScaleFromFontPx recovers 1.5x scale");

        var lerped = FilterLayout.LerpPill(new RectangleF(16, 70, 48, 30), new Rectangle(120, 70, 68, 30), 0.5f);
        Check(Math.Abs(lerped.X - 68f) < 0.01f && Math.Abs(lerped.Width - 58f) < 0.01f && Math.Abs(lerped.Height - 30f) < 0.01f, "FilterLayout.LerpPill interpolates position and width");
    }

    // ------------------------------------------------------------ Accent colour picker, HSV <-> RGB, accent= round-trip
    static void AccentAndHsvChecks()
    {
        // Primary & neutral HSV -> RGB
        var red = ColorPickerForm.HsvToRgb(0, 1, 1);
        Check(red.R == 255 && red.G == 0 && red.B == 0, "HsvToRgb(0, 1, 1) -> pure red");
        var green = ColorPickerForm.HsvToRgb(120, 1, 1);
        Check(green.R == 0 && green.G == 255 && green.B == 0, "HsvToRgb(120, 1, 1) -> pure green");
        var blue = ColorPickerForm.HsvToRgb(240, 1, 1);
        Check(blue.R == 0 && blue.G == 0 && blue.B == 255, "HsvToRgb(240, 1, 1) -> pure blue");
        var white = ColorPickerForm.HsvToRgb(0, 0, 1);
        Check(white.R == 255 && white.G == 255 && white.B == 255, "HsvToRgb(0, 0, 1) -> white");
        var black = ColorPickerForm.HsvToRgb(180, 1, 0);
        Check(black.R == 0 && black.G == 0 && black.B == 0, "HsvToRgb(180, 1, 0) -> black");

        // Round-trip RGB -> HSV -> RGB for every preset accent
        foreach (var preset in Theme.Presets)
        {
            ColorPickerForm.RgbToHsv(preset, out double h, out double s, out double v);
            var back = ColorPickerForm.HsvToRgb(h, s, v);
            Check(Math.Abs(back.R - preset.R) <= 1 && Math.Abs(back.G - preset.G) <= 1 && Math.Abs(back.B - preset.B) <= 1,
                "HSV round-trip for preset " + Theme.Hex(preset));
        }

        // Hex parsing + ContrastInk
        Check(Theme.TryHex("#4CA8FF", out var parsed) && parsed.R == 76 && parsed.G == 168 && parsed.B == 255, "Theme.TryHex parses #4CA8FF");
        Check(Theme.TryHex("b07cff", out var parsed2) && Theme.Hex(parsed2) == "#B07CFF", "Theme.TryHex parses bare lowercase hex");
        Check(!Theme.TryHex("not-a-hex", out _), "Theme.TryHex rejects invalid string");
        Check(Theme.ContrastInk(Color.White).R < 50, "ContrastInk on white is dark");
        Check(Theme.ContrastInk(Color.FromArgb(20, 20, 60)).R > 200, "ContrastInk on deep navy is light");

        // Dynamic SetAccent + restore default
        var origAccent = Theme.Accent;
        try
        {
            Theme.SetAccent(Color.FromArgb(76, 168, 255));
            Check(Theme.Accent.ToArgb() == Color.FromArgb(76, 168, 255).ToArgb(), "Theme.SetAccent updates Theme.Accent");
            Check(Theme.SelTint.R == 76 && Theme.SelTint.G == 168 && Theme.SelTint.B == 255, "Theme.SelTint follows dynamic Accent");
        }
        finally { Theme.SetAccent(origAccent); }

        // settings.ini accent= round-trip (temp file)
        string tmp = Path.Combine(Path.GetTempPath(), "pulp-accent-test-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            var s = new Settings { Accent = "#4CA8FF" };
            s.Save(tmp);
            var loaded = Settings.Load(tmp);
            Check(loaded.Accent == "#4CA8FF", "Settings accent= round-trips through settings.ini");
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    // ------------------------------------------------------------ the data folder (temporary folders only)
    static string Temp(string name)
    {
        string d = Path.Combine(Path.GetTempPath(), "PulpTests-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    // a real history with a name tag and a few made-up copies, closed the way Change folder closes it
    static void MakeHistory(string root, string tag, int items)
    {
        var s = new Store(root);
        s.SetMeta("tag", tag);
        for (int i = 0; i < items; i++) s.AddText(tag + " sample " + i, Kind.Text, null, null, "Test");
        s.FlushAndClose();
    }

    static string Tag(string root, out long count)
    {
        var s = new Store(root);
        try { count = s.Count(); return s.GetMeta("tag"); }
        finally { s.FlushAndClose(); }
    }

    static bool Same(string file, byte[] bytes) => File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(bytes);
    static string PictureName(char c) => new string(c, 40) + ".png";

    static void DataDirChecks()
    {
        string t = Temp("data");
        string appBefore = DataDir.AppDirOverride;
        try
        {
            FolderNameChecks(t);
            SwitchChecks(Path.Combine(t, "switch"));
            LegacyChecks(Path.Combine(t, "legacy"));
            PointerChecks(Path.Combine(t, "pointer"));
        }
        finally
        {
            DataDir.AppDirOverride = appBefore;
            DataDir.Active = null;
            try { Directory.Delete(t, true); } catch { }
        }
    }

    // never Pulp Data\Pulp Data
    static void FolderNameChecks(string t)
    {
        string x = Path.Combine(t, "names");
        string want = Path.Combine(x, "Pulp Data");
        Check(DataDir.ResolveRoot(x) == want, "picking a folder uses a Pulp Data folder inside it");
        Check(DataDir.ResolveRoot(want) == want && DataDir.ResolveRoot(want + "\\") == want, "picking Pulp Data itself does not nest another one");
        Check(string.Equals(DataDir.ResolveRoot(Path.Combine(x, "pulp data")), want, StringComparison.OrdinalIgnoreCase), "the name check ignores capitals");
        Check(DataDir.ResolveRoot(Path.Combine(want, "History")) == want && DataDir.ResolveRoot(Path.Combine(want, "Clipboard Images", "Thumbnails")) == want,
            "picking a folder inside Pulp Data reuses that Pulp Data");
        Directory.CreateDirectory(want);
        Check(DataDir.ResolveRoot(x) == want, "picking a folder that already holds Pulp Data reuses it");

        string cur = Path.Combine(t, "current");
        Check(DataDir.ValidateTarget(cur, "") != null, "an empty path is refused");
        Check(DataDir.ValidateTarget(cur, cur) != null && DataDir.ValidateTarget(cur, cur + "\\") != null, "the folder already in use is refused");
        Check(DataDir.ValidateTarget(cur, Path.Combine(cur, "sub")) != null, "a folder inside the current one is refused");
        Check(DataDir.ValidateTarget(cur, Path.Combine(t, "elsewhere")) == null, "any other folder is fine");
    }

    // Change folder: moving, and every answer to "this folder already has history"
    static void SwitchChecks(string t)
    {
        DataDir.AppDirOverride = Path.Combine(t, "app");
        string mine = Path.Combine(t, "a", "Pulp Data");
        MakeHistory(mine, "mine", 3);
        File.WriteAllText(Path.Combine(DataDir.ImagesDir(mine), PictureName('a')), "picture");
        File.WriteAllText(Path.Combine(DataDir.ThumbsDir(mine), PictureName('a')), "thumb");
        File.WriteAllText(DataDir.SettingsPath(mine), "theme=oled\r\n");
        Check(File.Exists(DataDir.DbPath(mine)) && File.Exists(Path.Combine(mine, ".pulp-data")), "a data folder has History\\pulp-history.db and the .pulp-data marker");
        Check(!File.Exists(DataDir.DbPath(mine) + "-wal") || new FileInfo(DataDir.DbPath(mine) + "-wal").Length == 0, "closing puts everything from the -wal into the database");

        // an empty destination: everything moves
        string pickB = Path.Combine(t, "b");
        Directory.CreateDirectory(pickB);
        Check(DataDir.FindExisting(pickB) == null, "an empty folder has no history to ask about");
        string b = DataDir.Switch(mine, pickB, DataDir.Choice.UseExisting);
        Check(b == Path.Combine(pickB, "Pulp Data") && Tag(b, out long n) == "mine" && n == 3, "moving takes the whole history to <picked>\\Pulp Data");
        Check(File.Exists(Path.Combine(DataDir.ImagesDir(b), PictureName('a'))) && File.Exists(Path.Combine(DataDir.ThumbsDir(b), PictureName('a'))) && File.Exists(DataDir.SettingsPath(b)),
            "pictures, thumbnails and settings move with it");
        Check(Directory.GetFileSystemEntries(pickB).Length == 1, "nothing is left loose next to Pulp Data");
        Check(!File.Exists(DataDir.DbPath(mine)), "the old copy is removed once the new one is checked");

        // a destination that already has a history
        string theirs = Path.Combine(t, "c", "Pulp Data");
        MakeHistory(theirs, "theirs", 2);
        File.WriteAllText(Path.Combine(DataDir.ImagesDir(theirs), PictureName('b')), "their picture");
        byte[] theirBytes = File.ReadAllBytes(DataDir.DbPath(theirs)), myBytes = File.ReadAllBytes(DataDir.DbPath(b));
        foreach (var pick in new[] { Path.Combine(t, "c"), theirs, DataDir.HistoryDir(theirs) })
        {
            var f = DataDir.FindExisting(pick);
            Check(f != null && f.DbPath == DataDir.DbPath(theirs) && f.LegacyDir == null, "existing history is detected when picking " + pick.Substring(t.Length + 1));
        }
        bool refused = false;
        try { DataDir.Move(b, theirs); } catch (InvalidOperationException) { refused = true; }
        Check(refused && Same(DataDir.DbPath(theirs), theirBytes), "a move never writes over an existing history");

        Check(DataDir.Switch(b, theirs, DataDir.Choice.Cancel) == null && Same(DataDir.DbPath(theirs), theirBytes) && Same(DataDir.DbPath(b), myBytes),
            "Cancel changes neither history");
        Check(DataDir.Switch(b, theirs, DataDir.Choice.UseExisting) == theirs && Same(DataDir.DbPath(theirs), theirBytes) && Same(DataDir.DbPath(b), myBytes),
            "Use existing history switches without touching either database");

        bool threw = false;
        try { DataDir.Switch(b, theirs, DataDir.Choice.Replace, (from, to) => { throw new IOException("simulated disk full"); }); }
        catch (IOException) { threw = true; }
        Check(threw && Same(DataDir.DbPath(theirs), theirBytes) && Same(DataDir.DbPath(b), myBytes) && File.Exists(Path.Combine(DataDir.ImagesDir(theirs), PictureName('b'))),
            "a failed Replace puts the other history back and keeps mine");

        Check(DataDir.Switch(b, theirs, DataDir.Choice.Replace) == theirs && Tag(theirs, out n) == "mine" && n == 3, "Replace puts the current history there");
        var baks = Directory.GetFiles(DataDir.HistoryDir(theirs), "replaced-*.db.bak");
        Check(baks.Length == 1 && Same(baks[0], theirBytes), "the replaced history is kept as a .bak");
        Check(Directory.GetDirectories(theirs, "Clipboard Images (replaced *").Any(d => File.Exists(Path.Combine(d, PictureName('b')))), "its pictures are kept with it");

        // a failed move leaves the source as it was
        string fail = Path.Combine(t, "fail");
        byte[] before = File.ReadAllBytes(DataDir.DbPath(theirs));
        int count = 0;
        threw = false;
        try { DataDir.Switch(theirs, fail, DataDir.Choice.UseExisting, (from, to) => { if (++count == 2) throw new IOException("simulated disk full"); File.Copy(from, to); }); }
        catch (IOException) { threw = true; }
        Check(threw && Same(DataDir.DbPath(theirs), before) && File.Exists(Path.Combine(DataDir.ImagesDir(theirs), PictureName('a'))), "a failed move keeps every source file");
        Check(!File.Exists(DataDir.DbPath(DataDir.ResolveRoot(fail))), "a failed move leaves no half history behind");

        // clean-up only deletes files Pulp made
        var store = new Store(theirs);
        string stray = Path.Combine(store.ImgDir, PictureName('c')), own = Path.Combine(store.ImgDir, "holiday.png");
        File.WriteAllText(stray, "x"); File.WriteAllText(own, "x");
        File.SetLastWriteTime(stray, DateTime.Now.AddHours(-1)); File.SetLastWriteTime(own, DateTime.Now.AddHours(-1));
        store.CleanOrphans();
        store.FlushAndClose();
        Check(!File.Exists(stray) && File.Exists(own), "clean-up removes Pulp's leftover pictures and never anyone else's files");

        // only a really damaged file counts as damaged
        string bad = Path.Combine(t, "bad", "Pulp Data");
        DataDir.EnsureLayout(bad);
        File.WriteAllText(DataDir.DbPath(bad), string.Concat(Enumerable.Repeat("this is not a database ", 200)));
        Exception why = null;
        try { new Store(bad).FlushAndClose(); } catch (Exception ex) { why = ex; }
        Check(why != null && Store.IsDamaged(why), "a broken database is recognised (" + (why == null ? "no error" : why.Message) + ")");
        Check(!Store.IsDamaged(new Exception("database is locked")) && !Store.IsDamaged(new Exception("unable to open database file")) && !Store.IsDamaged(new UnauthorizedAccessException()),
            "a locked or unreachable database is not treated as broken");
    }

    // 1.6 kept history.db, images\ and thumbs\ loose in %APPDATA%\Pulp
    static void LegacyChecks(string t)
    {
        string app = Path.Combine(t, "app");
        DataDir.AppDirOverride = app;
        Directory.CreateDirectory(Path.Combine(app, "images"));
        Directory.CreateDirectory(Path.Combine(app, "thumbs"));

        // copy the files while the database is open, so the newest rows are still only in the -wal
        string donor = Path.Combine(t, "donor", "Pulp Data");
        var s = new Store(donor);
        s.SetMeta("tag", "old");
        for (int i = 0; i < 5; i++) s.AddText("old sample " + i, Kind.Text, null, null, "Test");
        string oldDb = Path.Combine(app, "history.db");
        File.Copy(DataDir.DbPath(donor), oldDb);
        File.Copy(DataDir.DbPath(donor) + "-wal", oldDb + "-wal");
        s.FlushAndClose();
        Check(new FileInfo(oldDb + "-wal").Length > 0, "test data: the old history has rows still in its -wal");

        File.WriteAllText(Path.Combine(app, "images", PictureName('d')), "picture");
        File.WriteAllText(Path.Combine(app, "thumbs", PictureName('d')), "thumb");
        File.WriteAllText(Path.Combine(app, "images", "holiday.png"), "not Pulp's");
        File.WriteAllText(Path.Combine(app, "settings.ini"), "theme=oled\r\naccent=#4CA8FF\r\n");
        File.WriteAllText(Path.Combine(app, "crash.log"), "old log");
        File.WriteAllText(Path.Combine(app, "link-rules.txt"), "# rules");

        var found = DataDir.FindExisting(app);
        Check(found != null, "a 1.6 history is detected");
        var plan = DataDir.PlanStartup();
        Check(plan.Root == DataDir.DefaultRoot && plan.LegacyDir == app && plan.OtherRoot == null, "first start of the new version plans a move into Pulp Data");

        // a failure half way leaves the old layout as it was
        string root = plan.Root;
        int moves = 0;
        bool threw = false;
        try { DataDir.MigrateLegacy(app, root, (from, to) => { if (++moves == 2) throw new IOException("simulated"); File.Move(from, to); }); }
        catch (IOException) { threw = true; }
        Check(threw && File.Exists(oldDb) && File.Exists(Path.Combine(app, "images", PictureName('d'))) && File.Exists(Path.Combine(app, "thumbs", PictureName('d'))) && !File.Exists(DataDir.DbPath(root)),
            "a failed migration leaves the old files where they were");

        Check(DataDir.MigrateLegacy(app, root), "migration runs");
        DataDir.MigrateLegacyConfig(app, root);
        Check(Tag(root, out long n) == "old" && n == 5, "History\\pulp-history.db has every row, including the ones that were in the -wal (" + n + ")");
        Check(File.Exists(Path.Combine(root, "Clipboard Images", PictureName('d'))) && File.Exists(Path.Combine(root, "Clipboard Images", "Thumbnails", PictureName('d'))), "pictures are in Clipboard Images");
        Check(Settings.Load(DataDir.SettingsPath(root)).Accent == "#4CA8FF" && File.Exists(Path.Combine(root, "Config", "pulp-crash.log")) && File.Exists(Path.Combine(root, "Config", "link-rules.txt")),
            "settings, crash log and link rules are in Config");
        Check(File.Exists(Path.Combine(root, ".pulp-data")), "the marker file is there");
        Check(File.Exists(Path.Combine(DataDir.HistoryDir(root), "before-1.7-history.db.bak")), "the old database is kept as a backup");
        Check(File.Exists(Path.Combine(app, "images", "holiday.png")), "a file Pulp didn't make stays where it was");
        Check(!File.Exists(oldDb) && !File.Exists(Path.Combine(app, "settings.ini")) && !File.Exists(Path.Combine(app, "crash.log")), "no generic file names are left loose");
        Check(!DataDir.MigrateLegacy(app, root), "running it again does nothing");

        // the Config paths are what the app really uses
        DataDir.Active = root;
        var st = Settings.Load();
        st.Zoom = 120; st.Save();
        Check(Settings.Load(Path.Combine(root, "Config", "pulp-settings.ini")).Zoom == 120 && !File.Exists(Path.Combine(app, "settings.ini")), "settings are saved to Config\\pulp-settings.ini");
        Check(Log.Path == Path.Combine(root, "Config", "pulp-crash.log") && LinkCleaner.UserRulesPath == Path.Combine(root, "Config", "link-rules.txt"), "crash log and link rules paths are in Config");
        DataDir.Active = null;

        // picking a custom folder that still has the 1.6 layout
        string custom = Path.Combine(t, "custom");
        Directory.CreateDirectory(Path.Combine(custom, "images"));
        Directory.CreateDirectory(Path.Combine(custom, "thumbs"));
        File.Copy(DataDir.DbPath(donor), Path.Combine(custom, "history.db"));
        byte[] customBytes = File.ReadAllBytes(Path.Combine(custom, "history.db"));
        found = DataDir.FindExisting(custom);
        Check(found != null && found.LegacyDir == custom, "an old-layout history in a picked folder is detected");
        string cur = Path.Combine(t, "cur", "Pulp Data");
        MakeHistory(cur, "current", 1);
        Check(DataDir.Switch(cur, custom, DataDir.Choice.Cancel) == null && Same(Path.Combine(custom, "history.db"), customBytes), "Cancel leaves an old-layout history alone");
        string used = DataDir.Switch(cur, custom, DataDir.Choice.UseExisting);
        Check(used == Path.Combine(custom, "Pulp Data") && Tag(used, out n) == "old" && n == 5 && Tag(cur, out n) == "current", "Use existing history opens it from Pulp Data, mine stays");

        // someone else's history.db is not Pulp's
        string other = Path.Combine(t, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "history.db"), "another program's file");
        Check(DataDir.FindExisting(other) == null, "a lone history.db from another program is ignored");
    }

    // the custom folder survives restores and is never forgotten silently
    static void PointerChecks(string t)
    {
        string app = Path.Combine(t, "app");
        DataDir.AppDirOverride = app;
        Directory.CreateDirectory(app);
        var plan = DataDir.PlanStartup();
        Check(plan.Root == DataDir.DefaultRoot, "a new install uses %APPDATA%\\Pulp\\Pulp Data");

        // 1.6 with a custom folder
        string old = Path.Combine(t, "my folder");
        File.WriteAllText(Path.Combine(app, "settings.ini"), "theme=dark\r\ndatadir=" + old + "\r\n");
        plan = DataDir.PlanStartup();
        Check(plan.LegacyDir == old && plan.Root == Path.Combine(old, "Pulp Data"), "a 1.6 custom folder is carried over");

        string custom = Path.Combine(t, "custom", "Pulp Data");
        MakeHistory(custom, "custom", 1);
        DataDir.SavePointer(custom);
        Check(File.Exists(Path.Combine(app, "location.ini")), "the custom folder is saved in location.ini");
        plan = DataDir.PlanStartup();
        Check(plan.Root == custom && plan.OtherRoot == null && plan.LegacyDir == null, "next start opens the custom folder");

        // restoring old settings (no datadir=) no longer matters
        File.WriteAllText(Path.Combine(app, "settings.ini"), "theme=dark\r\n");
        Check(DataDir.PlanStartup().Root == custom, "restoring an old settings.ini does not move Pulp");

        // a restore that overwrites location.ini: ask
        File.WriteAllText(Path.Combine(app, "location.ini"), "folder=\r\n");
        plan = DataDir.PlanStartup();
        Check(plan.Root == custom && plan.OtherRoot == DataDir.DefaultRoot, "a restored location.ini makes Pulp ask instead of switching");
        File.Delete(Path.Combine(app, "location.ini"));
        plan = DataDir.PlanStartup();
        Check(plan.Root == custom && plan.OtherRoot == null, "a deleted location.ini is not forgotten");

        // an unplugged drive: the plan still names the folder, nothing is created there
        string gone = Path.Combine(t, "unplugged", "Pulp Data");
        DataDir.SavePointer(gone);
        Check(DataDir.PlanStartup().Root == gone && !Directory.Exists(gone), "a missing folder is still remembered");

        DataDir.SavePointer(DataDir.DefaultRoot);
        Check(DataDir.ReadPointer(DataDir.PointerPath) == "" && DataDir.PlanStartup().Root == DataDir.DefaultRoot, "going back to the default folder is saved too");
    }

    // ------------------------------------------------------------ Settings and the question dialog: nothing overlaps at 100% to 150%
    static void WindowLayoutChecks()
    {
        string t = Temp("ui");
        Store store = null;
        try
        {
            DataDir.AppDirOverride = t;
            DataDir.Active = Path.Combine(t, "a rather long folder name for a clipboard history", "Pulp Data");
            store = new Store(DataDir.Active);
            var app = FakeApp(store);

            using (var form = new SettingsForm(app, "History"))
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                {
                    form.Rescale(scale, null);
                    var cards = All(form).OfType<SettingsCard>().ToList();
                    var problems = cards.SelectMany(c => Problems(c.Controls.Cast<System.Windows.Forms.Control>(), c.ClientSize)).ToList();
                    foreach (var page in cards.Select(c => c.Parent).Distinct())   // titles, subtitles and cards (pages scroll down)
                        problems.AddRange(Problems(page.Controls.Cast<System.Windows.Forms.Control>(), new Size(page.Width, int.MaxValue)));
                    Check(cards.Count >= 10 && problems.Count == 0, "Settings at " + (int)(scale * 100) + "%: nothing overlaps, everything is inside its card and all text fits" + (problems.Count > 0 ? " (" + string.Join("; ", problems) + ")" : ""));
                    Check(All(form).OfType<FlatBtn>().Any(b => b.Text == "Open folder") && All(form).OfType<PathLabel>().Any(l => l.Text == DataDir.Active),
                        "Settings > History shows the data folder and an Open folder button");
                }

            foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                using (var d = new ChoiceDialog(scale, "This folder already has Pulp history", DataDir.DbPath(DataDir.Active),
                    "Use existing history switches to it without changing it. Your current history stays where it is now.\n\nReplace with current history moves yours there. The old one is kept as a .bak file.",
                    "Use existing history (recommended)", "Replace with current history", "Cancel"))
                {
                    var problems = Problems(d.Controls.Cast<System.Windows.Forms.Control>(), d.ClientSize).ToList();
                    Check(problems.Count == 0 && d.Controls.OfType<FlatBtn>().Count() == 3 && d.Choice == -1, "question dialog at " + (int)(scale * 100) + "%: three buttons, nothing overlaps" + (problems.Count > 0 ? " (" + string.Join("; ", problems) + ")" : ""));
                }
        }
        finally
        {
            store?.FlushAndClose();
            DataDir.Active = null;
            try { Directory.Delete(t, true); } catch { }
        }
    }

    static IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control c) =>
        c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x => new[] { x }.Concat(All(x)));

    static IEnumerable<string> Problems(IEnumerable<System.Windows.Forms.Control> controls, Size area)
    {
        var list = controls.ToList();
        const System.Windows.Forms.TextFormatFlags Wrap = System.Windows.Forms.TextFormatFlags.WordBreak | System.Windows.Forms.TextFormatFlags.NoPrefix | System.Windows.Forms.TextFormatFlags.NoPadding;
        for (int i = 0; i < list.Count; i++)
        {
            var a = list[i];
            string name = a.GetType().Name + " '" + (a.Text.Length > 24 ? a.Text.Substring(0, 24) : a.Text) + "'";
            if (a.Left < 0 || a.Top < 0 || a.Right > area.Width || a.Bottom > area.Height) yield return name + " leaves its box " + a.Bounds + " in " + area;
            for (int j = i + 1; j < list.Count; j++)
                if (a.Bounds.IntersectsWith(list[j].Bounds)) yield return name + " overlaps " + list[j].GetType().Name + " '" + list[j].Text + "'";
            if (a is FlatBtn && System.Windows.Forms.TextRenderer.MeasureText(a.Text, a.Font, Size.Empty, System.Windows.Forms.TextFormatFlags.NoPadding).Width > a.Width)
                yield return name + " text is wider than the button";
            if (a is System.Windows.Forms.Label && !(a is PathLabel) && !a.AutoSize && a.Text.Length > 0
                && System.Windows.Forms.TextRenderer.MeasureText(a.Text, a.Font, new Size(a.Width, int.MaxValue), Wrap).Height > a.Height + 1)
                yield return name + " text does not fit (needs " + System.Windows.Forms.TextRenderer.MeasureText(a.Text, a.Font, new Size(a.Width, int.MaxValue), Wrap) + ", has " + a.Size + ")";
        }
    }

    const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // an App made without its constructor: no tray, hotkey, clipboard or real settings
    static App FakeApp(Store store)
    {
        var app = (App)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(App));
        typeof(App).GetField("S", Private).SetValue(app, new Settings());
        typeof(App).GetField("Store", Private)?.SetValue(app, store);
        typeof(App).GetField("<Store>k__BackingField", Private)?.SetValue(app, store);
        typeof(App).GetField("AppIcon", Private).SetValue(app, SystemIcons.Application);
        return app;
    }

    static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, Private).GetValue(o);

    // the repository folder, found from where the test exe is
    static string Repo()
    {
        for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Theme.cs"))) return d.FullName;
        return null;
    }

    static void WithWindows(string name, Action<App, PulpPanel> run)
    {
        string t = Temp(name);
        Store store = null;
        try
        {
            DataDir.AppDirOverride = t;
            DataDir.Active = Path.Combine(t, "Pulp Data");
            store = new Store(DataDir.Active);
            var app = FakeApp(store);
            using (var panel = new PulpPanel(app)) run(app, panel);
        }
        finally
        {
            store?.FlushAndClose();
            DataDir.Active = null;
            try { Directory.Delete(t, true); } catch { }
        }
    }

    // ------------------------------------------------------------ filters and a history that checks and repairs itself
    static string Hex(char c) => new string(c, 40);

    // text, link, file and image rows, closed cleanly
    static void MakeMixed(string root, int each)
    {
        var s = new Store(root);
        for (int i = 0; i < each; i++)
        {
            s.AddText("plain note " + i, Kind.Text, null, null, "Test");
            s.AddText("https://example.com/page" + i, Kind.Link, null, null, "Test");
            s.AddFiles(new[] { @"C:\docs\file" + i + ".txt" }, "Test");
            string h = new string("0123456789abcdef"[i % 16], 39) + (char)('a' + i / 16);
            File.WriteAllBytes(s.ImagePath(h + ".png"), new byte[] { 1, 2, 3 });
            s.AddImage(h, h + ".png", 10 + i, 10, 3, "Test");
        }
        s.FlushAndClose();
    }

    // overwrites the page of one index with the page of another: the table is fine, that index now lies
    static void BreakIndex(string root, string victim, string donor)
    {
        string path = DataDir.DbPath(root);
        long pageSize, vPage, dPage;
        using (var d = new SqliteDb(path))
        {
            pageSize = d.Scalar("PRAGMA page_size");
            vPage = d.Scalar("SELECT rootpage FROM sqlite_master WHERE name=?", victim);
            dPage = d.Scalar("SELECT rootpage FROM sqlite_master WHERE name=?", donor);
        }
        var bytes = File.ReadAllBytes(path);
        Buffer.BlockCopy(bytes, (int)((dPage - 1) * pageSize), bytes, (int)((vPage - 1) * pageSize), (int)pageSize);
        File.WriteAllBytes(path, bytes);
    }

    static void FilterAndHealthChecks()
    {
        string t = Temp("health");
        string appBefore = DataDir.AppDirOverride;
        try
        {
            DataDir.AppDirOverride = Path.Combine(t, "app");

            // every filter returns its own kind and nothing else, and "Images" with no images is empty, never text
            string only = Path.Combine(t, "only", "Pulp Data");
            var texts = new Store(only);
            for (int i = 0; i < 90; i++) texts.AddText("note " + i, Kind.Text, null, null, "Test");
            Check(texts.List("is:image", 0, 80).Count == 0, "the Images filter shows no text when there are no images");
            Check(texts.List("is:text", 0, 80).Count == 80 && texts.List("is:text", 80, 80).Count == 10, "the Text filter pages through all text");
            texts.FlushAndClose();

            string mixed = Path.Combine(t, "mixed", "Pulp Data");
            MakeMixed(mixed, 20);
            var m = new Store(mixed);
            foreach (var pair in new[] { Tuple.Create("is:text", Kind.Text), Tuple.Create("is:link", Kind.Link), Tuple.Create("is:file", Kind.Files), Tuple.Create("is:image", Kind.Image) })
            {
                var list = m.List(pair.Item1, 0, 80);
                Check(list.Count == 20 && list.All(i => i.Kind == pair.Item2), pair.Item1 + " returns its 20 and only those");
            }
            Check(m.List("", 0, 200).Count == 80 && m.List("is:image note", 0, 80).Count == 0, "All shows everything, and a filter combined with a word still filters");
            long id = m.List("is:link", 0, 1)[0].Id;
            m.SetPinned(id, true);
            Check(m.List("is:pinned", 0, 10).Select(i => i.Id).SequenceEqual(new[] { id }), "the Pinned filter shows only pinned rows");
            m.FlushAndClose();

            // a table made by an older Pulp (columns missing) is completed instead of failing
            string old = Path.Combine(t, "old", "Pulp Data");
            DataDir.EnsureLayout(old);
            using (var d = new SqliteDb(DataDir.DbPath(old)))
            {
                d.Exec("CREATE TABLE items(id INTEGER PRIMARY KEY, kind INTEGER NOT NULL, ts INTEGER NOT NULL, created INTEGER NOT NULL, hash TEXT NOT NULL, text TEXT)");
                d.Exec("INSERT INTO items(kind, ts, created, hash, text) VALUES(0, 1, 1, 't:a', 'kept from an old version')");
            }
            var o = new Store(old);
            o.AddImage(Hex('e'), Hex('e') + ".png", 1, 1, 1, "Test");
            Check(o.List("", 0, 10).Count == 2 && o.List("is:image", 0, 10).Count == 1 && o.List("is:text", 0, 10).Single().Preview == "kept from an old version",
                "an older table gets its missing columns and keeps its clips");
            o.FlushAndClose();

            // an index that disagrees with its table is found at once after a crash or a copy, and rebuilt
            string bad = Path.Combine(t, "bad", "Pulp Data");
            MakeMixed(bad, 12);
            BreakIndex(bad, "ix_kind", "ix_order");
            var v = new Store(bad, verify: true);
            Check(v.Repaired, "a checked open notices a lying index and rebuilds it");
            Check(v.List("is:image", 0, 80).Count == 12 && v.List("is:image", 0, 80).All(i => i.Kind == Kind.Image) && v.List("is:text", 0, 80).Count == 12,
                "after the repair every filter is right again");
            v.FlushAndClose();
            var again = new Store(bad, verify: true);
            Check(!again.Repaired, "and the repaired history passes its next check");
            again.FlushAndClose();

            // closed cleanly: opened fast; killed (the flag is still 'open'): checked first
            string killed = Path.Combine(t, "killed", "Pulp Data");
            MakeMixed(killed, 12);
            BreakIndex(killed, "ix_kind", "ix_order");
            var k = new Store(killed);
            Check(!k.Repaired, "a history that closed cleanly is not checked again on every start");
            k.FlushAndClose();
            using (var d = new SqliteDb(DataDir.DbPath(killed))) d.Exec("INSERT OR REPLACE INTO meta(k, v) VALUES('clean', '0')");
            var k2 = new Store(killed);
            Check(k2.Repaired && k2.List("is:image", 0, 80).Count == 12, "a history that wasn't closed cleanly is checked, and repaired, before it is used");
            k2.FlushAndClose();

            // even a lying index that nobody checked can't put a wrong row under a filter
            string liar = Path.Combine(t, "liar", "Pulp Data");
            MakeMixed(liar, 12);
            BreakIndex(liar, "ix_kind", "ix_order");
            var l = new Store(liar);
            foreach (var w in new[] { "is:image", "is:text", "is:link", "is:file" })
            {
                var kind = w == "is:image" ? Kind.Image : w == "is:text" ? Kind.Text : w == "is:link" ? Kind.Link : Kind.Files;
                Check(l.List(w, 0, 80).All(i => i.Kind == kind), w + " never shows another kind, even with a broken index");
            }
            l.Reindex();
            Check(l.List("is:image", 0, 80).Count == 12 && l.List("is:text", 0, 80).Count == 12, "and a rebuild brings every row back under its filter");
            l.FlushAndClose();

            // salvage: every readable clip from a set-aside history lands in the new one, with its pins
            string src = Path.Combine(t, "src", "Pulp Data");
            MakeMixed(src, 10);
            var sv = new Store(src);
            sv.SetPinned(sv.List("is:text", 0, 1)[0].Id, true);
            sv.FlushAndClose();
            BreakIndex(src, "ix_hash", "ix_order");
            string dst = Path.Combine(t, "dst", "Pulp Data");
            var fresh = new Store(dst);
            long copied = fresh.Salvage(DataDir.DbPath(src));
            Check(copied == 40 && fresh.Count() == 40 && fresh.List("is:pinned", 0, 10).Count == 1 && fresh.List("is:image", 0, 80).Count == 10,
                "a damaged history gives back every clip it can still read (" + copied + " of 40)");
            fresh.FlushAndClose();

            // a copy that is the right size but not the same history is caught before the original is touched
            string from = Path.Combine(t, "move-from", "Pulp Data"), to = Path.Combine(t, "move-to", "Pulp Data");
            MakeMixed(from, 5);
            byte[] before = File.ReadAllBytes(DataDir.DbPath(from));
            bool threw = false;
            try
            {
                DataDir.Move(from, to, (a, b) =>
                {
                    if (b.EndsWith(".partial")) File.WriteAllBytes(b, Enumerable.Repeat((byte)0x5A, (int)new FileInfo(a).Length).ToArray());
                    else File.Copy(a, b);
                });
            }
            catch (IOException) { threw = true; }
            Check(threw && Same(DataDir.DbPath(from), before) && !File.Exists(DataDir.DbPath(to)), "a move whose copy doesn't hold the same clips is undone and the history stays where it was");
            DataDir.Move(from, to);
            Check(Tag(to, out long moved) == null && moved == 20, "a good move arrives with every clip (" + moved + " of 20)");
        }
        finally
        {
            DataDir.AppDirOverride = appBefore;
            DataDir.Active = null;
            try { Directory.Delete(t, true); } catch { }
        }
    }

    // the list on screen always belongs to the filter shown
    static void FilterPanelChecks()
    {
        Motion.Headless = true;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Forms.WindowsFormsSynchronizationContext());
        WithWindows("filters", (app, panel) =>
        {
            var store = app.Store;
            for (int i = 0; i < 6; i++)
            {
                store.AddText("note " + i, Kind.Text, null, null, "Test");
                string h = new string((char)('a' + i), 40);
                File.WriteAllBytes(store.ImagePath(h + ".png"), new byte[] { 1 });
                store.AddImage(h, h + ".png", 8, 8, 1, "Test");
            }
            Func<List<Item>> rows = () => Field<List<Item>>(panel, "rows");
            Action<Func<bool>> wait = done =>
            {
                for (int i = 0; i < 400 && !done(); i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(10); }
            };
            var reload = typeof(PulpPanel).GetMethod("Reload", Private);
            var setFilter = typeof(PulpPanel).GetMethod("SetFilter", Private);
            reload.Invoke(panel, new object[] { true, 0L });
            Check(rows().Count == 12, "All lists everything");

            setFilter.Invoke(panel, new object[] { 3 });   // Images
            Check(rows().Count == 0, "switching filter never leaves the old rows under the new one");
            wait(() => rows().Count > 0);
            Check(rows().Count == 6 && rows().All(i => i.Kind == Kind.Image), "Images shows the 6 images and no text");

            setFilter.Invoke(panel, new object[] { 1 });   // Text
            wait(() => rows().Count > 0 && rows().All(i => i.Kind == Kind.Text));
            Check(rows().Count == 6 && rows().All(i => i.Kind == Kind.Text), "Text shows the 6 notes and no images");

            setFilter.Invoke(panel, new object[] { 4 });   // Files: none yet
            wait(() => rows().Count == 0 && Field<string>(panel, "rowsQuery") == "is:file");
            Check(rows().Count == 0 && Field<string>(panel, "rowsQuery") == "is:file", "a filter with nothing in it is empty, not the previous list");

            setFilter.Invoke(panel, new object[] { 0 });
            wait(() => rows().Count == 12);
            Check(rows().Count == 12, "back on All everything is there");
        });
    }

    // ------------------------------------------------------------ Lexend for the app, Inter / Noto for what was copied
    static void FontScopeChecks()
    {
        Motion.Headless = true;
        WithWindows("fonts", (app, panel) =>
        {
            Func<string, string> face = n => Field<Font>(panel, n).Name;
            foreach (var n in new[] { "fSearch", "fChip", "fChipSel", "fFooter", "fEmpty" })
                Check(face(n).StartsWith("Lexend"), "the app's own text is Lexend: " + n + " (" + face(n) + ")");
            foreach (var n in new[] { "fTitle", "fMeta" })
                Check(face(n).StartsWith("Inter"), "clipboard content is Inter: " + n + " (" + face(n) + ")");
            foreach (var n in new[] { "fTitleAr", "fSearchAr" })
                Check(face(n).StartsWith("Noto Sans Arabic"), "Arabic is Noto Sans Arabic: " + n + " (" + face(n) + ")");
            // rows are drawn with these (MixedText)
            Check(Theme.Ui(Weight.SemiBold, PulpPanel.TitlePt, 1f).Name.StartsWith("Inter") && Theme.UiArabic(Weight.SemiBold, PulpPanel.TitlePt, 1f).Name.StartsWith("Noto Sans Arabic"),
                "row titles and detail lines resolve to Inter and Noto Sans Arabic");

            var search = Field<System.Windows.Forms.TextBox>(panel, "search");
            Check(search.Font.Name.StartsWith("Lexend"), "the search box and its placeholder are Lexend");
            search.Text = "اجتماع";
            Check(search.Font.Name.StartsWith("Noto Sans Arabic"), "typing Arabic switches the search box to Noto Sans Arabic");
            search.Text = "";
            Check(search.Font.Name.StartsWith("Lexend"), "and back to Lexend when cleared");

            // the bottoms of y, g and p must not be cut off
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                typeof(PulpPanel).GetMethod("ApplyDpi", Private).Invoke(panel, new object[] { scale, (Rectangle?)null });
                foreach (var typed in new[] { "", "اجتماع" })
                {
                    search.Text = typed;
                    Check(search.Height >= CrispTextBox.LineHeight(search.Font), "search box is tall enough for " + search.Font.Name + " at " + (int)(scale * 100) + "% (" + search.Height + " of " + CrispTextBox.LineHeight(search.Font) + ")");
                }
                search.Text = "";
                using (var form = new SettingsForm(app, "General"))
                {
                    form.Rescale(scale, null);
                    var cut = All(form).OfType<System.Windows.Forms.TextBox>().Where(b => !b.Multiline && b.Height < CrispTextBox.LineHeight(b.Font))
                        .Select(b => "'" + b.Text + "' " + b.Height + " of " + CrispTextBox.LineHeight(b.Font)).ToList();
                    Check(cut.Count == 0, "Settings text boxes are tall enough at " + (int)(scale * 100) + "%" + (cut.Count > 0 ? " (" + string.Join("; ", cut) + ")" : ""));
                }
            }

            using (var form = new SettingsForm(app, "General"))
            {
                var wrong = All(form).Where(c => c.Text.Length > 0 && !c.Font.Name.StartsWith("Lexend") && c.Font.Name != "Consolas")
                    .Select(c => c.GetType().Name + " " + c.Font.Name).ToList();
                Check(wrong.Count == 0, "Settings headings, labels and buttons are Lexend" + (wrong.Count > 0 ? " (" + string.Join("; ", wrong.Take(5)) + ")" : ""));
            }
        });
        Motion.Headless = false;

        string repo = Repo();
        string licence = repo == null ? "" : File.ReadAllText(Path.Combine(repo, "src", "fonts", "OFL.txt"));
        Check(licence.Contains("The Lexend Project Authors") && licence.Contains("The Inter Project Authors") && licence.Contains("The Noto Project Authors") && licence.Contains("SIL OPEN FONT LICENSE"),
            "the font licence file covers Lexend, Inter and Noto Sans Arabic");
    }

    // ------------------------------------------------------------ nothing stranded in a -wal, history found and restored
    // a history whose clips are still only in the -wal: the files are copied while it is open
    static void MakeUnflushed(string dbPath, string tag, int items)
    {
        string donor = Temp("donor");
        var s = new Store(donor);
        s.SetMeta("tag", tag);
        for (int i = 0; i < items; i++) s.AddText(tag + " sample " + i, Kind.Text, null, null, "Test");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath));
        File.Copy(DataDir.DbPath(donor), dbPath);
        File.Copy(DataDir.DbPath(donor) + "-wal", dbPath + "-wal");
        s.FlushAndClose();
        try { Directory.Delete(donor, true); } catch { }
    }

    // how many clips the database file holds on its own, without any -wal
    static long Alone(string dbPath)
    {
        string copy = Path.Combine(Temp("alone"), "only.db");
        File.Copy(dbPath, copy);
        long n = Store.CountItems(copy);
        try { Directory.Delete(Path.GetDirectoryName(copy), true); } catch { }
        return n;
    }

    static void RecoveryChecks()
    {
        string t = Temp("recovery");
        string appBefore = DataDir.AppDirOverride;
        try
        {
            DataDir.AppDirOverride = Path.Combine(t, "app");

            // WAL flushing
            string flush = Path.Combine(t, "flush", "Pulp Data");
            var s = new Store(flush);
            for (int i = 0; i < 5; i++) s.AddText("flush " + i, Kind.Text, null, null, "Test");
            Check(new FileInfo(DataDir.DbPath(flush) + "-wal").Length > 0, "test data: new clips wait in the -wal while Pulp runs");
            s.FlushAndClose();
            Check(Alone(DataDir.DbPath(flush)) == 5, "closing writes every clip into pulp-history.db itself");

            string loose = Path.Combine(t, "loose", "pulp-history.db");
            MakeUnflushed(loose, "loose", 5);
            Check(Alone(loose) < 5, "test data: without its -wal this database is missing clips");
            Check(Store.Checkpoint(loose) && Alone(loose) == 5, "a checkpoint puts a stranded -wal into the database");

            string from = Path.Combine(t, "from", "Pulp Data"), to = Path.Combine(t, "to", "Pulp Data");
            MakeUnflushed(DataDir.DbPath(from), "moved", 5);
            DataDir.Move(from, to);
            Check(Alone(DataDir.DbPath(to)) == 5, "moving a database with a stranded -wal keeps every clip");

            // empty here, history there: load it without asking
            string empty = Path.Combine(t, "empty", "Pulp Data");
            MakeHistory(empty, "empty", 0);
            string pick = Path.Combine(t, "adopt"), theirs = Path.Combine(pick, "Pulp Data");
            MakeUnflushed(DataDir.DbPath(theirs), "theirs", 5);
            byte[] db = File.ReadAllBytes(DataDir.DbPath(theirs)), wal = File.ReadAllBytes(DataDir.DbPath(theirs) + "-wal");
            var found = DataDir.FindExisting(pick);
            Check(found != null && DataDir.Decide(0, found) == DataDir.Step.Load, "an empty Pulp loads the folder's history without asking");
            Check(Same(DataDir.DbPath(theirs), db) && Same(DataDir.DbPath(theirs) + "-wal", wal), "looking inside a history changes nothing");
            Check(DataDir.Decide(3, found) == DataDir.Step.Ask, "two real histories: Pulp asks");
            string used = DataDir.Switch(empty, pick, DataDir.Choice.UseExisting);
            Check(used == theirs && Tag(used, out long n) == "theirs" && n == 5, "the loaded history has every clip, including those in the -wal");

            string blank = Path.Combine(t, "blank", "Pulp Data");
            MakeHistory(blank, "blank", 0);
            Check(DataDir.Decide(3, DataDir.FindExisting(blank)) == DataDir.Step.Replace, "an empty history in the picked folder is replaced without asking");
            Check(DataDir.Decide(3, null) == DataDir.Step.Move, "a folder without history just receives this one");

            // Replace backs up a complete database
            string mine = Path.Combine(t, "mine", "Pulp Data"), target = Path.Combine(t, "target", "Pulp Data");
            MakeHistory(mine, "mine", 2);
            MakeUnflushed(DataDir.DbPath(target), "target", 5);
            DataDir.Switch(mine, target, DataDir.Choice.Replace);
            var replaced = Directory.GetFiles(DataDir.HistoryDir(target)).Single(f => f.EndsWith(".bak"));
            Check(Alone(replaced) == 5, "the backup made by Replace is complete");

            // never Pulp Data\Pulp Data
            string named = Path.Combine(t, "My clips");
            MakeHistory(named, "named", 1);
            Check(DataDir.ResolveRoot(named) == named && DataDir.ResolveRoot(DataDir.HistoryDir(named)) == named, "a folder holding History\\pulp-history.db is used as it is");
            string outer = Path.Combine(t, "nest", "Pulp Data"), inner = Path.Combine(outer, "Pulp Data");
            MakeHistory(inner, "inner", 1);
            Check(DataDir.ResolveRoot(outer) == inner && DataDir.ResolveRoot(Path.Combine(t, "nest", "Pulp Data", "Pulp Data")) == inner, "an already nested history is found, and no deeper folder is made");

            // 1.6 files on their own, without the picture folders
            string old = Path.Combine(t, "old");
            MakeUnflushed(Path.Combine(old, "history.db"), "old", 5);
            found = DataDir.FindExisting(old);
            Check(found != null && found.LegacyDir == old, "an old history.db with its -wal is recognised by what is in it");
            used = DataDir.Switch(empty, old, DataDir.Choice.UseExisting);
            Check(Tag(used, out n) == "old" && n == 5, "it is migrated into History\\pulp-history.db with every clip");

            // Restore backup
            string root = Path.Combine(t, "restore", "Pulp Data");
            MakeHistory(root, "current", 2);
            var cur = new Store(root);
            cur.AddImage("e", PictureName('e'), 1, 1, 7, "Test");
            cur.FlushAndClose();
            File.WriteAllText(Path.Combine(DataDir.ImagesDir(root), PictureName('e')), "picture");
            string bak = Path.Combine(DataDir.HistoryDir(root), "before-1.7-history.db.bak");
            MakeUnflushed(bak, "backup", 5);
            string junk = Path.Combine(DataDir.HistoryDir(root), "junk.bak");
            File.WriteAllText(junk, "not a database");
            byte[] bakBytes = File.ReadAllBytes(bak), bakWal = File.ReadAllBytes(bak + "-wal");

            var list = DataDir.FindBackups(root);
            Check(list.Count == 1 && list[0].Path == bak && list[0].Items == 5 && list[0].Bytes == bakBytes.Length + bakWal.Length,
                "the backup is found, with its size including the -wal; other .bak files are ignored");
            string aside = DataDir.Restore(root, bak);
            Check(Tag(root, out n) == "backup" && n == 5, "restoring a .bak and .bak-wal pair brings back every clip");
            Check(aside != null && Store.CountItems(aside) == 3, "the history that was in use is saved first");
            Check(Same(bak, bakBytes) && Same(bak + "-wal", bakWal), "the backup itself is left as it was");
            Check(!File.Exists(Path.Combine(DataDir.ImagesDir(root), PictureName('e'))), "pictures only the old history used are set aside with it");

            bool threw = false;
            try { DataDir.Restore(root, junk); } catch (IOException) { threw = true; }
            Check(threw && Tag(root, out n) == "backup" && n == 5, "a file that isn't a history changes nothing");

            DataDir.Restore(root, aside);
            Check(Tag(root, out n) == "current" && n == 3 && File.Exists(Path.Combine(DataDir.ImagesDir(root), PictureName('e'))),
                "going back again returns the history and its picture");
        }
        finally
        {
            DataDir.AppDirOverride = appBefore;
            DataDir.Active = null;
            try { Directory.Delete(t, true); } catch { }
        }
    }

    static void RestoreButtonChecks()
    {
        Motion.Headless = true;
        WithWindows("restore-ui", (app, panel) =>
        {
            using (var form = new SettingsForm(app, "History"))
                Check(!All(form).OfType<FlatBtn>().Any(b => b.Text == "Restore backup"), "no Restore backup button without a backup");
            MakeUnflushed(Path.Combine(DataDir.HistoryDir(DataDir.Active), "before-1.7-history.db.bak"), "x", 5);
            using (var form = new SettingsForm(app, "History"))
                foreach (float scale in new[] { 1f, 1.25f, 1.5f })
                {
                    form.Rescale(scale, null);
                    var problems = All(form).OfType<SettingsCard>().SelectMany(c => Problems(c.Controls.Cast<System.Windows.Forms.Control>(), c.ClientSize)).ToList();
                    Check(All(form).OfType<FlatBtn>().Count(b => b.Text == "Restore backup") == 1
                        && All(form).OfType<System.Windows.Forms.Label>().Any(l => l.Text.StartsWith("Found backup: ")) && problems.Count == 0,
                        "Settings > History offers Restore backup at " + (int)(scale * 100) + "%, nothing overlaps" + (problems.Count > 0 ? " (" + string.Join("; ", problems) + ")" : ""));
                }
        });
        Motion.Headless = false;
    }

    // ------------------------------------------------------------ menu text, shortcut and checkmark sit in the middle of the row
    static void MenuCentreChecks()
    {
        var mode = Theme.Mode;
        Theme.SetMode(ThemeMode.Dark);
        Motion.Headless = true;
        // screen scale x zoom: 80% to 150% zoom on 100% to 150% screens
        foreach (float scale in new[] { 0.8f, 1f, 1.25f, 1.5f, 2.25f })
            using (var menu = new PulpContextMenu { Font = Theme.Lexend(Weight.Medium, Theme.MenuPt, scale), ShowImageMargin = true })
            {
                var item = new System.Windows.Forms.ToolStripMenuItem("HHHH")
                {
                    Checked = true, ShortcutKeyDisplayString = "HHH", ForeColor = Theme.Text, Font = menu.Font,
                    Padding = new System.Windows.Forms.Padding(6, 5, 6, 5),
                };
                menu.Items.Add(item);
                GC.KeepAlive(menu.Handle);
                menu.Size = menu.GetPreferredSize(Size.Empty);
                menu.PerformLayout();
                var offsets = new List<float>();
                using (var bmp = new Bitmap(menu.Width, menu.Height))
                {
                    menu.DrawToBitmap(bmp, new Rectangle(0, 0, menu.Width, menu.Height));
                    var row = item.Bounds;
                    int top = int.MaxValue, bottom = -1, last = -1000;
                    Action close = () => { if (bottom >= 0) offsets.Add((top + bottom + 1) / 2f - (row.Y + row.Height / 2f)); top = int.MaxValue; bottom = -1; };
                    for (int x = 6; x < bmp.Width - 6; x++)
                        for (int y = row.Y; y < Math.Min(row.Bottom, bmp.Height); y++)
                        {
                            var c = bmp.GetPixel(x, y);
                            if (c.R * 0.3 + c.G * 0.59 + c.B * 0.11 < 100) continue;
                            if (x - last > 7) close();   // a gap wider than between letters: checkmark, label, shortcut
                            last = x;
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y);
                        }
                    close();
                }
                Check(offsets.Count == 3 && offsets.All(o => Math.Abs(o) <= Math.Max(1.5f, scale)),
                    "menu checkmark, label and shortcut are centred at " + (int)(scale * 100) + "% (off by " + string.Join(", ", offsets.Select(o => o.ToString("0.0"))) + " px)");
            }
        Motion.Headless = false;
        Theme.SetMode(mode);
    }

    // ------------------------------------------------------------ taskbar / Alt+Tab icons
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);

    static void WindowIconChecks()
    {
        var before = Theme.Accent;
        Motion.Headless = true;
        try
        {
            Theme.SetAccent(Color.FromArgb(76, 168, 255));
            WithWindows("icons", (app, panel) =>
            {
                Func<System.Windows.Forms.Form, int, IntPtr> shown = (f, which) => Native.SendMessage(f.Handle, 0x007F /* WM_GETICON */, (IntPtr)which, IntPtr.Zero);
                var settings = new SettingsForm(app, "General");
                IntPtr big = shown(panel, 1), small = shown(panel, 0);
                Check(big == panel.Icon.Handle && small != IntPtr.Zero, "on startup the taskbar and title bar icons are the accent ones");
                Check(shown(settings, 1) == settings.Icon.Handle && settings.Icon.Handle != big, "Settings has its own icon");
                using (var bmp = panel.Icon.ToBitmap())
                {
                    var edge = bmp.GetPixel(bmp.Width / 12, bmp.Height / 2);
                    Check(edge.B > edge.R + 40, "the window icon is blue for a blue accent (" + edge + ")");
                }
                settings.Dispose();
                using (var bmp = panel.Icon.ToBitmap()) Check(shown(panel, 1) == big && bmp.Width > 0, "closing Settings leaves the main window's icon in place");

                Action<Color> pick = c => { Theme.SetAccent(c); panel.ApplyTheme(Theme.P, Theme.AccentText); };
                pick(Color.FromArgb(176, 124, 255));
                Check(shown(panel, 1) == panel.Icon.Handle, "a new accent reaches the taskbar at once");
                pick(Theme.DefaultAccent);
                Check(shown(panel, 1) == panel.Icon.Handle, "tangerine goes back to the exe's own icon");

                var colours = new[] { Color.FromArgb(76, 168, 255), Theme.DefaultAccent, Color.FromArgb(12, 200, 90) };
                for (int i = 0; i < 12; i++) pick(colours[i % 3]);   // warm up caches
                var me = System.Diagnostics.Process.GetCurrentProcess().Handle;
                int gdi = (int)GetGuiResources(me, 0), user = (int)GetGuiResources(me, 1);
                for (int i = 0; i < 120; i++) pick(colours[i % 3]);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                int gdiMore = (int)GetGuiResources(me, 0) - gdi, userMore = (int)GetGuiResources(me, 1) - user;
                Check(gdiMore < 40 && userMore < 20, "120 accent changes leak no icon handles (GDI " + gdiMore + ", USER " + userMore + ")");
            });
        }
        finally
        {
            Theme.SetAccent(before);
            Motion.Headless = false;
        }
    }

    // ------------------------------------------------------------ the accent colour reaches everything
    static bool Rgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    static void AccentChecks()
    {
        var before = Theme.Accent;
        Motion.Headless = true;
        try
        {
            Theme.SetAccent(Theme.DefaultAccent);
            Check(Rgb(Theme.LogoA, Color.FromArgb(224, 72, 11)) && Rgb(Theme.LogoB, Color.FromArgb(255, 174, 69)), "tangerine keeps the original logo colours");
            Check(Theme.NewAccentIcon() == null, "tangerine keeps the exe's own icon");

            foreach (var accent in new[] { Color.FromArgb(76, 168, 255), Color.FromArgb(176, 124, 255), Color.FromArgb(12, 200, 90) })
            {
                Theme.SetAccent(accent);
                string n = Theme.Hex(accent);
                Check(Rgb(Theme.Accent, accent) && Rgb(Theme.SelTint, accent) && Rgb(Theme.HoverWash, accent) && Rgb(Theme.SelRimTop, Theme.AccentText) && Rgb(Theme.SelRimBot, Theme.AccentText)
                    && Rgb(Theme.AccentSoft, accent) && Rgb(Theme.AccentHover, Theme.Mix(accent, Color.White, 0.22f)), n + ": selection wash, rim and hover colours follow");
                Check(Rgb(Theme.LogoA, Theme.Mix(accent, Color.Black, 0.55f)) && Rgb(Theme.LogoB, Theme.Mix(accent, Color.White, 0.08f)), n + ": the logo gradient is made from it");
            }

            Theme.SetAccent(Color.FromArgb(76, 168, 255));
            using (var b = Theme.RenderLogo(64))
            {
                var edge = b.GetPixel(5, 32);
                Check(b.Width == 64 && b.Height == 64 && edge.B > edge.R + 40, "the drawn logo is blue for a blue accent (" + edge + ")");
            }
            using (var b = new Bitmap(40, 40))
            {
                using (var g = Graphics.FromImage(b)) Theme.DrawLogo(g, new RectangleF(0, 0, 40, 40));
                var edge = b.GetPixel(3, 20);
                Check(edge.B > edge.R + 40, "the sidebar logo follows too (" + edge + ")");
            }

            // window icons: every window gets its own copy, and disposing one leaves the others alone
            var one = Theme.NewAccentIcon();
            var two = Theme.NewAccentIcon();
            Check(one != null && two != null && !ReferenceEquals(one, two), "each window gets its own icon");
            one.Dispose();
            using (var bmp = two.ToBitmap()) Check(bmp.Width > 0, "disposing one icon leaves the other usable");
            two.Dispose();

            string failure = null;
            WithWindows("accent", (app, panel) =>
            {
                try
                {
                    var settings = new SettingsForm(app, "General");
                    Action<Color> pick = c =>
                    {
                        var old = Theme.AccentText;
                        Theme.SetAccent(c);
                        panel.ApplyTheme(Theme.P, old);
                        if (!settings.IsDisposed) settings.ApplyTheme(Theme.P, old);
                    };
                    var seen = new List<System.Drawing.Icon>();
                    foreach (var c in Theme.Presets.Concat(new[] { Theme.DefaultAccent }))
                    {
                        pick(c);
                        seen.Add(panel.Icon);
                        using (var bmp = new Bitmap(settings.Width, settings.Height)) settings.DrawToBitmap(bmp, new Rectangle(Point.Empty, settings.Size));
                        using (var bmp = new Bitmap(panel.Width, panel.Height)) panel.DrawToBitmap(bmp, new Rectangle(Point.Empty, panel.Size));
                    }
                    Check(seen.Distinct().Count() > 5, "the window icon changes with the accent");
                    pick(Theme.Presets[2]);
                    settings.Dispose();
                    using (var bmp = panel.Icon.ToBitmap()) Check(bmp.Width > 0, "closing Settings leaves the main window's icon alive");
                    pick(Theme.Presets[9]);
                    pick(Theme.DefaultAccent);
                    using (var bmp = panel.Icon.ToBitmap()) Check(bmp.Width > 0, "switching back to tangerine after closing Settings works");
                }
                catch (Exception ex) { failure = ex.ToString(); }
            });
            Check(failure == null, "switching through every accent with both windows open never throws" + (failure == null ? "" : ": " + failure));
        }
        finally
        {
            Theme.SetAccent(before);
            Motion.Headless = false;
        }

        // no orange is written into the code anywhere else, so nothing can stay orange after a change
        string repo = Repo();
        Check(repo != null, "source folder found");
        if (repo == null) return;
        var orange = new System.Text.RegularExpressions.Regex(@"255,\s*138,\s*61|FF8A3D|224,\s*72,\s*11|255,\s*174,\s*69", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var left = Directory.GetFiles(Path.Combine(repo, "src"), "*.cs")
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => new { File = Path.GetFileName(f), Line = line, No = i + 1 }))
            .Where(x => orange.IsMatch(x.Line))
            .Where(x => !(x.File == "Theme.cs" && (x.Line.Contains("DefaultAccent =") || x.Line.Contains("SliceLogoA =") || x.Line.Contains("SliceLogoB ="))))
            .Select(x => x.File + ":" + x.No).ToList();
        Check(left.Count == 0, "no hardcoded orange left in the code" + (left.Count > 0 ? " (" + string.Join(", ", left) + ")" : ""));
    }

    // ------------------------------------------------------------ Commit 1: window bounds, tray restore, icon safety, preview path & hit-test
    static void HardeningChecks()
    {
        // 1. Rejecting/clamping -32000 and off-screen saved window rects across multi-monitor layouts
        Check(!WindowBounds.IsValidSaved(new Rectangle(-32000, -32000, 160, 28)), "WindowBounds rejects parked -32000 minimized rect");
        Check(!WindowBounds.IsValidSaved(new Rectangle(-32000, -32000, 500, 680)), "WindowBounds rejects -32000 even with normal size");
        Check(!WindowBounds.IsValidSaved(new Rectangle(100, 100, 50, 50)), "WindowBounds rejects degenerate tiny rect");
        Check(WindowBounds.IsValidSaved(new Rectangle(-1400, 100, 500, 680)), "WindowBounds accepts valid negative left-monitor rect");

        var primary = new Rectangle(0, 0, 1920, 1040);
        var leftMon = new Rectangle(-1920, 0, 1920, 1040);
        var screens2 = new[] { primary, leftMon };
        var screens1 = new[] { primary };

        var onLeft = new Rectangle(-1200, 120, 500, 680);
        Check(WindowBounds.EnsureVisible(onLeft, screens2, primary, new Size(500, 680)) == onLeft, "EnsureVisible keeps valid left-monitor position when monitor is attached");

        var unplugged = WindowBounds.EnsureVisible(onLeft, screens1, primary, new Size(500, 680));
        Check(primary.Contains(unplugged) && unplugged.Width == 500 && unplugged.Height == 680, "EnsureVisible re-centers onto primary when secondary monitor is unplugged");

        var parked = WindowBounds.EnsureVisible(new Rectangle(-32000, -32000, 500, 680), screens1, primary, new Size(500, 680));
        Check(primary.Contains(parked) && parked.X >= 0 && parked.Y >= 0, "EnsureVisible recovers parked -32000 rect onto primary");

        var huge = WindowBounds.EnsureVisible(new Rectangle(5000, 5000, 2400, 1500), screens1, primary, new Size(500, 680));
        Check(huge.Width <= primary.Width && huge.Height <= primary.Height && primary.Contains(huge), "EnsureVisible clamps oversized off-screen rect to monitor working area");

        // 2. Tray-restore opacity reset & icon clone/disposal safety across accent switches
        Motion.Headless = true;
        var accentBefore = Theme.Accent;
        try
        {
            WithWindows("hardening-tray", (app, panel) =>
            {
                panel.Opacity = 0.0;
                panel.ShowWindow();
                Check(Math.Abs(panel.Opacity - 1.0) < 0.001, "ShowWindow restores Opacity to 1.0");
                panel.HidePanel();
                Check(!panel.Visible, "HidePanel hides cleanly");

                // Icon clone/disposal safety: original icon stays alive across rapid accent switches and WindowIcon.Dispose()
                using (var orig = (Icon)app.AppIcon.Clone())
                {
                    using (var form = new System.Windows.Forms.Form())
                    using (var wi = new WindowIcon())
                    {
                        foreach (var c in new[] { Theme.Presets[2], Theme.DefaultAccent, Theme.Presets[5], Theme.DefaultAccent })
                        {
                            Theme.SetAccent(c);
                            wi.Apply(form, orig);
                        }
                        wi.Apply(form, null);
                    }
                    using (var bmp = orig.ToBitmap())
                        Check(bmp.Width > 0, "WindowIcon never disposes caller's original Icon across accent switches");
                }
            });
        }
        finally
        {
            Theme.SetAccent(accentBefore);
            Motion.Headless = false;
        }

        // 3. ImagePreviewPopup path resolution (new 1.7 Clipboard Images, legacy relative, absolute, legacy sibling, thumb fallback)
        string tmp = Path.Combine(Path.GetTempPath(), "PulpTests-imgpath-" + Guid.NewGuid().ToString("N"));
        try
        {
            string root = Path.Combine(tmp, "Pulp Data");
            DataDir.EnsureLayout(root);
            string imgDir = DataDir.ImagesDir(root);
            string thumbDir = DataDir.ThumbsDir(root);
            string legacyDir = Path.Combine(root, "images");
            Directory.CreateDirectory(legacyDir);

            string newFile = Path.Combine(imgDir, "aaa.png"); File.WriteAllBytes(newFile, new byte[] { 1 });
            string legFile = Path.Combine(legacyDir, "bbb.png"); File.WriteAllBytes(legFile, new byte[] { 2 });
            string thmFile = Path.Combine(thumbDir, "ccc.png"); File.WriteAllBytes(thmFile, new byte[] { 3 });
            string absFile = Path.Combine(tmp, "external.png"); File.WriteAllBytes(absFile, new byte[] { 4 });

            Check(Store.ResolveImagePath(root, imgDir, thumbDir, "aaa.png") == newFile, "ResolveImagePath: finds 1.7 Clipboard Images file");
            Check(Store.ResolveImagePath(root, imgDir, thumbDir, @"images\aaa.png") == newFile, "ResolveImagePath: strips legacy relative prefix to find file in Clipboard Images");
            Check(Store.ResolveImagePath(root, imgDir, thumbDir, "bbb.png") == legFile, "ResolveImagePath: falls back to legacy images\\ folder");
            Check(Store.ResolveImagePath(root, imgDir, thumbDir, "ccc.png") == thmFile, "ResolveImagePath: falls back to Thumbnails\\ when full image missing");
            Check(Store.ResolveImagePath(root, imgDir, thumbDir, absFile) == absFile, "ResolveImagePath: resolves absolute legacy path");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // 4. Hover hit-test math across scroll offsets, DPI, and Zoom 80-150%
        foreach (float scale in new[] { 0.8f, 1.0f, 1.25f, 1.5f, 2.25f })
        {
            int listTop = (int)Math.Round(112 * scale);
            int clientW = (int)Math.Round(500 * scale);
            int listH = (int)Math.Round(500 * scale);
            int hText = (int)Math.Round(80 * scale);
            int hImg = (int)Math.Round(104 * scale);
            var listRect = new Rectangle(0, listTop, clientW, listH);
            var heights = new[] { hText, hImg, hText, hImg };
            var tops = new[] { 0, hText, hText + hImg, hText * 2 + hImg };
            int scrollY = hText / 2;

            var img1Card = ImagePreviewLayout.RowCardRect(listTop, tops[1], scrollY, clientW, hImg, scale);
            var ptOnImg1 = new Point(img1Card.X + img1Card.Width / 2, img1Card.Y + img1Card.Height / 2);
            Check(ImagePreviewLayout.HitTestRowIndex(ptOnImg1, listRect, tops, heights, scrollY, scale) == 1,
                "HitTestRowIndex finds scrolled image row at scale " + scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            Check(ImagePreviewLayout.HitTestRowIndex(new Point(clientW / 2, listTop - 4), listRect, tops, heights, scrollY, scale) == -1,
                "HitTestRowIndex ignores points above listTop at scale " + scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    // ------------------------------------------------------------ Commit 2: Hide/Unhide, scaled row icons, hex swatch, video URLs
    static void FeatureChecks()
    {
        // 1. is_hidden schema migration on an existing DB without dropping rows + search privacy + real payload
        string tmp = Path.Combine(Path.GetTempPath(), "PulpTests-hidden-" + Guid.NewGuid().ToString("N"));
        try
        {
            string root = Path.Combine(tmp, "Pulp Data");
            DataDir.EnsureLayout(root);
            string dbPath = DataDir.DbPath(root);
            // Create a legacy 1.8.0 items table WITHOUT the is_hidden column
            using (var raw = new SqliteDb(dbPath))
            {
                raw.Exec(@"CREATE TABLE items(
                    id INTEGER PRIMARY KEY, kind INTEGER NOT NULL, ts INTEGER NOT NULL, created INTEGER NOT NULL,
                    pinned INTEGER NOT NULL DEFAULT 0, hash TEXT NOT NULL, text TEXT, html BLOB, rtf BLOB,
                    rich INTEGER NOT NULL DEFAULT 0, original TEXT, app TEXT, img TEXT,
                    w INTEGER NOT NULL DEFAULT 0, h INTEGER NOT NULL DEFAULT 0, bytes INTEGER NOT NULL DEFAULT 0,
                    lines INTEGER NOT NULL DEFAULT 0, len INTEGER NOT NULL DEFAULT 0, ocr INTEGER NOT NULL DEFAULT 0)");
                raw.Exec("INSERT INTO items(kind, ts, created, pinned, hash, text, app, lines, len) VALUES(0, 1000, 1000, 0, 't:legacy1', 'legacy keep me', 'Notepad', 1, 14)");
            }

            long secretId, normalId;
            using (var st = new Store(root))
            {
                var all = st.List("", 0, 20);
                Check(all.Count == 1 && all[0].Preview == "legacy keep me" && !all[0].IsHidden, "is_hidden migration keeps existing rows with IsHidden=false");

                secretId = st.AddText("super-secret-api-token-9988", Kind.Text, null, null, "Terminal");
                normalId = st.AddText("public-note-hello", Kind.Text, null, null, "Notepad");
                st.SetHidden(secretId, true);

                var secItem = st.GetItem(secretId);
                Check(secItem != null && secItem.IsHidden, "SetHidden(true) persists on the item");
                // Real payload is still intact for copying/pasting without revealing
                var full = st.Get(secretId);
                Check(full != null && full.Text == "super-secret-api-token-9988", "hidden item keeps full real clipboard payload");

                // Search privacy: searching for secret text must NOT return hidden item
                var hitSecret = st.List("super-secret-api-token", 0, 20);
                Check(hitSecret.Count == 0, "search does not match or leak hidden item text");
                var hitNormal = st.List("public-note", 0, 20);
                Check(hitNormal.Count == 1 && hitNormal[0].Id == normalId, "search still matches non-hidden items normally");
                var listedAll = st.List("", 0, 20);
                Check(listedAll.Any(x => x.Id == secretId && x.IsHidden), "unfiltered list still includes hidden item marked IsHidden");
                st.FlushAndClose();
            }

            // Reopen to confirm persistence across restarts
            using (var st2 = new Store(root))
            {
                var secItem = st2.GetItem(secretId);
                Check(secItem != null && secItem.IsHidden, "is_hidden survives reopen");
                st2.SetHidden(secretId, false);
                Check(!st2.GetItem(secretId).IsHidden, "SetHidden(false) clears hidden state");
                Check(st2.List("super-secret-api-token", 0, 20).Count == 1, "once unhidden permanently, search finds the item again");
                st2.FlushAndClose();
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }

        // 2. Hide / reveal / stop-hiding / auto-remask on tray hide in PulpPanel
        Motion.Headless = true;
        try
        {
            WithWindows("hidden-panel", (app, panel) =>
            {
                long id = app.Store.AddText("private-passphrase", Kind.Text, null, null, "Notes");
                var it = app.Store.GetItem(id);
                Check(!panel.IsMasked(it), "normal text item is not masked initially");

                // Clicking Eye hides it
                panel.ToggleEye(it);
                Check(it.IsHidden && panel.IsMasked(it), "ToggleEye on normal item marks it hidden and masked");

                // Clicking Eye again reveals inline
                panel.ToggleEye(it);
                Check(it.IsHidden && !panel.IsMasked(it) && panel.IsRevealed(it.Id), "ToggleEye on masked item reveals it inline");

                // Hiding to tray auto-remasks revealed items
                panel.ShowWindow();
                panel.SetRevealed(it.Id, true);
                Check(!panel.IsMasked(it), "item is revealed while panel is open");
                panel.HidePanel();
                Check(panel.IsMasked(it) && !panel.IsRevealed(it.Id), "HidePanel automatically re-masks temporarily revealed hidden items");

                // Stop hiding clears is_hidden permanently
                panel.StopHiding(it);
                Check(!it.IsHidden && !panel.IsMasked(it), "StopHiding permanently un-hides item");
            });
        }
        finally { Motion.Headless = false; }

        // 3. Scaled row action button hitboxes (non-overlapping at 100-150% DPI and 80-150% Zoom)
        foreach (float dpi in new[] { 1.0f, 1.25f, 1.5f })
        {
            foreach (int zoom in new[] { 80, 100, 120, 150 })
            {
                float s = dpi * zoom / 100f;
                int rowH = (int)Math.Round(80 * s) - (int)Math.Round(4 * s);
                int rightEdge = (int)Math.Round(480 * s);
                var rects = RowActionLayout.ComputeButtons(rightEdge, 120, rowH, 4, s);
                bool ok = rects.Length == 4
                    && RowActionLayout.ActionIconPx(s) >= 12f
                    && RowActionLayout.TypeIconPx(s) > RowActionLayout.ActionIconPx(s)
                    && rects[3].Right == rightEdge;
                for (int i = 0; i < rects.Length && ok; i++)
                {
                    if (rects[i].Width < 18 || rects[i].Height != rects[i].Width) ok = false;
                    if (rects[i].Top < 120 || rects[i].Bottom > 120 + rowH) ok = false;
                    if (i > 0 && rects[i].Left <= rects[i - 1].Right) ok = false; // strictly non-overlapping with gap
                }
                Check(ok, "RowActionLayout non-overlapping buttons at DPI " + (int)(dpi * 100) + "% zoom " + zoom + "%");
            }
        }

        // 4. Hex color parsing helper (#RGB and #RRGGBB)
        Check(RowHelpers.TryParseHexColor("#FF8A3D", out var c1) && c1.R == 255 && c1.G == 138 && c1.B == 61, "TryParseHexColor parses #RRGGBB");
        Check(RowHelpers.TryParseHexColor("  #0fA  ", out var c2) && c2.R == 0 && c2.G == 255 && c2.B == 170, "TryParseHexColor parses trimmed #RGB");
        Check(!RowHelpers.TryParseHexColor("FF8A3D", out _), "TryParseHexColor rejects missing #");
        Check(!RowHelpers.TryParseHexColor("#12345", out _), "TryParseHexColor rejects 5-digit hex");
        Check(!RowHelpers.TryParseHexColor("#GGGGGG", out _), "TryParseHexColor rejects non-hex characters");
        Check(!RowHelpers.TryParseHexColor("color #FF8A3D", out _), "TryParseHexColor rejects multi-word text");

        // 5. Video URL detection helper (Send to Pour)
        Check(Links.IsVideoUrl("https://www.youtube.com/watch?v=dQw4w9WgXcQ"), "IsVideoUrl matches YouTube watch URL");
        Check(Links.IsVideoUrl("https://youtu.be/dQw4w9WgXcQ"), "IsVideoUrl matches youtu.be short URL");
        Check(Links.IsVideoUrl("https://www.twitch.tv/shroud"), "IsVideoUrl matches Twitch URL");
        Check(Links.IsVideoUrl("https://www.tiktok.com/@user/video/123456"), "IsVideoUrl matches TikTok URL");
        Check(Links.IsVideoUrl("https://vimeo.com/12345678"), "IsVideoUrl matches Vimeo URL");
        Check(Links.IsVideoUrl("https://www.instagram.com/reel/ABC123/"), "IsVideoUrl matches Instagram reel URL");
        Check(Links.IsVideoUrl("https://x.com/user/status/123456789"), "IsVideoUrl matches X status URL");
        Check(!Links.IsVideoUrl("https://github.com/iiiPingo/pulp"), "IsVideoUrl rejects non-video GitHub URL");
        Check(!Links.IsVideoUrl("https://www.instagram.com/explore/"), "IsVideoUrl rejects non-video Instagram page");
        Check(!Links.IsVideoUrl("not a url at all"), "IsVideoUrl rejects plain text");
    }
}
