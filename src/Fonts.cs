using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace Pulp
{
    enum Weight { Medium, SemiBold, Bold }

    // Inter (English) + Noto Sans Arabic (Arabic) ship inside Pulp.exe (src/fonts, SIL Open Font License).
    // Official static, hinted TTFs in three weights each. They are loaded for this process only, never installed.
    // Two registrations are needed: GDI+ (Font objects) uses the PrivateFontCollection,
    // and GDI (TextRenderer, TextBox) finds the same fonts by name through AddFontMemResourceEx.
    static class Fonts
    {
        // family names as Windows sees them (name table ID 1). Bold is the "Bold" style of the plain family.
        public const string Sans = "Inter", SansMedium = "Inter Medium", SansSemi = "Inter SemiBold",
            Arabic = "Noto Sans Arabic", ArabicMedium = "Noto Sans Arabic Med", ArabicSemi = "Noto Sans Arabic SemBd",
            Lexend = "Lexend", LexendMedium = "Lexend Medium";
        public static readonly string[] Files = {
            "Inter-Medium.ttf", "Inter-SemiBold.ttf", "Inter-Bold.ttf",
            "NotoSansArabic-Medium.ttf", "NotoSansArabic-SemiBold.ttf", "NotoSansArabic-Bold.ttf" };
        public static readonly string[] UiFiles = { "Lexend-Medium.ttf", "Lexend-Bold.ttf" };

        static readonly PrivateFontCollection pfc = new PrivateFontCollection();
        static bool loaded;
        static readonly object gate = new object();

        [DllImport("gdi32.dll")]
        static extern IntPtr AddFontMemResourceEx(IntPtr pbFont, uint cbFont, IntPtr pdv, out uint pcFonts);

        static void Load()
        {
            lock (gate)
            {
                if (loaded) return;
                loaded = true;
                var asm = typeof(Fonts).Assembly;
                foreach (var name in Files)
                    LoadOne(asm, name);
                foreach (var name in UiFiles)
                    LoadOne(asm, name);
            }
        }

        static void LoadOne(System.Reflection.Assembly asm, string name)
        {
            try
            {
                byte[] data;
                using (var s = asm.GetManifestResourceStream("Pulp.Fonts." + name))
                {
                    if (s == null) return;
                    using (var ms = new MemoryStream()) { s.CopyTo(ms); data = ms.ToArray(); }
                }
                // GDI+ needs the memory to stay alive for the life of the process: never freed on purpose
                IntPtr mem = Marshal.AllocCoTaskMem(data.Length);
                Marshal.Copy(data, 0, mem, data.Length);
                pfc.AddMemoryFont(mem, data.Length);
                try { AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, out _); }
                catch (DllNotFoundException) { }      // not Windows (tests)
                catch (EntryPointNotFoundException) { }
            }
            catch { }   // a font that fails to load just falls back to Segoe UI
        }

        // the bundled family with this name, or null if it didn't load
        public static FontFamily Family(string name)
        {
            Load();
            foreach (var f in pfc.Families)
                if (f.Name == name) return Usable(f) ? f : Installed(name) ?? f;
            return Mono ? Installed(name) : null;
        }

        // Only off Windows (the tests under Mono): its GDI+ lists memory fonts but can't draw them, and names
        // Lexend Medium "Lexend", so there the same faces are taken from the installed fonts instead.
        static readonly bool Mono = Type.GetType("Mono.Runtime") != null;
        static bool Usable(FontFamily f)
        {
            if (!Mono) return true;
            try { using (var t = new Font(f, 10f, FontStyle.Regular, GraphicsUnit.Pixel)) return t.Height > 0; }
            catch { return false; }
        }
        static FontFamily Installed(string name)
        {
            try { var f = new FontFamily(name); return Usable(f) ? f : null; }
            catch { return null; }
        }

        // family + style for a weight (Bold lives in the plain family as its Bold style)
        public static string FamilyFor(Weight w, bool arabic)
        {
            switch (w)
            {
                case Weight.Bold: return arabic ? Arabic : Sans;
                case Weight.SemiBold: return arabic ? ArabicSemi : SansSemi;
                default: return arabic ? ArabicMedium : SansMedium;
            }
        }

        // points -> pixels at a scale (1 = 96 dpi). Fonts are made in pixels so each window can follow its
        // own monitor's DPI; a size in points would always use the main screen's DPI.
        public static float Px(float pt, float scale) => pt * 96f / 72f * scale;

        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();

        // shared, cached fonts: never dispose what this returns
        public static Font Get(Weight w, float pt, float scale, bool arabic = false)
        {
            float px = Math.Max(1f, (float)Math.Round(Px(pt, scale) * 4) / 4f);   // quarter pixels, so the cache stays small
            string key = (int)w + (arabic ? "a" : "l") + px.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var f)) return f;
                f = Make(w, px, arabic);
                cache[key] = f;
                return f;
            }
        }

        public static Font Make(Weight w, float px, bool arabic)
        {
            if (px < 1f || float.IsNaN(px) || float.IsInfinity(px)) px = 12f;
            var fam = Family(FamilyFor(w, arabic));
            var style = w == Weight.Bold ? FontStyle.Bold : FontStyle.Regular;
            if (fam != null && fam.IsStyleAvailable(style)) return new Font(fam, px, style, GraphicsUnit.Pixel);
            if (fam != null && fam.IsStyleAvailable(FontStyle.Regular)) return new Font(fam, px, FontStyle.Regular, GraphicsUnit.Pixel);
            return new Font("Segoe UI", px, w == Weight.Medium ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel);
        }

        // Minibar's bundled Lexend (Medium / Bold) for Settings, dropdown menus, Pulp name, and filters
        public static Font GetLexend(Weight w, float pt, float scale)
        {
            bool bold = w != Weight.Medium;
            float px = Math.Max(1f, (float)Math.Round(Px(pt, scale) * 4) / 4f);
            string key = (bold ? "xb" : "xm") + px.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var f)) return f;
                var fam = Family(bold ? Lexend : LexendMedium);
                var style = bold ? FontStyle.Bold : FontStyle.Regular;
                if (fam != null && fam.IsStyleAvailable(style)) f = new Font(fam, px, style, GraphicsUnit.Pixel);
                else if (fam != null && fam.IsStyleAvailable(FontStyle.Regular)) f = new Font(fam, px, FontStyle.Regular, GraphicsUnit.Pixel);
                else f = Make(w, px, false);
                cache[key] = f;
                return f;
            }
        }

        // a system font by name (icon glyphs, Consolas), cached the same way
        public static Font Plain(string family, float pt, float scale)
        {
            float px = Math.Max(1f, (float)Math.Round(Px(pt, scale) * 4) / 4f);
            string key = "i" + family + px.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            lock (cache)
            {
                if (cache.TryGetValue(key, out var f)) return f;
                f = new Font(family, px, FontStyle.Regular, GraphicsUnit.Pixel);
                cache[key] = f;
                return f;
            }
        }
    }
}
