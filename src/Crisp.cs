using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pulp
{
    // Grayscale antialiased text everywhere (no ClearType colour fringes).
    // Owner-drawn text sets the hint on its Graphics (Theme.Crisp). Native controls (TextBox, ComboBox)
    // draw with the HFONT they are given, so they get a copy of their Font made with ANTIALIASED_QUALITY.
    static class Crisp
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class LOGFONT
        {
            public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
            public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision, lfClipPrecision, lfQuality, lfPitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string lfFaceName;
        }
        [DllImport("gdi32.dll", CharSet = CharSet.Auto)] static extern IntPtr CreateFontIndirect([In] LOGFONT lf);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        const int WM_SETFONT = 0x0030;
        const byte ANTIALIASED_QUALITY = 4;

        // gives a native control a grayscale-antialiased copy of its Font; returns the new HFONT (caller frees the old)
        public static void ApplyFont(Control c, ref IntPtr hfont)
        {
            if (c == null || !c.IsHandleCreated) return;
            try
            {
                var lf = new LOGFONT();
                c.Font.ToLogFont(lf);
                lf.lfQuality = ANTIALIASED_QUALITY;
                IntPtr h = CreateFontIndirect(lf);
                if (h == IntPtr.Zero) return;
                SendMessage(c.Handle, WM_SETFONT, h, (IntPtr)1);
                Free(ref hfont);
                hfont = h;
            }
            catch { }
        }

        public static void Free(ref IntPtr hfont)
        {
            if (hfont == IntPtr.Zero) return;
            try { DeleteObject(hfont); } catch { }
            hfont = IntPtr.Zero;
        }
    }

    class CrispTextBox : TextBox
    {
        IntPtr hf;
        public int HorizontalMargin;
        const int WM_CHAR = 0x0102;
        // The height Windows needs to draw one line without cutting off y, g and p. A TextBox's own
        // idea of it is too small for Lexend.
        public static int LineHeight(Font f) => TextRenderer.MeasureText("Agy", f).Height;
        public void ApplyMargins()
        {
            if (IsHandleCreated && HorizontalMargin > 0)
                try { Native.SendMessage(Handle, 0x00D3 /* EM_SETMARGINS */, (IntPtr)3, (IntPtr)((HorizontalMargin << 16) | (HorizontalMargin & 0xFFFF))); }
                catch (EntryPointNotFoundException) { }   // only off Windows (the render tests under Mono)
                catch (DllNotFoundException) { }
        }
        protected override void WndProc(ref Message m)
        {
            // Swallow ASCII 0x7F (DEL box from Ctrl+Backspace) and 0x01 (Ctrl+A beep)
            if (m.Msg == WM_CHAR)
            {
                int ch = m.WParam.ToInt32();
                if (ch == 0x7F || ch == 0x01) return;
            }
            base.WndProc(ref m);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Crisp.ApplyFont(this, ref hf); ApplyMargins(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Crisp.ApplyFont(this, ref hf); ApplyMargins(); }
        protected override void OnHandleDestroyed(EventArgs e) { base.OnHandleDestroyed(e); Crisp.Free(ref hf); }
    }

    class CrispCombo : ComboBox
    {
        IntPtr hf;
        public CrispCombo()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Crisp.ApplyFont(this, ref hf); }
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            Crisp.ApplyFont(this, ref hf);
            ItemHeight = Math.Max(20, (int)Math.Ceiling(Font.GetHeight()) + 6);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            bool sel = (e.State & DrawItemState.Selected) != 0;
            bool editBox = (e.State & DrawItemState.ComboBoxEdit) != 0;
            Color bg = editBox ? Theme.Field : sel ? Theme.MenuHi : Theme.MenuBack;
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);
            if (e.Index >= 0 && e.Index < Items.Count)
            {
                string txt = GetItemText(Items[e.Index]);
                var tr = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
                TextRenderer.DrawText(g, txt, Font, tr, Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            }
        }
        protected override void OnHandleDestroyed(EventArgs e) { base.OnHandleDestroyed(e); Crisp.Free(ref hf); }
    }

    // a Label that draws its own text in grayscale with bundled Inter
    class CrispLabel : Label
    {
        public CrispLabel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); }
        // on the page or a card, the label shows the gradient (and the card's glass) behind its text
        protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, BackColor, ClientRectangle)) base.OnPaintBackground(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            var f = TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | (AutoSize ? TextFormatFlags.SingleLine : TextFormatFlags.WordBreak);
            switch (TextAlign)
            {
                case ContentAlignment.MiddleLeft: case ContentAlignment.MiddleCenter: case ContentAlignment.MiddleRight:
                    f = (f & ~TextFormatFlags.WordBreak) | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis; break;
                case ContentAlignment.BottomLeft: case ContentAlignment.BottomCenter: case ContentAlignment.BottomRight:
                    f |= TextFormatFlags.Bottom; break;
            }
            switch (TextAlign)
            {
                case ContentAlignment.TopCenter: case ContentAlignment.MiddleCenter: case ContentAlignment.BottomCenter: f |= TextFormatFlags.HorizontalCenter; break;
                case ContentAlignment.TopRight: case ContentAlignment.MiddleRight: case ContentAlignment.BottomRight: f |= TextFormatFlags.Right; break;
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : Theme.Dim, f);
        }
    }

    // tooltips drawn by Pulp: theme colours, Lexend, grayscale text, sized for the window's DPI
    static class Tips
    {
        public static ToolTip Make(Func<float> scale)
        {
            var t = new ToolTip { InitialDelay = 450, ReshowDelay = 100, AutoPopDelay = 4000, OwnerDraw = true };
            Func<Font> font = () => Theme.Lexend(Weight.Medium, 9.5f, scale());
            Func<int> pad = () => (int)Math.Round(8 * scale());
            const TextFormatFlags F = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            t.Popup += (o, e) =>
            {
                try
                {
                    var sz = TextRenderer.MeasureText(t.GetToolTip(e.AssociatedControl) ?? "", font(), Size.Empty, F);
                    e.ToolTipSize = new Size(sz.Width + pad() * 2, sz.Height + pad());
                }
                catch { }
            };
            t.Draw += (o, e) =>
            {
                try
                {
                    var g = e.Graphics;
                    Theme.Crisp(g);
                    Surface.FillPopup(g, e.Bounds, 0f, scale());
                    TextRenderer.DrawText(g, e.ToolTipText, font(), e.Bounds, Theme.Text, F | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                catch { }
            };
            return t;
        }
    }

    // One line of clip text in two fonts: Arabic runs in Noto Sans Arabic, the rest in Inter, placed in
    // bidi order. A line whose first letter is Arabic is right-aligned and reads right to left.
    // Too long: cut at the logical end with "…". Never clipped top or bottom (NoClipping).
    static class MixedText
    {
        const TextFormatFlags Base = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
            | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.NoClipping;
        const TextFormatFlags Measure = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        sealed class Piece { public string Text; public bool Arabic, Rtl; public int X, W; }
        sealed class Line { public List<Piece> Pieces = new List<Piece>(); public bool Rtl; public int Width; }

        static readonly Dictionary<string, Line> cache = new Dictionary<string, Line>();

        public static void Draw(Graphics g, string text, Weight w, float pt, float scale, Rectangle r, Color c)
        {
            if (string.IsNullOrEmpty(text) || r.Width <= 0) return;
            var lat = Theme.Ui(w, pt, scale);
            if (!Bidi.HasRtl(text))
            {
                TextRenderer.DrawText(g, text, lat, r, c, Base | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                return;
            }
            var ar = Theme.UiArabic(w, pt, scale);
            var line = Get(g, text, lat, ar, r.Width);
            int x0 = line.Rtl ? r.Right - line.Width : r.X;
            foreach (var p in line.Pieces)
            {
                var pr = new Rectangle(x0 + p.X, r.Y, p.W, r.Height);
                TextRenderer.DrawText(g, p.Text, p.Arabic ? ar : lat, pr, c,
                    Base | (p.Rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left));
            }
        }

        static Line Get(Graphics g, string text, Font lat, Font ar, int width)
        {
            string key = text + "\u0001" + lat.Name + lat.Size + "\u0001" + ar.Size + "\u0001" + width;
            if (cache.TryGetValue(key, out var hit)) return hit;
            var line = Build(g, text, lat, ar);
            if (line.Width > width)
            {
                // longest logical start that still fits with "…" after it
                int lo = 0, hi = text.Length - 1;
                Line best = Build(g, "…", lat, ar);
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2;
                    var l = Build(g, Bidi.Prefix(text, mid) + "…", lat, ar);
                    if (l.Width <= width) { best = l; lo = mid + 1; } else hi = mid - 1;
                }
                best.Rtl = line.Rtl;   // keep the alignment of the whole text
                line = best;
            }
            if (cache.Count > 600) cache.Clear();
            cache[key] = line;
            return line;
        }

        static Line Build(Graphics g, string text, Font lat, Font ar)
        {
            var line = new Line();
            var runs = Bidi.VisualOrder(Bidi.Runs(text, out bool rtl), rtl);
            line.Rtl = rtl;
            int x = 0;
            foreach (var run in runs)
            {
                string s = run.Of(text);
                var f = run.Arabic ? ar : lat;
                int w = TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), Measure | (run.Rtl ? TextFormatFlags.RightToLeft : 0)).Width;
                if (s.Trim().Length == 0) w = Math.Max(w, TextRenderer.MeasureText(g, "x" + s + "x", f, Size.Empty, Measure).Width - TextRenderer.MeasureText(g, "xx", f, Size.Empty, Measure).Width);
                line.Pieces.Add(new Piece { Text = s, Arabic = run.Arabic, Rtl = run.Rtl, X = x, W = w });
                x += w;
            }
            line.Width = x;
            return line;
        }
    }
}
