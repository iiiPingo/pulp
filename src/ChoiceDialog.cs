using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pulp
{
    // a path cut in the middle when it is too long, so the drive and the last folder stay readable
    class PathLabel : Label
    {
        public PathLabel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaintBackground(PaintEventArgs e) { if (!Theme.Backdrop(e.Graphics, this, BackColor, ClientRectangle)) base.OnPaintBackground(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Crisp(e.Graphics);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PathEllipsis);
        }
    }

    // A themed question: a title, the folder it is about, a short explanation and one button per answer,
    // stacked so nothing can overlap at any display scale. The first button is the recommended one.
    // Choice is the index of the pressed button, or -1 for Esc / closing the window.
    sealed class ChoiceDialog : Form
    {
        public int Choice { get; private set; } = -1;

        public ChoiceDialog(float s, string title, string path, string text, params string[] buttons)
        {
            int S(float v) => (int)Math.Round(v * s);
            Text = "Pulp";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);

            int width = S(460), pad = S(20), inner = width - pad * 2;
            var fTitle = Theme.Lexend(Weight.Bold, 12.5f, s);
            var fBody = Theme.Lexend(Weight.Medium, 10f, s);
            var fSmall = Theme.Lexend(Weight.Medium, 9f, s);
            const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

            int y = S(18);
            int th = TextRenderer.MeasureText(title, fTitle, new Size(inner, int.MaxValue), Wrap).Height + S(4);
            Controls.Add(new CrispLabel { Text = title, Font = fTitle, ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = false, Bounds = new Rectangle(pad, y, inner, th) });
            y += th + S(8);
            if (!string.IsNullOrEmpty(path))
            {
                Controls.Add(new PathLabel { Text = path, Font = fSmall, ForeColor = Theme.Sub, BackColor = Theme.Bg, Bounds = new Rectangle(pad, y, inner, S(20)) });
                y += S(28);
            }
            int bh = TextRenderer.MeasureText(text, fBody, new Size(inner, int.MaxValue), Wrap).Height + S(6);
            Controls.Add(new CrispLabel { Text = text, Font = fBody, ForeColor = Theme.Text, BackColor = Theme.Bg, AutoSize = false, Bounds = new Rectangle(pad, y, inner, bh) });
            y += bh + S(14);

            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                var b = new FlatBtn(buttons[i], s, i == 0) { Bounds = new Rectangle(pad, y, inner, S(36)), BackColor = Theme.Bg };
                b.Click += (o, e) => { Choice = index; DialogResult = DialogResult.OK; Close(); };
                Controls.Add(b);
                y += S(44);
            }
            ClientSize = new Size(width, y + S(10));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
        }

        // the family's gradient page
        protected override void OnPaintBackground(PaintEventArgs e) => Theme.Canvas(e.Graphics, ClientSize, ClientRectangle);

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            foreach (Control c in Controls) if (c is FlatBtn) { c.Focus(); break; }   // Enter picks the recommended answer
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public static int Ask(IWin32Window owner, string title, string path, string text, params string[] buttons)
        {
            using (var d = new ChoiceDialog(Dpi.ForPoint(Cursor.Position), title, path, text, buttons))
            {
                d.TopMost = true;
                if (owner != null) { d.StartPosition = FormStartPosition.CenterParent; d.ShowDialog(owner); }
                else d.ShowDialog();
                return d.Choice;
            }
        }
    }
}
