using System;
using System.Globalization;
using System.Windows.Forms;

namespace Pulp
{
    readonly struct TextEditResult
    {
        public readonly string Text;
        public readonly int Caret;
        public readonly int DeleteStart;
        public readonly int DeleteLength;

        public TextEditResult(string text, int caret, int deleteStart, int deleteLength)
        {
            Text = text;
            Caret = caret;
            DeleteStart = deleteStart;
            DeleteLength = deleteLength;
        }
    }

    // Shared keyboard polish for all TextBoxes: Ctrl+Backspace, Ctrl+Delete, Ctrl+A without DEL boxes or beeps.
    static class TextInputs
    {
        enum CharKind { Newline, Space, Word, Punct }

        static CharKind Classify(char c)
        {
            if (c == '\r' || c == '\n') return CharKind.Newline;
            if (char.IsWhiteSpace(c)) return CharKind.Space;
            if (char.IsLetterOrDigit(c) || c == '_') return CharKind.Word;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.SpacingCombiningMark || cat == UnicodeCategory.EnclosingMark)
                return CharKind.Word;
            return CharKind.Punct;
        }

        // Pure static word-boundary deletion before the caret (or deletes active selection).
        public static TextEditResult DeletePrevWord(string text, int selStart, int selLen)
        {
            text = text ?? "";
            int n = text.Length;
            int start = Math.Max(0, Math.Min(selStart, n));
            int len = Math.Max(0, Math.Min(selLen, n - start));
            if (len > 0)
                return new TextEditResult(text.Remove(start, len), start, start, len);
            if (start == 0)
                return new TextEditResult(text, 0, 0, 0);

            int i = start;
            // Newline right before caret: delete \r\n or single \n/\r
            if (text[i - 1] == '\n')
            {
                i--;
                if (i > 0 && text[i - 1] == '\r') i--;
                return new TextEditResult(text.Remove(i, start - i), i, i, start - i);
            }
            if (text[i - 1] == '\r')
            {
                i--;
                return new TextEditResult(text.Remove(i, start - i), i, i, start - i);
            }

            // Skip horizontal spaces before caret first
            while (i > 0 && Classify(text[i - 1]) == CharKind.Space) i--;
            if (i > 0)
            {
                var k = Classify(text[i - 1]);
                if (k == CharKind.Word || k == CharKind.Punct)
                {
                    while (i > 0 && Classify(text[i - 1]) == k) i--;
                }
            }
            return new TextEditResult(text.Remove(i, start - i), i, i, start - i);
        }

        // Pure static word-boundary deletion after the caret (or deletes active selection).
        public static TextEditResult DeleteNextWord(string text, int selStart, int selLen)
        {
            text = text ?? "";
            int n = text.Length;
            int start = Math.Max(0, Math.Min(selStart, n));
            int len = Math.Max(0, Math.Min(selLen, n - start));
            if (len > 0)
                return new TextEditResult(text.Remove(start, len), start, start, len);
            if (start >= n)
                return new TextEditResult(text, start, start, 0);

            int i = start;
            // Newline right at caret
            if (text[i] == '\r')
            {
                i++;
                if (i < n && text[i] == '\n') i++;
                return new TextEditResult(text.Remove(start, i - start), start, start, i - start);
            }
            if (text[i] == '\n')
            {
                i++;
                return new TextEditResult(text.Remove(start, i - start), start, start, i - start);
            }

            var k = Classify(text[i]);
            if (k == CharKind.Space)
            {
                while (i < n && Classify(text[i]) == CharKind.Space) i++;
            }
            else
            {
                while (i < n && Classify(text[i]) == k) i++;
                while (i < n && Classify(text[i]) == CharKind.Space) i++;
            }
            return new TextEditResult(text.Remove(start, i - start), start, start, i - start);
        }

        public static void Attach(TextBox tb)
        {
            if (tb == null) return;
            tb.KeyDown += (o, e) => HandleKeyDown(tb, e);
        }

        public static bool HandleKeyDown(TextBox tb, KeyEventArgs e)
        {
            if (tb == null || e == null || !e.Control || e.Alt || e.Shift) return false;
            if (e.KeyCode == Keys.Back)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (!tb.ReadOnly) Apply(tb, DeletePrevWord(tb.Text, tb.SelectionStart, tb.SelectionLength));
                return true;
            }
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (!tb.ReadOnly) Apply(tb, DeleteNextWord(tb.Text, tb.SelectionStart, tb.SelectionLength));
                return true;
            }
            if (e.KeyCode == Keys.A && tb.ShortcutsEnabled)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                tb.SelectAll();
                return true;
            }
            return false;
        }

        static void Apply(TextBox tb, TextEditResult res)
        {
            if (res.DeleteLength <= 0) return;
            try
            {
                tb.Select(res.DeleteStart, res.DeleteLength);
                tb.SelectedText = "";
            }
            catch
            {
                tb.Text = res.Text;
                tb.SelectionStart = Math.Max(0, Math.Min(res.Caret, tb.TextLength));
                tb.SelectionLength = 0;
            }
        }
    }
}
