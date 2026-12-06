using System;
using System.Drawing;

namespace Pulp
{
    // Places the filter buttons (All / Text / Links / Images / Files / Pinned) left of the Keep on top
    // button. Every filter always shows: first the side padding shrinks from padMax down to padMin,
    // and only if they still don't fit on one line do they wrap onto a second line (and a third, at
    // sizes no window allows). Pure logic, tested off Windows.
    static class FilterLayout
    {
        public sealed class Result
        {
            public Rectangle[] Chips;
            public int Lines, Pad, Bottom;
        }

        // textW: each label's width (measured in the bold font, so picking a filter never moves the others)
        // x0..right: room on the first line (right = just left of the Keep on top button);
        // later lines use x0..fullRight
        public static Result Fit(int[] textW, int x0, int y0, int right, int fullRight, int chipH, int gap, int lineGap, int padMax, int padMin)
        {
            int n = textW.Length;
            var res = new Result { Chips = new Rectangle[n], Lines = 1 };
            int sum = 0;
            foreach (int w in textW) sum += w;
            for (int pad = padMax; pad >= padMin; pad--)
            {
                int total = sum + pad * 2 * n + gap * Math.Max(0, n - 1);
                if (total > right - x0) continue;
                int x = x0;
                for (int i = 0; i < n; i++)
                {
                    int w = textW[i] + pad * 2;
                    res.Chips[i] = new Rectangle(x, y0, w, chipH);
                    x += w + gap;
                }
                res.Pad = pad;
                res.Bottom = y0 + chipH;
                return res;
            }
            // wrap: the fewest lines, and among those the roomiest padding
            int bestPad = padMax, bestLines = int.MaxValue;
            for (int pad = padMax; pad >= padMin; pad--)
            {
                int lines = Wrap(textW, x0, y0, right, fullRight, chipH, gap, lineGap, pad, null);
                if (lines < bestLines) { bestLines = lines; bestPad = pad; }
            }
            res.Pad = bestPad;
            res.Lines = Wrap(textW, x0, y0, right, fullRight, chipH, gap, lineGap, bestPad, res.Chips);
            int cy = res.Chips[n - 1].Y;
            res.Bottom = cy + chipH;
            return res;
        }

        static int Wrap(int[] textW, int x0, int y0, int right, int fullRight, int chipH, int gap, int lineGap, int p, Rectangle[] outRects)
        {
            int cx = x0, cy = y0, limit = right, lines = 1;
            for (int i = 0; i < textW.Length; i++)
            {
                int w = textW[i] + p * 2;
                if (cx > x0 && cx + w > limit)
                {
                    cx = x0;
                    cy += chipH + lineGap;
                    limit = fullRight;
                    lines++;
                }
                w = Math.Min(w, Math.Max(1, limit - cx));   // a lone label wider than the window: squeezed, never overlapping
                if (outRects != null) outRects[i] = new Rectangle(cx, cy, w, chipH);
                cx += w + gap;
            }
            return lines;
        }

        // Interpolates a gliding pill rectangle between two chip rects for tests and animations.
        public static RectangleF LerpPill(RectangleF from, Rectangle to, float t)
        {
            float k = Math.Max(0f, Math.Min(1f, t));
            return new RectangleF(
                from.X + (to.X - from.X) * k,
                from.Y + (to.Y - from.Y) * k,
                from.Width + (to.Width - from.Width) * k,
                from.Height + (to.Height - from.Height) * k);
        }
    }
}
