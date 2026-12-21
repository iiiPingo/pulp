using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pulp
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            using (var mutex = new Mutex(true, "Pulp.SingleInstance.v1", out bool created))
            {
                bool exit = args.Contains("--exit");
                if (!created)
                {
                    if ((exit ? Native.WM_EXITPULP : Native.WM_SHOWPULP) != 0)
                        Native.PostMessage((IntPtr)0xffff, exit ? Native.WM_EXITPULP : Native.WM_SHOWPULP, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                if (exit) return;   // asked to close, but Pulp wasn't running
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                FocusRing.Install();   // switches and buttons show a focus ring only while the keyboard is in use
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (o, e) => Log.Crash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (o, e) => Log.Crash(e.ExceptionObject as Exception);
                TaskScheduler.UnobservedTaskException += (o, e) => { Log.Crash(e.Exception); e.SetObserved(); };
                // background work posts results back to the UI thread through this context,
                // so it must exist before anything is created
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                App app;
                try
                {
                    if (!DataStartup.Prepare()) return;   // the user chose Quit at a question about the data folder
                    app = new App(args.Contains("--tray"));
                }
                catch (Exception ex)
                {
                    Log.Crash(ex);
                    MessageBox.Show("Pulp couldn't start:\n\n" + ex.Message + "\n\nDetails are in " + Log.Path, "Pulp", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Application.Run(app);
                GC.KeepAlive(mutex);
            }
        }
    }

    // before anything is opened: find the data folder, and move a 1.6 layout into it
    static class DataStartup
    {
        // the user's folder is missing and they chose the default one for this run
        public static bool UsingFallback;

        public static bool Prepare()
        {
            var plan = DataDir.PlanStartup();
            string root = plan.Root;
            if (plan.OtherRoot != null)
            {
                int pick = ChoiceDialog.Ask(null, "Pulp's data folder setting was changed", root,
                    "Pulp was using the folder above, but its settings now point to:\n" + plan.OtherRoot + "\n\nThis can happen after restoring a backup. Nothing is deleted either way.",
                    "Keep using my current folder", "Switch to the other folder", "Quit");
                if (pick != 0 && pick != 1) return false;
                if (pick == 1) root = plan.OtherRoot;
            }

            // a chosen folder that isn't there (unplugged drive, renamed folder) is never silently replaced by an empty one
            string need = plan.LegacyDir ?? root;
            while (!DataDir.PathsEqual(root, DataDir.DefaultRoot) && !Directory.Exists(need))
            {
                int pick = ChoiceDialog.Ask(null, "Pulp can't find your data folder", need,
                    "Is the drive plugged in? If you use the default folder for now, Pulp still remembers yours and looks for it next time.",
                    "Try again", "Use the default folder for now", "Quit");
                if (pick == 1) { UsingFallback = true; DataDir.Active = DataDir.DefaultRoot; DataDir.EnsureLayout(DataDir.Active); return true; }
                if (pick != 0) return false;
            }

            if (plan.LegacyDir != null)
            {
                DataDir.MigrateLegacy(plan.LegacyDir, root);
                DataDir.MigrateLegacyConfig(DataDir.AppDir, root);
            }
            DataDir.Active = root;
            DataDir.EnsureLayout(root);
            DataDir.SavePointer(root);
            return true;
        }
    }

    static class Log
    {
        public static string Path => DataDir.CrashPath(DataDir.Active);
        static readonly object gate = new object();
        public static void Crash(Exception ex)
        {
            if (ex == null) return;
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                    var fi = new FileInfo(Path);
                    if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(Path); // never let it grow forever
                    File.AppendAllText(Path, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + ex + "\r\n\r\n");
                }
            }
            catch { }
        }
    }

    // one background thread for captures: images are decoded/compressed here, never on the UI thread
    class Worker : IDisposable
    {
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        public Worker()
        {
            new Thread(Run) { IsBackground = true, Name = "PulpWorker", Priority = ThreadPriority.BelowNormal }.Start();
        }
        void Run()
        {
            foreach (var a in q.GetConsumingEnumerable())
                try { a(); } catch (Exception ex) { Log.Crash(ex); }
        }
        public void Post(Action a) { try { q.Add(a); } catch { } }
        public void Flush()
        {
            using (var done = new ManualResetEventSlim(false))
            {
                try { q.Add(() => done.Set()); done.Wait(5000); }
                catch { }
            }
        }
        public void Dispose() { try { q.CompleteAdding(); } catch { } }
    }

    class MsgWindow : NativeWindow, IDisposable
    {
        readonly App app;
        public bool HotkeyOk;
        public MsgWindow(App a)
        {
            app = a;
            CreateHandle(new CreateParams { Caption = "PulpMsgWindow" });
            Native.AddClipboardFormatListener(Handle);
        }
        public bool SetHotkey(Hotkey h)
        {
            Native.UnregisterHotKey(Handle, 1);
            HotkeyOk = Native.RegisterHotKey(Handle, 1, h.Modifiers | 0x4000 /* MOD_NOREPEAT */, (int)h.Key);
            return HotkeyOk;
        }
        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg == 0x031D) app.OnClipboardUpdate();
                else if (m.Msg == 0x0312) app.OnHotkey();
                else if (Native.WM_SHOWPULP != 0 && m.Msg == Native.WM_SHOWPULP) app.OpenFromTray();
                else if (Native.WM_EXITPULP != 0 && m.Msg == Native.WM_EXITPULP) app.ExitSoon();
                else if (Native.WM_MBTHEME != 0 && m.Msg == Native.WM_MBTHEME) app.TakeOutsideTheme();
                else if (m.Msg == 0x0016 /* WM_ENDSESSION */ && m.WParam != IntPtr.Zero) app.OnSessionEnd();
            }
            catch (Exception ex) { Log.Crash(ex); }
            base.WndProc(ref m);
        }
        public void Dispose()
        {
            Native.RemoveClipboardFormatListener(Handle);
            Native.UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }
    }

    class App : ApplicationContext
    {
        public readonly Settings S;
        public Store Store { get; private set; }
        public readonly Icon AppIcon;
        public readonly PulpPanel Panel;
        public LinkCleaner Cleaner { get; private set; }
        SettingsForm settingsForm;

        readonly NotifyIcon tray;
        readonly PulpContextMenu menu;
        readonly MsgWindow msg;
        readonly Worker worker = new Worker();
        readonly SynchronizationContext ui;
        readonly System.Windows.Forms.Timer captureTimer;
        uint ignoreSeq, lastSeq;
        int captureAttempt, adds;
        Action balloonAction;
        WinEventHook fgHook;
        int modal;   // >0 while a dialog we opened from the panel is up
        bool menuFromPanel;

        static Font MenuFont(float scale) => Theme.Lexend(Weight.Medium, Theme.MenuPt, scale);

        public App(bool startHidden)
        {
            ui = SynchronizationContext.Current;
            S = Settings.Load();
            Motion.SmoothUiEnabled = S.SmoothUi;
            Theme.SetMode(S.Theme);
            if (Theme.TryHex(S.Accent, out var savedAccent)) Theme.SetAccent(savedAccent);
            Store = OpenStore();
            Cleaner = LinkCleaner.LoadDefault();
            if (DataStartup.UsingFallback) S.FirstRun = false;   // not a new install: don't touch Start with Windows
            if (S.FirstRun) { Settings.StartWithWindows = true; S.Save(); }

            try { AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { AppIcon = SystemIcons.Application; }

            Panel = new PulpPanel(this);
            menu = new PulpContextMenu { Font = MenuFont(Dpi.Primary), ShowImageMargin = true };
            menu.Opening += (o, e) =>
            {
                // opened from the tray or from the window: text sized for the monitor it opens on
                if (!menuFromPanel) menu.Font = MenuFont(Dpi.ForPoint(Cursor.Position));
                menuFromPanel = false;
                BuildMenu();
                e.Cancel = false;
            };
            menu.Closed += (o, e) => ReleasePanel();

            tray = new NotifyIcon { Text = "Pulp", Visible = true, ContextMenuStrip = menu, Icon = TrayArt.Render(S.Paused) };
            tray.MouseClick += (o, e) => { try { if (e.Button == MouseButtons.Left) TogglePanelFromTray(); } catch (Exception ex) { Log.Crash(ex); } };
            tray.BalloonTipClicked += (o, e) => { try { var a = balloonAction; balloonAction = null; a?.Invoke(); } catch (Exception ex) { Log.Crash(ex); } };
            tray.BalloonTipClosed += (o, e) => balloonAction = null;
            UpdateTray();

            captureTimer = new System.Windows.Forms.Timer { Interval = 60 };
            captureTimer.Tick += (o, e) => { try { CaptureTick(); } catch (Exception ex) { Log.Crash(ex); } };

            msg = new MsgWindow(this);
            lastSeq = Native.GetClipboardSequenceNumber();   // don't re-record what was already there at startup
            if (!msg.SetHotkey(S.Hotkey))
                Balloon("Pulp", S.Hotkey + " is already used by another app. Click here to pick a different shortcut.", ToolTipIcon.Warning, () => OpenSettings("General"));
            else if (S.FirstRun)
                Balloon("Pulp is keeping your clipboard", "Press " + S.Hotkey + " to open your history.", ToolTipIcon.None, OpenFromTray);

            worker.Post(Housekeeping);
            CleanTemp();
            // remember the last window outside Pulp: that's where Enter pastes
            Panel.Target = Native.GetForegroundWindow();
            fgHook = WinEventHook.Foreground(hwnd =>
            {
                if (!ValidTarget(hwnd)) return;
                Panel.Target = hwnd;
                Panel.TargetChanged();
            });
            if (!startHidden) Panel.ShowWindow();
            if (startupNote != null) { Balloon("Pulp", startupNote, ToolTipIcon.None, OpenDataFolder); startupNote = null; }
        }

        Store OpenStore(bool setAsideDamaged = true, bool verify = false)
        {
            string dir = DataDir.Active;
            try { return Opened(new Store(dir, verify)); }
            catch (DllNotFoundException) { throw new Exception("Windows' built-in SQLite (winsqlite3.dll) is missing. Pulp needs Windows 10 or 11."); }
            catch (Exception ex) when (setAsideDamaged && Store.IsDamaged(ex))
            {
                // a damaged database shouldn't stop the app: set it aside, start a fresh one and copy back every clip that can still be read.
                // Any other problem (file in use, no access) stops here instead of showing an empty history.
                Log.Crash(ex);
                string db = DataDir.DbPath(dir);
                if (!File.Exists(db)) throw;
                string broken = Path.Combine(DataDir.HistoryDir(dir), "history.broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db");
                foreach (var ext in new[] { "", "-wal", "-shm" })
                    if (File.Exists(db + ext)) File.Move(db + ext, broken + ext);
                var fresh = new Store(dir);
                long kept = fresh.Salvage(broken);
                startupNote = kept > 0
                    ? "Pulp repaired a damaged history and kept " + kept.ToString("N0") + " items."
                    : "Pulp's history file was damaged and has been set aside. A new one was started.";
                return Opened(fresh);
            }
        }

        // a history that was repaired while opening says so once
        Store Opened(Store st)
        {
            if (st.Repaired) startupNote = "Pulp repaired its history file. Nothing was lost.";
            return st;
        }

        string startupNote;

        void Housekeeping()
        {
            Store.CleanOrphans();
            Store.Maintain(S.MaxItems, S.KeepFormatting);
            Store.EnforceImageCap((long)S.ImageCapMB * 1024 * 1024);
        }

        void Ui(Action a) => ui.Post(_ => { try { a(); } catch (Exception ex) { Log.Crash(ex); } }, null);

        // ------------------------------------------------------------ tray
        void UpdateTray()
        {
            Icon next = null;
            try { next = TrayArt.Render(S.Paused); }
            catch (Exception ex) { Log.Crash(ex); }
            if (next != null)
            {
                var old = tray.Icon;
                tray.Icon = next;
                if (old != null && !ReferenceEquals(old, next)) try { old.Dispose(); } catch { }
            }
            tray.Text = S.Paused ? "Pulp · paused" : "Pulp · " + S.Hotkey;
        }

        void Balloon(string title, string text, ToolTipIcon icon, Action click)
        {
            balloonAction = click;
            tray.ShowBalloonTip(5000, title, text, icon);
        }

        void TogglePanelFromTray()
        {
            // clicking the tray takes focus first, so "was it just active?" decides between hide and show
            bool iconic = Panel.IsHandleCreated && Native.IsIconic(Panel.Handle);
            if (Panel.Visible && Panel.WindowState != FormWindowState.Minimized && !iconic && Panel.RecentlyActive) { Panel.HidePanel(true); return; }
            Panel.ShowWindow();
        }

        public void OpenFromTray()
        {
            Panel.ShowWindow();
        }

        public void OnHotkey()
        {
            if (Panel.Visible && Form.ActiveForm == Panel) { Panel.HidePanel(true); return; }
            // kept on top and showing (after a paste it isn't the active window): the hotkey still hides it
            if (S.KeepOnTop && Panel.Visible && Panel.WindowState != FormWindowState.Minimized) { Panel.HidePanel(); return; }
            IntPtr fg = Native.GetForegroundWindow();
            if (ValidTarget(fg)) Panel.Target = fg;
            Panel.ShowWindow();
        }

        // ------------------------------------------------------------ capture
        public void OnClipboardUpdate()
        {
            if (S.Paused) return;
            uint seq = Native.GetClipboardSequenceNumber();
            if (seq == ignoreSeq || seq == lastSeq) return;
            // apps often write several formats in a row: wait a beat, then read once
            captureAttempt = 0;
            captureTimer.Stop();
            captureTimer.Interval = 60;
            captureTimer.Start();
        }

        void CaptureTick()
        {
            captureTimer.Stop();
            uint seq = Native.GetClipboardSequenceNumber();
            if (S.Paused || seq == ignoreSeq || seq == lastSeq) return;
            ReadResult r;
            Snapshot snap;
            try { r = Clip.Read(msg.Handle, out snap); }
            catch (Exception ex) { Log.Crash(ex); lastSeq = seq; return; }
            if (r == ReadResult.Busy)
            {
                // someone else has the clipboard open; back off and try again (about 3 s in total)
                if (++captureAttempt < 14) { captureTimer.Interval = Math.Min(400, 30 + captureAttempt * 30); captureTimer.Start(); }
                return;
            }
            lastSeq = seq;
            if (r != ReadResult.Ok || snap == null) return;
            if (S.IsIgnored(snap.Exe)) return;
            if (S.CleanLinks && snap.Text != null && Links.IsSingleUrl(snap.Text)) CleanOnClipboard(snap);
            worker.Post(() => Ingest(snap));
        }

        // a single copied link: swap in the cleaned version right away (only if nobody changed the clipboard meanwhile)
        void CleanOnClipboard(Snapshot snap)
        {
            string cleaned;
            try { cleaned = Cleaner.Clean(snap.Text); }
            catch (Exception ex) { Log.Crash(ex); return; }
            if (cleaned == null) return;
            uint seq = Clip.Write(msg.Handle, new Clip.Payload { Text = cleaned }, snap.Seq);
            if (seq == 0) return;
            ignoreSeq = seq;
            lastSeq = seq;
            snap.Original = snap.Text.Trim();
            snap.Text = cleaned;
            snap.Html = snap.Rtf = null;
        }

        void Ingest(Snapshot s)
        {
            if (s.Files != null)
                Store.AddFiles(s.Files, s.AppName);
            else if (s.Text != null)
            {
                bool link = Links.IsSingleUrl(s.Text);
                Store.AddText(link ? s.Text.Trim() : s.Text, link ? Kind.Link : Kind.Text, s.Html, s.Rtf, s.AppName, s.Original);
            }
            else if (s.Png != null || s.Dib != null)
            {
                if (!S.SaveImages) return;
                try { IngestImage(s); }
                catch (Exception ex)
                {
                    // never silent: the log has the reason, and a notice says an image was lost
                    Log.Crash(ex);
                    Ui(() => ImageNotSaved("Pulp couldn't keep a copied image: " + ex.Message));
                    return;
                }
            }
            else return;
            if (++adds % 25 == 0) Store.Maintain(S.MaxItems, S.KeepFormatting);
            Ui(Panel.StoreChanged);
        }

        void IngestImage(Snapshot s)
        {
            Pixels px = null;
            try { if (s.Png != null) px = ImageTools.FromBytes(s.Png); } catch (Exception ex) { Log.Crash(ex); }
            try { if (px == null && s.Dib != null) px = ImageTools.FromDib(s.Dib); } catch (Exception ex) { Log.Crash(ex); }
            s.Png = s.Dib = null;
            if (px == null)
            {
                Log.Crash(new InvalidDataException("A copied image couldn't be read (unsupported, or over " + ImageTools.MaxMegapixels + " megapixels)."));
                Ui(() => ImageNotSaved("Pulp couldn't read the copied image."));
                return;
            }
            DataDir.EnsureLayout(Store.Dir);   // the picture folders must exist right now, whatever happened to them since startup
            int w = px.W, h = px.H;
            string hash = ImageTools.Hash(px);
            long existing = Store.FindHash("i:" + hash);
            if (existing != 0 && File.Exists(Store.ImagePath(hash + ".png")))
            {
                Store.Touch(existing);   // same picture again: just move it to the top
            }
            else
            {
                if (existing != 0) Store.Delete(existing);
                string name = hash + ".png";
                long bytes;
                using (var bmp = ImageTools.ToBitmap(px))
                {
                    px = null;
                    bytes = ImageTools.SavePng(bmp, Store.ImagePath(name));
                    using (var th = ImageTools.Thumb(bmp, 256, 160)) bytes += ImageTools.SavePng(th, Store.ThumbPath(name));
                }
                Store.AddImage(hash, name, w, h, bytes, s.AppName);
                Store.EnforceImageCap((long)S.ImageCapMB * 1024 * 1024);
            }
            if ((long)w * h > 2000000)
            {
                // give big screenshot buffers back to Windows right away
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            }
        }

        DateTime lastImageNotice = DateTime.MinValue;

        // at most one notice every ten minutes
        void ImageNotSaved(string text)
        {
            if ((DateTime.Now - lastImageNotice).TotalMinutes < 10) return;
            lastImageNotice = DateTime.Now;
            Balloon("Pulp", text, ToolTipIcon.Warning, OpenDataFolder);
        }

        // ------------------------------------------------------------ using an item
        static readonly int MyPid = System.Diagnostics.Process.GetCurrentProcess().Id;

        public bool ValidTarget(IntPtr h)
        {
            if (h == IntPtr.Zero || !Native.IsWindow(h) || h == Panel.Handle) return false;
            string c = Native.ClassOf(h);
            if (Native.ProcessIdOf(h) == MyPid) return false;
            // taskbar, tray overflow, Start/search, Alt+Tab: never paste targets
            return c != "Shell_TrayWnd" && c != "Shell_SecondaryTrayWnd" && c != "NotifyIconOverflowWindow" && c != "TopLevelWindowForOverflowXamlIsland"
                && c != "Windows.UI.Core.CoreWindow" && c != "XamlExplorerHostIslandWindow" && c != "MultitaskingViewFrame" && c != "ForegroundStaging" && c != "TaskSwitcherWnd";
        }

        Clip.Payload BuildPayload(Full f, bool plain)
        {
            var p = new Clip.Payload();
            switch (f.Kind)
            {
                case Kind.Files:
                    var paths = (f.Text ?? "").Split('\n').Where(x => x.Length > 0).ToArray();
                    if (plain) p.Text = string.Join("\r\n", paths); else p.Files = paths;
                    break;
                case Kind.Image:
                    string path = Store.ResolveImagePath(f.Img);
                    if (plain && !string.IsNullOrWhiteSpace(f.Text)) { p.Text = f.Text; break; } // OCR text, once stage 3 is in
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                    p.Png = File.ReadAllBytes(path);
                    using (var b = ImageTools.Load(path)) p.Dib = ImageTools.ToDib(b);
                    break;
                default:
                    p.Text = f.Text ?? "";
                    if (!plain) { p.Html = f.Html; p.Rtf = f.Rtf; }
                    break;
            }
            return p;
        }

        // Enter / click: put the item on the clipboard and paste it into the window that was active
        public async void Use(Item it, bool plain, bool copyOnly, IntPtr target)
        {
            try
            {
                bool paste = !copyOnly && S.PasteOnEnter && ValidTarget(target);
                if (paste && S.HideAfterPaste && !S.KeepOnTop) Panel.HidePanel();   // kept on top: stays visible
                Full f = Store.Get(it.Id);
                if (f == null) return;
                Clip.Payload p = f.Kind == Kind.Image ? await Task.Run(() => BuildPayload(f, plain)) : BuildPayload(f, plain);
                if (p == null) { Balloon("Pulp", "That image file is missing.", ToolTipIcon.Warning, null); return; }
                uint seq = Clip.Write(msg.Handle, p);
                if (seq == 0) { Balloon("Pulp", "Another app is holding the clipboard. Try again in a moment.", ToolTipIcon.Warning, null); return; }
                ignoreSeq = seq;
                lastSeq = seq;
                long id = it.Id;
                worker.Post(() => Store.Touch(id));
                if (copyOnly || !S.PasteOnEnter || !ValidTarget(target)) return;

                Native.SetForegroundWindow(target);
                for (int i = 0; i < 30 && Native.GetForegroundWindow() != target; i++)
                {
                    await Task.Delay(10);
                    if (i == 8) Native.ForceForeground(target);
                }
                await Task.Delay(40);
                if (Native.GetForegroundWindow() == target) Native.SendCtrlV();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        public void TogglePin(Item it)
        {
            it.Pinned = !it.Pinned;
            bool pin = it.Pinned;
            long id = it.Id;
            worker.Post(() => { Store.SetPinned(id, pin); Ui(Panel.StoreChanged); });
            Panel.Invalidate();
        }

        public void SetHidden(Item it, bool hidden)
        {
            if (it == null) return;
            it.IsHidden = hidden;
            long id = it.Id;
            if (worker != null) worker.Post(() => { Store?.SetHidden(id, hidden); Ui(Panel.StoreChanged); });
            else Store?.SetHidden(id, hidden);
            Panel?.Invalidate();
        }

        public void DeleteItem(Item it)
        {
            long id = it.Id;
            worker.Post(() => { Store.Delete(id); Ui(Panel.StoreChanged); });
        }

        void ClearHistory() => ClearHistoryFrom(Panel.Visible ? Panel : null);

        public void ClearHistoryFrom(IWin32Window owner)
        {
            Panel.SuppressHide = true;
            modal++;
            DialogResult r;
            try { r = MessageBox.Show(owner, "Delete everything in your clipboard history except pinned items?", "Clear history", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2); }
            finally { modal--; Panel.SuppressHide = false; }
            if (r != DialogResult.Yes) { if (Panel.Visible) Panel.Activate(); return; }
            worker.Post(() =>
            {
                int n = Store.ClearUnpinned();
                Ui(() => { Panel.StoreChanged(); Balloon("Pulp", n.ToString("N0") + " items cleared. Pinned items were kept.", ToolTipIcon.None, null); });
            });
            if (Panel.Visible) Panel.Activate();
        }

        static string NiceName(Item it) => "Pulp " + DateTimeOffset.FromUnixTimeMilliseconds(it.Ts).LocalDateTime.ToString("yyyy-MM-dd HHmmss") + ".png";

        static string TempDir => Path.Combine(Path.GetTempPath(), "Pulp");

        static void CleanTemp()
        {
            try
            {
                if (!Directory.Exists(TempDir)) return;
                foreach (var f in Directory.EnumerateFiles(TempDir))
                    if ((DateTime.Now - File.GetLastWriteTime(f)).TotalHours > 12) try { File.Delete(f); } catch { }
            }
            catch { }
        }

        public DataObject DragData(Item it)
        {
            var f = Store.Get(it.Id);
            if (f == null) return null;
            var d = new DataObject();
            switch (f.Kind)
            {
                case Kind.Image:
                    {
                        string src = Store.ResolveImagePath(f.Img);
                        if (string.IsNullOrEmpty(src) || !File.Exists(src)) return null;
                        Directory.CreateDirectory(TempDir);
                        string dst = Path.Combine(TempDir, NiceName(it));
                        if (!File.Exists(dst)) File.Copy(src, dst, true);
                        d.SetData(DataFormats.FileDrop, new[] { dst });
                        break;
                    }
                case Kind.Files:
                    {
                        var paths = (f.Text ?? "").Split('\n').Where(p => p.Length > 0 && (File.Exists(p) || Directory.Exists(p))).ToArray();
                        if (paths.Length == 0) d.SetText(f.Text ?? ""); else d.SetData(DataFormats.FileDrop, paths);
                        break;
                    }
                default:
                    if (string.IsNullOrEmpty(f.Text)) return null;
                    d.SetText(f.Text);
                    break;
            }
            return d;
        }

        public void SaveImageAs(Item it)
        {
            var f = Store.Get(it.Id);
            if (f == null || f.Kind != Kind.Image) return;
            string src = Store.ResolveImagePath(f.Img);
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) return;
            string dir = Directory.Exists(S.SaveFolder) ? S.SaveFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            using (var dlg = new SaveFileDialog { Filter = "PNG image (*.png)|*.png", FileName = NiceName(it), InitialDirectory = dir, OverwritePrompt = true, AddExtension = true, DefaultExt = "png" })
            {
                Panel.SuppressHide = true;
                modal++;
                DialogResult r;
                try { r = dlg.ShowDialog(Panel.Visible ? Panel : null); }
                finally { modal--; Panel.SuppressHide = false; }
                if (r == DialogResult.OK)
                {
                    try
                    {
                        File.Copy(src, dlg.FileName, true);
                        S.SaveFolder = Path.GetDirectoryName(dlg.FileName);
                        S.Save();
                    }
                    catch (Exception ex) { MessageBox.Show(Panel.Visible ? Panel : null, "Couldn't save the image: " + ex.Message, "Pulp"); }
                }
                if (Panel.Visible) { Panel.Activate(); Panel.FocusSearch(); }
            }
        }

        void OpenImage(Item it)
        {
            var f = Store.Get(it.Id);
            if (f?.Img == null) return;
            string path = Store.ResolveImagePath(f.Img);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }

        void ShowFileInFolder(Item it)
        {
            var f = Store.Get(it.Id);
            string first = (f?.Text ?? "").Split('\n').FirstOrDefault(p => p.Length > 0);
            if (first == null) return;
            try
            {
                if (File.Exists(first) || Directory.Exists(first)) Process.Start("explorer.exe", "/select,\"" + first + "\"");
                else if (Directory.Exists(Path.GetDirectoryName(first))) Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(first) + "\"");
            }
            catch { }
        }

        void OpenLink(Item it)
        {
            var f = Store.Get(it.Id);
            if (f?.Text == null || !Links.IsSingleUrl(f.Text)) return;
            try { Process.Start(new ProcessStartInfo(f.Text.Trim()) { UseShellExecute = true }); } catch { }
        }

        void SendToPour(Item it)
        {
            string pourExe = PourLauncher.FindPourExe();
            if (string.IsNullOrEmpty(pourExe)) return;
            var f = Store.Get(it.Id);
            if (f?.Text == null || !Links.IsSingleUrl(f.Text)) return;
            try
            {
                Process.Start(new ProcessStartInfo(pourExe, "\"" + f.Text.Trim() + "\"") { UseShellExecute = false });
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        public void OpenDataFolder()
        {
            try
            {
                string dir = DataDir.Active;
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch { }
        }

        public bool ChangeDataDirectory(IWin32Window owner = null)
        {
            IWin32Window parent = owner ?? (Panel.Visible ? Panel : null);
            string current = DataDir.Active;
            string picked = Modal(() => FolderPicker.Pick(parent, "Choose where Pulp keeps its data", current));

            if (string.IsNullOrWhiteSpace(picked))
            {
                if (owner == null && Panel.Visible) { Panel.Activate(); Panel.FocusSearch(); }
                return false;
            }

            string root, err;
            DataDir.Found found = null;
            try
            {
                root = DataDir.ResolveRoot(picked);
                err = DataDir.ValidateTarget(current, root);
                if (err == null) found = DataDir.FindExisting(picked);
            }
            catch (Exception ex) { root = null; err = "That folder can't be used: " + ex.Message; }
            if (err != null)
            {
                Modal(() => MessageBox.Show(parent, err, "Change folder", MessageBoxButtons.OK, MessageBoxIcon.Information));
                return false;
            }

            // an empty side is settled without a question; only two real histories need one
            var step = DataDir.Decide(Store.Count(), found);
            var choice = step == DataDir.Step.Replace ? DataDir.Choice.Replace : DataDir.Choice.UseExisting;
            if (step == DataDir.Step.Ask)
            {
                int pick = Modal(() => ChoiceDialog.Ask(parent, "This folder already has Pulp history", found.DbPath,
                    "Use existing history switches to it without changing it. Your current history stays where it is now.\n\n"
                    + "Replace with current history moves yours there. The old one is kept as a .bak file.",
                    "Use existing history (recommended)", "Replace with current history", "Cancel"));
                if (pick != 0 && pick != 1) return false;
                choice = pick == 0 ? DataDir.Choice.UseExisting : DataDir.Choice.Replace;
            }

            // Pause captures and drain the worker so nothing touches the database while files move
            bool wasPaused = S.Paused;
            S.Paused = true;
            captureTimer.Stop();
            worker.Flush();
            Panel.PrepareStoreSwap();
            long before = Store.Count();   // a move must arrive with every one of these
            Store.FlushAndClose();

            string failed = null;
            bool moved = false;
            Store opened = null;
            try
            {
                DataDir.Switch(current, picked, choice);
                moved = found == null || choice == DataDir.Choice.Replace;
                DataDir.Active = root;
                opened = OpenStore(setAsideDamaged: false, verify: true);
                if (moved && opened.Count() != before)
                    throw new IOException("The moved history has " + opened.Count().ToString("N0") + " items instead of " + before.ToString("N0") + ".");
                DataDir.SavePointer(root);
                Store = opened;
            }
            catch (Exception ex)
            {
                Log.Crash(ex);
                failed = ex.Message;
                opened?.FlushAndClose();
                // if the history already moved, bring it back, or an empty one would be opened in its old place
                if (moved && !File.Exists(DataDir.DbPath(current)))
                    try { DataDir.Move(root, current); }
                    catch (Exception ex2) { Log.Crash(ex2); current = root; }
                DataDir.Active = current;
                try { Store = OpenStore(verify: true); DataDir.SavePointer(current); } catch (Exception ex2) { Log.Crash(ex2); }
            }
            startupNote = null;
            S.Paused = wasPaused;
            S.Save();
            Cleaner = LinkCleaner.LoadDefault();
            Panel.SetStore(Store);
            settingsForm?.RefreshDataDir();
            if (failed != null)
            {
                Modal(() => MessageBox.Show(parent, "Couldn't change the data folder: " + failed + "\n\nYour history is still in " + current, "Change folder", MessageBoxButtons.OK, MessageBoxIcon.Error));
                return false;
            }
            Balloon("Pulp", found != null && choice == DataDir.Choice.UseExisting ? "Loaded existing history from folder" : "Data folder moved to " + root, ToolTipIcon.None, OpenDataFolder);
            return true;
        }

        public static string Describe(DataDir.Backup b) =>
            b.When.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " · "
            + b.Items.ToString("N0") + (b.Items == 1 ? " item" : " items") + " · " + PulpPanel.FmtSize(b.Bytes);

        // Settings > History > Restore backup: one confirmation (or a pick, if there are several), then it's back
        public bool RestoreBackup(IWin32Window owner)
        {
            var backups = DataDir.FindBackups(DataDir.Active).Take(4).ToList();
            if (backups.Count == 0) return false;
            bool one = backups.Count == 1;
            var buttons = (one ? new[] { "Restore backup" } : backups.Select(Describe).ToArray()).Concat(new[] { "Cancel" }).ToArray();
            int pick = Modal(() => ChoiceDialog.Ask(owner, one ? "Restore this backup?" : "Which backup should be restored?",
                one ? backups[0].Path : DataDir.HistoryDir(DataDir.Active),
                (one ? "Your history goes back to " + Describe(backups[0]) + ".\n\n" : "") + "What you have now is saved first, so nothing is lost.",
                buttons));
            if (pick < 0 || pick >= backups.Count) return false;

            bool wasPaused = S.Paused;
            S.Paused = true;
            captureTimer.Stop();
            worker.Flush();
            Panel.PrepareStoreSwap();
            Store.FlushAndClose();

            string failed = null;
            try { DataDir.Restore(DataDir.Active, backups[pick].Path); }
            catch (Exception ex) { Log.Crash(ex); failed = ex.Message; }
            try { Store = OpenStore(verify: true); }
            catch (Exception ex) { Log.Crash(ex); failed = failed ?? ex.Message; }
            startupNote = null;
            S.Paused = wasPaused;
            Panel.SetStore(Store);
            settingsForm?.RefreshDataDir();
            if (failed != null)
            {
                Modal(() => MessageBox.Show(owner, "Couldn't restore the backup: " + failed, "Restore backup", MessageBoxButtons.OK, MessageBoxIcon.Error));
                return false;
            }
            Balloon("Pulp", "Restored clipboard history from backup", ToolTipIcon.None, OpenFromTray);
            return true;
        }

        // a dialog opened from the panel: the panel stays put while it's up
        T Modal<T>(Func<T> show)
        {
            Panel.SuppressHide = true;
            modal++;
            try { return show(); }
            finally { modal--; Panel.SuppressHide = false; }
        }

        public void SetPaused(bool p)
        {
            if (S.Paused == p) return;
            S.Paused = p;
            S.Save();
            if (!p) lastSeq = Native.GetClipboardSequenceNumber(); // don't grab what was copied while paused
            UpdateTray();
            Panel.Invalidate();
        }

        // ------------------------------------------------------------ settings
        public void OpenSettings(string page = null)
        {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
            settingsForm = new SettingsForm(this, page) { TopMost = S.KeepOnTop };   // above Pulp when Pulp is kept on top
            settingsForm.FormClosed += (o, e) => settingsForm = null;
            settingsForm.Show();
            settingsForm.Activate();
        }

        bool hotkeySuspended;
        public void SuspendHotkey() { if (msg == null) return; Native.UnregisterHotKey(msg.Handle, 1); hotkeySuspended = true; }
        public void ResumeHotkey() { if (hotkeySuspended && msg != null) { msg.SetHotkey(S.Hotkey); hotkeySuspended = false; } }

        public bool ApplyHotkey(Hotkey h)
        {
            if (msg.SetHotkey(h)) { S.Hotkey = h; S.Save(); UpdateTray(); return true; }
            msg.SetHotkey(S.Hotkey);
            return false;
        }

        public void SaveRules(string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LinkCleaner.UserRulesPath));
                File.WriteAllText(LinkCleaner.UserRulesPath, (text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"), System.Text.Encoding.UTF8);
            }
            catch (Exception ex) { Log.Crash(ex); }
            Cleaner = new LinkCleaner(text);
        }

        public void SettingsChanged()
        {
            Motion.SmoothUiEnabled = S.SmoothUi;
            S.Save();
            UpdateTray();
            Panel.Invalidate();
            worker.Post(() => { Housekeeping(); Ui(Panel.StoreChanged); });
        }

        // Smooth UI: applied immediately when toggled in Settings, saved in settings.ini
        public void SetSmoothUi(bool on)
        {
            try
            {
                S.SmoothUi = on;
                Motion.SmoothUiEnabled = on;
                S.Save();
                Panel.Invalidate();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // UI zoom (80% to 150%): one zoom for the history window and the settings window, saved as zoom= in settings.ini
        public void SetZoom(int pct)
        {
            try { Panel.SetZoom(pct); }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // called by the history window after it took a new zoom (Ctrl + wheel there, or the buttons in Settings)
        public void ZoomChanged()
        {
            try { if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ApplyZoom(); }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // Keep on top (button at the right of the filter row): applied at once, saved in settings.ini
        public void SetKeepOnTop(bool on)
        {
            try
            {
                S.KeepOnTop = on;
                S.Save();
                Panel.SetKeepOnTop(on);
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.TopMost = on;
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // Dark / OLED / Light: switches every open window right away and saves the choice
        public void ApplyTheme(ThemeMode m)
        {
            try
            {
                var before = Theme.P;
                var accentBefore = Theme.AccentText;
                S.Theme = m;
                S.Save();
                if (before.Mode == m) return;
                Theme.SetMode(m);
                Panel.ApplyTheme(before, accentBefore);
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ApplyTheme(before, accentBefore);
                Ux.Retheme();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // Accent colour: updates all open windows and tray icon live and saves accent=#RRGGBB in settings.ini
        public void ApplyAccent(Color c)
        {
            try
            {
                var before = Theme.P;
                var accentBefore = Theme.AccentText;
                c = Color.FromArgb(255, c.R, c.G, c.B);
                Theme.SetAccent(c);
                S.Accent = c.ToArgb() == Theme.DefaultAccent.ToArgb() ? "" : Theme.Hex(c);
                S.Save();
                UpdateTray();
                Panel.ApplyTheme(before, accentBefore);
                if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.ApplyTheme(before, accentBefore);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // Minibar's "Apply theme to all apps" wrote theme= and accent= into pulp-settings.ini and broadcast Minibar.Theme.v1.
        // Only those two keys are read back (everything else in memory may be newer than the file), then applied live
        // through the same paths as the Settings window, so the next save keeps them.
        public void TakeOutsideTheme() => TakeOutsideTheme(Settings.Load());

        public void TakeOutsideTheme(Settings f)
        {
            try
            {
                if (f == null || f.FirstRun) return;   // no file: nothing written for Pulp
                if (f.Theme != Theme.Mode) ApplyTheme(f.Theme);
                var want = Theme.TryHex(f.Accent, out var c) ? c : Theme.DefaultAccent;   // empty or the default hex = tangerine
                if (want.ToArgb() != Theme.Accent.ToArgb()) ApplyAccent(want);   // the swatch row reads Theme.Accent as it paints
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        public void CopyOriginal(Item it)
        {
            var f = Store.Get(it.Id);
            if (f?.Original == null) return;
            uint seq = Clip.Write(msg.Handle, new Clip.Payload { Text = f.Original });
            if (seq == 0) { Balloon("Pulp", "Another app is holding the clipboard. Try again in a moment.", ToolTipIcon.Warning, null); return; }
            ignoreSeq = seq;
            lastSeq = seq;
        }

        // clean exit on request: after this message is handled, not inside it
        public void ExitSoon()
        {
            var t = new System.Windows.Forms.Timer { Interval = 10 };
            t.Tick += (o, e) => { t.Stop(); t.Dispose(); try { Exit(); } catch (Exception ex) { Log.Crash(ex); ExitThread(); } };
            t.Start();
        }

        // Windows is shutting down or signing out: Exit never runs, so flush the history here
        public void OnSessionEnd()
        {
            captureTimer.Stop();
            worker.Flush();
            Store.FlushAndClose();
        }

        void Exit()
        {
            settingsForm?.Close();
            Panel.SaveBounds();
            Panel.AllowClose = true;
            fgHook?.Dispose();
            tray.Visible = false;
            var ti = tray.Icon;
            tray.Icon = null;
            try { ti?.Dispose(); } catch { }
            try { tray.Dispose(); } catch { }
            captureTimer.Stop();
            msg.Dispose();
            Panel.Hide();
            worker.Flush();        // a copy being saved right now finishes first
            worker.Dispose();
            Store.FlushAndClose(); // everything in the -wal goes into pulp-history.db
            ExitThread();
        }

        // ------------------------------------------------------------ menus
        void ReleasePanel()
        {
            if (!Panel.IsHandleCreated) { Panel.SuppressHide = false; return; }
            Panel.BeginInvoke((Action)(() =>
            {
                if (modal > 0) return;
                Panel.SuppressHide = false;
                if (Panel.Visible && Form.ActiveForm == Panel) Panel.FocusSearch();
            }));
        }

        ToolStripMenuItem Mi(string text, Action click, bool check = false, bool isChecked = false, string keys = null, Font font = null)
        {
            var it = new ToolStripMenuItem(text)
            {
                ForeColor = Theme.Text,
                Checked = check && isChecked,
                Padding = new Padding(6, 5, 6, 5),
            };
            if (font != null) it.Font = font;
            if (keys != null) it.ShortcutKeyDisplayString = keys;
            if (click != null) it.Click += (o, e) => { try { click(); } catch (Exception ex) { Log.Crash(ex); } };
            return it;
        }

        void BuildMenu()
        {
            menu.Items.Clear();
            float sc = MenuLayout.ScaleFromFontPx(menu.Font.Size);
            Font fReg = Theme.Lexend(Weight.Medium, Theme.MenuPt, sc);
            Font fSemi = Theme.Lexend(Weight.Bold, Theme.MenuPt, sc);
            menu.Items.Add(Mi("Open Pulp", OpenFromTray, keys: S.Hotkey.ToString(), font: fSemi));
            menu.Items.Add(Mi("Pause recording", () => SetPaused(!S.Paused), true, S.Paused, font: fReg));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Mi("Clean links", () => { S.CleanLinks = !S.CleanLinks; S.Save(); }, true, S.CleanLinks, font: fReg));
            menu.Items.Add(Mi("Keep screenshots and images", () => { S.SaveImages = !S.SaveImages; S.Save(); }, true, S.SaveImages, font: fReg));
            menu.Items.Add(Mi("Start with Windows", () => { Settings.StartWithWindows = !Settings.StartWithWindows; }, true, Settings.StartWithWindows, font: fReg));
            menu.Items.Add(Mi("Settings…", () => OpenSettings(), font: fReg));
            menu.Items.Add(Mi("Open data folder", OpenDataFolder, font: fReg));
            menu.Items.Add(Mi("Change folder…", () => ChangeDataDirectory(), font: fReg));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Mi("Clear history…", ClearHistory, font: fReg));
            menu.Items.Add(Mi("Exit", Exit, font: fReg));
        }

        public void ShowMainMenu(Point screen)
        {
            Panel.SuppressHide = true;
            menu.Font = MenuFont(Panel.MonitorScale);
            menuFromPanel = true;
            menu.Show(screen, ToolStripDropDownDirection.BelowLeft);
        }

        public void ShowRowMenu(Item it, Point screen)
        {
            Font fReg = MenuFont(Panel.MonitorScale);
            var m = new PulpContextMenu { Font = fReg, ShowImageMargin = false };
            bool canPaste = S.PasteOnEnter && ValidTarget(Panel.Target);
            IntPtr target = Panel.Target;
            if (canPaste) m.Items.Add(Mi("Paste", () => Use(it, false, false, target), keys: "Enter", font: fReg));
            if (canPaste && it.Kind != Kind.Image) m.Items.Add(Mi(it.Kind == Kind.Files ? "Paste as file paths" : "Paste as plain text", () => Use(it, true, false, target), font: fReg));
            m.Items.Add(Mi("Copy", () => Use(it, false, true, IntPtr.Zero), keys: canPaste ? "Ctrl+Enter" : "Enter", font: fReg));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi(it.Pinned ? "Unpin" : "Pin", () => TogglePin(it), keys: "Ctrl+P", font: fReg));
            if (it.Kind == Kind.Text || it.Kind == Kind.Link)
            {
                if (!it.IsHidden)
                {
                    m.Items.Add(Mi("Hide text", () => Panel.ToggleEye(it), font: fReg));
                }
                else
                {
                    bool masked = Panel.IsMasked(it);
                    m.Items.Add(Mi(masked ? "Unhide text" : "Hide text", () => Panel.ToggleEye(it), font: fReg));
                    m.Items.Add(Mi("Stop hiding", () => Panel.StopHiding(it), font: fReg));
                }
            }
            if (it.Kind == Kind.Image)
            {
                m.Items.Add(Mi("Save image as...", () => SaveImageAs(it), keys: "Ctrl+S", font: fReg));
                m.Items.Add(Mi("Open image", () => OpenImage(it), font: fReg));
            }
            if (it.Kind == Kind.Files) m.Items.Add(Mi("Show in folder", () => ShowFileInFolder(it), font: fReg));
            if (it.Kind == Kind.Link)
            {
                m.Items.Add(Mi("Open link", () => OpenLink(it), font: fReg));
                if (!Panel.IsMasked(it) && Links.IsVideoUrl(it.Preview) && !string.IsNullOrEmpty(PourLauncher.FindPourExe()))
                    m.Items.Add(Mi("Send to Pour", () => SendToPour(it), font: fReg));
            }
            if (it.Original != null && !Panel.IsMasked(it)) m.Items.Add(Mi("Copy original link (before cleaning)", () => CopyOriginal(it), font: fReg));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Mi("Delete", () => DeleteItem(it), keys: "Del", font: fReg));
            Panel.SuppressHide = true;
            m.Closed += (o, e) => ReleasePanel();
            m.Show(screen);
        }
    }

    // Quiet, standalone-safe Pour.exe detector (cached for 30s so right-click menu open is instant).
    static class PourLauncher
    {
        static string cachedPath;
        static DateTime cachedAt = DateTime.MinValue;

        public static string FindPourExe()
        {
            if ((DateTime.UtcNow - cachedAt).TotalSeconds < 30 && (cachedPath == null || File.Exists(cachedPath)))
                return cachedPath;

            cachedAt = DateTime.UtcNow;
            cachedPath = Probe();
            return cachedPath;
        }

        static string Probe()
        {
            try
            {
                string myDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
                string parent = Path.GetDirectoryName(myDir) ?? "";
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var candidates = new[]
                {
                    Path.Combine(myDir, "Pour.exe"),
                    Path.Combine(parent, "Pour", "Pour.exe"),
                    Path.Combine(parent, "Pour", "src", "bin", "Release", "net48", "Pour.exe"),
                    Path.Combine(local, "Pour", "Pour.exe"),
                    Path.Combine(local, "Minibar", "Apps", "Pour", "Pour.exe"),
                    Path.Combine(local, "Programs", "Pour", "Pour.exe"),
                };
                foreach (var c in candidates)
                    if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;

                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    string v = k?.GetValue("Pour") as string;
                    if (!string.IsNullOrEmpty(v))
                    {
                        string exe = ExtractExe(v);
                        if (!string.IsNullOrEmpty(exe) && File.Exists(exe)) return exe;
                    }
                }
            }
            catch { }
            return null;
        }

        static string ExtractExe(string cmd)
        {
            cmd = (cmd ?? "").Trim();
            if (cmd.Length == 0) return null;
            if (cmd[0] == '"')
            {
                int end = cmd.IndexOf('"', 1);
                return end > 1 ? cmd.Substring(1, end - 1) : null;
            }
            int sp = cmd.IndexOf(' ');
            return sp > 0 ? cmd.Substring(0, sp) : cmd;
        }
    }
}
