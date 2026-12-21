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
        Font fTitle, fTitleAr, fMeta, fChip, fChipSel, fSearch, fSearchAr, fFooter, fEmpty, fIcon, fIconSmall, fIconRow;
        long zoomNoteUntil;     // footer shows "Zoom 110%" until this tick
        readonly List<Hit> hits = new List<Hit>();
        readonly Timer searchTimer;
        readonly ThumbCache thumbs;
        readonly ToolTip tip;
        readonly ImagePreviewPopup preview;

        List<Item> rows = new List<Item>();
        readonly List<int> tops = new List<int>();
        readonly HashSet<long> revealedIds = new HashSet<long>();
        int totalH, scrollY, sel, gen;
        // 120fps spring scrolling + auto-fading overlay scrollbar + gliding pills
        float scrollGoal;
        bool scrollGliding;
        float searchFocusAlpha, menuPress;
        float filterPillX, filterPillY, filterPillW, filterPillH;
        bool filterPillInit;
        float rowHoverY, rowHoverH, rowHoverAlpha;
        bool rowHoverInit;
        float sbAlpha, sbExpand;
        bool menuDown;
        readonly Timer sbHideTimer = new Timer { Interval = 700 };
        readonly Timer zoomNoteTimer = new Timer { Interval = 1600 };   // hides the footer zoom note
        int zoomWheel;          // Ctrl+wheel steps added up until one full notch
        readonly Timer touchIdle = new Timer { Interval = 150 };
        bool more, loadingMore;
        long count;
        // the list on screen always belongs to the filter and search shown: while another one loads the list is empty,
        // and a failed load says so instead of leaving the old rows under the new filter
        string rowsQuery = "";
        bool loading, repairTried;
        string loadError;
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
        int FooterH => S(40);
        int ListH => Math.Max(S(60), Ht - ListTop - FooterH);
        Rectangle SearchField => new Rectangle(Pad, S(14), W - Pad * 2 - S(36) - S(8), S(42));
        Rectangle SearchClearRect => new Rectangle(SearchField.Right - S(30), SearchField.Y + (SearchField.Height - S(24)) / 2, S(24), S(24));
        Rectangle MenuButton => new Rectangle(W - Pad - S(36), S(14) + (S(42) - S(36)) / 2, S(36), S(36));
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
        readonly WindowIcon winIcon = new WindowIcon();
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
            winIcon.Apply(this, app.AppIcon);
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
            preview = new ImagePreviewPopup(app.Store);

            search = new CrispTextBox { AutoSize = false, BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text };
            MakeFonts();
            TextInputs.Attach(search);
            search.KeyDown += SearchKeyDown;
            search.PreviewKeyDown += (o, e) => { if (e.KeyCode == Keys.Tab) e.IsInputKey = true; };
            search.TextChanged += (o, e) => { SyncSearchFont(); Invalidate(SearchField); searchTimer.Stop(); searchTimer.Start(); };
            search.GotFocus += (o, e) => Motion.To(this, "searchFocus", 1f, 140.0, v => { searchFocusAlpha = v; if (Visible) Invalidate(Rectangle.Inflate(SearchField, S(4), S(4))); });
            search.LostFocus += (o, e) => Motion.To(this, "searchFocus", 0f, 160.0, v => { searchFocusAlpha = v; if (Visible) Invalidate(Rectangle.Inflate(SearchField, S(4), S(4))); });
            search.HandleCreated += (o, e) => { try { Native.SendMessage(search.Handle, 0x1501, (IntPtr)1, "Search your clipboard"); } catch { } };
            Controls.Add(search);

            sbHideTimer.Tick += (o, e) =>
            {
                sbHideTimer.Stop();
                try
                {
                    if (!sbDrag && !sbHover)
                        Motion.To(this, "sbAlpha", 0f, 240.0, v => { sbAlpha = v; if (Visible) Invalidate(BarZone); });
                }
                catch (Exception ex) { Log.Crash(ex); }
            };
            zoomNoteTimer.Tick += (o, e) => { zoomNoteTimer.Stop(); try { Invalidate(new Rectangle(0, Ht - FooterH, W, FooterH)); } catch (Exception ex) { Log.Crash(ex); } };
            touchIdle.Tick += (o, e) => { touchIdle.Stop(); try { Invalidate(); } catch (Exception ex) { Log.Crash(ex); } };
            searchTimer = new Timer { Interval = 110 };
            searchTimer.Tick += (o, e) => { searchTimer.Stop(); try { if (search.Text.Trim() != query) { query = search.Text.Trim(); Reload(false); } } catch (Exception ex) { Log.Crash(ex); } };

            Relayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle, Theme.Bg, Theme.Border);   // title bar matches the window (Win11)
            winIcon.Push(this);
        }

        // live theme switch (Settings > General > Theme)
        public void ApplyTheme(Palette before, Color accentBefore)
        {
            BackColor = Theme.Bg;
            search.BackColor = Theme.Field;
            search.ForeColor = Theme.Text;
            if (IsHandleCreated) Theme.ApplyTitleBar(Handle, Theme.Bg, Theme.Border);
            winIcon.Apply(this, app.AppIcon);
            Invalidate(true);
        }

        public void PrepareStoreSwap()
        {
            preview?.Dismiss(instant: true);
            thumbs.Trim(0, true);
        }

        public void SetStore(Store newStore)
        {
            thumbs.SetStore(newStore);
            preview?.SetStore(newStore);
            StoreChanged();
        }

        public float MonitorScale => dpi;   // menus opened from this window use its monitor's scale

        void MakeFonts()
        {
            // clipboard content: Inter + Noto Sans Arabic
            fTitle = Theme.Ui(Weight.SemiBold, TitlePt, s);
            fTitleAr = Theme.UiArabic(Weight.SemiBold, TitlePt, s);
            fMeta = Theme.Ui(Weight.Medium, MetaPt, s);
            // the app's own words: Lexend (Arabic typed in the search box switches to Noto)
            fChip = Theme.Lexend(Weight.Medium, ChipPt, s);
            fChipSel = Theme.Lexend(Weight.Bold, ChipPt, s);
            fSearch = Theme.Lexend(Weight.Medium, SearchPt, s);
            fSearchAr = Theme.UiArabic(Weight.Medium, SearchPt, s);
            fFooter = Theme.Lexend(Weight.Medium, MetaPt, s);
            fEmpty = Theme.Lexend(Weight.Bold, TitlePt, s);
            fIcon = Theme.Icon(11.5f, s);
            fIconSmall = Theme.Icon(10f, s);
            fIconRow = Theme.Icon(14f, s);
            Font = fMeta;
            ApplySearchFont();   // fonts are shared and cached: never disposed here
        }

        // switch between Lexend and Noto Sans Arabic, so Arabic search text matches the clips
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

        // Ctrl + wheel, Ctrl + = / - / 0, or the zoom buttons in Settings. This window keeps its size; Settings follows the zoom.
        public void SetZoom(int pct)
        {
            pct = Zoom.Clamp(pct);
            zoomNoteUntil = DateTime.UtcNow.Ticks + TimeSpan.TicksPerMillisecond * 1500;
            zoomNoteTimer.Stop(); zoomNoteTimer.Start();
            if (pct == app.S.Zoom && Math.Abs(s - dpi * pct / 100f) < 0.001f) { Invalidate(); return; }
            app.S.Zoom = pct;
            Rescale(dpi * pct / 100f);
            try { app.S.Save(); } catch { }
            app.ZoomChanged();   // the settings window follows the same zoom
        }

        // new zoom or DPI: fonts, rows and layout follow, and the same row stays at the top of the list
        void Rescale(float newS)
        {
            if (newS <= 0.01f || float.IsNaN(newS) || float.IsInfinity(newS)) return;
            int anchor = -1, into = 0;
            for (int i = 0; i < tops.Count; i++) if (tops[i] <= scrollY) anchor = i; else break;
            if (anchor >= 0) into = scrollY - tops[anchor];
            float oldS = s > 0.01f ? s : newS;
            s = newS;
            MakeFonts();
            SnapScroll();
            filterPillInit = false;
            LayoutRows();
            Relayout();
            scrollY = anchor >= 0 && anchor < tops.Count ? tops[anchor] + (int)Math.Round(into * s / oldS) : 0;
            scrollGoal = scrollY;
            ClampScroll();
            hover = null;
            preview?.Dismiss(instant: true);
            Invalidate();
        }

        // moved to a monitor with another DPI (or placed on one): everything is redrawn at the new size,
        // never stretched. suggested = the rectangle Windows proposes for the new DPI.
        void ApplyDpi(float d, Rectangle? suggested)
        {
            if (d <= 0.01f || float.IsNaN(d) || float.IsInfinity(d)) return;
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
            int x = f.X + S(40) - m;
            int rightPad = search.TextLength > 0 ? S(34) : S(12);
            int h = Math.Min(f.Height - S(4), CrispTextBox.LineHeight(search.Font));
            var bounds = new Rectangle(x, f.Y + (f.Height - h) / 2, Math.Max(S(20), f.Right - x - rightPad + m), h);
            if (search.Bounds != bounds) search.Bounds = bounds;
            search.ApplyMargins();
        }

        // filters left of the Keep on top button: tighter first, a second line only if they still don't fit
        void LayoutChips()
        {
            chips = LayoutFilters(FilterTextWidths(fChipSel), W, s);
            listTop = chips.Bottom + (int)Math.Round(12 * s);
            if (chips != null && filter >= 0 && filter < chips.Chips.Length)
            {
                var cr = chips.Chips[filter];
                if (!filterPillInit || !Visible)
                {
                    filterPillInit = true;
                    filterPillX = cr.X; filterPillY = cr.Y; filterPillW = cr.Width; filterPillH = cr.Height;
                    Motion.Snap(this, "fpx", cr.X); Motion.Snap(this, "fpy", cr.Y);
                    Motion.Snap(this, "fpw", cr.Width); Motion.Snap(this, "fph", cr.Height);
                }
            }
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
            bool iconic = IsHandleCreated && Native.IsIconic(Handle);
            bool wasVisible = Visible && WindowState != FormWindowState.Minimized && !iconic;
            // Cancel any lingering hide animation and guarantee full opacity
            Motion.CancelOwner(this);
            if (Opacity < 1.0) Opacity = 1.0;

            if (!placed)
            {
                PlaceFromSettings();
                placed = true;
            }
            else if (!iconic && WindowState != FormWindowState.Minimized)
            {
                EnsureOnVisibleMonitor();
            }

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

            // If natively minimized, SW_RESTORE before setting WindowState = Normal so WinForms doesn't desync
            if (iconic || WindowState == FormWindowState.Minimized)
            {
                if (IsHandleCreated) Native.ShowWindow(Handle, Native.SW_RESTORE);
                WindowState = FormWindowState.Normal;
                EnsureOnVisibleMonitor();
            }

            Relayout();
            placing = !wasVisible;
            try { Show(); } finally { placing = false; }
            if (Opacity < 1.0) Opacity = 1.0;
            SyncDpi();   // Windows knows best which monitor it ended up on
            EnsureOnVisibleMonitor();

            // Reliable foreground activation while preserving Keep on top state
            if (!app.S.KeepOnTop)
            {
                TopMost = true;
                TopMost = false;
            }
            else if (!TopMost)
            {
                TopMost = true;
            }
            Activate();
            Native.ForceForeground(Handle);
            search.Focus();
            if (!wasVisible) search.SelectAll();
            Invalidate();
        }

        void EnsureOnVisibleMonitor()
        {
            var workAreas = Screen.AllScreens.Select(sc => sc.WorkingArea).ToArray();
            var fallback = Screen.FromPoint(Cursor.Position).WorkingArea;
            var cur = Bounds;
            var fixedRect = WindowBounds.EnsureVisible(cur, workAreas, fallback, Size, S(40), S(10), S(30));
            if (fixedRect != cur)
            {
                placing = true;
                try { Bounds = fixedRect; }
                finally { placing = false; }
            }
        }

        void PlaceFromSettings()
        {
            var st = app.S;
            var r = new Rectangle(st.WinX, st.WinY, st.WinW, st.WinH);
            var workAreas = Screen.AllScreens.Select(sc => sc.WorkingArea).ToArray();
            bool onScreen = WindowBounds.IsVisibleOnAny(r, workAreas, S(40), S(10), S(30));
            placing = true;
            try
            {
                if (onScreen)
                {
                    ApplyDpi(Dpi.ForRect(r), null);   // sizes for that monitor; the saved size is kept as it was
                    Bounds = WindowBounds.EnsureVisible(r, workAreas, Screen.FromRectangle(r).WorkingArea, Size, S(40), S(10), S(30));
                    return;
                }
                var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                placing = false;
                ApplyDpi(Dpi.ForPoint(Cursor.Position), null);
                placing = true;
                Bounds = WindowBounds.EnsureVisible(Rectangle.Empty, workAreas, wa, Size, S(40), S(10), S(30));
            }
            finally { placing = false; }
        }

        public void SaveBounds()
        {
            if (!placed) return;
            bool iconic = IsHandleCreated && Native.IsIconic(Handle);
            var b = (WindowState == FormWindowState.Normal && !iconic) ? Bounds : RestoreBounds;
            if (!WindowBounds.IsValidSaved(b)) return;
            app.S.WinX = b.X; app.S.WinY = b.Y; app.S.WinW = b.Width; app.S.WinH = b.Height;
            app.S.Save();
        }

        // restore: hand focus back to the window that was active before (Esc, hotkey again)
        public void HidePanel(bool restore = false)
        {
            RemaskAll();
            if (!Visible) return;
            preview?.Dismiss(instant: true);
            SaveBounds();
            Hide();
            LastHidden = DateTime.Now;
            if (restore && app.ValidTarget(Target)) Native.SetForegroundWindow(Target);
        }

        // Hidden text items: masked by default; revealed inline until re-masked or Pulp hides/minimizes/closes
        public bool IsRevealed(long id) => revealedIds.Contains(id);
        public bool IsMasked(Item it) => it != null && it.IsHidden && !revealedIds.Contains(it.Id);

        public void SetRevealed(long id, bool reveal)
        {
            if (reveal) revealedIds.Add(id);
            else revealedIds.Remove(id);
            Invalidate();
        }

        public void ToggleEye(Item it)
        {
            if (it == null || (it.Kind != Kind.Text && it.Kind != Kind.Link)) return;
            if (!it.IsHidden)
            {
                revealedIds.Remove(it.Id);
                app.SetHidden(it, true);
            }
            else
            {
                if (revealedIds.Contains(it.Id)) revealedIds.Remove(it.Id);
                else revealedIds.Add(it.Id);
                Invalidate();
            }
        }

        public void StopHiding(Item it)
        {
            if (it == null) return;
            revealedIds.Remove(it.Id);
            if (it.IsHidden) app.SetHidden(it, false);
        }

        public void RemaskAll()
        {
            if (revealedIds.Count == 0) return;
            revealedIds.Clear();
            if (Visible) Invalidate();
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
            preview?.Dismiss();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            RemaskAll();
            // the close button just tucks Pulp back into the tray; Exit in the tray menu really quits
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(true); return; }
            SaveBounds();
            base.OnFormClosing(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) { RemaskAll(); return; }
            if (search == null || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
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
            preview?.Dismiss();
            Reload(false);   // first, so nothing in the pill's animation can ever stop the list from following the filter
            try
            {
                if (chips != null && filter < chips.Chips.Length)
                {
                    var cr = chips.Chips[filter];
                    Motion.SpringTo(this, "fpx", cr.X, 24f, v => { filterPillX = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fpy", cr.Y, 24f, v => { filterPillY = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fpw", cr.Width, 24f, v => { filterPillW = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fph", cr.Height, 24f, v => { filterPillH = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                RemaskAll();
                preview?.Dismiss(instant: true);
                sbHideTimer.Stop();
                zoomNoteTimer.Stop();
                touchIdle.Stop();
                scrollGliding = false;
                sbAlpha = 0f; sbExpand = 0f;
                rowHoverAlpha = 0f; rowHoverInit = false;
                Motion.CancelOwner(this);
                thumbs.Trim(12, true);
                rows = new List<Item>();
                tops.Clear();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Motion.CancelOwner(this);
                sbHideTimer.Dispose();
                zoomNoteTimer.Dispose();
                touchIdle.Dispose();
                searchTimer.Dispose();
                preview?.Dispose();
                tip?.Dispose();
            }
            base.Dispose(disposing);
            if (disposing) winIcon.Dispose();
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
            var st = app.Store;
            if (st == null) return;
            int g = ++gen;
            string q = EffectiveQuery;
            int want = Math.Max(Page, Math.Min(rows.Count, 400));
            if (sync)
            {
                try { Apply(st.List(q, 0, want), want, st.Count(), keepId, q); }
                catch (Exception ex) { Log.Crash(ex); Failed(ex); }
                return;
            }
            if (q != rowsQuery)
            {
                want = Page;
                // a different filter or search: don't leave the old rows standing under it while this one loads
                rows = new List<Item>();
                tops.Clear();
                totalH = 0; more = false; sel = 0;
                loading = true;
                scrollY = 0; SnapScroll();
                Invalidate();
            }
            Task.Run(() => Tuple.Create(st.List(q, 0, want), st.Count())).ContinueWith(t =>
            {
                if (g != gen || IsDisposed) return;
                if (t.IsFaulted) { Log.Crash(t.Exception); Failed(t.Exception.GetBaseException()); return; }
                Apply(t.Result.Item1, want, t.Result.Item2, keepId, q);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // The history couldn't be read. Say so, try once to repair it (rebuilding the indexes), then load again.
        void Failed(Exception ex)
        {
            rows = new List<Item>();
            tops.Clear();
            totalH = 0; more = false; loading = false;
            loadError = ex.Message;
            Invalidate();
            if (repairTried || IsDisposed) return;
            repairTried = true;
            var store = app.Store;
            Task.Run(() => store.Reindex()).ContinueWith(t =>
            {
                if (t.IsFaulted) { Log.Crash(t.Exception); return; }
                if (!IsDisposed && Visible) Reload(false);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Apply(List<Item> list, int want, long total, long keepId, string q)
        {
            rows = list;
            rowsQuery = q;
            loading = false;
            loadError = null;
            repairTried = false;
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
            var st = app.Store;
            if (!more || loadingMore || st == null) return;
            loadingMore = true;
            int g = gen, off = rows.Count;
            string q = EffectiveQuery;
            Task.Run(() => st.List(q, off, Page)).ContinueWith(t =>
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
        }

        // a jump (keyboard, new search, reload): no glide
        void SnapScroll()
        {
            scrollGliding = false;
            scrollGoal = scrollY;
            Motion.Snap(this, "scrollY", scrollY);
        }

        void WakeScrollbar()
        {
            if (!HasBar) return;
            Motion.To(this, "sbAlpha", 1f, 120.0, v => { sbAlpha = v; if (Visible) Invalidate(BarZone); });
            sbHideTimer.Stop();
            if (!sbDrag && !sbHover) sbHideTimer.Start();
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
            preview?.Dismiss();
            sel = Math.Max(0, Math.Min(rows.Count - 1, sel + delta));
            EnsureVisible();
            Invalidate();
        }

        // ------------------------------------------------------------ keyboard
        void SearchKeyDown(object o, KeyEventArgs e)
        {
            if (e.Handled) return;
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
                    preview?.Dismiss(instant: true);
                    if (search.Text.Length > 0) search.Clear(); else HidePanel(true);
                    break;
                case Keys.P when e.Control: if (it != null) app.TogglePin(it); break;
                case Keys.C when e.Control && search.SelectionLength == 0: if (it != null) app.Use(it, false, true, IntPtr.Zero); break;
                case Keys.S when e.Control: if (it != null && it.Kind == Kind.Image) app.SaveImageAs(it); break;
                case Keys.Delete when !e.Control && (e.Shift || search.Text.Length == 0): if (it != null) app.DeleteItem(it); break;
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
            Icons.Glyph(g, glyph, f ?? fIcon, r, color ?? (hover == key ? Theme.Text : Theme.Sub));
            AddHit(r, key, click);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            var g = e.Graphics;
            Theme.Crisp(g);   // grayscale text, no ClearType fringes
            Theme.Canvas(g, ClientSize, ClientRectangle);   // the page: the family's gradient, lit by the accent
            hits.Clear();

            // list
            var lr = ListRect;
            if (loadError != null)
            {
                int ey = lr.Y + Math.Min(S(150), lr.Height / 3);
                TextRenderer.DrawText(g, "Couldn't read your history", fEmpty, new Rectangle(0, ey, W, S(28)), Theme.Text, C);
                TextRenderer.DrawText(g, "Pulp is repairing it. Close and reopen this window.", fFooter, new Rectangle(0, ey + S(30), W, S(24)), Theme.Sub, C);
            }
            else if (loading && rows.Count == 0) { }
            else if (rows.Count == 0)
            {
                string head = query.Length > 0 ? "No matches" : filter != 0 ? "No " + FilterNames[filter].ToLowerInvariant() + " yet" : app.S.Paused ? "Recording is paused" : "Nothing copied yet";
                string sub = query.Length > 0 ? "Try fewer words" + (filter != 0 ? ", or switch back to All" : "") : filter == 5 ? "Pin anything with Ctrl+P" : "Copy some text, a link, files or a screenshot";
                int ey = lr.Y + Math.Min(S(150), lr.Height / 3);
                TextRenderer.DrawText(g, head, fEmpty, new Rectangle(0, ey, W, S(28)), Theme.Text, C);
                TextRenderer.DrawText(g, sub, fFooter, new Rectangle(0, ey + S(30), W, S(24)), Theme.Sub, C);
            }
            else
            {
                g.SetClip(lr);
                // Single subtle gliding hover pill behind non-selected hovered rows
                if (rowHoverAlpha > 0.01f && rowHoverH > 2f)
                {
                    var hr = new RectangleF(S(10), rowHoverY, W - S(20), rowHoverH);
                    Surface.FillHoverPill(g, hr, S(12), rowHoverAlpha);
                    Surface.FillAccentHover(g, hr, S(12), rowHoverAlpha * 0.35f);
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    int y = lr.Y + tops[i] - scrollY, h = RowH(rows[i]);
                    if (y + h < lr.Y) continue;
                    if (y > lr.Bottom) break;
                    DrawRow(g, i, new Rectangle(S(10), y + S(2), W - S(20), h - S(4)), lr);
                }
                g.ResetClip();
                if (totalH > ListH && sbAlpha > 0.01f)
                {
                    var t = ThumbRect();
                    float tw = S(4) + (S(7) - S(4)) * sbExpand;
                    var baseC = sbDrag || sbHover ? Theme.AccentText : Theme.ScrollThumb;
                    int a = Math.Max(0, Math.Min(255, (int)Math.Round(sbAlpha * (sbDrag || sbHover ? 225 : 175))));
                    Theme.Fill(g, new RectangleF(W - S(4) - tw, t.Y, tw, t.Height), Color.FromArgb(a, baseC), tw / 2f);
                }
            }

            // header and footer are painted last, over the page again, so scrolled rows never show through
            g.ResetClip();
            Theme.Canvas(g, ClientSize, new Rectangle(0, 0, W, ListTop));
            Theme.Canvas(g, ClientSize, new Rectangle(0, Ht - FooterH, W, FooterH));
            // Soft top fade above footer so scrolling rows glide cleanly behind it
            int fadeH = S(14);
            var fadeR = new Rectangle(0, Ht - FooterH - fadeH, W, fadeH);
            if (fadeR.Height > 0 && rows.Count > 0)
            {
                Theme.CanvasFade(g, ClientSize, fadeR);
            }
            // Ultra-subtle footer divider
            using (var p = new Pen(Color.FromArgb(Theme.IsLight ? 20 : 18, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255, Theme.IsLight ? 0 : 255), 1f))
                g.DrawLine(p, Pad, Ht - FooterH, W - Pad, Ht - FooterH);

            Theme.DrawTopLine(g, W, dpi);

            // search bar: generous capsule corners, recessed depth fill, smooth fading accent focus ring
            var sf = SearchField;
            Surface.FillRecessed(g, sf, S(13), s, searchFocusAlpha);
            Icons.Glyph(g, Theme.GSearch, fIconSmall, new Rectangle(sf.X + S(10), sf.Y, S(24), sf.Height), search.Focused ? Theme.Text : Theme.Sub);
            if (search.TextLength > 0)
            {
                var cr = SearchClearRect;
                bool chov = hover == "search:clear";
                if (chov) Surface.FillAccentHover(g, cr, cr.Height / 2f, 1.4f);
                DrawClearGlyph(g, cr, chov ? Theme.Text : Theme.Sub);
                AddHit(cr, "search:clear", () => { search.Clear(); search.Focus(); });
            }

            // rounded ... menu button with subtle hover halo and tactile spring press
            var mb = MenuButton;
            float pressInset = menuPress * S(1.4f);
            var mbDraw = new RectangleF(mb.X + pressInset, mb.Y + pressInset, mb.Width - pressInset * 2f, mb.Height - pressInset * 2f);
            if (hover == "menu" || menuDown)
            {
                Surface.FillAccentHover(g, mbDraw, S(11), menuDown ? 1.6f : 1.15f);
                Surface.DrawSpecularRim(g, mbDraw, S(11), s, Theme.HoverRimTop, Theme.HoverRimBot);
            }
            Icons.Glyph(g, Theme.GMore, fIcon, Rectangle.Round(mbDraw), hover == "menu" || menuDown ? Theme.Text : Theme.Sub);
            AddHit(mb, "menu", () => app.ShowMainMenu(PointToScreen(new Point(MenuButton.Right - S(4), MenuButton.Bottom))));

            // filter buttons: spring-gliding active accent pill + soft translucent hover pills on inactive tabs
            if (chips != null && filter >= 0 && filter < chips.Chips.Length)
            {
                var activeTarget = chips.Chips[filter];
                if (!filterPillInit)
                {
                    filterPillInit = true;
                    filterPillX = activeTarget.X; filterPillY = activeTarget.Y;
                    filterPillW = activeTarget.Width; filterPillH = activeTarget.Height;
                }
                else if (Math.Abs(filterPillX - activeTarget.X) > 0.5f || Math.Abs(filterPillY - activeTarget.Y) > 0.5f || Math.Abs(filterPillW - activeTarget.Width) > 0.5f)
                {
                    Motion.SpringTo(this, "fpx", activeTarget.X, 24f, v => { filterPillX = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fpy", activeTarget.Y, 24f, v => { filterPillY = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fpw", activeTarget.Width, 24f, v => { filterPillW = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                    Motion.SpringTo(this, "fph", activeTarget.Height, 24f, v => { filterPillH = v; if (Visible) Invalidate(new Rectangle(0, 0, W, ListTop)); });
                }

                // Inactive hover pills first
                for (int i = 0; i < FilterNames.Length; i++)
                {
                    string key = "chip:" + i;
                    if (i != filter && hover == key)
                        Surface.FillAccentHover(g, chips.Chips[i], chips.Chips[i].Height / 2f, 1.15f);
                }

                // Gliding active accent pill
                var pillR = new RectangleF(filterPillX, filterPillY, Math.Max(4f, filterPillW), Math.Max(4f, filterPillH));
                Theme.Halo(g, pillR, pillR.Height / 2f, Theme.Accent, S(4), Theme.IsLight ? 40 : 64);
                Surface.FillAccentPill(g, pillR, pillR.Height / 2f, s);

                // Labels & hit rects
                for (int i = 0; i < FilterNames.Length; i++)
                {
                    var cr = chips.Chips[i];
                    string key = "chip:" + i;
                    bool on = i == filter;
                    TextRenderer.DrawText(g, FilterNames[i], on ? fChipSel : fChip, cr, on ? Theme.Ink : hover == key ? Theme.Text : Theme.Sub, C);
                    int idx = i;
                    AddHit(cr, key, () => SetFilter(idx));
                }
            }

            // Keep on top: off = dim icon, subtle hover pill; on = luminous accent pill with dark icon
            var ob = OnTopButton;
            bool top = app.S.KeepOnTop;
            if (top) Surface.FillAccentPill(g, ob, S(9), s, hover == "ontop");
            else if (hover == "ontop") Surface.FillAccentHover(g, ob, S(9), 1.15f);
            float ib = S(16);
            Theme.DrawOnTopIcon(g, new RectangleF(ob.X + (ob.Width - ib) / 2f, ob.Y + (ob.Height - ib) / 2f, ib, ib),
                top ? Theme.Ink : hover == "ontop" ? Theme.Text : Theme.Sub, s);
            AddHit(ob, "ontop", () => app.SetKeepOnTop(!app.S.KeepOnTop));

            // footer
            var fr = new Rectangle(Pad + S(5), Ht - FooterH + S(2), W - Pad * 2 - S(10), FooterH - S(4));
            string left = app.S.Paused ? "Paused · not recording" : loading ? "Searching..." : Filtering ? rows.Count + (more ? "+" : "") + " found" : count.ToString("N0") + (count == 1 ? " item" : " items");
            bool zoomNote = DateTime.UtcNow.Ticks < zoomNoteUntil;
            if (zoomNote) left = "Zoom " + app.S.Zoom + "%" + (app.S.Zoom == Zoom.Normal ? "" : "  ·  Ctrl+0 to reset");
            TextRenderer.DrawText(g, left, fFooter, fr, zoomNote || app.S.Paused ? Theme.AccentText : Theme.Sub, L);
        }

        void DrawClearGlyph(Graphics g, Rectangle r, Color c)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, d = S(4);
            using (var pen = new Pen(c, Math.Max(1.3f, 1.5f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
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

            if (selected)
            {
                Theme.Halo(g, r, S(12), Theme.Accent, S(3), Theme.IsLight ? 16 : 22);   // a faint glow of the accent round the chosen row
                Surface.FillCard(g, r, S(12), s, selected: true);
            }
            if (selected) Theme.Fill(g, new RectangleF(r.X + S(5), r.Y + S(13), S(3.5f), r.Height - S(26)), Theme.Accent, S(1.75f));
            AddHit(Rectangle.Intersect(r, clip), rowKey, () => app.Use(it, false, false, Target), pt => app.ShowRowMenu(it, PointToScreen(pt)), it);

            int x = r.X + S(16);
            if (it.Kind == Kind.Image)
            {
                int lift = hov ? S(1) : 0;
                var tb = new Rectangle(x, r.Y + S(6) - lift, S(126), r.Height - S(12));
                DrawThumb(g, it, tb, hov);
                x = tb.Right + S(17);
            }
            else
            {
                // no box behind the icon, just the crisp vector glyph (~20% larger for clarity)
                var ib = new Rectangle(x, r.Y + (r.Height - S(38)) / 2, S(38), S(38));
                string glyph = it.Kind == Kind.Link ? Theme.GLink : it.Kind == Kind.Files ? Theme.GFolder : Theme.GText;
                Icons.Draw(g, glyph, ib, it.Kind == Kind.Link ? Theme.AccentText : Theme.Sub, RowActionLayout.TypeIconPx(s));
                x = ib.Right + S(14);
            }

            bool masked = IsMasked(it);
            bool canHide = it.Kind == Kind.Text || it.Kind == Kind.Link;

            // right side: actions on hover, pin/hidden cues otherwise
            int right = r.Right - S(10);
            if (hov)
            {
                var acts = new List<Tuple<string, string, Action>>();
                if (it.Kind == Kind.Image)
                {
                    acts.Add(Tuple.Create(Theme.GCopy, "copy", (Action)(() => app.Use(it, false, true, IntPtr.Zero))));
                    acts.Add(Tuple.Create(Theme.GSave, "save", (Action)(() => app.SaveImageAs(it))));
                }
                if (it.Original != null && !masked)
                    acts.Add(Tuple.Create(Theme.GUndo, "orig", (Action)(() => app.CopyOriginal(it))));
                if (canHide)
                    acts.Add(Tuple.Create(masked ? Theme.GEye : (it.IsHidden ? Theme.GEyeOff : Theme.GEyeOff), "eye", (Action)(() => ToggleEye(it))));
                acts.Add(Tuple.Create(it.Pinned ? Theme.GUnpin : Theme.GPin, "pin", (Action)(() => app.TogglePin(it))));
                acts.Add(Tuple.Create(Theme.GDelete, "del", (Action)(() => app.DeleteItem(it))));

                var rects = RowActionLayout.ComputeButtons(right, r.Y, r.Height, acts.Count, s);
                float glyphPx = RowActionLayout.ActionIconPx(s);
                for (int ai = 0; ai < acts.Count; ai++)
                {
                    var a = acts[ai];
                    var br = rects[ai];
                    string key = actPrefix + a.Item2;
                    bool isHov = hover == key;
                    bool isDel = a.Item2 == "del";
                    if (isHov)
                    {
                        if (isDel) Theme.Fill(g, br, Color.FromArgb(Theme.IsLight ? 36 : 42, Theme.Red), S(9));
                        else Surface.FillAccentHover(g, br, S(9), 1.7f);
                    }
                    // Delete hover = Theme.Red; Pinned, Hidden/Revealed Eye, Undo, and hovered actions = Theme.AccentText
                    Color c;
                    if (isDel) c = isHov ? Theme.Red : Theme.Sub;
                    else if (isHov || a.Item2 == "orig" || (a.Item2 == "pin" && it.Pinned) || (a.Item2 == "eye" && it.IsHidden))
                        c = Theme.AccentText;
                    else
                        c = Theme.Sub;
                    Icons.Draw(g, a.Item1, br, c, glyphPx);
                    AddHit(Rectangle.Intersect(br, clip), key, a.Item3, null, it);
                }
                right = rects.Length > 0 ? rects[0].Left - S(6) : right;
            }
            else
            {
                float cuePx = RowActionLayout.ActionIconPx(s) * 0.92f;
                int cueW = S(24);
                if (it.Pinned)
                {
                    Icons.Draw(g, Theme.GPinned, new Rectangle(right - cueW, r.Y, cueW, r.Height), Theme.AccentText, cuePx);
                    right -= cueW + S(4);
                }
                if (it.IsHidden)
                {
                    Icons.Draw(g, masked ? Theme.GEyeOff : Theme.GEye, new Rectangle(right - cueW, r.Y, cueW, r.Height),
                        masked ? Theme.Dim : Theme.AccentText, cuePx);
                    right -= cueW + S(4);
                }
            }

            // title + grey detail line, centred as a block in the row
            int titleH = S(24), metaH = S(20), gap = S(3);
            int ty = r.Y + (r.Height - (titleH + gap + metaH)) / 2;
            int titleX = x;
            string titleText = masked ? "••••••••••••" : Title(it);
            Color titleColor = masked ? Theme.Sub : Theme.Text;

            // Low-bloat quick win: tiny rounded color swatch next to single hex color clips (#RGB / #RRGGBB)
            if (!masked && it.Kind == Kind.Text && RowHelpers.TryParseHexColor(it.Preview, out Color hexColor))
            {
                int sw = S(14);
                var swRect = new RectangleF(titleX, ty + (titleH - sw) / 2f, sw, sw);
                Theme.Fill(g, swRect, hexColor, S(4));
                Color borderCol = Color.FromArgb(Theme.IsLight ? 60 : 75, Theme.IsLight ? Color.Black : Color.White);
                Theme.Stroke(g, swRect, borderCol, S(4), Math.Max(1f, s));
                titleX += sw + S(8);
            }

            MixedText.Draw(g, titleText, Weight.SemiBold, TitlePt, s, new Rectangle(titleX, ty, Math.Max(0, right - titleX), titleH), titleColor);
            var mr = new Rectangle(x, ty + titleH + gap, Math.Max(0, right - x), metaH);
            string meta = Meta(it);
            if (it.IsHidden)
            {
                string tag = masked ? "Hidden" : "Visible";
                int tw = TextRenderer.MeasureText(g, tag, fMeta, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, tag, fMeta, new Rectangle(mr.X, mr.Y, tw + S(2), mr.Height), masked ? Theme.Dim : Theme.AccentText, L);
                mr = new Rectangle(mr.X + tw + S(2), mr.Y, Math.Max(0, mr.Width - tw - S(2)), mr.Height);
                meta = "  ·  " + meta;
            }
            if (it.Original != null && !masked)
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

        void DrawThumb(Graphics g, Item it, Rectangle box, bool hovered)
        {
            float rad = S(9);
            var inner = Rectangle.Inflate(box, -S(3), -S(3));
            // the size the picture should have here: fitted in the box, never bigger than the picture itself
            int ow = it.W > 0 ? it.W : inner.Width, oh = it.H > 0 ? it.H : inner.Height;
            double k = Math.Min(1.0, Math.Min((double)inner.Width / ow, (double)inner.Height / oh));
            var want = new Size(Math.Max(1, (int)Math.Round(ow * k)), Math.Max(1, (int)Math.Round(oh * k)));
            var bmp = thumbs.Get(it.Img, want, it.W, it.H);

            var state = g.Save();
            using (var path = Theme.Round(box, rad))
            {
                g.SetClip(path, CombineMode.Intersect);
                Theme.Fill(g, box, Theme.ThumbBg, rad);
                if (bmp == null)
                {
                    Icons.Glyph(g, Theme.GImage, fIcon, box, Theme.Sub);
                }
                else
                {
                    double kb = Math.Min(1.0, Math.Min((double)want.Width / bmp.Width, (double)want.Height / bmp.Height));
                    int w = Math.Max(1, (int)Math.Round(bmp.Width * kb)), h = Math.Max(1, (int)Math.Round(bmp.Height * kb));
                    var dr = new Rectangle(inner.X + (inner.Width - w) / 2, inner.Y + (inner.Height - h) / 2, w, h);
                    using (var innerClip = Theme.Round(dr, S(5)))
                    {
                        g.SetClip(innerClip, CombineMode.Intersect);
                        Surface.DrawCheckerboard(g, dr, S(6));
                        bool exact = w == bmp.Width && h == bmp.Height;
                        bool gliding = scrollGliding || touchIdle.Enabled;
                        g.InterpolationMode = exact ? InterpolationMode.NearestNeighbor : gliding ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = exact || gliding ? PixelOffsetMode.HighSpeed : PixelOffsetMode.HighQuality;
                        g.DrawImage(bmp, dr, 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
                    }
                }
            }
            g.Restore(state);

            // Gentle rim brighten on hover so the user feels it is previewable
            Color topRim = hovered ? Color.FromArgb(Theme.IsLight ? 95 : 100, Theme.Accent) : Theme.FieldRimTop;
            Color botRim = hovered ? Color.FromArgb(Theme.IsLight ? 45 : 40, Theme.Accent) : Theme.FieldRimBot;
            Surface.DrawSpecularRim(g, box, rad, s, topRim, botRim);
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
            SnapScroll();
            scrollGoal = y;
            if (y == scrollY) return;
            scrollY = y;
            WakeScrollbar();
            preview?.Dismiss();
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
            preview?.Dismiss();
            downItem = null;
            if (e.Button != MouseButtons.Left) return;
            if (HasBar && BarZone.Contains(e.Location))
            {
                var t = ThumbRect();
                sbGrab = t.Contains(e.Location) ? e.Y - t.Y : t.Height / 2;   // track click: centre the thumb there
                sbDrag = true;
                Capture = true;
                WakeScrollbar();
                Motion.SpringTo(this, "sbExpand", 1f, 26f, v => { sbExpand = v; if (Visible) Invalidate(BarZone); });
                BarTo(e.Y);
                return;
            }
            var h = FindHit(e.Location);
            if (h != null && h.Key == "menu")
            {
                menuDown = true;
                Motion.SpringTo(this, "menuPress", 1f, 32f, v => { menuPress = v; if (Visible) Invalidate(MenuButton); });
                return;
            }
            if (h != null && h.Key.StartsWith("row:", StringComparison.Ordinal)) { downItem = h.Row; downPt = e.Location; }
        }

        void UpdateRowHoverPill(Hit h)
        {
            if (h?.Row != null)
            {
                int idx = rows.IndexOf(h.Row);
                if (idx >= 0 && idx != sel)
                {
                    float y = ListRect.Y + tops[idx] - scrollY + S(2);
                    float hh = RowH(rows[idx]) - S(4);
                    if (!rowHoverInit)
                    {
                        rowHoverInit = true;
                        rowHoverY = y; rowHoverH = hh;
                        Motion.Snap(this, "rowHY", y);
                        Motion.Snap(this, "rowHH", hh);
                    }
                    else
                    {
                        Motion.SpringTo(this, "rowHY", y, 26f, v => { rowHoverY = v; if (Visible) Invalidate(ListRect); });
                        Motion.SpringTo(this, "rowHH", hh, 26f, v => { rowHoverH = v; if (Visible) Invalidate(ListRect); });
                    }
                    Motion.To(this, "rowHA", 1f, 110.0, v => { rowHoverAlpha = v; if (Visible) Invalidate(ListRect); });
                    return;
                }
            }
            if (rowHoverAlpha > 0.01f || rowHoverInit)
                Motion.To(this, "rowHA", 0f, 120.0, v => { rowHoverAlpha = v; if (Visible) Invalidate(ListRect); }, () => { rowHoverInit = false; });
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sbDrag) { BarTo(e.Y); return; }
            bool onBar = HasBar && BarZone.Contains(e.Location);
            if (onBar != sbHover)
            {
                sbHover = onBar;
                if (sbHover) WakeScrollbar();
                else sbHideTimer.Start();
                Motion.SpringTo(this, "sbExpand", sbHover ? 1f : 0f, 26f, v => { sbExpand = v; if (Visible) Invalidate(BarZone); });
                Invalidate(BarZone);
            }
            if (onBar)
            {
                if (hover != null) { hover = null; UpdateRowHoverPill(null); preview?.Dismiss(); Invalidate(); }
                Cursor = Cursors.Default;
                return;
            }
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
            bool isImageRowHit = h?.Row != null && h.Row.Kind == Kind.Image && k != null
                && (k.StartsWith("row:", StringComparison.Ordinal) || k.StartsWith("act:", StringComparison.Ordinal));
            if (k != hover)
            {
                hover = k;
                UpdateRowHoverPill(h);
                if (isImageRowHit)
                {
                    int idx = rows.IndexOf(h.Row);
                    if (idx >= 0)
                    {
                        var rowRect = ImagePreviewLayout.RowCardRect(ListRect.Y, tops[idx], scrollY, W, RowH(rows[idx]), s);
                        preview?.HoverImage(h.Row, RectangleToScreen(rowRect), Bounds, dpi);
                    }
                }
                else
                {
                    preview?.Dismiss();
                }
                Invalidate();
                string label = k == "ontop" ? (app.S.KeepOnTop ? "Stop keeping on top" : "Keep on top") : TipFor(k, h?.Row);
                if (label != tip.GetToolTip(this)) tip.SetToolTip(this, label);
            }
            else if (isImageRowHit && preview != null && preview.ActiveItemId != h.Row.Id && preview.PendingItemId != h.Row.Id)
            {
                // Re-arm preview if it was dismissed (e.g. click, Esc, deactivate) while cursor stayed on the same image row
                int idx = rows.IndexOf(h.Row);
                if (idx >= 0)
                {
                    var rowRect = ImagePreviewLayout.RowCardRect(ListRect.Y, tops[idx], scrollY, W, RowH(rows[idx]), s);
                    preview.HoverImage(h.Row, RectangleToScreen(rowRect), Bounds, dpi);
                }
            }
            Cursor = h != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            preview?.Dismiss();
            if (menuDown)
            {
                menuDown = false;
                Motion.SpringTo(this, "menuPress", 0f, 32f, v => { menuPress = v; if (Visible) Invalidate(MenuButton); });
            }
            if (sbHover && !sbDrag)
            {
                sbHover = false;
                sbHideTimer.Start();
                Motion.SpringTo(this, "sbExpand", 0f, 26f, v => { sbExpand = v; if (Visible) Invalidate(BarZone); });
                Invalidate(BarZone);
            }
            if (hover != null) { hover = null; UpdateRowHoverPill(null); Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (menuDown)
            {
                menuDown = false;
                Motion.SpringTo(this, "menuPress", 0f, 32f, v => { menuPress = v; if (Visible) Invalidate(MenuButton); });
            }
            if (sbDrag)
            {
                sbDrag = false;
                Capture = false;
                sbHover = HasBar && BarZone.Contains(e.Location);
                if (!sbHover)
                {
                    sbHideTimer.Start();
                    Motion.SpringTo(this, "sbExpand", 0f, 26f, v => { sbExpand = v; if (Visible) Invalidate(BarZone); });
                }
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
            preview?.Dismiss();
            if ((ModifierKeys & Keys.Control) != 0)
            {
                // Ctrl + wheel zooms; a touchpad pinch/scroll sends small steps, so add them up
                zoomWheel += e.Delta;
                if (Math.Abs(zoomWheel) >= 120) { SetZoom(Zoom.Step(app.S.Zoom, zoomWheel)); zoomWheel = 0; }
                return;
            }
            WakeScrollbar();
            // the real delta: a touchpad sends small steps and scrolls by the pixel
            if (!scrollGliding) scrollGoal = scrollY;
            float goal = Math.Max(0, Math.Min(MaxScroll, scrollGoal - e.Delta * S(64) * 3 / 120f));
            if (Math.Abs(e.Delta) < 120 || !Motion.EffectiveEnabled)
            {
                // touchpad (1:1 finger tracking) or Smooth UI off (instant snap)
                scrollGliding = false;
                scrollGoal = goal;
                Motion.Snap(this, "scrollY", goal);
                int y = (int)Math.Round(goal);
                if (y == scrollY) return;
                scrollY = y;
                if (more && scrollY + ListH > totalH - S(400)) LoadMore();
                hover = null;
                UpdateRowHoverPill(null);
                Invalidate();
                Update();
                touchIdle.Stop(); touchIdle.Start();   // repaint thumbnails at full quality once the fingers stop
                return;
            }
            scrollGoal = goal;
            scrollGliding = true;
            Motion.SpringTo(this, "scrollY", scrollGoal, 22f, v =>
            {
                int y = Math.Max(0, Math.Min(MaxScroll, (int)Math.Round(v)));
                if (y == scrollY) return;
                scrollY = y;
                if (more && scrollY + ListH > totalH - S(400)) LoadMore();
                hover = null;
                UpdateRowHoverPill(null);
                if (Visible) Invalidate();
            }, () =>
            {
                scrollGliding = false;
                if (Visible) Invalidate();   // final crisp thumbnail pass at rest
            }, initial: scrollY);
        }

        string TipFor(string key, Item row)
        {
            if (key == null) return null;
            if (key == "menu") return "Menu";
            if (key == "search:clear") return "Clear search";
            if (key == "ontop") return null;   // set by the caller: depends on the setting
            if (key.StartsWith("chip:", StringComparison.Ordinal)) return "Ctrl+" + (int.Parse(key.Substring(5)) + 1) + "  (Tab cycles)";
            int i = key.LastIndexOf(':');
            if (!key.StartsWith("act:", StringComparison.Ordinal) || i < 0) return null;
            switch (key.Substring(i + 1))
            {
                case "copy": return "Copy again";
                case "save": return "Save image as...";
                case "eye": return row != null && row.IsHidden ? (IsRevealed(row.Id) ? "Hide text" : "Unhide text") : "Hide text";
                case "pin": return row != null && row.Pinned ? "Unpin" : "Pin";
                case "del": return "Delete";
                case "orig": return "Copy the original link (before cleaning)";
            }
            return null;
        }

        void StartDrag(Item it)
        {
            preview?.Dismiss(instant: true);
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

    // Pure saved-window-bounds validation & multi-monitor clamping (unit-tested).
    static class WindowBounds
    {
        // Reject parked Win32 minimized coordinates (-32000, -32000) and degenerate rects.
        public static bool IsValidSaved(Rectangle r) =>
            r.Width >= 100 && r.Height >= 100 && r.X > -10000 && r.Y > -10000 && r.X < 30000 && r.Y < 30000;

        public static bool IsVisibleOnAny(Rectangle r, IEnumerable<Rectangle> workAreas, int insetX = 40, int insetY = 10, int bandH = 30)
        {
            if (!IsValidSaved(r) || workAreas == null) return false;
            var grab = new Rectangle(r.X + insetX, r.Y + insetY, Math.Max(1, r.Width - insetX * 2), Math.Max(1, bandH));
            return workAreas.Any(wa => wa.Width > 0 && wa.Height > 0 && wa.IntersectsWith(grab));
        }

        // Ensures the window rect is reachable on an active monitor; if off-screen or parked at -32000, centers/clamps onto fallbackWorkArea.
        public static Rectangle EnsureVisible(Rectangle r, IEnumerable<Rectangle> workAreas, Rectangle fallbackWorkArea, Size fallbackSize, int insetX = 40, int insetY = 10, int bandH = 30)
        {
            if (IsVisibleOnAny(r, workAreas, insetX, insetY, bandH))
                return r;
            int w = IsValidSaved(r) ? r.Width : Math.Max(100, fallbackSize.Width);
            int h = IsValidSaved(r) ? r.Height : Math.Max(100, fallbackSize.Height);
            if (fallbackWorkArea.Width > 0) w = Math.Min(w, fallbackWorkArea.Width);
            if (fallbackWorkArea.Height > 0) h = Math.Min(h, fallbackWorkArea.Height);
            int x = fallbackWorkArea.X + Math.Max(0, (fallbackWorkArea.Width - w) / 2);
            int y = fallbackWorkArea.Y + Math.Max(0, (fallbackWorkArea.Height - h) / 2);
            return new Rectangle(x, y, w, h);
        }
    }

    // Pure row action button layout & icon sizing math (unit-tested at 100-150% DPI and 80-150% Zoom).
    static class RowActionLayout
    {
        public static float ActionIconPx(float scale) => Math.Max(10f, 16.5f * scale);
        public static float TypeIconPx(float scale) => Math.Max(12f, 21f * scale);
        public static int ButtonSize(float scale) => Math.Max(18, (int)Math.Round(31 * scale));
        public static int ButtonGap(float scale) => Math.Max(2, (int)Math.Round(4 * scale));

        public static Rectangle[] ComputeButtons(int rightEdge, int rowY, int rowH, int count, float scale)
        {
            if (count <= 0) return new Rectangle[0];
            int bw = ButtonSize(scale);
            int gap = ButtonGap(scale);
            int totalW = count * bw + (count - 1) * gap;
            int bx = rightEdge - totalW;
            int by = rowY + (rowH - bw) / 2;
            var res = new Rectangle[count];
            for (int i = 0; i < count; i++)
            {
                res[i] = new Rectangle(bx + i * (bw + gap), by, bw, bw);
            }
            return res;
        }
    }

    // Pure helpers for hex color swatch detection & masked display logic (unit-tested).
    static class RowHelpers
    {
        public static bool TryParseHexColor(string text, out Color color)
        {
            color = Color.Empty;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.Length != 4 && t.Length != 7) return false;
            if (t[0] != '#') return false;
            for (int i = 1; i < t.Length; i++)
            {
                char ch = t[i];
                bool hex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
                if (!hex) return false;
            }
            if (t.Length == 4)
            {
                int r = Convert.ToInt32(new string(t[1], 2), 16);
                int g = Convert.ToInt32(new string(t[2], 2), 16);
                int b = Convert.ToInt32(new string(t[3], 2), 16);
                color = Color.FromArgb(255, r, g, b);
                return true;
            }
            int rv = Convert.ToInt32(t.Substring(1, 2), 16);
            int gv = Convert.ToInt32(t.Substring(3, 2), 16);
            int bv = Convert.ToInt32(t.Substring(5, 2), 16);
            color = Color.FromArgb(255, rv, gv, bv);
            return true;
        }
    }

    // Small LRU of decoded thumbnails, plus sharp copies made from the full image when a box needs more
    // pixels than the saved thumbnail has (high zoom / high DPI). Those are made in the background at
    // exactly the box size, so scrolling only ever copies them 1:1. Nothing is ever scaled up.
    class ThumbCache
    {
        Store store;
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
                    string p = store.ResolveImagePath(img);
                    if (string.IsNullOrEmpty(p) || !File.Exists(p)) return null;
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
                if (!File.Exists(p)) p = store.ResolveImagePath(img);
                if (!string.IsNullOrEmpty(p) && File.Exists(p))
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

        public void SetStore(Store s)
        {
            Trim(0, true);
            store = s;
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
