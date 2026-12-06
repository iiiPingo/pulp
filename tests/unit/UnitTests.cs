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
        TextInputChecks();
        MotionChecks();
        ImagePreviewChecks();
        MenuAndPillChecks();
        AccentAndHsvChecks();
        DataDirChecks();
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

    // ------------------------------------------------------------ Data directory validation, settings round-trip & migration
    static void DataDirChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "pulp-datadir-test-" + Guid.NewGuid().ToString("N"));
        string cur = Path.Combine(root, "current");
        string nested = Path.Combine(cur, "sub");
        string dest = Path.Combine(root, "moved");
        string failDest = Path.Combine(root, "fail-dest");
        string ini = Path.Combine(root, "settings.ini");

        try
        {
            Directory.CreateDirectory(cur);

            // Validation rules
            Check(DataDir.ValidateTarget(cur, "") != null, "DataDir.ValidateTarget rejects empty path");
            Check(DataDir.ValidateTarget(cur, cur) != null, "DataDir.ValidateTarget blocks same folder");
            Check(DataDir.ValidateTarget(cur, cur + Path.DirectorySeparatorChar) != null, "DataDir.ValidateTarget blocks same folder with trailing slash");
            Check(DataDir.ValidateTarget(cur, nested) != null, "DataDir.ValidateTarget blocks nested subfolder");
            Check(DataDir.ValidateTarget(cur, dest) == null, "DataDir.ValidateTarget allows external sibling folder");

            // datadir= settings round-trip
            var st = new Settings { DataDir = dest };
            st.Save(ini);
            var reloaded = Settings.Load(ini);
            Check(reloaded.DataDir == dest && reloaded.EffectiveDataDir == dest, "Settings datadir= round-trips cleanly");

            // Create fake data in cur (history.db, images/, thumbs/)
            Directory.CreateDirectory(Path.Combine(cur, "images"));
            Directory.CreateDirectory(Path.Combine(cur, "thumbs"));
            File.WriteAllText(Path.Combine(cur, "history.db"), "fake-sqlite-bytes-12345");
            File.WriteAllText(Path.Combine(cur, "images", "abc.png"), "fake-image-payload");
            File.WriteAllText(Path.Combine(cur, "thumbs", "abc.png"), "fake-thumb");

            // Rollback on copy failure keeps source untouched and removes partial destination files
            bool threw = false;
            int count = 0;
            try
            {
                DataDir.Migrate(cur, failDest, (src, dst) =>
                {
                    if (++count == 2) throw new IOException("simulated disk full");
                    File.Copy(src, dst, true);
                });
            }
            catch (IOException) { threw = true; }
            Check(threw, "DataDir.Migrate propagates IO failure");
            Check(File.Exists(Path.Combine(cur, "history.db")) && File.Exists(Path.Combine(cur, "images", "abc.png")),
                "DataDir.Migrate rollback preserves all source files");
            Check(!File.Exists(Path.Combine(failDest, "history.db")), "DataDir.Migrate rollback cleans partial destination files");

            // Clean migration moves all files and removes old copies
            DataDir.Migrate(cur, dest);
            Check(File.Exists(Path.Combine(dest, "history.db")) && File.ReadAllText(Path.Combine(dest, "history.db")) == "fake-sqlite-bytes-12345",
                "DataDir.Migrate moves history.db with exact contents");
            Check(File.Exists(Path.Combine(dest, "images", "abc.png")) && File.Exists(Path.Combine(dest, "thumbs", "abc.png")),
                "DataDir.Migrate moves images/ and thumbs/");
            Check(!File.Exists(Path.Combine(cur, "history.db")) && !File.Exists(Path.Combine(cur, "images", "abc.png")),
                "DataDir.Migrate removes old files from previous folder after verification");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }
}
