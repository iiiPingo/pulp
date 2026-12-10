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
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(0, 0, Width, Height);
            Surface.FillCard(g, r, S(10), s);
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
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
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
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            float t = Math.Max(0f, Math.Min(1f, anim));
            var pill = new RectangleF(S(1), (Height - S(20)) / 2f, S(40), S(20));
            if (t > 0.01f)
            {
                if (Enabled) Surface.FillAccentPill(g, pill, pill.Height / 2f, s);
                else Theme.Fill(g, pill, Theme.Dim, pill.Height / 2f);
                if (t < 0.99f)
                {
                    int offA = (int)Math.Round((1f - t) * 255);
                    Theme.Fill(g, pill, Color.FromArgb(offA, Theme.Field), pill.Height / 2f);
                    Theme.Stroke(g, pill, Color.FromArgb(offA, Focused ? Theme.Text : Theme.Sub), pill.Height / 2f, Math.Max(1, s));
                }
            }
            else
            {
                Surface.FillRecessed(g, pill, pill.Height / 2f, s, Focused ? 0.6f : 0f);
                Theme.Stroke(g, new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1f, pill.Height - 1f), Focused ? Theme.Text : Theme.Sub, pill.Height / 2f, Math.Max(1, s));
            }
            float d = S(12) + (S(14) - S(12)) * t;
            float kxOff = pill.X + S(4);
            float kxOn = pill.Right - S(3) - d;
            float kx = kxOff + (kxOn - kxOff) * t;
            Color knobC = Theme.Mix(Theme.Sub, Theme.KnobOn, t);
            using (var b = new SolidBrush(knobC))
                g.FillEllipse(b, kx, pill.Y + (pill.Height - d) / 2f, d, d);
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
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            var r = new RectangleF(0, 0, Width, Height);
            float rad = S(8);
            Color fg;
            if (Primary)
            {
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
            if (Focused && !Primary)
                Theme.Stroke(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Theme.Accent, rad, Math.Max(1, s));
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
            g.Clear(Parent != null ? Parent.BackColor : BackColor);
            var track = new RectangleF(0, 0, Width, Height);
            Surface.FillRecessed(g, track, S(9), s, Focused ? 0.6f : 0f);
            if (!pillInit) { pillInit = true; pillX = Cell(index).X; }
            int cellW = (Width - S(8)) / Items.Length;
            for (int i = 0; i < Items.Length; i++)
            {
                if (i == hover && i != index)
                    Surface.FillAccentHover(g, Cell(i), S(6), 1.0f);
            }
            var activeR = new RectangleF(pillX, S(4), cellW, Height - S(8));
            Surface.FillCard(g, activeR, S(6), s, selected: true);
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

    // Blend-style accent swatch row with spring hover (naturalFreq: 38f, dampingRatio: 0.7f),
    // selected outer ring + inner card gap ring, and "+" custom colour picker button.
    class AccentPicker : Control
    {
        readonly float s;
        readonly Font fPlus;
        readonly Dictionary<string, float> swT = new Dictionary<string, float>();
        string hoverKey;
        public event Action<Color> ColorPicked;
        public event Action CustomClicked;

        public AccentPicker(float scale)
        {
            s = scale;
            fPlus = Theme.Lexend(Weight.Bold, 11f, scale);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = S(34);
        }

        int S(float v) => (int)Math.Round(v * s);
        float Sf(float v) => v * s;
        float SwT(string key) => swT.TryGetValue(key, out float v) ? v : 0f;
        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        void SwatchAnim(string key, float to)
        {
            Motion.SpringTo(this, "sw:" + key, to, omega: 38f, onUpdate: v => { swT[key] = v; if (!IsDisposed) Invalidate(); }, initial: SwT(key), dampingRatio: 0.7f);
        }

        Rectangle SwatchBox(int i)
        {
            int total = Theme.Presets.Length + 1;
            int d = S(24);
            int pad = S(4);
            int span = Math.Max(d, Width - pad * 2 - d);
            int x = pad + span * i / Math.Max(1, total - 1);
            int y = (Height - d) / 2;
            return new Rectangle(x, y, d, d);
        }

        string HitAt(Point p)
        {
            for (int i = 0; i < Theme.Presets.Length; i++)
                if (Rectangle.Inflate(SwatchBox(i), S(3), S(3)).Contains(p)) return "p:" + i;
            if (Rectangle.Inflate(SwatchBox(Theme.Presets.Length), S(3), S(3)).Contains(p)) return "custom";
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
            if (hoverKey != null)
            {
                SwatchAnim(hoverKey, 0f);
                hoverKey = null;
                Invalidate();
            }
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
            g.Clear(Parent != null ? Parent.BackColor : BackColor);

            var picked = Theme.Accent;
            bool isPreset = false;
            for (int i = 0; i < Theme.Presets.Length; i++)
            {
                string key = "p:" + i;
                var box = SwatchBox(i);
                var mid = new PointF(box.X + box.Width / 2f, box.Y + box.Height / 2f);
                bool sel = Theme.Presets[i].ToArgb() == picked.ToArgb();
                if (sel)
                {
                    isPreset = true;
                    Theme.Disc(g, mid, box.Width / 2f + Sf(2f), Theme.Text);
                    Theme.Disc(g, mid, box.Width / 2f, Theme.Card);
                }
                float inset = sel ? Sf(2.5f) : Lerp(Sf(3f), Sf(0.5f), SwT(key));
                Theme.Disc(g, mid, box.Width / 2f - inset, Theme.Presets[i]);
            }

            var cbox = SwatchBox(Theme.Presets.Length);
            var cmid = new PointF(cbox.X + cbox.Width / 2f, cbox.Y + cbox.Height / 2f);
            bool customSel = !isPreset;
            if (customSel)
            {
                Theme.Disc(g, cmid, cbox.Width / 2f + Sf(2f), Theme.Text);
                Theme.Disc(g, cmid, cbox.Width / 2f, Theme.Card);
            }
            Color cFill = customSel ? picked : (hoverKey == "custom" ? Theme.CardHover : Theme.CardHi);
            float cInset = customSel ? Sf(2.5f) : Lerp(Sf(2f), Sf(0.5f), SwT("custom"));
            Theme.Disc(g, cmid, cbox.Width / 2f - cInset, cFill);
            if (!customSel)
            {
                TextRenderer.DrawText(g, "+", fPlus, cbox, hoverKey == "custom" ? Theme.Text : Theme.Sub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Motion.CancelOwner(this);
            base.Dispose(disposing);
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
        Segmented themePick;
        AccentPicker accentPick;
        readonly WindowIcon winIcon = new WindowIcon();
        Hotkey pendingHotkey;
        bool hotkeySuspended, showingBuiltIn;
        string userRulesText;

        int S(float v) => (int)Math.Round(v * s);
        int NavExpanded => S(168);
        int NavCollapsed => S(52);
        int NavW => (int)Math.Round(navWAnim > 0 ? navWAnim : (sidebarCollapsed ? NavCollapsed : NavExpanded));
        int W => S(720);
        int H => S(620);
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
            s = Dpi.ForPoint(Cursor.Position);   // it opens centred on the screen under the mouse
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
            ShowPage(start < 0 ? 0 : start);
        }

        void LayoutSidebarDependent()
        {
            var c = Content;
            foreach (var p in pagePanels)
            {
                p.Location = c.Location;
                p.Size = c.Size;
                int cardW = c.Width - (p.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth + S(4) : 0);
                foreach (Control child in p.Controls)
                    if (child is SettingsCard) child.Width = cardW;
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
            if (Math.Abs(d - s) > 0.001f) Rescale(d, null);
        }

        public void Rescale(float d, Rectangle? suggested)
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
            if (themePick != null) themePick.Index = (int)Theme.Mode;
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

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !(hotkeyBox != null && hotkeyBox.Box.Focused)) { Close(); e.Handled = true; }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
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
            var p = new Panel { Location = c.Location, Size = c.Size, BackColor = Theme.Bg, Font = fBody, Visible = false, AutoScroll = true };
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

            // Card 1: Appearance (Theme + Accent swatches + Smooth UI)
            var cApp = AddCard(p, "Appearance", y, S(202));
            Lbl(cApp, "Theme", S(48));
            themePick = new Segmented(s, "Dark", "OLED", "Light") { Location = new Point(S(88), S(40)), Index = (int)Theme.Mode, BackColor = cApp.BackColor };
            themePick.Picked += i => app.ApplyTheme((ThemeMode)i);
            cApp.Controls.Add(themePick);

            Lbl(cApp, "Accent", S(94));
            accentPick = new AccentPicker(s) { Location = new Point(S(84), S(86)), Width = cApp.Width - S(100), BackColor = cApp.BackColor };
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

            tSmoothUi = AddToggle(cApp, "Smooth UI", S(136), app.S.SmoothUi);
            tSmoothUi.Changed += () => app.SetSmoothUi(tSmoothUi.On);
            Lbl(cApp, "Smooth animations and scrolling. Turn off for lower CPU use.", S(164), Theme.Dim, fSmall, x: 68, h: S(20));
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
            g.Clear(Theme.Bg);
            using (var b = new SolidBrush(Theme.Nav)) g.FillRectangle(b, 0, 0, NavW, H);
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
            TextRenderer.DrawText(g, "\uE700", fNavIcon, tr, hoverToggle ? Theme.Text : Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // Spring-gliding active nav pill + left accent bar
            if (!navPillInit) { navPillInit = true; navPillY = NavItem(page).Y; }
            var activeR = new RectangleF(S(8), navPillY, Math.Max(S(36), NavW - S(16)), S(36));
            Surface.FillCard(g, activeR, S(8), s, selected: true);
            Theme.Fill(g, new RectangleF(activeR.X + S(2), activeR.Y + S(9), S(3), activeR.Height - S(18)), Theme.Accent, S(1.5f));

            for (int i = 0; i < pages.Length; i++)
            {
                var r = NavItem(i);
                if (i == hoverNav && i != page) Surface.FillAccentHover(g, r, S(8), 1.0f);
                var fg = i == page ? Theme.Text : Theme.Sub;
                if (showLabels)
                {
                    var iconR = new Rectangle(r.X + S(10), r.Y, S(24), r.Height);
                    TextRenderer.DrawText(g, pageIcons[i], fNavIcon, iconR, i == page ? Theme.AccentText : Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(g, pages[i], fNav, new Rectangle(r.X + S(38), r.Y, Math.Max(0, r.Width - S(42)), r.Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, pageIcons[i], fNavIcon, r, i == page ? Theme.AccentText : Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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
