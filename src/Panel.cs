using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pulp
{
    class PulpPanel : Form
    {
        class Hit { public Rectangle R; public string Key; public Action Click; public Action<Point> Right; public Item Row; }

        readonly App app;
        float dpi;              // this window's monitor scale (1 = 100%), follows the window between monitors
        float s;                // monitor scale x zoom: every size goes through S()
        readonly CrispTextBox search;
        Font fTitle, fTitleAr, fMeta, fChip, fChipSel, fSearch, fSearchAr, fIcon, fIconSmall, fIconRow;
        long zoomNoteUntil;     // footer shows "Zoom 110%" until this tick
        readonly List<Hit> hits = new List<Hit>();
        readonly Timer searchTimer;
        readonly ThumbCache thumbs;
        readonly ToolTip tip;

        List<Item> rows = new List<Item>();
        readonly List<int> tops = new List<int>();
        int totalH, scrollY, sel, gen;
        // smooth scrolling: the wheel moves scrollGoal, scrollAnim eases scrollY toward it (~60 fps)
        float scrollPos, scrollGoal, scrollFrom;
        readonly System.Diagnostics.Stopwatch scrollClock = new System.Diagnostics.Stopwatch();
        const double ScrollMs = 220;   // each wheel notch glides for this long, easing out
        readonly Timer scrollAnim = new Timer { Interval = 10 };
        readonly Timer zoomNoteTimer = new Timer { Interval = 1600 };   // hides the footer zoom note
        int zoomWheel;          // Ctrl+wheel steps added up until one full notch
        readonly Timer touchIdle = new Timer { Interval = 150 };
        bool more, loadingMore;
        long count;
        string hover, query = "";
        Point downPt;
        Item downItem;

        public IntPtr Target;
        public bool SuppressHide;
        public DateTime LastHidden = DateTime.MinValue;

        const int Page = 80;
        // sizes at 100% (the 1.5.0 layout)
        public const int BaseMinW = 380, BaseMinH = 420, BaseW = 500, BaseH = 680;
        public const float TitlePt = 12f, MetaPt = 10f, ChipPt = 10f, SearchPt = 11.5f;
        int S(float v) => (int)Math.Round(v * s);
        int W => ClientSize.Width;
        int Ht => ClientSize.Height;
        int Pad => S(16);
        int listTop = 112;      // below the filters (one line: 112 at 100%; more if they wrap)
        int ListTop => listTop;
        int FooterH => S(36);
        int ListH => Math.Max(S(60), Ht - ListTop - FooterH);
        Rectangle SearchField => new Rectangle(Pad, S(14), W - Pad * 2 - S(34) - S(8), S(42));
        Rectangle MenuButton => new Rectangle(W - Pad - S(34), S(14) + (S(42) - S(34)) / 2, S(34), S(34));
        Rectangle OnTopButton => OnTopRect(W, s);
        Rectangle ListRect => new Rectangle(0, ListTop, W, ListH);
        int RowH(Item it) => it.Kind == Kind.Image ? S(104) : S(80);

        // quick filters shown as buttons under the search box (Ctrl+1..6 or Tab to switch)
        static readonly string[] FilterNames = { "All", "Text", "Links", "Images", "Files", "Pinned" };
        static readonly string[] FilterWords = { "", "is:text", "is:link", "is:image", "is:file", "is:pinned" };
        int filter;
        FilterLayout.Result chips;
        string EffectiveQuery => (FilterWords[filter] + " " + query).Trim();
        bool Filtering => filter != 0 || query.Length > 0;
        string targetName;
        IntPtr targetNameFor;
        DateTime lastDeactivated = DateTime.MinValue;
        public bool AllowClose;
        bool placing;           // moving to the saved place: a DPI change then keeps the saved size

        public PulpPanel(App a)
        {
            app = a;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = true;
            MaximizeBox = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            Text = "Pulp";
            Icon = app.AppIcon;
            KeyPreview = false;
            TopMost = app.S.KeepOnTop;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            dpi = Dpi.ForPoint(Cursor.Position);   // where it opens the first time; corrected once placed
            s = dpi;    // window size below uses screen scale only; zoom never resizes the window
            MinimumSize = new Size(S(BaseMinW), S(BaseMinH));
            ClientSize = new Size(S(BaseW), S(BaseH));
            s = dpi * Zoom.Clamp(app.S.Zoom) / 100f;
            tip = Tips.Make(() => dpi);
            thumbs = new ThumbCache(app.Store, 48, () => { if (Visible) Invalidate(); });

            search = new CrispTextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text };
            MakeFonts();
            search.KeyDown += SearchKeyDown;
            search.PreviewKeyDown += (o, e) => { if (e.KeyCode == Keys.Tab) e.IsInputKey = true; };
            search.TextChanged += (o, e) => { SyncSearchFont(); searchTimer.Stop(); searchTimer.Start(); };
            search.HandleCreated += (o, e) => { try { Native.SendMessage(search.Handle, 0x1501, (IntPtr)1, "Search your clipboard"); } catch { } };
            Controls.Add(search);

            scrollAnim.Tick += (o, e) => ScrollStep();
            zoomNoteTimer.Tick += (o, e) => { zoomNoteTimer.Stop(); Invalidate(new Rectangle(0, Ht - FooterH, W, FooterH)); };
            touchIdle.Tick += (o, e) => { touchIdle.Stop(); Invalidate(); };
            searchTimer = new Timer { Interval = 110 };
            searchTimer.Tick += (o, e) => { searchTimer.Stop(); if (search.Text.Trim() != query) { query = search.Text.Trim(); Reload(false); } };

            Relayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle, Theme.Bg, Theme.Border);   // title bar matches the window (Win11)
        }

        // live theme switch (Settings > General > Theme)
        public void ApplyTheme(Palette before, Color accentBefore)
        {
            BackColor = Theme.Bg;
            search.BackColor = Theme.Field;
            search.ForeColor = Theme.Text;
            if (IsHandleCreated) Theme.ApplyTitleBar(Handle, Theme.Bg, Theme.Border);
            Invalidate(true);
        }

        public float MonitorScale => dpi;   // menus opened from this window use its monitor's scale

        void MakeFonts()
        {
            fTitle = Theme.Ui(Weight.SemiBold, TitlePt, s);
            fTitleAr = Theme.UiArabic(Weight.SemiBold, TitlePt, s);
            fMeta = Theme.Ui(Weight.Medium, MetaPt, s);
            fChip = Theme.Ui(Weight.SemiBold, ChipPt, s);
            fChipSel = Theme.Ui(Weight.Bold, ChipPt, s);
            fSearch = Theme.Ui(Weight.Medium, SearchPt, s);
            fSearchAr = Theme.UiArabic(Weight.Medium, SearchPt, s);
            fIcon = Theme.Icon(11.5f, s);
            fIconSmall = Theme.Icon(10f, s);
            fIconRow = Theme.Icon(14f, s);
            ApplySearchFont();   // fonts are shared and cached: never disposed here
        }

        // switch between bundled Inter and Noto Sans Arabic so Arabic search text matches the clips
        void ApplySearchFont()
        {
            if (search == null) return;
            var want = Bidi.HasArabic(search.Text) ? fSearchAr : fSearch;
            if (ReferenceEquals(search.Font, want)) return;
            if (search.IsHandleCreated)
            {
                int ss = search.SelectionStart, sl = search.SelectionLength;
                search.Font = want;
                search.SelectionStart = Math.Min(ss, search.TextLength);
                search.SelectionLength = Math.Min(sl, search.TextLength - search.SelectionStart);
            }
            else search.Font = want;
        }

        void SyncSearchFont()
        {
            ApplySearchFont();
            LayoutSearch();
        }

        // Ctrl + wheel, Ctrl + = / - / 0. Only this window zooms; its size stays the same.
        void SetZoom(int pct)
        {
            pct = Zoom.Clamp(pct);
            zoomNoteUntil = DateTime.UtcNow.Ticks + TimeSpan.TicksPerMillisecond * 1500;
            zoomNoteTimer.Stop(); zoomNoteTimer.Start();
            if (pct == app.S.Zoom && Math.Abs(s - dpi * pct / 100f) < 0.001f) { Invalidate(); return; }
            app.S.Zoom = pct;
            Rescale(dpi * pct / 100f);
            try { app.S.Save(); } catch { }
        }

        // new zoom or DPI: fonts, rows and layout follow, and the same row stays at the top of the list
        void Rescale(float newS)
        {
            int anchor = -1, into = 0;
            for (int i = 0; i < tops.Count; i++) if (tops[i] <= scrollY) anchor = i; else break;
            if (anchor >= 0) into = scrollY - tops[anchor];
            float oldS = s;
            s = newS;
            MakeFonts();
            scrollAnim.Stop();
            LayoutRows();
            Relayout();
            scrollY = anchor >= 0 && anchor < tops.Count ? tops[anchor] + (int)Math.Round(into * s / oldS) : 0;
            scrollGoal = scrollPos = scrollFrom = scrollY;
            ClampScroll();
            hover = null;
            Invalidate();
        }

        // moved to a monitor with another DPI (or placed on one): everything is redrawn at the new size,
        // never stretched. suggested = the rectangle Windows proposes for the new DPI.
        void ApplyDpi(float d, Rectangle? suggested)
        {
            if (d <= 0) return;
            bool changed = Math.Abs(d - dpi) > 0.001f;
            if (changed)
            {
                float k = d / dpi;
                dpi = d;
                var min = new Size((int)Math.Round(BaseMinW * d), (int)Math.Round(BaseMinH * d));
                if (min.Width < MinimumSize.Width || min.Height < MinimumSize.Height) MinimumSize = min;   // shrink the limit before the window
                if (suggested.HasValue) Bounds = suggested.Value;
                else if (!placing && !Visible) Size = new Size((int)Math.Round(Width * k), (int)Math.Round(Height * k));
                MinimumSize = min;
                Rescale(dpi * Zoom.Clamp(app.S.Zoom) / 100f);
            }
            else if (suggested.HasValue) Bounds = suggested.Value;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Dpi.WM_DPICHANGED)
            {
                try { ApplyDpi(Dpi.FromMessage(m.WParam), placing ? (Rectangle?)null : Dpi.SuggestedRect(m.LParam)); }
                catch (Exception ex) { Log.Crash(ex); }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        void SyncDpi() { if (IsHandleCreated) ApplyDpi(Dpi.ForWindow(Handle), null); }

        void Relayout()
        {
            LayoutChips();
            LayoutSearch();
            ClampScroll();
        }

        void LayoutSearch()
        {
            if (search == null) return;
            var f = SearchField;
            int m = S(3);   // room for Arabic glyph overhang on the edges without shifting the text origin
            search.HorizontalMargin = m;
            int x = f.X + S(42) - m;
            var bounds = new Rectangle(x, f.Y + (f.Height - search.PreferredHeight) / 2, Math.Max(S(20), f.Right - x - S(12) + m), search.PreferredHeight);
            if (search.Bounds != bounds) search.Bounds = bounds;
            search.ApplyMargins();
        }

        // filters left of the Keep on top button: tighter first, a second line only if they still don't fit
        void LayoutChips()
        {
            chips = LayoutFilters(FilterTextWidths(fChipSel), W, s);
            listTop = chips.Bottom + (int)Math.Round(12 * s);
        }

        public static string[] Filters => (string[])FilterNames.Clone();

        public static int[] FilterTextWidths(Font bold)
        {
            var w = new int[FilterNames.Length];
            for (int i = 0; i < w.Length; i++)
                w[i] = TextRenderer.MeasureText(FilterNames[i], bold, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            return w;
        }

        // the Keep on top button sits under the menu button at the far right of the filter row
        public static Rectangle OnTopRect(int clientW, float s)
        {
            int S(float v) => (int)Math.Round(v * s);
            int menuX = clientW - S(16) - S(34);
            return new Rectangle(menuX + (S(34) - S(30)) / 2, S(70), S(30), S(30));
        }

        public static FilterLayout.Result LayoutFilters(int[] textW, int clientW, float s)
        {
            int S(float v) => (int)Math.Round(v * s);
            var tb = OnTopRect(clientW, s);
            return FilterLayout.Fit(textW, S(16), tb.Y, tb.X - S(8), clientW - S(16), tb.Height, S(4), S(6), S(14), S(6));
        }

        // ------------------------------------------------------------ show / hide
        bool placed;

        // open (or bring to the front) with a fresh search; the window keeps its own size and place
        public void ShowWindow()
        {
            bool wasVisible = Visible && WindowState != FormWindowState.Minimized;
            if (!placed) { PlaceFromSettings(); placed = true; }
            if (!wasVisible)
            {
                hover = null;
                downItem = null;
                searchTimer.Stop();
                search.Text = "";
                query = "";
                sel = 0;
                scrollY = 0;
                SnapScroll();
                Reload(true);
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Relayout();
            placing = !wasVisible;
            try { Show(); } finally { placing = false; }
            SyncDpi();   // Windows knows best which monitor it ended up on
            Activate();
            Native.ForceForeground(Handle);
            search.Focus();
            if (!wasVisible) search.SelectAll();
            Invalidate();
        }

        void PlaceFromSettings()
        {
            var st = app.S;
            var r = new Rectangle(st.WinX, st.WinY, st.WinW, st.WinH);
            bool onScreen = st.WinW > 0 && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X + S(40), r.Y + S(10), Math.Max(1, r.Width - S(80)), S(30))));
            placing = true;
            try
            {
                if (onScreen)
                {
                    ApplyDpi(Dpi.ForRect(r), null);   // sizes for that monitor; the saved size is kept as it was
                    Bounds = r;
                    return;
                }
                var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                placing = false;
                ApplyDpi(Dpi.ForPoint(Cursor.Position), null);
                placing = true;
                Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            }
            finally { placing = false; }
        }

        public void SaveBounds()
        {
            if (!placed) return;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (b.Width < 100 || b.Height < 100) return;
            app.S.WinX = b.X; app.S.WinY = b.Y; app.S.WinW = b.Width; app.S.WinH = b.Height;
            app.S.Save();
        }

        // restore: hand focus back to the window that was active before (Esc, hotkey again)
        public void HidePanel(bool restore = false)
        {
            if (!Visible) return;
            SaveBounds();
            Hide();
            LastHidden = DateTime.Now;
            if (restore && app.ValidTarget(Target)) Native.SetForegroundWindow(Target);
        }

        // Keep on top (the button at the right of the filters): saved, applied at once
        public void SetKeepOnTop(bool on)
        {
            TopMost = on;
            Invalidate();
        }

        public bool RecentlyActive => Form.ActiveForm == this || (DateTime.Now - lastDeactivated).TotalMilliseconds < 400;

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            lastDeactivated = DateTime.Now;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // the close button just tucks Pulp back into the tray; Exit in the tray menu really quits
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(true); return; }
            SaveBounds();
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (search == null) return;
            Relayout();
            ClampScroll();
            Invalidate();
        }

        protected override void OnResizeEnd(EventArgs e) { base.OnResizeEnd(e); SaveBounds(); }

        public void TargetChanged() { if (Visible) Invalidate(new Rectangle(0, Ht - FooterH, W, FooterH)); }

        void SetFilter(int f)
        {
            f = ((f % FilterNames.Length) + FilterNames.Length) % FilterNames.Length;
            if (f == filter) return;
            filter = f;
            Reload(false);
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) { thumbs.Trim(12, true); rows = new List<Item>(); tops.Clear(); }
        }

        // a new capture or a change from elsewhere
        public void StoreChanged()
        {
            if (!Visible) return;
            long selId = sel >= 0 && sel < rows.Count ? rows[sel].Id : 0;
            Reload(!Filtering, selId);
        }

        // ------------------------------------------------------------ data
        void Reload(bool sync, long keepId = 0)
        {
            int g = ++gen;
            string q = EffectiveQuery;
            int want = Math.Max(Page, Math.Min(rows.Count, 400));
            if (sync)
            {
                try { Apply(app.Store.List(q, 0, want), want, app.Store.Count(), keepId); }
                catch (Exception ex) { Log.Crash(ex); }
                return;
            }
            Task.Run(() => Tuple.Create(app.Store.List(q, 0, want), app.Store.Count())).ContinueWith(t =>
            {
                if (t.IsFaulted) { Log.Crash(t.Exception); return; }
                if (g != gen || IsDisposed) return;
                Apply(t.Result.Item1, want, t.Result.Item2, keepId);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Apply(List<Item> list, int want, long total, long keepId)
        {
            rows = list;
            more = list.Count >= want;
            count = total;
            loadingMore = false;
            int keep = keepId != 0 ? rows.FindIndex(r => r.Id == keepId) : -1;
            if (keep >= 0) sel = keep;
            else if (keepId != 0) sel = Math.Max(0, Math.Min(sel, rows.Count - 1));   // the selected item was deleted
            else { sel = 0; scrollY = 0; SnapScroll(); }
            LayoutRows();
            EnsureVisible();
            Invalidate();
        }

        void LoadMore()
        {
            if (!more || loadingMore) return;
            loadingMore = true;
            int g = gen, off = rows.Count;
            string q = EffectiveQuery;
            Task.Run(() => app.Store.List(q, off, Page)).ContinueWith(t =>
            {
                loadingMore = false;
                if (t.IsFaulted) { Log.Crash(t.Exception); return; }
                if (g != gen || IsDisposed) return;
                rows.AddRange(t.Result);
                more = t.Result.Count >= Page;
                LayoutRows();
                Invalidate();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void LayoutRows()
        {
            tops.Clear();
            int y = 0;
            foreach (var r in rows) { tops.Add(y); y += RowH(r); }
            totalH = y;
            ClampScroll();
        }

        int MaxScroll => Math.Max(0, totalH - ListH + S(4));

        void ClampScroll()
        {
            scrollY = Math.Max(0, Math.Min(scrollY, MaxScroll));
            scrollGoal = Math.Max(0, Math.Min(scrollGoal, MaxScroll));
            scrollPos = Math.Max(0, Math.Min(scrollPos, MaxScroll));
        }

        // a jump (keyboard, new search, reload): no glide
        void SnapScroll() { scrollAnim.Stop(); scrollGoal = scrollPos = scrollY; }

        // time-based: the position depends on elapsed time, not on how many timer ticks arrived,
        // so a slow frame never turns into a jump
        void ScrollStep()
        {
            double t = Math.Min(1, scrollClock.Elapsed.TotalMilliseconds / ScrollMs);
            double e = 1 - Math.Pow(1 - t, 3);   // ease-out cubic
            scrollPos = (float)(scrollFrom + (scrollGoal - scrollFrom) * e);
            bool ended = false;
            if (t >= 1) { scrollPos = scrollGoal; scrollAnim.Stop(); ended = true; }
            int y = (int)Math.Round(scrollPos);
            if (y == scrollY && !ended) return;   // (the last frame repaints thumbnails at full quality)
            scrollY = y;
            if (more && scrollY + ListH > totalH - S(400)) LoadMore();
            hover = null;
            Invalidate();
            Update();
        }

        void EnsureVisible()
        {
            if (sel < 0 || sel >= rows.Count) return;
            int y = tops[sel], h = RowH(rows[sel]), before = scrollY;
            if (y < scrollY) scrollY = y;
            else if (y + h > scrollY + ListH) scrollY = y + h - ListH + S(4);
            ClampScroll();
            if (scrollY != before) SnapScroll();
            if (more && scrollY + ListH > totalH - S(400)) LoadMore();
        }

        Item Selected => sel >= 0 && sel < rows.Count ? rows[sel] : null;

        void MoveSel(int delta)
        {
            if (rows.Count == 0) return;
            sel = Math.Max(0, Math.Min(rows.Count - 1, sel + delta));
            EnsureVisible();
            Invalidate();
        }

        // ------------------------------------------------------------ keyboard
        void SearchKeyDown(object o, KeyEventArgs e)
        {
            bool handled = true;
            var it = Selected;
            switch (e.KeyCode)
            {
                case Keys.Oemplus when e.Control: case Keys.Add when e.Control: SetZoom(Zoom.Step(app.S.Zoom, 1)); break;
                case Keys.OemMinus when e.Control: case Keys.Subtract when e.Control: SetZoom(Zoom.Step(app.S.Zoom, -1)); break;
                case Keys.D0 when e.Control: case Keys.NumPad0 when e.Control: SetZoom(Zoom.Normal); break;
                case Keys.Down: MoveSel(1); break;
                case Keys.Up: MoveSel(-1); break;
                case Keys.PageDown: MoveSel(7); break;
                case Keys.PageUp: MoveSel(-7); break;
                case Keys.Home when e.Control: MoveSel(-rows.Count); break;
                case Keys.End when e.Control: MoveSel(rows.Count); break;
                case Keys.Enter:
                    if (it != null) app.Use(it, plain: false, copyOnly: e.Control, target: Target);
                    break;
                case Keys.Tab: SetFilter(filter + (e.Shift ? -1 : 1)); break;
                case Keys.D1 when e.Control: case Keys.D2 when e.Control: case Keys.D3 when e.Control:
                case Keys.D4 when e.Control: case Keys.D5 when e.Control: case Keys.D6 when e.Control:
                    SetFilter(e.KeyCode - Keys.D1); break;
                case Keys.Escape:
                    if (search.Text.Length > 0) search.Clear(); else HidePanel(true);
                    break;
                case Keys.P when e.Control: if (it != null) app.TogglePin(it); break;
                case Keys.C when e.Control && search.SelectionLength == 0: if (it != null) app.Use(it, false, true, IntPtr.Zero); break;
                case Keys.S when e.Control: if (it != null && it.Kind == Kind.Image) app.SaveImageAs(it); break;
                case Keys.Delete when e.Shift || search.Text.Length == 0: if (it != null) app.DeleteItem(it); break;
                case Keys.Back when e.Control:
                    {
                        // TextBox would insert a box character; delete the previous word instead
                        int c = search.SelectionStart;
                        if (search.SelectionLength > 0) { search.SelectedText = ""; break; }
                        int i = c;
                        while (i > 0 && char.IsWhiteSpace(search.Text[i - 1])) i--;
                        while (i > 0 && !char.IsWhiteSpace(search.Text[i - 1])) i--;
                        search.Text = search.Text.Remove(i, c - i);
                        search.SelectionStart = i;
                        break;
                    }
                default: handled = false; break;
            }
            if (handled) { e.Handled = true; e.SuppressKeyPress = true; }
        }

        // ------------------------------------------------------------ painting
        const TextFormatFlags L = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        const TextFormatFlags R = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        const TextFormatFlags C = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        void AddHit(Rectangle r, string key, Action click, Action<Point> right = null, Item row = null)
            => hits.Add(new Hit { R = r, Key = key, Click = click, Right = right, Row = row });

        Hit FindHit(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i];
            return null;
        }

        void IconButton(Graphics g, string glyph, Rectangle r, string key, Action click, Font f = null, Color? color = null)
        {
            if (hover == key) Theme.Fill(g, r, Theme.CardHover, S(8));
            TextRenderer.DrawText(g, glyph, f ?? fIcon, r, color ?? (hover == key ? Theme.Text : Theme.Sub), C);
            AddHit(r, key, click);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Crisp(g);   // grayscale text, no ClearType fringes
            g.Clear(Theme.Bg);
            hits.Clear();

            // list
            var lr = ListRect;
            if (rows.Count == 0)
            {
                string head = query.Length > 0 ? "No matches" : filter != 0 ? "No " + FilterNames[filter].ToLowerInvariant() + " yet" : app.S.Paused ? "Recording is paused" : "Nothing copied yet";
                string sub = query.Length > 0 ? "Try fewer words" + (filter != 0 ? ", or switch back to All" : "") : filter == 5 ? "Pin anything with Ctrl+P" : "Copy some text, a link, files or a screenshot";
                int ey = lr.Y + Math.Min(S(150), lr.Height / 3);
                TextRenderer.DrawText(g, head, fTitle, new Rectangle(0, ey, W, S(28)), Theme.Text, C);
                TextRenderer.DrawText(g, sub, fMeta, new Rectangle(0, ey + S(30), W, S(24)), Theme.Sub, C);
            }
            else
            {
                g.SetClip(lr);
                for (int i = 0; i < rows.Count; i++)
                {
                    int y = lr.Y + tops[i] - scrollY, h = RowH(rows[i]);
                    if (y + h < lr.Y) continue;
                    if (y > lr.Bottom) break;
                    DrawRow(g, i, new Rectangle(S(10), y + S(2), W - S(20), h - S(4)), lr);
                }
                g.ResetClip();
                if (totalH > ListH)
                {
                    var t = ThumbRect();
                    bool big = sbDrag || sbHover;   // grows a little under the mouse, like Windows 11
                    int tw = big ? S(6) : S(3);
                    Theme.Fill(g, new Rectangle(W - S(4) - tw, t.Y, tw, t.Height), big ? Theme.Sub : Theme.ScrollThumb, tw / 2f);
                }
            }

            // header and footer are painted last, over solid background, so scrolled rows never show through
            g.ResetClip();
            using (var bg = new SolidBrush(Theme.Bg))
            {
                g.FillRectangle(bg, 0, 0, W, ListTop);
                g.FillRectangle(bg, 0, Ht - FooterH, W, FooterH);
            }
            Theme.DrawTopLine(g, W, dpi);

            // search
            var sf = SearchField;
            Theme.Fill(g, sf, Theme.Field, S(10));
            if (search.Focused) Theme.Stroke(g, sf, Theme.FocusEdge, S(10), Math.Max(1, s));
            else Theme.Edge(g, sf, S(10), s);
            TextRenderer.DrawText(g, Theme.GSearch, fIconSmall, new Rectangle(sf.X + S(10), sf.Y, S(24), sf.Height), Theme.Sub, C);
            IconButton(g, Theme.GMore, MenuButton, "menu", () => app.ShowMainMenu(PointToScreen(new Point(MenuButton.Right - S(4), MenuButton.Bottom))));

            // filter buttons: the picked one is an accent pill, the rest plain text (a soft fill under the mouse)
            for (int i = 0; i < FilterNames.Length && chips != null; i++)
            {
                var cr = chips.Chips[i];
                string key = "chip:" + i;
                bool on = i == filter;
                if (on) Theme.Fill(g, cr, Theme.Accent, cr.Height / 2f);
                else if (hover == key) Theme.Fill(g, cr, Theme.ChipHover, cr.Height / 2f);
                TextRenderer.DrawText(g, FilterNames[i], on ? fChipSel : fChip, cr, on ? Theme.Ink : hover == key ? Theme.Text : Theme.Sub, C);
                int idx = i;
                AddHit(cr, key, () => SetFilter(idx));
            }

            // Keep on top: off = dim icon, no fill; on = accent fill with a dark icon
            var ob = OnTopButton;
            bool top = app.S.KeepOnTop;
            if (top) Theme.Fill(g, ob, hover == "ontop" ? Theme.AccentHover : Theme.Accent, S(8));
            else if (hover == "ontop") Theme.Fill(g, ob, Theme.ChipHover, S(8));
            float ib = S(16);
            Theme.DrawOnTopIcon(g, new RectangleF(ob.X + (ob.Width - ib) / 2f, ob.Y + (ob.Height - ib) / 2f, ib, ib),
                top ? Theme.Ink : hover == "ontop" ? Theme.Text : Theme.Sub, s);
            AddHit(ob, "ontop", () => app.SetKeepOnTop(!app.S.KeepOnTop));

            // footer (no divider line)
            var fr = new Rectangle(Pad + S(5), Ht - FooterH, W - Pad * 2 - S(10), FooterH);
            string left = app.S.Paused ? "Paused · not recording" : Filtering ? rows.Count + (more ? "+" : "") + " found" : count.ToString("N0") + (count == 1 ? " item" : " items");
            bool zoomNote = DateTime.UtcNow.Ticks < zoomNoteUntil;
            if (zoomNote) left = "Zoom " + app.S.Zoom + "%" + (app.S.Zoom == Zoom.Normal ? "" : "  ·  Ctrl+0 to reset");
            TextRenderer.DrawText(g, left, fMeta, fr, zoomNote || app.S.Paused ? Theme.AccentText : Theme.Sub, L);
        }

        string TargetName()
        {
            if (targetNameFor != Target || targetName == null)
            {
                targetNameFor = Target;
                targetName = Clip.AppNameOf(Target) ?? "the last app";
            }
            return targetName;
        }

        void DrawRow(Graphics g, int i, Rectangle r, Rectangle clip)
        {
            var it = rows[i];
            bool selected = i == sel;
            string rowKey = "row:" + it.Id, actPrefix = "act:" + it.Id + ":";
            bool hov = hover == rowKey || (hover != null && hover.StartsWith(actPrefix, StringComparison.Ordinal));

            if (selected) { Theme.Fill(g, r, Theme.Card, S(12)); Theme.Edge(g, r, S(12), s); }
            else if (hov) Theme.Fill(g, r, Theme.CardSoft, S(12));
            if (selected) Theme.Fill(g, new Rectangle(r.X + S(5), r.Y + S(13), S(3), r.Height - S(26)), Theme.Accent, S(1.5f));
            AddHit(Rectangle.Intersect(r, clip), rowKey, () => app.Use(it, false, false, Target), pt => app.ShowRowMenu(it, PointToScreen(pt)), it);

            int x = r.X + S(16);
            if (it.Kind == Kind.Image)
            {
                var tb = new Rectangle(x, r.Y + S(6), S(126), r.Height - S(12));
                DrawThumb(g, it, tb);
                x = tb.Right + S(17);
            }
            else
            {
                // no box behind the icon, just the glyph
                var ib = new Rectangle(x, r.Y + (r.Height - S(36)) / 2, S(36), S(36));
                string glyph = it.Kind == Kind.Link ? Theme.GLink : it.Kind == Kind.Files ? Theme.GFolder : Theme.GText;
                TextRenderer.DrawText(g, glyph, fIconRow, ib, it.Kind == Kind.Link ? Theme.AccentText : Theme.Sub, C);
                x = ib.Right + S(16);
            }

            // right side: actions on hover, pin marker otherwise
            int right = r.Right - S(10);
            if (hov)
            {
                var acts = new List<Tuple<string, string, Action>>();
                if (it.Kind == Kind.Image)
                {
                    acts.Add(Tuple.Create(Theme.GCopy, "copy", (Action)(() => app.Use(it, false, true, IntPtr.Zero))));
                    acts.Add(Tuple.Create(Theme.GSave, "save", (Action)(() => app.SaveImageAs(it))));
                }
                if (it.Original != null)
                    acts.Add(Tuple.Create(Theme.GUndo, "orig", (Action)(() => app.CopyOriginal(it))));
                acts.Add(Tuple.Create(it.Pinned ? Theme.GUnpin : Theme.GPin, "pin", (Action)(() => app.TogglePin(it))));
                acts.Add(Tuple.Create(Theme.GDelete, "del", (Action)(() => app.DeleteItem(it))));
                int bw = S(30), bx = right - bw * acts.Count, by = r.Y + (r.Height - bw) / 2;
                foreach (var a in acts)
                {
                    var br = new Rectangle(bx, by, bw, bw);
                    string key = actPrefix + a.Item2;
                    if (hover == key) Theme.Fill(g, br, Theme.CardHover, S(8));
                    Color c = a.Item2 == "pin" && it.Pinned ? Theme.AccentText : hover == key ? Theme.Text : Theme.Sub;
                    TextRenderer.DrawText(g, a.Item1, fIconSmall, br, c, C);
                    AddHit(Rectangle.Intersect(br, clip), key, a.Item3, null, it);
                    bx += bw;
                }
                right -= bw * acts.Count + S(4);
            }
            else if (it.Pinned)
            {
                TextRenderer.DrawText(g, Theme.GPinned, fIconSmall, new Rectangle(right - S(22), r.Y, S(22), r.Height), Theme.AccentText, C);
                right -= S(26);
            }

            // title + grey detail line, centred as a block in the row
            int titleH = S(24), metaH = S(20), gap = S(3);
            int ty = r.Y + (r.Height - (titleH + gap + metaH)) / 2;
            MixedText.Draw(g, Title(it), Weight.SemiBold, TitlePt, s, new Rectangle(x, ty, right - x, titleH), Theme.Text);
            var mr = new Rectangle(x, ty + titleH + gap, right - x, metaH);
            string meta = Meta(it);
            if (it.Original != null)
            {
                // cleaned links get an accent tag; the undo button (hover) copies the original
                const string tag = "cleaned";
                int tw = TextRenderer.MeasureText(g, tag, fMeta, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, tag, fMeta, new Rectangle(mr.X, mr.Y, tw + S(2), mr.Height), Theme.AccentText, L);
                mr = new Rectangle(mr.X + tw + S(2), mr.Y, Math.Max(0, mr.Width - tw - S(2)), mr.Height);
                meta = "  ·  " + meta;
            }
            MixedText.Draw(g, meta, Weight.Medium, MetaPt, s, mr, Theme.Sub);
        }

        void DrawThumb(Graphics g, Item it, Rectangle box)
        {
            Theme.Fill(g, box, Theme.ThumbBg, S(8));
            Theme.Edge(g, box, S(8), s);
            var inner = Rectangle.Inflate(box, -S(4), -S(4));
            // the size the picture should have here: fitted in the box, never bigger than the picture itself
            int ow = it.W > 0 ? it.W : inner.Width, oh = it.H > 0 ? it.H : inner.Height;
            double k = Math.Min(1.0, Math.Min((double)inner.Width / ow, (double)inner.Height / oh));
            var want = new Size(Math.Max(1, (int)Math.Round(ow * k)), Math.Max(1, (int)Math.Round(oh * k)));
            var bmp = thumbs.Get(it.Img, want, it.W, it.H);
            if (bmp == null)
            {
                TextRenderer.DrawText(g, Theme.GImage, fIcon, box, Theme.Sub, C);
                return;
            }
            // drawn at the wanted size or smaller: a small saved thumbnail is never stretched up
            // (a sharp copy from the full image is made in the background when the box needs more pixels)
            double kb = Math.Min(1.0, Math.Min((double)want.Width / bmp.Width, (double)want.Height / bmp.Height));
            int w = Math.Max(1, (int)Math.Round(bmp.Width * kb)), h = Math.Max(1, (int)Math.Round(bmp.Height * kb));
            var dr = new Rectangle(inner.X + (inner.Width - w) / 2, inner.Y + (inner.Height - h) / 2, w, h);
            var state = g.Save();
            using (var path = Theme.Round(inner, S(5)))
            {
                g.SetClip(path, CombineMode.Intersect);
                bool exact = w == bmp.Width && h == bmp.Height;
                // full quality at rest; a cheaper filter while gliding keeps every frame on time
                bool gliding = scrollAnim.Enabled || touchIdle.Enabled;
                g.InterpolationMode = exact ? InterpolationMode.NearestNeighbor : gliding ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = exact || gliding ? PixelOffsetMode.HighSpeed : PixelOffsetMode.HighQuality;
                g.DrawImage(bmp, dr, 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
            }
            g.Restore(state);
        }

        static string Collapse(string s, int max = 160)
        {
            var sb = new System.Text.StringBuilder(Math.Min(s.Length, max));
            bool space = false;
            foreach (char ch in s)
            {
                if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
                if (sb.Length >= max) break;
            }
            return sb.ToString();
        }

        static string Title(Item it)
        {
            switch (it.Kind)
            {
                case Kind.Link: return Links.Display(it.Preview);
                case Kind.Files:
                    {
                        var parts = it.Preview.Split('\n');
                        string name = Path.GetFileName(parts[0].TrimEnd('\\'));
                        if (name.Length == 0) name = parts[0];
                        int n = it.Lines;
                        return n > 1 ? name + "  + " + (n - 1) + " more" : name;
                    }
                case Kind.Image: return "Image  ·  " + it.W + " × " + it.H;
                default:
                    {
                        // first non-empty line
                        foreach (var line in it.Preview.Split('\n'))
                        {
                            var t = Collapse(line);
                            if (t.Length > 0) return t;
                        }
                        return "(blank)";
                    }
            }
        }

        string Meta(Item it)
        {
            var parts = new List<string> { Ago(it.Ts) };
            if (!string.IsNullOrEmpty(it.App)) parts.Add(it.App);
            switch (it.Kind)
            {
                case Kind.Text:
                    if (it.Lines > 1) parts.Add(it.Lines.ToString("N0") + " lines");
                    else if (it.Len > 120) parts.Add(it.Len.ToString("N0") + " chars");
                    break;
                case Kind.Files:
                    {
                        string dir = Path.GetDirectoryName(it.Preview.Split('\n')[0].TrimEnd('\\')) ?? "";
                        if (dir.Length > 0) parts.Add(ShortPath(dir));
                        break;
                    }
                case Kind.Image: parts.Add(FmtSize(it.Bytes)); break;
            }
            return string.Join("  ·  ", parts);
        }

        static string ShortPath(string p)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (p.StartsWith(home, StringComparison.OrdinalIgnoreCase)) p = "~" + p.Substring(home.Length);
            return p;
        }

        public static string FmtSize(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024) + " KB";
            return (b / 1048576.0).ToString("0.0") + " MB";
        }

        public static string Ago(long ts)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(ts).LocalDateTime;
            var now = DateTime.Now;
            var d = now - t;
            if (d.TotalSeconds < 60) return "just now";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min ago";
            if (t.Date == now.Date) return t.ToString("HH:mm");
            if (t.Date == now.Date.AddDays(-1)) return "Yesterday " + t.ToString("HH:mm");
            if (d.TotalDays < 6) return t.ToString("ddd HH:mm");
            if (t.Year == now.Year) return t.ToString("d MMM");
            return t.ToString("d MMM yyyy");
        }

        // ------------------------------------------------------------ scroll bar (drag the thumb, or click the track to jump there)
        bool sbDrag, sbHover;
        int sbGrab;
        bool HasBar => totalH > ListH;
        Rectangle BarZone => new Rectangle(W - S(13), ListTop, S(13), ListH);

        Rectangle ThumbRect()
        {
            int trackH = ListH - S(8);
            int thumbH = Math.Max(S(24), (int)((long)trackH * ListH / Math.Max(1, totalH)));
            int thumbY = ListTop + S(4) + (int)((long)(trackH - thumbH) * scrollY / Math.Max(1, MaxScroll));
            return new Rectangle(W - S(13), thumbY, S(13), thumbH);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (sbDrag && !Capture) { sbDrag = false; Invalidate(); }
        }

        void BarTo(int mouseY)
        {
            var t = ThumbRect();
            int trackH = ListH - S(8), room = Math.Max(1, trackH - t.Height);
            float f = Math.Max(0, Math.Min(1, (mouseY - sbGrab - ListTop - S(4)) / (float)room));
            int y = (int)Math.Round(f * MaxScroll);
            scrollAnim.Stop();
            scrollGoal = scrollPos = scrollFrom = y;
            if (y == scrollY) return;
            scrollY = y;
            if (more && scrollY + ListH > totalH - S(400)) LoadMore();
            hover = null;
            touchIdle.Stop(); touchIdle.Start();
            Invalidate();
            Update();
        }

        // ------------------------------------------------------------ mouse
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            downItem = null;
            if (e.Button != MouseButtons.Left) return;
            if (HasBar && BarZone.Contains(e.Location))
            {
                var t = ThumbRect();
                sbGrab = t.Contains(e.Location) ? e.Y - t.Y : t.Height / 2;   // track click: centre the thumb there
                sbDrag = true;
                Capture = true;
                BarTo(e.Y);
                return;
            }
            var h = FindHit(e.Location);
            if (h != null && h.Key.StartsWith("row:", StringComparison.Ordinal)) { downItem = h.Row; downPt = e.Location; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sbDrag) { BarTo(e.Y); return; }
            bool onBar = HasBar && BarZone.Contains(e.Location);
            if (onBar != sbHover) { sbHover = onBar; Invalidate(); }
            if (onBar) { if (hover != null) { hover = null; Invalidate(); } Cursor = Cursors.Default; return; }
            if (e.Button == MouseButtons.Left && downItem != null)
            {
                var ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - downPt.X) > ds.Width || Math.Abs(e.Y - downPt.Y) > ds.Height)
                {
                    var it = downItem;
                    downItem = null;
                    StartDrag(it);
                    return;
                }
            }
            var h = FindHit(e.Location);
            string k = h?.Key;
            if (k != hover)
            {
                hover = k;
                Invalidate();
                string label = k == "ontop" ? (app.S.KeepOnTop ? "Stop keeping on top" : "Keep on top") : TipFor(k, h?.Row);
                if (label != tip.GetToolTip(this)) tip.SetToolTip(this, label);
            }
            Cursor = h != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (sbHover && !sbDrag) { sbHover = false; Invalidate(); }
            if (hover != null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (sbDrag)
            {
                sbDrag = false;
                Capture = false;
                sbHover = HasBar && BarZone.Contains(e.Location);
                Invalidate();
                if (Visible && !SuppressHide) search.Focus();
                return;
            }
            var h = FindHit(e.Location);
            bool wasDown = downItem != null && h != null && h.Row == downItem;
            downItem = null;
            if (h == null) return;
            if (e.Button == MouseButtons.Left)
            {
                if (h.Key.StartsWith("row:", StringComparison.Ordinal) && !wasDown) return; // a drag ended here, or the press began elsewhere
                if (h.Row != null && h.Key.StartsWith("row:", StringComparison.Ordinal)) sel = rows.IndexOf(h.Row);
                h.Click?.Invoke();
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (h.Row != null) { sel = rows.IndexOf(h.Row); Invalidate(); }
                h.Right?.Invoke(e.Location);
            }
            Invalidate();
            if (Visible && !SuppressHide) search.Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) != 0)
            {
                // Ctrl + wheel zooms; a touchpad pinch/scroll sends small steps, so add them up
                zoomWheel += e.Delta;
                if (Math.Abs(zoomWheel) >= 120) { SetZoom(Zoom.Step(app.S.Zoom, zoomWheel)); zoomWheel = 0; }
                return;
            }
            // the real delta: a touchpad sends small steps and scrolls by the pixel
            if (!scrollAnim.Enabled) scrollPos = scrollY;
            float goal = Math.Max(0, Math.Min(MaxScroll, scrollGoal - e.Delta * S(64) * 3 / 120f));
            if (Math.Abs(e.Delta) < 120)
            {
                // touchpad: many tiny steps that already arrive smoothly; follow the fingers 1:1,
                // a glide on top only makes it lag behind
                scrollAnim.Stop();
                scrollGoal = scrollPos = goal;
                scrollFrom = goal;
                int y = (int)Math.Round(goal);
                if (y == scrollY) return;
                scrollY = y;
                if (more && scrollY + ListH > totalH - S(400)) LoadMore();
                hover = null;
                Invalidate();
                Update();
                touchIdle.Stop(); touchIdle.Start();   // repaint thumbnails at full quality once the fingers stop
                return;
            }
            scrollFrom = scrollPos;   // retarget from wherever the glide is right now
            scrollGoal = goal;
            scrollClock.Restart();
            ScrollStep();
            scrollAnim.Start();
        }

        static string TipFor(string key, Item row)
        {
            if (key == null) return null;
            if (key == "menu") return "Menu";
            if (key == "ontop") return null;   // set by the caller: depends on the setting
            if (key.StartsWith("chip:", StringComparison.Ordinal)) return "Ctrl+" + (int.Parse(key.Substring(5)) + 1) + "  (Tab cycles)";
            int i = key.LastIndexOf(':');
            if (!key.StartsWith("act:", StringComparison.Ordinal) || i < 0) return null;
            switch (key.Substring(i + 1))
            {
                case "copy": return "Copy again";
                case "save": return "Save as PNG";
                case "pin": return row != null && row.Pinned ? "Unpin" : "Pin";
                case "del": return "Delete";
                case "orig": return "Copy the original link (before cleaning)";
            }
            return null;
        }

        void StartDrag(Item it)
        {
            DataObject data;
            try { data = app.DragData(it); }
            catch (Exception ex) { Log.Crash(ex); return; }
            if (data == null) return;
            SuppressHide = true;
            try { DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Link); }
            catch (Exception ex) { Log.Crash(ex); }
            finally { SuppressHide = false; }
            if (Visible) { Activate(); Native.ForceForeground(Handle); search.Focus(); }
        }

        public void FocusSearch() { if (Visible) search.Focus(); }
    }

    // Small LRU of decoded thumbnails, plus sharp copies made from the full image when a box needs more
    // pixels than the saved thumbnail has (high zoom / high DPI). Those are made in the background at
    // exactly the box size, so scrolling only ever copies them 1:1. Nothing is ever scaled up.
    class ThumbCache
    {
        readonly Store store;
        readonly int cap;
        readonly Action repaint;
        readonly Lru small, sharp;
        readonly HashSet<string> missing = new HashSet<string>(), pending = new HashSet<string>();
        int epoch;
        TaskScheduler ui;

        public ThumbCache(Store s, int capacity, Action onSharpReady)
        {
            store = s; cap = capacity; repaint = onSharpReady;
            small = new Lru(capacity);
            sharp = new Lru(32);
        }

        // img: stored file name; want: the size it is drawn at; origW/H: the picture's real size
        public Bitmap Get(string img, Size want, int origW, int origH)
        {
            var b = Small(img);
            if (b == null) return null;
            if (b.Width >= want.Width && b.Height >= want.Height) return b;    // big enough: only ever scaled down
            if (origW > 0 && origH > 0 && origW <= b.Width && origH <= b.Height) return b;   // the picture itself is this small
            string key = img + "@" + want.Width + "x" + want.Height;
            var hit = sharp.Get(key);
            if (hit != null) return hit;
            if (!pending.Contains(key))
            {
                pending.Add(key);
                int ep = epoch;
                if (ui == null) ui = TaskScheduler.FromCurrentSynchronizationContext();
                Task.Run(() =>
                {
                    string p = store.ImagePath(img);
                    if (!File.Exists(p)) return null;
                    using (var full = ImageTools.Load(p)) return ImageTools.Thumb(full, want.Width, want.Height);
                }).ContinueWith(t =>
                {
                    pending.Remove(key);
                    if (t.IsFaulted || t.Result == null) return;
                    if (ep != epoch) { t.Result.Dispose(); return; }
                    sharp.Add(key, t.Result);
                    repaint?.Invoke();
                }, ui);
            }
            return b;   // until the sharp copy is ready (a moment), drawn at its own size
        }

        Bitmap Small(string img)
        {
            if (string.IsNullOrEmpty(img) || missing.Contains(img)) return null;
            var hit = small.Get(img);
            if (hit != null) return hit;
            Bitmap b = null;
            try
            {
                string p = store.ThumbPath(img);
                if (!File.Exists(p)) p = store.ImagePath(img);
                if (File.Exists(p))
                {
                    b = ImageTools.Load(p);
                    if (b.Width > 400 || b.Height > 300) { var t = ImageTools.Thumb(b, 256, 160); b.Dispose(); b = t; }
                }
            }
            catch { b = null; }
            if (b == null) { missing.Add(img); return null; }
            small.Add(img, b);
            return b;
        }

        public void Trim(int keep, bool forgetMissing = false)
        {
            small.Trim(keep);
            sharp.Trim(forgetMissing ? 0 : Math.Min(keep, 32));
            if (forgetMissing) { missing.Clear(); epoch++; }
        }

        sealed class Lru
        {
            readonly int cap;
            readonly Dictionary<string, LinkedListNode<Tuple<string, Bitmap>>> map = new Dictionary<string, LinkedListNode<Tuple<string, Bitmap>>>();
            readonly LinkedList<Tuple<string, Bitmap>> list = new LinkedList<Tuple<string, Bitmap>>();
            public Lru(int capacity) { cap = capacity; }
            public Bitmap Get(string k)
            {
                if (!map.TryGetValue(k, out var node)) return null;
                list.Remove(node); list.AddFirst(node);
                return node.Value.Item2;
            }
            public void Add(string k, Bitmap b)
            {
                if (map.TryGetValue(k, out var old)) { list.Remove(old); old.Value.Item2.Dispose(); }
                map[k] = list.AddFirst(Tuple.Create(k, b));
                Trim(cap);
            }
            public void Trim(int keep)
            {
                while (list.Count > keep)
                {
                    var last = list.Last;
                    list.RemoveLast();
                    map.Remove(last.Value.Item1);
                    last.Value.Item2.Dispose();
                }
            }
        }
    }
}
