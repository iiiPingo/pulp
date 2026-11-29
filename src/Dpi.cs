using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Pulp
{
    // Per-monitor DPI (the manifest asks for PerMonitorV2, falling back to PerMonitor and then system DPI).
    // Every helper falls back quietly on older Windows: GetDpiForWindow needs Windows 10 1607,
    // GetDpiForMonitor Windows 8.1.
    static class Dpi
    {
        public const int WM_DPICHANGED = 0x02E0;

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        // scale of the main screen (1 = 96 dpi): the last fallback
        public static float Primary
        {
            get
            {
                try
                {
                    IntPtr dc = GetDC(IntPtr.Zero);
                    try { int v = GetDeviceCaps(dc, 88 /* LOGPIXELSX */); return v > 0 ? v / 96f : 1f; }
                    finally { ReleaseDC(IntPtr.Zero, dc); }
                }
                catch { return 1f; }
            }
        }

        public static float ForWindow(IntPtr h)
        {
            try { if (h != IntPtr.Zero) { uint d = GetDpiForWindow(h); if (d > 0) return d / 96f; } }
            catch { }
            return Primary;
        }

        public static float ForPoint(Point p)
        {
            try
            {
                IntPtr mon = MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out uint x, out _) == 0 && x > 0) return x / 96f;
            }
            catch { }
            return Primary;
        }

        // the monitor most of this rectangle sits on (by its centre)
        public static float ForRect(Rectangle r) => ForPoint(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));

        // WM_DPICHANGED: new DPI in the low word of wParam, the suggested window rectangle in lParam
        public static float FromMessage(IntPtr wParam) => (wParam.ToInt64() & 0xFFFF) / 96f;

        public static Rectangle SuggestedRect(IntPtr lParam)
        {
            var r = (RECT)Marshal.PtrToStructure(lParam, typeof(RECT));
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
    }
}
