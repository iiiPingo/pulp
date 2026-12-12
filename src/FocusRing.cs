using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pulp
{
    // Stray outlines: Pulp's own switches and buttons drew an accent ring whenever they had the focus, and Windows hands the
    // focus out on its own (a window coming back with Alt+Tab, a TopMost window being shown, a page being hidden). So rings
    // now show only while the keyboard is in use: after Tab or an arrow key (Alt and Win not held), and they go away on any
    // mouse click. Text boxes keep their own focus border, because a caret field really is in use.
    static class FocusRing
    {
        public static bool Keyboard { get; private set; }
        public static bool Show(Control c) => Keyboard && c != null && c.Focused;
        public static void SetForTest(bool keyboard) => Keyboard = keyboard;
        static bool installed;
        public static void Install() { if (installed) return; installed = true; Application.AddMessageFilter(new Filter()); }

        public static void Saw(int msg, Keys key, bool altOrWin = false)
        {
            const int WM_KEYDOWN = 0x0100;
            if (msg == WM_KEYDOWN)
            {
                if (altOrWin) return;
                if (key == Keys.Tab || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down) Set(true);
            }
            else if (msg == 0x0201 || msg == 0x0204 || msg == 0x0207 || msg == 0x020B        // mouse buttons in a window
                  || msg == 0x00A1 || msg == 0x00A4 || msg == 0x00A7 || msg == 0x00AB) Set(false);   // and on its title bar
        }

        static void Set(bool keyboard)
        {
            if (Keyboard == keyboard) return;
            Keyboard = keyboard;
            try { Control.FromHandle(GetFocus())?.Invalidate(); } catch { }
        }

        [DllImport("user32.dll")] static extern IntPtr GetFocus();
        [DllImport("user32.dll")] static extern short GetKeyState(int key);
        static bool AltOrWin() { try { return GetKeyState(0x12) < 0 || GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0; } catch { return false; } }

        sealed class Filter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                try { if (m.Msg == 0x0100) Saw(m.Msg, (Keys)((long)m.WParam & 0xFFFF), AltOrWin()); else Saw(m.Msg, Keys.None); } catch { }
                return false;
            }
        }
    }
}
