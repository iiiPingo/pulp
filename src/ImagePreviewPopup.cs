using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pulp
{
    // Pure layout & aspect-fit math for the floating image hover preview popup (unit-tested).
    static class ImagePreviewLayout
    {
        // Fit origW x origH inside maxW x maxH preserving exact aspect ratio, without upscaling tiny images.
        public static Size FitImage(int origW, int origH, int maxW, int maxH)
        {
            if (origW <= 0 || origH <= 0 || maxW <= 0 || maxH <= 0)
                return new Size(Math.Max(1, Math.Min(maxW, 120)), Math.Max(1, Math.Min(maxH, 90)));
            double k = Math.Min(1.0, Math.Min((double)maxW / origW, (double)maxH / origH));
            int w = Math.Max(1, (int)Math.Round(origW * k));
            int h = Math.Max(1, (int)Math.Round(origH * k));
            return new Size(w, h);
        }

        // Smart placement beside Pulp (right or left depending on available monitor WorkingArea space),
        // vertically aligned to the hovered row and clamped cleanly inside workArea (handles negative coords).
        public static Point Place(Rectangle rowScreen, Rectangle ownerScreen, Size popupSize, Rectangle workArea, int gap, out bool placedRight)
        {
            int rightSpace = workArea.Right - (ownerScreen.Right + gap);
            int leftSpace = (ownerScreen.Left - gap) - workArea.Left;

            int x;
            if (rightSpace >= popupSize.Width)
            {
                placedRight = true;
                x = ownerScreen.Right + gap;
            }
            else if (leftSpace >= popupSize.Width)
            {
                placedRight = false;
                x = ownerScreen.Left - gap - popupSize.Width;
            }
            else if (rightSpace >= leftSpace)
            {
                placedRight = true;
                x = ownerScreen.Right + gap;
            }
            else
            {
                placedRight = false;
                x = ownerScreen.Left - gap - popupSize.Width;
            }

            int y = rowScreen.Y + (rowScreen.Height - popupSize.Height) / 2;

            // Clamp cleanly inside workArea
            int maxX = Math.Max(workArea.Left, workArea.Right - popupSize.Width);
            int maxY = Math.Max(workArea.Top, workArea.Bottom - popupSize.Height);
            x = Math.Max(workArea.Left, Math.Min(x, maxX));
            y = Math.Max(workArea.Top, Math.Min(y, maxY));
            return new Point(x, y);
        }

        // Pure row-card rectangle math accounting for scroll offset, DPI, Zoom, and row card padding (unit-tested).
        public static Rectangle RowCardRect(int listTop, int rowTop, int scrollY, int clientW, int rowH, float uiScale)
        {
            int padX = (int)Math.Round(10 * uiScale);
            int padY = (int)Math.Round(2 * uiScale);
            return new Rectangle(padX, listTop + rowTop - scrollY + padY, Math.Max(0, clientW - padX * 2), Math.Max(0, rowH - padY * 2));
        }

        // Pure hover hit-test for row index given client mouse point, list viewport, row tops/heights, scrollY, and scale.
        public static int HitTestRowIndex(Point clientPt, Rectangle listRect, IReadOnlyList<int> rowTops, IReadOnlyList<int> rowHeights, int scrollY, float uiScale)
        {
            if (rowTops == null || rowHeights == null || !listRect.Contains(clientPt)) return -1;
            int n = Math.Min(rowTops.Count, rowHeights.Count);
            for (int i = 0; i < n; i++)
            {
                var card = RowCardRect(listRect.Y, rowTops[i], scrollY, listRect.Width, rowHeights[i], uiScale);
                if (card.Bottom < listRect.Top) continue;
                if (card.Top > listRect.Bottom) break;
                if (Rectangle.Intersect(card, listRect).Contains(clientPt)) return i;
            }
            return -1;
        }
    }

    // 32-bit premultiplied alpha layered floating image hover preview window.
    // Strictly click-through (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED),
    // never steals focus, never shows in Alt+Tab, zero GDI leaks, 0% CPU when hidden.
    sealed class ImagePreviewPopup : Form
    {
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_TOPMOST = 0x00000008;
        const int SW_SHOWNOACTIVATE = 4;
        const int ULW_ALPHA = 2;
        const byte AC_SRC_OVER = 0;
        const byte AC_SRC_ALPHA = 1;

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        Store store;
        readonly System.Windows.Forms.Timer dwellTimer = new System.Windows.Forms.Timer { Interval = 260 };
        readonly PreviewCache cache = new PreviewCache(4);

        CancellationTokenSource loadCts;
        Item pendingItem, activeItem;
        Rectangle pendingRowRect, pendingOwnerRect;
        float pendingScale = 1f, scale = 1f;
        Bitmap currentBmp, prevBmp;
        float showAlpha, crossFade = 1f, animScale = 1f, glideOffsetX;
        float curX, curY, curW, curH;
        bool isShowing, isFadingOut, placedRight = true;
        int shadowPad;

        public long ActiveItemId => (isShowing && !isFadingOut && activeItem != null) ? activeItem.Id : 0;
        public long PendingItemId => pendingItem != null ? pendingItem.Id : 0;

        public ImagePreviewPopup(Store s)
        {
            store = s;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            dwellTimer.Tick += (o, e) =>
            {
                dwellTimer.Stop();
                try
                {
                    if (pendingItem != null) ShowForItem(pendingItem, pendingRowRect, pendingOwnerRect, pendingScale, immediateSwitch: false);
                }
                catch (Exception ex) { Log.Crash(ex); }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation => true;

        int S(float v) => (int)Math.Round(v * scale);

        public void SetStore(Store s)
        {
            Dismiss(instant: true);
            cache.Clear();
            currentBmp = null;
            prevBmp = null;
            store = s;
        }

        public void HoverImage(Item it, Rectangle rowScreen, Rectangle ownerScreen, float uiScale)
        {
            if (it == null || it.Kind != Kind.Image || string.IsNullOrEmpty(it.Img))
            {
                Dismiss();
                return;
            }
            if (isShowing && !isFadingOut && activeItem != null && activeItem.Id == it.Id)
            {
                // Already showing this item; keep position updated if window moved
                pendingItem = it;
                pendingRowRect = rowScreen;
                pendingOwnerRect = ownerScreen;
                pendingScale = uiScale;
                return;
            }

            pendingItem = it;
            pendingRowRect = rowScreen;
            pendingOwnerRect = ownerScreen;
            pendingScale = uiScale;

            if (isShowing && !isFadingOut)
            {
                // Already visible: immediately switch with cross-fade + spring glide, zero dwell delay
                dwellTimer.Stop();
                ShowForItem(it, rowScreen, ownerScreen, uiScale, immediateSwitch: true);
            }
            else
            {
                // Not visible yet: wait 260ms of steady hover
                dwellTimer.Stop();
                dwellTimer.Start();
            }
        }

        public void Dismiss(bool instant = false)
        {
            dwellTimer.Stop();
            pendingItem = null;
            CancelLoad();

            if (!isShowing) return;
            if (instant || !Motion.EffectiveEnabled)
            {
                FinishHide();
                return;
            }
            if (isFadingOut) return;
            isFadingOut = true;
            Motion.To(this, "alpha", 0f, 120.0, v => { showAlpha = v; RenderLayered(); }, FinishHide);
        }

        void FinishHide()
        {
            Motion.CancelOwner(this);
            isShowing = false;
            isFadingOut = false;
            activeItem = null;
            currentBmp = null;
            prevBmp = null;
            showAlpha = 0f;
            try
            {
                if (IsHandleCreated) ShowWindow(Handle, Native.SW_HIDE);
                if (Visible) Hide();
            }
            catch { }
        }

        void CancelLoad()
        {
            if (loadCts != null)
            {
                try { loadCts.Cancel(); loadCts.Dispose(); } catch { }
                loadCts = null;
            }
        }

        void ShowForItem(Item it, Rectangle rowScreen, Rectangle ownerScreen, float uiScale, bool immediateSwitch)
        {
            scale = Math.Max(0.75f, uiScale);
            shadowPad = S(22);

            int maxImgW = S(420), maxImgH = S(340);
            var imgSz = ImagePreviewLayout.FitImage(it.W, it.H, maxImgW, maxImgH);
            int pad = S(10);
            int metaH = S(32);
            int cardW = Math.Max(S(200), imgSz.Width + pad * 2);
            int cardH = Math.Max(S(110), imgSz.Height + pad * 2 + metaH);
            int winW = cardW + shadowPad * 2;
            int winH = cardH + shadowPad * 2;

            var wa = Screen.FromRectangle(ownerScreen).WorkingArea;
            var cardPt = ImagePreviewLayout.Place(rowScreen, ownerScreen, new Size(cardW, cardH), wa, S(12), out placedRight);
            int targetX = cardPt.X - shadowPad;
            int targetY = cardPt.Y - shadowPad;

            prevBmp = immediateSwitch ? currentBmp : null;
            activeItem = it;
            isFadingOut = false;

            string cacheKey = it.Img + "@" + imgSz.Width + "x" + imgSz.Height;
            var cached = cache.Get(cacheKey);
            if (cached != null)
            {
                currentBmp = cached;
                crossFade = immediateSwitch && prevBmp != null && Motion.EffectiveEnabled ? 0f : 1f;
            }
            else
            {
                currentBmp = null;
                crossFade = 1f;
                StartAsyncLoad(it, imgSz, cacheKey);
            }

            bool currentlyVisible = isShowing && IsHandleCreated && Native.IsWindowVisible(Handle);
            if (!currentlyVisible)
            {
                // Cancel any lingering fade-out animation (and its FinishHide completion) before starting a fresh reveal
                Motion.CancelOwner(this);
                isShowing = true;
                curX = targetX; curY = targetY; curW = winW; curH = winH;
                Motion.Snap(this, "x", curX);
                Motion.Snap(this, "y", curY);
                Motion.Snap(this, "w", curW);
                Motion.Snap(this, "h", curH);

                if (Motion.EffectiveEnabled)
                {
                    showAlpha = 0.01f;
                    animScale = 0.94f;
                    glideOffsetX = placedRight ? -S(8) : S(8);
                    Motion.Snap(this, "alpha", showAlpha);
                    Motion.Snap(this, "scale", 0.94f);
                    Motion.Snap(this, "glide", glideOffsetX);
                    Motion.To(this, "alpha", 1f, 180.0, v => { showAlpha = v; RenderLayered(); });
                    Motion.To(this, "scale", 1f, 180.0, v => { animScale = v; RenderLayered(); });
                    Motion.To(this, "glide", 0f, 180.0, v => { glideOffsetX = v; RenderLayered(); });
                }
                else
                {
                    showAlpha = 1f;
                    animScale = 1f;
                    glideOffsetX = 0f;
                }

                if (!IsHandleCreated) CreateHandle();
                RenderLayered();
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
                // Ensure popup sits above MainForm even when Keep on top is ON, without stealing focus
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            }
            else
            {
                // Already visible: spring-glide position & size, cross-fade image, keep above Keep-on-top owner
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                Motion.To(this, "alpha", 1f, 120.0, v => { showAlpha = v; RenderLayered(); });
                Motion.To(this, "scale", 1f, 120.0, v => { animScale = v; RenderLayered(); });
                Motion.To(this, "glide", 0f, 120.0, v => { glideOffsetX = v; RenderLayered(); });
                Motion.SpringTo(this, "x", targetX, 24f, v => { curX = v; RenderLayered(); });
                Motion.SpringTo(this, "y", targetY, 24f, v => { curY = v; RenderLayered(); });
                Motion.SpringTo(this, "w", winW, 24f, v => { curW = v; RenderLayered(); });
                Motion.SpringTo(this, "h", winH, 24f, v => { curH = v; RenderLayered(); });
                if (cached != null && prevBmp != null && Motion.EffectiveEnabled)
                {
                    Motion.Snap(this, "xfade", 0f);
                    Motion.To(this, "xfade", 1f, 140.0, v => { crossFade = v; RenderLayered(); }, () => { prevBmp = null; });
                }
                RenderLayered();
            }
        }

        void StartAsyncLoad(Item it, Size imgSz, string cacheKey)
        {
            CancelLoad();
            var st = store;
            if (st == null || it == null || string.IsNullOrEmpty(it.Img)) return;
            var cts = new CancellationTokenSource();
            loadCts = cts;
            var token = cts.Token;
            string imgName = it.Img;
            long itemId = it.Id;
            var ui = TaskScheduler.FromCurrentSynchronizationContext();

            Task.Run(() =>
            {
                if (token.IsCancellationRequested) return null;
                string path = st.ResolveImagePath(imgName);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                using (var full = ImageTools.Load(path))
                {
                    if (token.IsCancellationRequested) return null;
                    if (full.Width <= imgSz.Width && full.Height <= imgSz.Height)
                        return new Bitmap(full);
                    return ImageTools.Thumb(full, imgSz.Width, imgSz.Height);
                }
            }, token).ContinueWith(t =>
            {
                if (t.IsCanceled || t.IsFaulted) { t.Exception?.Handle(_ => true); return; }
                var bmp = t.Result;
                if (bmp == null) return;
                if (IsDisposed || token.IsCancellationRequested || !isShowing || activeItem == null || activeItem.Id != itemId)
                {
                    bmp.Dispose();
                    return;
                }
                cache.Add(cacheKey, bmp);
                currentBmp = bmp;
                if (Motion.EffectiveEnabled)
                {
                    crossFade = 0f;
                    Motion.Snap(this, "xfade", 0f);
                    Motion.To(this, "xfade", 1f, 140.0, v => { crossFade = v; RenderLayered(); }, () => { prevBmp = null; });
                }
                else
                {
                    crossFade = 1f;
                    prevBmp = null;
                    RenderLayered();
                }
            }, ui);
        }

        void RenderLayered()
        {
            if (IsDisposed || !IsHandleCreated || !isShowing) return;
            int w = Math.Max(4, (int)Math.Round(curW));
            int h = Math.Max(4, (int)Math.Round(curH));
            byte masterAlpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(showAlpha * 255f)));

            using (var canvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(canvas))
                {
                    Theme.Crisp(g);
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    float cx = w / 2f, cy = h / 2f;
                    if (Math.Abs(animScale - 1f) > 0.001f)
                    {
                        g.TranslateTransform(cx, cy);
                        g.ScaleTransform(animScale, animScale);
                        g.TranslateTransform(-cx, -cy);
                    }

                    var card = new RectangleF(shadowPad, shadowPad, Math.Max(10, w - shadowPad * 2), Math.Max(10, h - shadowPad * 2));
                    float rad = S(13);

                    // Soft multi-pass feathered drop shadow
                    Surface.DrawFeatheredShadow(g, card, rad, 7, S(14), S(6), Theme.IsLight ? 42 : 95);

                    // Smoked-glass rounded popup surface + directional 1px specular rim
                    Surface.FillPopup(g, card, rad, scale);

                    int pad = S(10);
                    int metaH = S(32);
                    var imgArea = new Rectangle(
                        (int)Math.Round(card.X) + pad,
                        (int)Math.Round(card.Y) + pad,
                        Math.Max(10, (int)Math.Round(card.Width) - pad * 2),
                        Math.Max(10, (int)Math.Round(card.Height) - pad * 2 - metaH));

                    // Rounded image surface with subtle checkerboard for transparent PNGs
                    float imgRad = S(8);
                    var state = g.Save();
                    using (var clipPath = Theme.Round(imgArea, imgRad))
                    {
                        g.SetClip(clipPath, CombineMode.Intersect);
                        Surface.DrawCheckerboard(g, imgArea, S(8));
                        if (prevBmp != null && crossFade < 0.99f)
                            DrawFittedImage(g, prevBmp, imgArea, 1f - crossFade);
                        if (currentBmp != null)
                            DrawFittedImage(g, currentBmp, imgArea, crossFade);
                    }
                    g.Restore(state);
                    Surface.DrawSpecularRim(g, imgArea, imgRad, scale, Theme.HoverRimTop, Theme.HoverRimBot);

                    // Bottom metadata bar: dimensions · source app · file size
                    if (activeItem != null)
                    {
                        var metaRect = new Rectangle(
                            (int)Math.Round(card.X) + pad,
                            imgArea.Bottom + S(6),
                            Math.Max(10, (int)Math.Round(card.Width) - pad * 2),
                            metaH - S(4));

                        var parts = new List<string>();
                        if (activeItem.W > 0 && activeItem.H > 0) parts.Add(activeItem.W + " × " + activeItem.H);
                        if (!string.IsNullOrEmpty(activeItem.App)) parts.Add(activeItem.App);
                        if (activeItem.Bytes > 0) parts.Add(PulpPanel.FmtSize(activeItem.Bytes));
                        string metaText = string.Join("  ·  ", parts);

                        var metaFont = Theme.Ui(Weight.Medium, 9.5f, scale);
                        using (var br = new SolidBrush(Theme.Sub))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        {
                            g.DrawString(metaText, metaFont, br, metaRect, sf);
                        }
                    }
                }

                PushLayeredBitmap(canvas, (int)Math.Round(curX + glideOffsetX), (int)Math.Round(curY), masterAlpha);
            }
        }

        static void DrawFittedImage(Graphics g, Bitmap bmp, Rectangle area, float alpha)
        {
            if (bmp == null || alpha <= 0.01f) return;
            double k = Math.Min(1.0, Math.Min((double)area.Width / bmp.Width, (double)area.Height / bmp.Height));
            int dw = Math.Max(1, (int)Math.Round(bmp.Width * k));
            int dh = Math.Max(1, (int)Math.Round(bmp.Height * k));
            var dr = new Rectangle(area.X + (area.Width - dw) / 2, area.Y + (area.Height - dh) / 2, dw, dh);

            if (alpha >= 0.99f)
            {
                g.DrawImage(bmp, dr, 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
            }
            else
            {
                using (var ia = new ImageAttributes())
                {
                    var cm = new ColorMatrix { Matrix33 = Math.Max(0f, Math.Min(1f, alpha)) };
                    ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                    g.DrawImage(bmp, dr, 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
                }
            }
        }

        void PushLayeredBitmap(Bitmap bmp, int x, int y, byte alpha)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = IntPtr.Zero;
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                memDc = CreateCompatibleDC(screenDc);
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);
                var size = new SIZE { CX = bmp.Width, CY = bmp.Height };
                var srcPt = new POINT { X = 0, Y = 0 };
                var dstPt = new POINT { X = x, Y = y };
                var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = AC_SRC_ALPHA };
                UpdateLayeredWindow(Handle, screenDc, ref dstPt, ref size, memDc, ref srcPt, 0, ref blend, ULW_ALPHA);
            }
            catch { }
            finally
            {
                if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                dwellTimer.Stop();
                dwellTimer.Dispose();
                CancelLoad();
                Motion.CancelOwner(this);
                cache.Clear();
            }
            base.Dispose(disposing);
        }

        sealed class PreviewCache
        {
            readonly int cap;
            readonly Dictionary<string, LinkedListNode<Tuple<string, Bitmap>>> map = new Dictionary<string, LinkedListNode<Tuple<string, Bitmap>>>();
            readonly LinkedList<Tuple<string, Bitmap>> list = new LinkedList<Tuple<string, Bitmap>>();

            public PreviewCache(int capacity) { cap = capacity; }

            public Bitmap Get(string k)
            {
                if (!map.TryGetValue(k, out var node)) return null;
                list.Remove(node);
                list.AddFirst(node);
                return node.Value.Item2;
            }

            public void Add(string k, Bitmap b)
            {
                if (map.TryGetValue(k, out var old)) { list.Remove(old); old.Value.Item2.Dispose(); }
                map[k] = list.AddFirst(Tuple.Create(k, b));
                while (list.Count > cap)
                {
                    var last = list.Last;
                    list.RemoveLast();
                    map.Remove(last.Value.Item1);
                    last.Value.Item2.Dispose();
                }
            }

            public void Clear()
            {
                foreach (var item in list) item.Item2.Dispose();
                list.Clear();
                map.Clear();
            }
        }
    }
}
