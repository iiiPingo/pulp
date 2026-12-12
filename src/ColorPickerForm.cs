using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pulp
{
    // The family's colour picker (the same one as Fizz): a saturation and brightness square, a hue bar, an old | new
    // preview (click the old half to go back), a hex box, the preset swatches, and Cancel / Apply, all on the gradient page.
    sealed class ColorPickerForm : Form
    {
        // client size at 100%; every part is placed on a 16 px margin so the window is even on both sides
        public const int FormWidth = 360, FormHeight = 360;
        const int Pad = 16, SvW = 282, SvH = 200, HueW = 30, Gap = 16, PrevW = 80, HexW = 120, RowH = 32, SwH = 26, BtnW = 96;

        float s;
        readonly Color original;
        readonly DarkBox hexBox;
        readonly FlatBtn btnCancel, btnApply;
        bool syncHex;
        int drag;                 // 0 none, 1 square, 2 hue bar
        Bitmap svBmp, hueBmp;
        double svHue = -1;

        double hue, sat, val;
        public Color SelectedColor => HsvToRgb(hue, sat, val);

        public ColorPickerForm(float scale, Color initial)
        {
            s = scale;
            original = Color.FromArgb(255, initial.R, initial.G, initial.B);
            RgbToHsv(original, out hue, out sat, out val);

            Text = "Custom accent colour";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            hexBox = new DarkBox(s) { BackColor = Theme.Bg };
            hexBox.Box.MaxLength = 7;
            hexBox.Box.Text = Theme.Hex(original);
            hexBox.Box.LostFocus += (o, e) => UpdateHexText();
            hexBox.Box.TextChanged += (o, e) =>
            {
                if (syncHex) return;
                if (Theme.TryHex(hexBox.Box.Text, out var c))
                {
                    RgbToHsv(c, out hue, out sat, out val);
                    Invalidate();
                }
            };
            Controls.Add(hexBox);

            btnCancel = new FlatBtn("Cancel", s) { BackColor = Theme.Bg };
            btnCancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);
            btnApply = new FlatBtn("Apply", s, true) { BackColor = Theme.Bg };
            btnApply.Click += (o, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(btnApply);
            Place();
        }

        int S(float v) => (int)Math.Round(v * s);

        // ---------- layout (all at 100%, scaled) ----------
        internal Rectangle SvRect => new Rectangle(S(Pad), S(Pad), S(SvW), S(SvH));
        internal Rectangle HueRect => new Rectangle(S(Pad + SvW + Gap), S(Pad), S(HueW), S(SvH));
        internal Rectangle PrevRect => new Rectangle(S(Pad), S(Pad + SvH + 14), S(PrevW), S(RowH));
        internal Rectangle HexRect => new Rectangle(PrevRect.Right + S(12), PrevRect.Y, S(HexW), S(RowH));
        internal Rectangle SwRect => new Rectangle(S(Pad), PrevRect.Bottom + S(14), S(FormWidth - 2 * Pad), S(SwH));
        internal Rectangle ApplyRect => new Rectangle(S(FormWidth - Pad - BtnW), S(FormHeight - Pad - RowH), S(BtnW), S(RowH));
        internal Rectangle CancelRect => new Rectangle(ApplyRect.X - S(8) - S(BtnW), ApplyRect.Y, S(BtnW), S(RowH));

        void Place()
        {
            Font = Theme.Lexend(Weight.Medium, 10f, s);
            ClientSize = new Size(S(FormWidth), S(FormHeight));
            hexBox.Bounds = HexRect;
            hexBox.Box.Font = Theme.Lexend(Weight.Medium, 10f, s);
            btnCancel.Bounds = CancelRect;
            btnCancel.Font = Theme.Lexend(Weight.Medium, 10f, s);
            btnApply.Bounds = ApplyRect;
            btnApply.Font = Theme.Lexend(Weight.Bold, 10f, s);
            svBmp?.Dispose(); svBmp = null; svHue = -1;
            hueBmp?.Dispose(); hueBmp = null;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
        }

        // Apply has the keyboard to start with (Enter applies), so the hex box doesn't open with its text selected
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ActiveControl = btnApply;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Dpi.WM_DPICHANGED)
            {
                float newScale = Dpi.FromMessage(m.WParam);
                var suggested = Dpi.SuggestedRect(m.LParam);
                if (newScale > 0.25f && Math.Abs(s - newScale) > 0.001f)
                {
                    s = newScale;
                    Place();
                    var target = SizeFromClientSize(new Size(S(FormWidth), S(FormHeight)));
                    SetBounds(suggested.X, suggested.Y, target.Width, target.Height);
                    Invalidate(true);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (keyData == Keys.Enter) { DialogResult = DialogResult.OK; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void UpdateHexText()
        {
            syncHex = true;
            try { hexBox.Box.Text = Theme.Hex(SelectedColor); hexBox.Box.SelectionStart = hexBox.Box.Text.Length; }
            finally { syncHex = false; }
        }

        void Changed() { UpdateHexText(); Invalidate(); }

        // ---------- mouse ----------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var sv = SvRect; var hr = HueRect;
            if (Rectangle.Inflate(sv, S(4), S(4)).Contains(e.Location)) { drag = 1; Capture = true; PickSv(e.Location); return; }
            if (Rectangle.Inflate(hr, S(4), S(4)).Contains(e.Location)) { drag = 2; Capture = true; PickHue(e.Y); return; }
            var pr = PrevRect;
            if (pr.Contains(e.Location) && e.X < pr.X + pr.Width / 2) { RgbToHsv(original, out hue, out sat, out val); Changed(); return; }
            int i = SwatchAt(e.Location);
            if (i >= 0) { RgbToHsv(Theme.Presets[i], out hue, out sat, out val); Changed(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag == 1) PickSv(e.Location);
            else if (drag == 2) PickHue(e.Y);
            else
            {
                var pr = PrevRect;
                bool hand = SvRect.Contains(e.Location) || HueRect.Contains(e.Location) || SwatchAt(e.Location) >= 0
                    || (pr.Contains(e.Location) && e.X < pr.X + pr.Width / 2);
                Cursor = hand ? Cursors.Hand : Cursors.Default;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = 0; Capture = false; }

        void PickSv(Point p)
        {
            var r = SvRect;
            sat = Clamp01((p.X - r.X) / (double)Math.Max(1, r.Width - 1));
            val = 1 - Clamp01((p.Y - r.Y) / (double)Math.Max(1, r.Height - 1));
            Changed();
        }

        void PickHue(int y)
        {
            var r = HueRect;
            hue = Clamp01((y - r.Y) / (double)Math.Max(1, r.Height - 1)) * 359.999;
            Changed();
        }

        // the preset swatch under p, or -1
        internal int SwatchAt(Point p)
        {
            int n = Theme.Presets.Length;
            var r = SwRect;
            if (n == 0 || !r.Contains(p)) return -1;
            float cell = r.Width / (float)n;
            int i = (int)((p.X - r.X) / cell);
            return i >= 0 && i < n ? i : -1;
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        // ---------- paint ----------
        protected override void OnPaintBackground(PaintEventArgs e) => Theme.Canvas(e.Graphics, ClientSize, ClientRectangle);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);
            EnsureBitmaps();
            var edge = Color.FromArgb(Theme.IsLight ? 40 : 60, Theme.IsLight ? Color.Black : Color.White);

            // saturation / brightness square with a white ring reticle
            var sv = SvRect;
            Clipped(g, sv, S(8), () => g.DrawImageUnscaled(svBmp, sv.Location));
            Theme.Stroke(g, sv, edge, S(8));
            float cx = sv.X + (float)sat * (sv.Width - 1), cy = sv.Y + (1 - (float)val) * (sv.Height - 1), rr = S(7);
            using (var p1 = new Pen(Color.FromArgb(160, 0, 0, 0), S(3))) g.DrawEllipse(p1, cx - rr, cy - rr, rr * 2, rr * 2);
            using (var p2 = new Pen(Color.White, Math.Max(1.5f, s * 1.6f))) g.DrawEllipse(p2, cx - rr, cy - rr, rr * 2, rr * 2);

            // hue bar with a white pill thumb
            var hr = HueRect;
            Clipped(g, hr, S(6), () => g.DrawImageUnscaled(hueBmp, hr.Location));
            Theme.Stroke(g, hr, edge, S(6));
            float hy = hr.Y + (float)(hue / 360.0) * (hr.Height - 1);
            var knob = new RectangleF(hr.X - S(3), hy - S(3), hr.Width + S(6), S(6));
            using (var path = Theme.Round(knob, S(3)))
            {
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(140, 0, 0, 0), 1f)) g.DrawPath(p, path);
            }

            // old | new preview
            var pr = PrevRect;
            Clipped(g, pr, S(8), () =>
            {
                using (var b = new SolidBrush(original)) g.FillRectangle(b, pr.X, pr.Y, pr.Width / 2f, pr.Height);
                using (var b = new SolidBrush(SelectedColor)) g.FillRectangle(b, pr.X + pr.Width / 2f, pr.Y, pr.Width - pr.Width / 2f, pr.Height);
            });
            Theme.Stroke(g, pr, edge, S(8));

            // preset swatches, the current one ringed
            int n = Theme.Presets.Length;
            var sw = SwRect;
            float cell = sw.Width / (float)n, d = Math.Min(cell - S(6), sw.Height - S(4));
            Color now = SelectedColor;
            for (int i = 0; i < n; i++)
            {
                var c = Theme.Presets[i];
                float x = sw.X + i * cell + (cell - d) / 2f, y = sw.Y + (sw.Height - d) / 2f;
                using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, d, d);
                if (c.ToArgb() == now.ToArgb())
                    using (var p = new Pen(Theme.Text, Math.Max(1.5f, s * 1.6f))) g.DrawEllipse(p, x - S(2), y - S(2), d + S(4), d + S(4));
            }
        }

        static void Clipped(Graphics g, Rectangle r, float rad, Action draw)
        {
            using (var clip = Theme.Round(r, rad))
            {
                var st = g.Save();
                g.SetClip(clip);
                draw();
                g.Restore(st);
            }
        }

        void EnsureBitmaps()
        {
            var sr = SvRect;
            if (svBmp == null || svBmp.Width != sr.Width || svBmp.Height != sr.Height || Math.Abs(svHue - hue) > 0.2)
            {
                svBmp?.Dispose();
                int w = Math.Max(1, sr.Width), h = Math.Max(1, sr.Height);
                svBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var data = svBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var row = new int[w];
                    for (int y = 0; y < h; y++)
                    {
                        double v = 1.0 - y / (double)Math.Max(1, h - 1);
                        for (int x = 0; x < w; x++) row[x] = HsvToRgb(hue, x / (double)Math.Max(1, w - 1), v).ToArgb();
                        Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, w);
                    }
                }
                finally { svBmp.UnlockBits(data); }
                svHue = hue;
            }
            var hr = HueRect;
            if (hueBmp == null || hueBmp.Width != hr.Width || hueBmp.Height != hr.Height)
            {
                hueBmp?.Dispose();
                int w = Math.Max(1, hr.Width), h = Math.Max(1, hr.Height);
                hueBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var gg = Graphics.FromImage(hueBmp))
                    for (int y = 0; y < h; y++)
                        using (var p = new Pen(HsvToRgb(360.0 * y / Math.Max(1, h - 1), 1, 1))) gg.DrawLine(p, 0, y, w, y);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { svBmp?.Dispose(); svBmp = null; hueBmp?.Dispose(); hueBmp = null; }
            base.Dispose(disposing);
        }

        // Pure HSV <-> RGB conversions (unit-tested)
        public static Color HsvToRgb(double h, double s, double v)
        {
            h = ((h % 360.0) + 360.0) % 360.0;
            s = Math.Max(0, Math.Min(1, s));
            v = Math.Max(0, Math.Min(1, v));
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb(255,
                (int)Math.Round((r + m) * 255),
                (int)Math.Round((g + m) * 255),
                (int)Math.Round((b + m) * 255));
        }

        public static void RgbToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max <= 1e-9 ? 0 : d / max;
            if (d <= 1e-9) h = 0;
            else if (max == r) h = 60.0 * (((g - b) / d) % 6);
            else if (max == g) h = 60.0 * ((b - r) / d + 2);
            else h = 60.0 * ((r - g) / d + 4);
            if (h < 0) h += 360.0;
        }
    }
}
