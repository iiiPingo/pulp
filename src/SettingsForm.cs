using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Pulp
{
    // ---------------------------------------------------------------- small themed controls
    static class Ux
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
        // native scroll bars that follow the theme (dark on Dark / OLED, normal on Light)
        static readonly List<WeakReference> themed = new List<WeakReference>();
        public static void DarkScrollbars(Control c)
        {
            themed.Add(new WeakReference(c));
            c.HandleCreated += (o, e) => ApplyScrollTheme(c);
        }
        static void ApplyScrollTheme(Control c)
        {
            try { if (c.IsHandleCreated) SetWindowTheme(c.Handle, Theme.IsLight ? "Explorer" : "DarkMode_Explorer", null); } catch { }
        }
        public static void Retheme()
        {
            themed.RemoveAll(w => !(w.Target is Control c) || c.IsDisposed);
            foreach (var w in themed) if (w.Target is Control c) { ApplyScrollTheme(c); c.Invalidate(true); }
        }
    }

    // Grouped rounded card surface (Blend-style): vertical sheen + directional 1px specular rim across Dark, OLED, Light.
    class SettingsCard : Panel
    {
        readonly float s;
        readonly string title;
        readonly Font fHead;
        public SettingsCard(float scale, string header = null)
        {
            s = scale;
            title = header;
            fHead = Theme.Lexend(Weight.Bold, 10.5f, scale);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Lexend(Weight.Medium, 10f, scale);
        }
        int S(float v) => (int)Math.Round(v * s);
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this, Parent != null ? Parent.BackColor : Theme.Bg);   // the page's gradient round the corners
            var r = new RectangleF(0, 0, Width, Height);
            Theme.Tile(g, r, Theme.Card, S(12), s);   // glass over the gradient, lit along the top
            if (!string.IsNullOrEmpty(title))
            {
                TextRenderer.DrawText(g, title, fHead, new Rectangle(S(16), S(10), Math.Max(0, Width - S(32)), S(24)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }
    }

    class DarkBox : Panel
    {
        public readonly TextBox Box;
        readonly float s;
        float focusAlpha;
        public DarkBox(float scale, bool multiline = false, bool mono = false)
        {
            s = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Padding = multiline ? new Padding(S(10), S(8), S(4), S(8)) : new Padding(S(10), S(5), S(10), S(4));
            Box = new CrispTextBox
            {
                AutoSize = multiline,   // one line: as tall as the box allows, so no letters are cut off
                BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text,
                Font = mono ? Fonts.Plain("Consolas", 10f, scale) : Theme.Lexend(Weight.Medium, 10f, scale),
                Multiline = multiline, AcceptsReturn = multiline, WordWrap = false, Dock = DockStyle.Fill,
                ScrollBars = multiline ? ScrollBars.Both : ScrollBars.None,
            };
            if (multiline) Ux.DarkScrollbars(Box);
            TextInputs.Attach(Box);
            Box.GotFocus += (o, e) => Motion.To(this, "focus", 1f, 140.0, v => { focusAlpha = v; if (!IsDisposed) Invalidate(); });
            Box.LostFocus += (o, e) => Motion.To(this, "focus", 0f, 160.0, v => { focusAlpha = v; if (!IsDisposed) Invalidate(); });
            Controls.Add(Box);
        }
        int S(float v) => (int)Math.Round(v * s);
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Crisp(e.Graphics);
            Theme.Back(e.Graphics, this);
            var r = new RectangleF(0, 0, Width, Height);
            Surface.FillRecessed(e.Graphics, r, S(8), s, focusAlpha, Box.ReadOnly && Box.Multiline);
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Box.Focus(); }
        protected override void Dispose(bool disposing) { if (disposing) Motion.CancelOwner(this); base.Dispose(disposing); }
    }

    class Toggle : Control
    {
        bool on;
        float anim;
        readonly float s;
        public event Action Changed;
        public Toggle(string text, float scale)
        {
            s = scale;
            Text = text;
            Font = Theme.Lexend(Weight.Medium, 10f, scale);
            ForeColor = Theme.Text;
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = S(28);
        }
        int S(float v) => (int)Math.Round(v * s);
        public bool On
        {
            get => on;
            set
            {
                if (on == value) return;
                on = value;
                if (IsHandleCreated && Visible)
                    Motion.SpringTo(this, "knob", on ? 1f : 0f, 26f, v => { anim = v; if (!IsDisposed) Invalidate(); }, initial: anim);
                else
                {
                    anim = on ? 1f : 0f;
                    Motion.Snap(this, "knob", anim);
                    Invalidate();
                }
            }
        }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); On = !On; Changed?.Invoke(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space) { On = !On; Changed?.Invoke(); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) Motion.CancelOwner(this); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            float t = Math.Max(0f, Math.Min(1f, anim));
            var pill = new RectangleF(S(1), (Height - S(20)) / 2f, S(40), S(20));
            bool ring = FocusRing.Show(this);   // only while the keyboard is in use (see FocusRing)
            // off: a sunken well; on: the lit accent, faded in as the knob travels
            Theme.Well(g, pill, pill.Height / 2f, s);
            if (t > 0.01f)
            {
                int a = (int)Math.Round(255 * Math.Min(1f, t * 1.4f));
                if (Enabled) Theme.AccentFill(g, pill, pill.Height / 2f, 0, a);
                else Theme.Fill(g, pill, Color.FromArgb(a, Theme.Dim), pill.Height / 2f);
            }
            if (ring) Theme.Stroke(g, RectangleF.Inflate(pill, S(2), S(2)), Theme.AccentText, pill.Height / 2f + S(2), Math.Max(1, s));
            float d = S(12) + (S(14) - S(12)) * t;
            float kxOff = pill.X + S(4);
            float kxOn = pill.Right - S(3) - d;
            float kx = kxOff + (kxOn - kxOff) * t;
            Color knobC = Theme.Mix(Theme.Sub, Theme.KnobOn, t);
            var knob = new RectangleF(kx, pill.Y + (pill.Height - d) / 2f, d, d);
            if (!Theme.IsLight) using (var sh = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillEllipse(sh, knob.X, knob.Y + Math.Max(1, s), d, d);
            using (var b = new SolidBrush(knobC)) g.FillEllipse(b, knob);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(S(52), 0, Width - S(52), Height), Enabled ? ForeColor : Theme.Dim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    class FlatBtn : Control
    {
        public bool Primary, Danger, Selected;
        bool hover, down;
        readonly float s;
        public FlatBtn(string text, float scale, bool primary = false)
        {
            s = scale;
            Text = text;
            Primary = primary;
            Font = Theme.Lexend(primary ? Weight.Bold : Weight.Medium, 10f, scale);
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(S(96), S(32));
        }
        int S(float v) => (int)Math.Round(v * s);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            var r = new RectangleF(0, 0, Width, Height);
            float rad = S(8);
            Color fg;
            if (Primary)
            {
                if (hover && !down) Theme.Halo(g, r, rad, Theme.Accent, S(3), Theme.IsLight ? 50 : 80);
                Surface.FillAccentPill(g, r, rad, s, hover && !down);
                fg = Theme.Ink;
            }
            else if (Selected)
            {
                Surface.FillCard(g, r, rad, s, selected: true);
                fg = Theme.Text;
            }
            else
            {
                Surface.FillCard(g, r, rad, s, selected: false, hovered: hover || down);
                if (hover || down) Surface.FillAccentHover(g, r, rad, down ? 1.6f : 0.9f);
                fg = Danger ? Theme.DangerText : Theme.Text;
            }
            if (FocusRing.Show(this))   // only while the keyboard is in use (see FocusRing)
                Theme.Stroke(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Primary ? Theme.Ink : Theme.AccentText, rad, Math.Max(1, s));
            if (Selected)
                Theme.Fill(g, new RectangleF(Width / 2f - S(8), Height - S(5), S(16), S(2.5f)), Theme.Accent, S(1.25f));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    // a row of choices, one picked (Theme: Dark / OLED / Light), with spring-gliding active pill
    class Segmented : Control
    {
        public readonly string[] Items;
        int index, hover = -1;
        float pillX;
        bool pillInit;
        readonly float s;
        public event Action<int> Picked;
        public Segmented(float scale, params string[] items)
        {
            s = scale;
            Items = items;
            Font = Theme.Lexend(Weight.Medium, 10f, scale);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(S(96) * items.Length + S(8), S(36));
        }
        int S(float v) => (int)Math.Round(v * s);
        public int Index
        {
            get => index;
            set
            {
                value = Math.Max(0, Math.Min(Items.Length - 1, value));
                if (index == value && pillInit) return;
                index = value;
                var target = Cell(index).X;
                if (pillInit && IsHandleCreated && Visible)
                    Motion.SpringTo(this, "pillX", target, 24f, v => { pillX = v; if (!IsDisposed) Invalidate(); }, initial: pillX);
                else
                {
                    pillInit = true;
                    pillX = target;
                    Motion.Snap(this, "pillX", pillX);
                    Invalidate();
                }
            }
        }
        Rectangle Cell(int i)
        {
            int w = (Width - S(8)) / Items.Length;
            return new Rectangle(S(4) + i * w, S(4), w, Height - S(8));
        }
        int Hit(Point p) { for (int i = 0; i < Items.Length; i++) if (Cell(i).Contains(p)) return i; return -1; }
        void Pick(int i) { if (i < 0 || i >= Items.Length) return; bool changed = i != index; Index = i; if (changed) Picked?.Invoke(i); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Focus(); if (e.Button == MouseButtons.Left) Pick(Hit(e.Location)); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { Pick(index - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Pick(index + 1); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) Motion.CancelOwner(this); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            var track = new RectangleF(0, 0, Width, Height);
            Theme.Well(g, track, S(9), s);   // a sunken groove the chosen pill slides along
            if (FocusRing.Show(this))   // only while the keyboard is in use (see FocusRing)
                Theme.Stroke(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Theme.AccentText, S(9), Math.Max(1, s));
            if (!pillInit) { pillInit = true; pillX = Cell(index).X; }
            int cellW = (Width - S(8)) / Items.Length;
            for (int i = 0; i < Items.Length; i++)
            {
                if (i == hover && i != index)
                    Surface.FillAccentHover(g, Cell(i), S(6), 1.0f);
            }
            var activeR = new RectangleF(pillX, S(4), cellW, Height - S(8));
            Theme.Tile(g, activeR, Theme.CardHi, S(6), s);   // the chosen one: brighter glass with a lit edge
            Theme.Fill(g, new RectangleF(activeR.X + activeR.Width / 2f - S(8), activeR.Bottom - S(4), S(16), S(2.5f)), Theme.Accent, S(1.25f));
            for (int i = 0; i < Items.Length; i++)
            {
                var c = Cell(i);
                bool sel = i == index;
                TextRenderer.DrawText(g, Items[i], Font, c, sel || i == hover ? Theme.Text : Theme.Sub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }
    }

    // The accent swatch row (the same as Echoa's): lit accent circles in even 36 px cells, a ring that fades in on hover
    // and stays on the chosen one, and a drawn "+" in a small glass circle for a colour of your own.
    class AccentPicker : Control
    {
        readonly float s;
        readonly Dictionary<string, float> swT = new Dictionary<string, float>();
        string hoverKey;
        public event Action<Color> ColorPicked;
        public event Action CustomClicked;

        public AccentPicker(float scale)
        {
            s = scale;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = S(36);
        }

        int S(float v) => (int)Math.Round(v * s);
        float SwT(string key) => swT.TryGetValue(key, out float v) ? v : 0f;
        int Count => Theme.Presets.Length + 1;
        int CellW => Math.Max(1, Math.Min(S(36), Width / Count));

        void SwatchAnim(string key, float to)
        {
            Motion.SpringTo(this, "sw:" + key, to, omega: 34f, onUpdate: v => { swT[key] = v; if (!IsDisposed) Invalidate(); }, initial: SwT(key), dampingRatio: 0.7f);
        }

        // cell i (the last one is "+"), each the full height of the row so every circle sits on the row's centre line
        internal Rectangle SwatchBox(int i) => new Rectangle(i * CellW, 0, CellW, Height);

        string HitAt(Point p)
        {
            for (int i = 0; i < Count; i++)
                if (SwatchBox(i).Contains(p)) return i == Theme.Presets.Length ? "custom" : "p:" + i;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string h = HitAt(e.Location);
            if (h != hoverKey)
            {
                if (hoverKey != null) SwatchAnim(hoverKey, 0f);
                hoverKey = h;
                if (hoverKey != null) SwatchAnim(hoverKey, 1f);
                Cursor = hoverKey != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverKey != null) { SwatchAnim(hoverKey, 0f); hoverKey = null; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            string h = HitAt(e.Location);
            if (h == null) return;
            if (h == "custom") CustomClicked?.Invoke();
            else if (h.StartsWith("p:", StringComparison.Ordinal) && int.TryParse(h.Substring(2), out int idx) && idx >= 0 && idx < Theme.Presets.Length)
                ColorPicked?.Invoke(Theme.Presets[idx]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            var picked = Theme.Accent;
            bool isPreset = Array.Exists(Theme.Presets, c => c.ToArgb() == picked.ToArgb());
            float k = CellW / (float)S(36);
            for (int i = 0; i < Count; i++)
            {
                var cell = SwatchBox(i);
                bool custom = i == Theme.Presets.Length;
                string key = custom ? "custom" : "p:" + i;
                bool sel = custom ? !isPreset : Theme.Presets[i].ToArgb() == picked.ToArgb();
                float hov = SwT(key);
                var mid = new PointF(cell.X + cell.Width / 2f, cell.Y + cell.Height / 2f);
                float ring = Math.Max(sel ? 1f : 0f, hov * 0.75f);
                if (ring > 0.02f)
                {
                    float outer = (13.6f + 1.8f * ring) * s * k;
                    Color rc = sel ? Theme.Text : Theme.Mix(Theme.Sub, Theme.Text, 0.3f);
                    float w = 1.8f * s * k, rr = outer - w / 2f;
                    using (var pen = new Pen(Color.FromArgb((int)Math.Round(255 * Math.Min(1f, ring)), rc), w))
                        g.DrawEllipse(pen, mid.X - rr, mid.Y - rr, rr * 2f, rr * 2f);
                }
                float r = (10.8f + 1.2f * hov) * s * k;
                var sr = new RectangleF(mid.X - r, mid.Y - r, r * 2f, r * 2f);
                if (custom && isPreset)
                {
                    Surface.FillCard(g, sr, r, s, selected: false, hovered: hov > 0.5f);
                    // drawn, not typed: a typed "+" sits off the middle of the circle (the font's own spacing), a drawn one cannot
                    Icons.Draw(g, "\uE710", sr, hoverKey == "custom" ? Theme.Text : Theme.Sub, r * 1.15f);
                }
                else Theme.AccentFill(g, sr, r, hov, 255, custom ? picked : Theme.Presets[i]);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Motion.CancelOwner(this);
            base.Dispose(disposing);
        }
    }

    // A clickable mini preview of one theme (the same cards as Fizz): that theme's own gradient page, side menu,
    // a glass card with two text lines and an accent switch, and the name under it. The chosen one gets the accent edge.
    class ThemeCard : Control
    {
        readonly Palette pal;
        readonly float s;
        bool hover;
        bool selected;
        public readonly ThemeMode Mode;
        public event Action<ThemeMode> Picked;

        public ThemeCard(ThemeMode mode, string name, float scale)
        {
            Mode = mode;
            pal = Palette.For(mode);
            s = scale;
            Text = name;
            Font = Theme.Lexend(Weight.Medium, 10f, scale);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }
        int S(float v) => (int)Math.Round(v * s);
        Color Rim => pal.Hairline.A > 0 ? pal.Hairline : pal.EdgeTop;   // Dark has no hairline, so its lit edge stands in
        public bool Selected { get => selected; set { if (selected == value) return; selected = value; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); if (!selected) Picked?.Invoke(Mode); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        // the name strip under the preview
        internal Rectangle LabelRect => new Rectangle(S(12), Height - S(30), Width - S(24), S(26));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            var outer = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float rad = S(10);
            if (selected) Theme.Halo(g, outer, rad, Theme.Accent, S(4), Theme.IsLight ? 40 : 60);
            Surface.FillCard(g, outer, rad, s, selected: false, hovered: hover && !selected);
            if (selected) Theme.Fill(g, outer, Color.FromArgb(Theme.IsLight ? 22 : 30, Theme.Accent), rad);
            if (selected) Theme.Stroke(g, outer, Theme.Accent, rad, Math.Max(1.5f, s * 1.5f));
            else if (FocusRing.Show(this)) Theme.Stroke(g, outer, Theme.AccentText, rad, Math.Max(1, s));

            // the mini window, in that theme's own colours
            var win = new RectangleF(S(10) + 0.5f, S(10) + 0.5f, Width - S(20) - 1, Height - S(30) - S(14));
            if (win.Width > 8 && win.Height > 8)
            {
                using (var path = Theme.Round(win, S(6)))
                {
                    using (var b = new LinearGradientBrush(new RectangleF(win.X, win.Y - 1, win.Width, win.Height + 2), pal.CanvasTop, pal.CanvasBottom, 90f))
                        g.FillPath(b, path);
                    var st = g.Save();
                    g.SetClip(path);
                    var nav = new RectangleF(win.X, win.Y, win.Width * 0.24f, win.Height);
                    using (var b = new SolidBrush(pal.NavShade)) g.FillRectangle(b, nav);
                    g.Restore(st);
                    using (var pen = new Pen(Palette.Over(pal.CanvasTop, Rim), 1f)) g.DrawPath(pen, path);
                }
                var card = new RectangleF(win.X + win.Width * 0.24f + S(8), win.Y + S(8), win.Width * 0.76f - S(16), win.Height - S(16));
                if (card.Width > 8 && card.Height > 8)
                {
                    using (var path = Theme.Round(card, S(4)))
                    {
                        using (var b = new SolidBrush(Palette.Over(pal.Bg, pal.GCard))) g.FillPath(b, path);
                        using (var pen = new Pen(Palette.Over(pal.Bg, Rim), 1f)) g.DrawPath(pen, path);
                    }
                    float lh = Math.Max(2f, S(4));
                    using (var b = new SolidBrush(pal.Text)) g.FillRectangle(b, card.X + S(8), card.Y + S(8), card.Width * 0.55f, lh);
                    using (var b = new SolidBrush(pal.Sub)) g.FillRectangle(b, card.X + S(8), card.Y + S(8) + lh * 2.2f, card.Width * 0.38f, lh);
                    float th = S(10), tw = S(18);
                    Theme.AccentFill(g, new RectangleF(card.Right - tw - S(8), card.Bottom - th - S(8), tw, th), th / 2);
                }
            }
            var lr = LabelRect;
            TextRenderer.DrawText(g, Text, Font, lr, selected ? Theme.Text : Theme.Sub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            if (selected)
            {
                float d = S(8);
                using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, lr.Right - d, lr.Y + (lr.Height - d) / 2f, d, d);
            }
        }
    }

    // A round icon button (zoom out / zoom in): the icon is drawn, not typed, so it sits exactly in the middle at every size.
    class RoundBtn : Control
    {
        readonly float s;
        public string Glyph;
        bool hover, down;
        public RoundBtn(string glyph, float scale)
        {
            Glyph = glyph;
            s = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(S(32), S(32));
        }
        int S(float v) => (int)Math.Round(v * s);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        // the circle: as big as the shorter side, in the middle
        internal RectangleF Circle { get { float d = Math.Min(Width, Height) - 1f; return new RectangleF((Width - d) / 2f, (Height - d) / 2f, d, d); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            Theme.Back(g, this);
            var r = Circle;
            Surface.FillCard(g, r, r.Height / 2f, s, selected: false, hovered: hover || down);
            if (hover || down) Surface.FillAccentHover(g, r, r.Height / 2f, down ? 1.6f : 0.9f);
            if (FocusRing.Show(this)) Theme.Stroke(g, r, Theme.AccentText, r.Height / 2f, Math.Max(1, s));
            Icons.Draw(g, Glyph, r, Enabled ? Theme.Text : Theme.Dim, r.Height * 0.5f);
        }
    }

    // ---------------------------------------------------------------- the window
    class SettingsForm : Form
    {
        readonly App app;
        float s;                // this window's monitor scale; a DPI change rebuilds the page controls
        readonly string[] pages = { "General", "History", "Link cleaner", "Ignored apps" };
        static readonly string[] pageIcons = { "\uE713", "\uE81C", "\uE71B", "\uE8D7" }; // Settings, History, Link, Shield/Apps
        readonly List<Panel> pagePanels = new List<Panel>();
        Font fBody, fSmall, fTitle, fNav, fNavIcon, fLogo;
        int page, hoverNav = -1;
        bool hoverToggle;
        bool sidebarCollapsed;
        float navWAnim, navPillY;
        bool navPillInit;
        Label status;
        FlatBtn saveBtn, cancelBtn;
        ToolTip navTip;

        // controls
        DarkBox hotkeyBox, maxItems, imageCap, keepFmt, rules, tryLink, ignored;
        Toggle tPaste, tHide, tStart, tPaused, tSmoothUi, tImages, tClean;
        Label imageUsage, dataDirLabel, tryResult, rulesErrors, backupNote;
        SettingsCard dataCard;
        FlatBtn restoreBtn;   // only there when History\ holds a backup
        FlatBtn rulesMine, rulesBuiltIn;
        ComboBox runningApps;
        ThemeCard[] themeCards;
        CrispLabel zoomValue;
        float dpi;              // the monitor's own scale; s is this times the UI zoom
        int workH;              // height of the screen's work area, so a big zoom never makes the window taller than the screen
        AccentPicker accentPick;
        readonly WindowIcon winIcon = new WindowIcon();
        Hotkey pendingHotkey;
        bool hotkeySuspended, showingBuiltIn;
        string userRulesText;

        int S(float v) => (int)Math.Round(v * s);
        int NavExpanded => S(168);
        int NavCollapsed => S(52);
        int NavW => (int)Math.Round(navWAnim > 0 ? navWAnim : (sidebarCollapsed ? NavCollapsed : NavExpanded));
        // 720 x 620 at 100%, never taller than the screen's work area (less room for the title bar)
        internal const int BaseW = 720, BaseH = 620, BaseMinH = 360;
        internal static Size ClientFor(float scale, float monitorDpi, int workAreaH)
        {
            int r(float v) => (int)Math.Round(v * scale);
            return new Size(r(BaseW), Math.Min(r(BaseH), Math.Max(r(BaseMinH), workAreaH - (int)Math.Round(56 * monitorDpi))));
        }
        int W => ClientFor(s, dpi, workH).Width;
        int H => ClientFor(s, dpi, workH).Height;
        float ZoomedScale(float d) => d * Zoom.Clamp(app.S.Zoom) / 100f;
        Rectangle Content => new Rectangle(NavW + S(20), S(16), W - NavW - S(40), H - S(82));
        Rectangle ToggleRect => new Rectangle(sidebarCollapsed ? (NavW - S(32)) / 2 : NavW - S(38), S(19), S(32), S(32));

        public SettingsForm(App a, string startPage)
        {
            app = a;
            Text = "Pulp settings";
            winIcon.Apply(this, app.AppIcon);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            dpi = Dpi.ForPoint(Cursor.Position);   // it opens centred on the screen under the mouse
            s = ZoomedScale(dpi);
            sidebarCollapsed = app.S.SidebarCollapsed;
            navWAnim = sidebarCollapsed ? NavCollapsed : NavExpanded;
            navTip = Tips.Make(() => s);
            pendingHotkey = app.S.Hotkey;
            Build(startPage);
        }

        void MakeFonts()
        {
            fBody = Theme.Lexend(Weight.Medium, 10f, s);
            fSmall = Theme.Lexend(Weight.Medium, 9f, s);
            fTitle = Theme.Lexend(Weight.Bold, 15f, s);
            fNav = Theme.Lexend(Weight.Medium, 10.5f, s);
            fNavIcon = Theme.Icon(11.5f, s);
            fLogo = Theme.Lexend(Weight.Bold, 13f, s);
            Font = fBody;
        }

        void Build(string startPage)
        {
            try { workH = Screen.FromPoint(IsHandleCreated ? new Point(Left + Width / 2, Top + Height / 2) : Cursor.Position).WorkingArea.Height; }
            catch { workH = 100000; }
            ClientSize = new Size(W, H);
            navWAnim = sidebarCollapsed ? NavCollapsed : NavExpanded;
            navPillInit = false;
            MakeFonts();
            BuildGeneral();
            BuildHistory();
            BuildLinks();
            BuildIgnored();

            saveBtn = new FlatBtn("Save", s, true) { Location = new Point(W - S(20) - S(96), H - S(50)) };
            saveBtn.Click += (o, e) => Save();
            cancelBtn = new FlatBtn("Cancel", s) { Location = new Point(saveBtn.Left - S(104), saveBtn.Top) };
            cancelBtn.Click += (o, e) => Close();
            status = new CrispLabel { AutoSize = false, Location = new Point(NavW + S(20), saveBtn.Top), Size = new Size(cancelBtn.Left - NavW - S(32), saveBtn.Height), ForeColor = Theme.Red, Font = fSmall, TextAlign = ContentAlignment.MiddleLeft, BackColor = Theme.Bg };
            Controls.Add(saveBtn);
            Controls.Add(cancelBtn);
            Controls.Add(status);
            AcceptButton = null;
            CancelButton = null;

            int start = Array.IndexOf(pages, startPage ?? "");
            AnchorCardRows();
            ShowPage(start < 0 ? 0 : start);
            LayoutSidebarDependent();
        }

        // Card rows keep their right inset when a card gets wider or narrower (side menu folded, scroll bar shown):
        // whatever was laid out to end 16 px from the card's right edge stays 16 px from it.
        void AnchorCardRows()
        {
            foreach (var p in pagePanels)
                foreach (Control card in p.Controls)
                {
                    if (!(card is SettingsCard)) continue;
                    int right = card.Width - S(16);
                    foreach (Control c in card.Controls)
                    {
                        if (Math.Abs(c.Right - right) > 1) continue;
                        c.Anchor = c.Left < card.Width / 2 ? AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Top | AnchorStyles.Right;
                    }
                }
        }

        // the width every card on a page gets: the whole page, less the scroll bar when the page has to scroll
        internal static int CardWidth(Panel p, float scale)
        {
            int bottom = 0;
            foreach (Control c in p.Controls) bottom = Math.Max(bottom, c.Bottom - p.AutoScrollPosition.Y);
            bool scrolls = bottom > p.ClientSize.Height + 1;
            return p.Width - (scrolls ? SystemInformation.VerticalScrollBarWidth + (int)Math.Round(6 * scale) : 0);
        }

        void LayoutSidebarDependent()
        {
            var c = Content;
            foreach (var p in pagePanels)
            {
                p.Location = c.Location;
                p.Size = c.Size;
                int cardW = CardWidth(p, s);
                // cards and the page's note line are never wider than the page beside its scroll bar, so it never scrolls sideways
                foreach (Control child in p.Controls)
                    if ((child is SettingsCard || (child is Label l && !l.AutoSize)) && child.Width != cardW) child.Width = cardW;
            }
            if (status != null && cancelBtn != null)
            {
                status.Location = new Point(NavW + S(20), saveBtn.Top);
                status.Size = new Size(Math.Max(S(40), cancelBtn.Left - NavW - S(32)), saveBtn.Height);
            }
        }

        void ToggleSidebar()
        {
            sidebarCollapsed = !sidebarCollapsed;
            app.S.SidebarCollapsed = sidebarCollapsed;
            try { app.S.Save(); } catch { }
            float target = sidebarCollapsed ? NavCollapsed : NavExpanded;
            Motion.To(this, "navW", target, 180.0, v =>
            {
                navWAnim = v;
                if (!IsDisposed) { LayoutSidebarDependent(); Invalidate(); }
            }, () =>
            {
                navWAnim = target;
                if (!IsDisposed) { LayoutSidebarDependent(); Invalidate(); }
            }, initial: navWAnim);
        }

        // moved to a monitor with another DPI: rebuild every control at the new size (never stretched),
        // keeping whatever was typed or switched but not saved yet
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Dpi.WM_DPICHANGED)
            {
                try { Rescale(Dpi.FromMessage(m.WParam), Dpi.SuggestedRect(m.LParam)); }
                catch (Exception ex) { Log.Crash(ex); }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ActiveControl = null;
            if (hotkeyBox.Box.Focused) Focus();
            float d = Dpi.ForWindow(Handle);
            if (Math.Abs(d - dpi) > 0.001f) Rescale(d, null);
        }

        // a new monitor scale (d): the same zoom on top of it
        public void Rescale(float d, Rectangle? suggested)
        {
            if (d > 0.25f) dpi = d;
            RebuildAt(ZoomedScale(dpi), suggested);
        }

        // the UI zoom changed (here or in the history window): rebuild at the new size where the window is now
        public void ApplyZoom()
        {
            if (IsDisposed) return;
            RebuildAt(ZoomedScale(dpi), Visible ? new Rectangle(Location, Size) : (Rectangle?)null);
            KeepOnScreen();
        }

        void KeepOnScreen()
        {
            if (!Visible) return;
            try
            {
                var wa = Screen.FromControl(this).WorkingArea;
                int x = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width));
                int y = Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height));
                if (x != Left || y != Top) Location = new Point(x, y);
            }
            catch { }
        }

        void SetZoom(int pct) => app.SetZoom(pct);

        void RebuildAt(float d, Rectangle? suggested)
        {
            if (Math.Abs(d - s) < 0.001f) { if (suggested.HasValue) Location = suggested.Value.Location; return; }
            var on = new[] { tPaste.On, tHide.On, tStart.On, tPaused.On, tSmoothUi.On, tImages.On, tClean.On };
            var texts = new[] { maxItems.Box.Text, imageCap.Box.Text, keepFmt.Box.Text, tryLink.Box.Text, ignored.Box.Text };
            object running = runningApps.SelectedItem;
            bool builtIn = showingBuiltIn;
            string st = status.Text;
            int pg = page;
            if (hotkeyBox.Box.Focused) ActiveControl = null;

            SuspendLayout();
            var old = new List<Control>();
            foreach (Control c in Controls) old.Add(c);
            Controls.Clear();
            foreach (var c in old) c.Dispose();
            pagePanels.Clear();
            s = d;
            Build(pages[pg]);
            tPaste.On = on[0]; tHide.On = on[1]; tStart.On = on[2]; tPaused.On = on[3]; tSmoothUi.On = on[4]; tImages.On = on[5]; tClean.On = on[6];
            maxItems.Box.Text = texts[0]; imageCap.Box.Text = texts[1]; keepFmt.Box.Text = texts[2]; tryLink.Box.Text = texts[3]; ignored.Box.Text = texts[4];
            if (running != null && runningApps.Items.Contains(running)) runningApps.SelectedItem = running;
            ShowRules(builtIn);
            status.Text = st;
            if (suggested.HasValue) Location = suggested.Value.Location;
            else if (Visible) CenterToScreen();
            ResumeLayout(true);
            Invalidate(true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
            winIcon.Push(this);
        }

        // live theme / accent switch: owner-drawn controls repaint, native ones get their colours remapped by role
        public void ApplyTheme(Palette before, Color accentBefore)
        {
            Theme.Recolour(this, before, accentBefore);
            if (themeCards != null) foreach (var tc in themeCards) tc.Selected = tc.Mode == Theme.Mode;
            if (IsHandleCreated) Theme.ApplyTitleBar(Handle);
            winIcon.Apply(this, app.AppIcon);
            Invalidate(true);
        }

        public void RefreshDataDir()
        {
            if (dataDirLabel != null && !dataDirLabel.IsDisposed)
                dataDirLabel.Text = DataDir.Active;
            UpdateUsage();
            ShowBackups();
        }

        // a Restore backup row at the bottom of the Data folder card, when there is something to restore
        void ShowBackups()
        {
            if (dataCard == null || dataCard.IsDisposed) return;
            List<DataDir.Backup> found;
            try { found = DataDir.FindBackups(DataDir.Active); }
            catch (Exception ex) { Log.Crash(ex); return; }
            bool any = found.Count > 0;
            if (any && restoreBtn == null)
            {
                dataCard.Height = S(180);
                restoreBtn = Btn(dataCard, "Restore backup", S(16), S(132), S(140), () => { if (app.RestoreBackup(this)) RefreshDataDir(); });
                backupNote = Lbl(dataCard, "", S(138), Theme.Dim, fSmall, x: 168, h: S(20));
            }
            else if (!any && restoreBtn != null)
            {
                restoreBtn.Dispose();
                backupNote.Dispose();
                restoreBtn = null;
                backupNote = null;
                dataCard.Height = S(138);
            }
            if (!any) return;
            var b = found[0];
            string date = b.When.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            backupNote.Text = found.Count == 1
                ? "Found backup: " + PulpPanel.FmtSize(b.Bytes) + ", " + date
                : "Found " + found.Count + " backups, newest " + PulpPanel.FmtSize(b.Bytes);
        }

        // Ctrl + = / - / 0 zoom the whole UI, as in the history window
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!(hotkeyBox != null && hotkeyBox.Box.Focused) && (keyData & Keys.Control) != 0 && (keyData & Keys.Alt) == 0)
            {
                var k = keyData & Keys.KeyCode;
                if (k == Keys.Oemplus || k == Keys.Add) { SetZoom(Zoom.Step(app.S.Zoom, 1)); return true; }
                if (k == Keys.OemMinus || k == Keys.Subtract) { SetZoom(Zoom.Step(app.S.Zoom, -1)); return true; }
                if (k == Keys.D0 || k == Keys.NumPad0) { SetZoom(Zoom.Normal); return true; }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Ctrl + mouse wheel anywhere over this window zooms too (the wheel would otherwise go to the page under the pointer)
        sealed class WheelZoom : IMessageFilter
        {
            readonly SettingsForm f;
            int acc;
            public WheelZoom(SettingsForm form) { f = form; }
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020A || f.IsDisposed || !f.ContainsFocus) return false;   // WM_MOUSEWHEEL, only while this window is active
                if ((Control.ModifierKeys & Keys.Control) == 0) return false;
                int delta = (short)((long)m.WParam >> 16 & 0xFFFF);
                acc += delta;
                if (Math.Abs(acc) >= 120) { f.SetZoom(Zoom.Step(f.app.S.Zoom, acc)); acc = 0; }
                return true;
            }
        }
        WheelZoom wheelZoom;

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (wheelZoom == null) { wheelZoom = new WheelZoom(this); Application.AddMessageFilter(wheelZoom); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !(hotkeyBox != null && hotkeyBox.Box.Focused)) { Close(); e.Handled = true; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (wheelZoom != null) { Application.RemoveMessageFilter(wheelZoom); wheelZoom = null; }
            Motion.CancelOwner(this);
            base.OnFormClosed(e);
            if (hotkeySuspended) { app.ResumeHotkey(); hotkeySuspended = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Motion.CancelOwner(this); navTip?.Dispose(); }
            base.Dispose(disposing);
            if (disposing) winIcon.Dispose();
        }

        // ------------------------------------------------------------ layout helpers
        Panel NewPage(string title, string subtitle, out int y)
        {
            var c = Content;
            var p = new SPanel { Location = c.Location, Size = c.Size, BackColor = Theme.Bg, Font = fBody, Visible = false, AutoScroll = true };
            Ux.DarkScrollbars(p);
            p.Controls.Add(new CrispLabel { Text = title, Font = fTitle, ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 0), BackColor = Theme.Bg });
            if (subtitle != null)
            {
                p.Controls.Add(new CrispLabel { Text = subtitle, Font = fSmall, ForeColor = Theme.Sub, AutoSize = false, Size = new Size(c.Width - S(4), S(40)), Location = new Point(0, S(32)), BackColor = Theme.Bg });
                y = S(78);
            }
            else y = S(38);
            Controls.Add(p);
            pagePanels.Add(p);
            return p;
        }

        SettingsCard AddCard(Panel p, string header, int y, int h)
        {
            int w = p.Width - S(18);
            var card = new SettingsCard(s, header) { Location = new Point(0, y), Size = new Size(w, h) };
            p.Controls.Add(card);
            return card;
        }

        Label Lbl(Control p, string text, int y, Color? color = null, Font f = null, int h = 0, int x = 16, int w = 0)
        {
            int sx = S(x);
            var l = new CrispLabel { Text = text, Font = f ?? fBody, ForeColor = color ?? Theme.Text, BackColor = p.BackColor, AutoSize = h == 0 && w == 0, Location = new Point(sx, y) };
            if (h > 0 || w > 0) l.Size = new Size(w > 0 ? w : Math.Max(S(40), p.Width - sx - S(16)), h > 0 ? h : S(20));
            p.Controls.Add(l);
            return l;
        }

        // a row's label, as tall as the row and centred on it, so it lines up with the controls beside it
        Label RowLabel(Control p, string text, int y, int rowH, int w)
        {
            var l = new CrispLabel { Text = text, Font = fBody, ForeColor = Theme.Text, BackColor = p.BackColor, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Location = new Point(S(16), y), Size = new Size(w, rowH) };
            p.Controls.Add(l);
            return l;
        }

        Toggle AddToggle(Control p, string text, int y, bool value)
        {
            var t = new Toggle(text, s) { Location = new Point(S(16), y), Width = Math.Max(S(120), p.Width - S(32)), BackColor = p.BackColor, On = value };
            p.Controls.Add(t);
            return t;
        }

        DarkBox Box(Control p, int x, int y, int w, int h, bool multiline = false, bool mono = false)
        {
            var b = new DarkBox(s, multiline, mono) { Location = new Point(x, y), Size = new Size(w, h), BackColor = p.BackColor };
            p.Controls.Add(b);
            return b;
        }

        DarkBox Number(Control p, int x, int y, int value)
        {
            var b = Box(p, x, y, S(96), S(32));
            b.Box.Text = value.ToString();
            b.Box.TextAlign = HorizontalAlignment.Right;
            b.Box.KeyPress += (o, e) => { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };
            return b;
        }

        // "label [ 123 ] suffix", placed by measured text width inside a card
        DarkBox LabeledNumber(Control p, string label, string suffix, int y, int value)
        {
            Lbl(p, label, y + S(6));
            int w = TextRenderer.MeasureText(label, fBody, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            var box = Number(p, S(16) + w + S(10), y, value);
            Lbl(p, suffix, y + S(6), x: 0);
            var suf = p.Controls[p.Controls.Count - 1];
            suf.Location = new Point(box.Right + S(10), y + S(6));
            return box;
        }

        FlatBtn Btn(Control p, string text, int x, int y, int w, Action click)
        {
            var b = new FlatBtn(text, s) { Location = new Point(x, y), Size = new Size(w, S(32)), BackColor = p.BackColor };
            b.Click += (o, e) => click();
            p.Controls.Add(b);
            return b;
        }

        // ------------------------------------------------------------ pages
        void BuildGeneral()
        {
            var p = NewPage("General", null, out int y);

            // Card 1: Appearance. Theme cards (as in Fizz), accent swatches, UI zoom and Smooth UI, each on its own row;
            // a row's label and its controls share one centre line, and every row ends 16 px from the card's right edge.
            var cApp = AddCard(p, "Appearance", y, S(352));
            int inner = cApp.Width - S(32);
            Lbl(cApp, "Theme", S(40), Theme.Sub, fSmall, h: S(20));
            var modes = new[] { ThemeMode.Oled, ThemeMode.Dark, ThemeMode.Light };
            var names = new[] { "OLED", "Dark", "Light" };
            themeCards = new ThemeCard[modes.Length];
            int gap = S(12), tcW = (inner - gap * (modes.Length - 1)) / modes.Length, tcH = S(104);
            for (int i = 0; i < modes.Length; i++)
            {
                // the last card takes any odd pixels, so the row ends exactly on the right inset
                int x = S(16) + i * (tcW + gap), w = i == modes.Length - 1 ? S(16) + inner - x : tcW;
                var tc = new ThemeCard(modes[i], names[i], s) { Location = new Point(x, S(64)), Size = new Size(w, tcH), BackColor = cApp.BackColor, Selected = modes[i] == Theme.Mode };
                tc.Picked += m => app.ApplyTheme(m);
                themeCards[i] = tc;
                cApp.Controls.Add(tc);
            }

            int rowH = S(36), labelW = S(80), ctrlX = S(16) + labelW;
            int rowAccent = S(64) + tcH + S(14);
            RowLabel(cApp, "Accent", rowAccent, rowH, labelW);
            accentPick = new AccentPicker(s) { Location = new Point(ctrlX, rowAccent), Size = new Size(cApp.Width - S(16) - ctrlX, rowH), BackColor = cApp.BackColor };
            accentPick.ColorPicked += c => app.ApplyAccent(c);
            accentPick.CustomClicked += () =>
            {
                using (var dlg = new ColorPickerForm(s, Theme.Accent) { TopMost = TopMost })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                        app.ApplyAccent(dlg.SelectedColor);
                }
            };
            cApp.Controls.Add(accentPick);

            int rowZoom = rowAccent + rowH + S(8);
            RowLabel(cApp, "UI zoom", rowZoom, rowH, labelW);
            int btn = S(32), by = rowZoom + (rowH - btn) / 2;
            var zOut = new RoundBtn("\uE738", s) { Location = new Point(ctrlX, by), Size = new Size(btn, btn), BackColor = cApp.BackColor };
            zOut.Click += (o, e) => SetZoom(Zoom.Step(app.S.Zoom, -1));
            zoomValue = new CrispLabel { Text = Zoom.Clamp(app.S.Zoom) + "%", Font = fBody, ForeColor = Theme.Text, BackColor = cApp.BackColor, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(zOut.Right + S(4), rowZoom), Size = new Size(S(60), rowH) };
            var zIn = new RoundBtn("\uE710", s) { Location = new Point(zoomValue.Right + S(4), by), Size = new Size(btn, btn), BackColor = cApp.BackColor };
            zIn.Click += (o, e) => SetZoom(Zoom.Step(app.S.Zoom, 1));
            var zReset = Btn(cApp, "Reset", zIn.Right + S(12), by, S(80), () => SetZoom(Zoom.Normal));
            zOut.Enabled = app.S.Zoom > Zoom.Min;
            zIn.Enabled = app.S.Zoom < Zoom.Max;
            cApp.Controls.Add(zOut); cApp.Controls.Add(zoomValue); cApp.Controls.Add(zIn);
            Lbl(cApp, "or Ctrl + mouse wheel", rowZoom + (rowH - S(20)) / 2, Theme.Dim, fSmall, x: (int)Math.Round((zReset.Right + S(12)) / s), h: S(20));

            int rowSmooth = rowZoom + rowH + S(10);
            tSmoothUi = AddToggle(cApp, "Smooth UI", rowSmooth, app.S.SmoothUi);
            tSmoothUi.Changed += () => app.SetSmoothUi(tSmoothUi.On);
            Lbl(cApp, "Smooth animations and scrolling. Turn off for lower CPU use.", rowSmooth + S(28), Theme.Dim, fSmall, x: 68, h: S(20));
            cApp.Height = rowSmooth + S(28) + S(20) + S(16);
            y += cApp.Height + S(12);

            // Card 2: Shortcut & startup
            var cKey = AddCard(p, "Shortcut & startup", y, S(176));
            Lbl(cKey, "Shortcut that opens Pulp", S(40));
            hotkeyBox = Box(cKey, S(16), S(64), S(190), S(32));
            var hb = hotkeyBox.Box;
            hb.ReadOnly = true;
            hb.TabStop = false;
            hb.ShortcutsEnabled = false;
            hb.BackColor = Theme.Field;
            hb.Cursor = Cursors.Hand;
            hb.Text = pendingHotkey.ToString();
            var hint = Lbl(cKey, "Click the box, then press the new shortcut (Ctrl, Alt or Win + key).", S(60), Theme.Dim, fSmall, x: 218, w: cKey.Width - S(234), h: S(40));
            hb.GotFocus += (o, e) => { if (!hotkeySuspended) { app.SuspendHotkey(); hotkeySuspended = true; } hint.Text = "Press the shortcut now… (Esc to cancel)"; hint.ForeColor = Theme.AccentText; };
            hb.LostFocus += (o, e) => { if (hotkeySuspended) { app.ResumeHotkey(); hotkeySuspended = false; } hint.Text = "Click the box, then press the new shortcut (Ctrl, Alt or Win + key)."; hint.ForeColor = Theme.Dim; };
            hb.PreviewKeyDown += (o, e) => e.IsInputKey = true;
            hb.KeyDown += (o, e) =>
            {
                e.Handled = true; e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Escape) { hb.Text = pendingHotkey.ToString(); ActiveControl = null; return; }
                if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) return;
                bool win = Native.KeyDown(0x5B) || Native.KeyDown(0x5C);
                if (!e.Control && !e.Alt && !win) { hint.Text = "Add Ctrl, Alt or Win so normal typing isn't caught."; hint.ForeColor = Theme.Red; return; }
                pendingHotkey = new Hotkey(e.KeyCode, e.Control, e.Alt, e.Shift, win);
                hb.Text = pendingHotkey.ToString();
                hint.Text = "Got it. Press Save to use " + pendingHotkey + ".";
                hint.ForeColor = Theme.Sub;
            };
            tStart = AddToggle(cKey, "Start Pulp with Windows", S(106), Settings.StartWithWindows);
            tPaused = AddToggle(cKey, "Pause recording", S(138), app.S.Paused);
            y += cKey.Height + S(12);

            // Card 3: Pasting
            var cPaste = AddCard(p, "Pasting", y, S(128));
            tPaste = AddToggle(cPaste, "Paste automatically when I press Enter", S(40), app.S.PasteOnEnter);
            Lbl(cPaste, "Off: Enter only copies, and you paste with Ctrl+V yourself.", S(68), Theme.Dim, fSmall, x: 68, h: S(20));
            tHide = AddToggle(cPaste, "Hide Pulp after pasting", S(92), app.S.HideAfterPaste);
            y += cPaste.Height + S(12);

            // Card 4: Windows clipboard
            var cWin = AddCard(p, "Windows clipboard history (Win+V)", y, S(128));
            Lbl(cWin, "Pulp leaves Win+V alone. If you only want Pulp, turn off \"Clipboard history\" in Windows Settings > System > Clipboard.", S(38), Theme.Sub, fSmall, h: S(40));
            Btn(cWin, "Open Windows clipboard settings", S(16), S(84), S(280), () => { try { Process.Start(new ProcessStartInfo("ms-settings:clipboard") { UseShellExecute = true }); } catch { } });
        }

        void BuildHistory()
        {
            var p = NewPage("History", "Pinned items are never removed. Lowering a limit removes the oldest unpinned items when you save.", out int y);

            // Card 1: Limits
            var cLim = AddCard(p, "History limits", y, S(168));
            maxItems = LabeledNumber(cLim, "Keep up to", "text, link and file items", S(40), app.S.MaxItems);
            keepFmt = LabeledNumber(cLim, "Keep formatting for the newest", "items", S(82), app.S.KeepFormatting);
            Lbl(cLim, "Bold, colours and links are kept when those items are pasted. Older items paste as plain text.", S(118), Theme.Dim, fSmall, h: S(40));
            y += cLim.Height + S(12);

            // Card 2: Images
            var cImg = AddCard(p, "Images", y, S(140));
            tImages = AddToggle(cImg, "Keep screenshots and images", S(40), app.S.SaveImages);
            imageCap = LabeledNumber(cImg, "Image storage limit", "MB", S(74), app.S.ImageCapMB);
            imageUsage = Lbl(cImg, "", S(112), Theme.Dim, fSmall, h: S(20));
            y += cImg.Height + S(12);

            // Card 3: Data folder & cleanup
            var cData = AddCard(p, "Data folder", y, S(138));
            dataCard = cData;
            restoreBtn = null;
            backupNote = null;
            dataDirLabel = new PathLabel { Text = DataDir.Active, Font = fSmall, ForeColor = Theme.Text, BackColor = cData.BackColor, Location = new Point(S(16), S(38)), Size = new Size(cData.Width - S(32), S(20)) };
            cData.Controls.Add(dataDirLabel);
            Lbl(cData, "Inside: History, Clipboard Images and Config.", S(62), Theme.Dim, fSmall, h: S(20));
            Btn(cData, "Open folder", S(16), S(90), S(120), app.OpenDataFolder);
            Btn(cData, "Change folder…", S(144), S(90), S(140), () => { if (app.ChangeDataDirectory(this)) RefreshDataDir(); });
            var clear = Btn(cData, "Clear history…", S(292), S(90), S(130), () => { app.ClearHistoryFrom(this); UpdateUsage(); });
            clear.Danger = true;
            UpdateUsage();
        }

        void UpdateUsage()
        {
            try
            {
                app.Store.ImageUsage(out long n, out long bytes);
                imageUsage.Text = "Now using " + PulpPanel.FmtSize(bytes) + " for " + n.ToString("N0") + (n == 1 ? " image" : " images");
            }
            catch { }
        }

        void BuildLinks()
        {
            var p = NewPage("Link cleaner", null, out int y);

            // Card 1: Toggle
            var cTog = AddCard(p, "Link cleaning", y, S(116));
            tClean = AddToggle(cTog, "Clean links when I copy them", S(38), app.S.CleanLinks);
            Lbl(cTog, "Removes tracking, shortens Amazon and noon product links, unwraps redirect links.", S(67), Theme.Dim, fSmall, x: 68, h: S(40));
            y += cTog.Height + S(12);

            // Card 2: Rules
            var cRules = AddCard(p, "Rules", y, S(268));
            rulesMine = Btn(cRules, "Your rules", S(16), S(38), S(106), () => ShowRules(false));
            rulesBuiltIn = Btn(cRules, "Built-in rules", S(128), S(38), S(116), () => ShowRules(true));
            Lbl(cRules, "Saved in Config\\link-rules.txt", S(45), Theme.Dim, fSmall, x: 256, w: cRules.Width - S(272));
            if (userRulesText == null)
            {
                try { userRulesText = File.Exists(LinkCleaner.UserRulesPath) ? File.ReadAllText(LinkCleaner.UserRulesPath, Encoding.UTF8) : LinkCleaner.UserTemplate; }
                catch { userRulesText = LinkCleaner.UserTemplate; }
            }
            rules = Box(cRules, S(16), S(78), cRules.Width - S(32), S(156), true, true);
            rules.Box.Text = Crlf(userRulesText);
            rules.Box.TextChanged += (o, e) => { if (!showingBuiltIn) { userRulesText = rules.Box.Text; CheckRules(); } };
            rulesErrors = Lbl(cRules, "", S(240), Theme.Red, fSmall, h: S(20));
            y += cRules.Height + S(12);

            // Card 3: Try a link
            var cTry = AddCard(p, "Try a link", y, S(124));
            tryLink = Box(cTry, S(16), S(38), cTry.Width - S(32), S(32));
            tryLink.Box.TextChanged += (o, e) => TryLink();
            tryResult = Lbl(cTry, "Paste a link to see what Pulp would do with it.", S(76), Theme.Dim, fSmall, h: S(40));
            ShowRules(false);
        }

        static string Crlf(string t) => (t ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");

        void ShowRules(bool builtIn)
        {
            showingBuiltIn = builtIn;
            rules.Box.ReadOnly = builtIn;
            rules.Box.Text = builtIn ? Crlf(LinkCleaner.BuiltIn) : Crlf(userRulesText);
            rules.Box.ForeColor = builtIn ? Theme.Sub : Theme.Text;
            rules.Box.BackColor = builtIn ? Theme.FieldReadOnly : Theme.Field;
            rulesMine.Selected = !builtIn;
            rulesBuiltIn.Selected = builtIn;
            rulesMine.Invalidate(); rulesBuiltIn.Invalidate(); rules.Invalidate();
            CheckRules();
        }

        void CheckRules()
        {
            var lc = new LinkCleaner(userRulesText);
            var errs = lc.Errors.Where(x => !x.StartsWith("built-in")).ToList();
            rulesErrors.Text = errs.Count == 0 ? "" : "Can't read " + errs[0] + (errs.Count > 1 ? " (+" + (errs.Count - 1) + " more)" : "");
            TryLink();
        }

        void TryLink()
        {
            if (tryLink == null) return;
            string t = tryLink.Box.Text.Trim();
            if (t.Length == 0) { tryResult.Text = "Paste a link to see what Pulp would do with it."; tryResult.ForeColor = Theme.Dim; return; }
            if (!Links.IsSingleUrl(t)) { tryResult.Text = "That isn't a single http(s) link."; tryResult.ForeColor = Theme.Dim; return; }
            var lc = new LinkCleaner(userRulesText);
            string r = lc.Clean(t);
            if (r == null) { tryResult.Text = "No change: nothing Pulp knows to remove."; tryResult.ForeColor = Theme.Sub; return; }
            tryResult.Text = r + "\n" + lc.Describe(t);
            tryResult.ForeColor = Theme.AccentText;
        }

        void BuildIgnored()
        {
            var p = NewPage("Ignored apps", "Pulp never records anything copied from these apps (one per line). Password managers that mark copies as private are skipped automatically as well.", out int y);

            // Card 1: List
            var cList = AddCard(p, "Ignored executables", y, S(286));
            ignored = Box(cList, S(16), S(38), cList.Width - S(32), S(232), true);
            ignored.Box.Text = string.Join("\r\n", app.S.IgnoreApps);
            y += cList.Height + S(12);

            // Card 2: Add running app
            var cAdd = AddCard(p, "Add an app that's running now", y, S(86));
            runningApps = new CrispCombo
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Field, ForeColor = Theme.Text,
                Font = fBody, Location = new Point(S(16), S(40)), Width = S(310), IntegralHeight = false, MaxDropDownItems = 14,
            };
            cAdd.Controls.Add(runningApps);
            Btn(cAdd, "Add", S(336), S(39), S(80), () =>
            {
                if (!(runningApps.SelectedItem is string exe)) return;
                var list = ignored.Box.Lines.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                if (!list.Any(x => string.Equals(x, exe, StringComparison.OrdinalIgnoreCase))) list.Add(exe);
                ignored.Box.Text = string.Join("\r\n", list);
            });
            runningApps.DropDown += (o, e) => FillRunning();
            FillRunning();
        }

        void FillRunning()
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pr in Process.GetProcesses())
            {
                try
                {
                    if (pr.MainWindowHandle == IntPtr.Zero || pr.Id == Process.GetCurrentProcess().Id) continue;
                    names.Add(pr.ProcessName + ".exe");
                }
                catch { }
                finally { pr.Dispose(); }
            }
            object sel = runningApps.SelectedItem;
            runningApps.Items.Clear();
            foreach (var n in names) runningApps.Items.Add(n);
            if (sel != null && runningApps.Items.Contains(sel)) runningApps.SelectedItem = sel;
            else if (runningApps.Items.Count > 0) runningApps.SelectedIndex = 0;
        }

        // ------------------------------------------------------------ nav
        Rectangle NavItem(int i) => new Rectangle(S(8), S(70) + i * S(40), Math.Max(S(36), NavW - S(16)), S(36));

        void ShowPage(int i)
        {
            page = i;
            for (int k = 0; k < pagePanels.Count; k++) pagePanels[k].Visible = k == i;
            status.Text = "";
            if (i == 1) RefreshDataDir();
            float targetY = NavItem(page).Y;
            if (!navPillInit || !Visible)
            {
                navPillInit = true;
                navPillY = targetY;
                Motion.Snap(this, "navPillY", targetY);
            }
            else
            {
                Motion.SpringTo(this, "navPillY", targetY, 26f, v => { navPillY = v; if (!IsDisposed) Invalidate(new Rectangle(0, 0, NavW + S(4), H)); }, initial: navPillY);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);   // grayscale text, no ClearType fringes
            Theme.Canvas(g, ClientSize, ClientRectangle);   // the family's gradient, lit by the accent
            if (Theme.P.NavShade.A > 0) using (var b = new SolidBrush(Theme.P.NavShade)) g.FillRectangle(b, 0, 0, NavW, H);   // the menu, a shade deeper
            using (var p = new Pen(Color.FromArgb(Theme.IsLight ? 24 : 20, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255), 1f))
                g.DrawLine(p, NavW - 1, 0, NavW - 1, H);
            Theme.DrawTopLine(g, W, s);

            bool showLabels = NavW > S(95);
            if (showLabels)
            {
                Theme.DrawLogo(g, new RectangleF(S(14), S(20), S(28), S(28)));
                TextRenderer.DrawText(g, "Pulp", fLogo, new Rectangle(S(48), S(18), Math.Max(0, NavW - S(90)), S(32)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            // Tonic-style white glyph sidebar collapse toggle
            var tr = ToggleRect;
            if (hoverToggle) Surface.FillAccentHover(g, tr, S(8), 1.2f);
            Icons.Glyph(g, "\uE700", fNavIcon, tr, hoverToggle ? Theme.Text : Theme.Sub);

            // Spring-gliding active nav pill + left accent bar
            if (!navPillInit) { navPillInit = true; navPillY = NavItem(page).Y; }
            var activeR = new RectangleF(S(8), navPillY, Math.Max(S(36), NavW - S(16)), S(36));
            // the chosen page: glass tinted with the accent, lit along the top, with a glowing accent bar on its left
            Theme.Fill(g, activeR, Color.FromArgb(Theme.IsLight ? 34 : 40, Theme.Accent), S(8));
            Theme.Lit(g, activeR, S(8), s);
            var bar = new RectangleF(activeR.X + S(2), activeR.Y + S(9), S(3), activeR.Height - S(18));
            Theme.Halo(g, bar, S(1.5f), Theme.Accent, S(3), Theme.IsLight ? 40 : 70);
            Theme.Fill(g, bar, Theme.Accent, S(1.5f));

            for (int i = 0; i < pages.Length; i++)
            {
                var r = NavItem(i);
                if (i == hoverNav && i != page) Surface.FillAccentHover(g, r, S(8), 1.0f);
                var fg = i == page ? Theme.Text : Theme.Sub;
                if (showLabels)
                {
                    var iconR = new Rectangle(r.X + S(10), r.Y, S(24), r.Height);
                    Icons.Glyph(g, pageIcons[i], fNavIcon, iconR, i == page ? Theme.AccentText : Theme.Sub);
                    TextRenderer.DrawText(g, pages[i], fNav, new Rectangle(r.X + S(38), r.Y, Math.Max(0, r.Width - S(42)), r.Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    Icons.Glyph(g, pageIcons[i], fNavIcon, r, i == page ? Theme.AccentText : Theme.Sub);
                }
            }
            if (showLabels)
                TextRenderer.DrawText(g, "Version " + Application.ProductVersion.Split('+')[0], fSmall, new Rectangle(S(14), H - S(40), Math.Max(0, NavW - S(20)), S(20)), Theme.Dim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool ht = ToggleRect.Contains(e.Location);
            int h = -1;
            if (!ht) for (int i = 0; i < pages.Length; i++) if (NavItem(i).Contains(e.Location)) h = i;
            if (h != hoverNav || ht != hoverToggle)
            {
                hoverNav = h;
                hoverToggle = ht;
                Cursor = (h >= 0 || ht) ? Cursors.Hand : Cursors.Default;
                string tipText = ht ? (sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar") : (h >= 0 && sidebarCollapsed ? pages[h] : null);
                if (tipText != navTip.GetToolTip(this)) navTip.SetToolTip(this, tipText);
                Invalidate(new Rectangle(0, 0, NavW + S(4), H));
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverNav != -1 || hoverToggle) { hoverNav = -1; hoverToggle = false; Invalidate(new Rectangle(0, 0, NavW + S(4), H)); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (ToggleRect.Contains(e.Location)) { ToggleSidebar(); return; }
            for (int i = 0; i < pages.Length; i++) if (NavItem(i).Contains(e.Location)) { ShowPage(i); return; }
        }

        // ------------------------------------------------------------ save
        bool ReadNumber(DarkBox b, int min, int max, string what, int pageIndex, out int value)
        {
            if (int.TryParse(b.Box.Text.Trim(), out value) && value >= min && value <= max) return true;
            ShowPage(pageIndex);
            status.Text = what + " must be between " + min.ToString("N0") + " and " + max.ToString("N0") + ".";
            b.Box.Focus();
            return false;
        }

        void Save()
        {
            if (!ReadNumber(maxItems, 100, 10000000, "Items to keep", 1, out int mi)) return;
            if (!ReadNumber(imageCap, 50, 1000000, "Image limit", 1, out int cap)) return;
            if (!ReadNumber(keepFmt, 0, 1000000, "Formatting count", 1, out int kf)) return;
            var errs = new LinkCleaner(userRulesText).Errors.Where(x => !x.StartsWith("built-in")).ToList();
            if (errs.Count > 0) { ShowPage(2); ShowRules(false); status.Text = "Fix the link rule marked in red first."; return; }

            if (hotkeySuspended) { app.ResumeHotkey(); hotkeySuspended = false; }
            if (pendingHotkey.ToString() != app.S.Hotkey.ToString() && !app.ApplyHotkey(pendingHotkey))
            {
                ShowPage(0);
                status.Text = pendingHotkey + " is already used by another app. Pick a different shortcut.";
                return;
            }

            var st = app.S;
            st.PasteOnEnter = tPaste.On;
            st.HideAfterPaste = tHide.On;
            st.SmoothUi = tSmoothUi.On;
            Settings.StartWithWindows = tStart.On;
            st.MaxItems = mi;
            st.ImageCapMB = cap;
            st.KeepFormatting = kf;
            st.SaveImages = tImages.On;
            st.CleanLinks = tClean.On;
            st.IgnoreApps = ignored.Box.Lines.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            app.SaveRules(userRulesText);
            app.SetPaused(tPaused.On);
            app.SettingsChanged();
            Close();
        }
    }
}
