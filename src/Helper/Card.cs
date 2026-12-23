using System;
using System.Drawing;
using System.Windows.Forms;

namespace CozyBot.Helper
{
    // A small window that never takes the keyboard and is left out of screen captures.
    sealed class Card : Form
    {
        const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
        const TextFormatFlags Centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        const int NoActivate = 0x08000000, TopMostWindow = 0x8, ToolWindow = 0x80;
        const int MouseActivate = 0x21, MouseNoActivate = 3;

        readonly Look look;
        readonly float scale;
        readonly Font font;
        readonly Font small;
        string text;
        string button;
        Rectangle textArea;
        Rectangle buttonArea;

        public sealed class Look
        {
            public int Width;
            public int TextSize;
            public Color Back;
            public Color Accent;
            public Color ButtonText;

            public static readonly Look Quiet = new()
            {
                Width = 340, TextSize = 20,
                Back = Color.FromArgb(38, 43, 38), Accent = Color.FromArgb(196, 199, 155), ButtonText = Color.FromArgb(43, 47, 28)
            };
            public static readonly Look Urgent = new()
            {
                Width = 640, TextSize = 34,
                Back = Color.FromArgb(178, 24, 36), Accent = Color.White, ButtonText = Color.FromArgb(178, 24, 36)
            };
        }

        public Card(Look look, Screen screen, int sizePercent)
        {
            this.look = look;
            scale = Native.ScaleAt(screen.Bounds.Location) * sizePercent / 100f;
            font = new Font(Handwriting.Family, look.TextSize * scale, GraphicsUnit.Pixel);
            small = new Font(Handwriting.Family, Math.Max(17, look.TextSize * 0.6f) * scale, GraphicsUnit.Pixel);
            Area = screen.WorkingArea;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = look.Back;
            ForeColor = Color.FromArgb(248, 242, 226);
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        // True when the button was clicked, false for anywhere else on the card.
        public event Action<bool> Clicked;

        public Rectangle Area { get; }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= NoActivate | TopMostWindow | ToolWindow;
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.HideFromCapture(Handle);
            Native.RoundCorners(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == MouseActivate) m.Result = (IntPtr)MouseNoActivate;
            else base.WndProc(ref m);
        }

        int Px(int size) => (int)Math.Round(size * scale);

        // Sets the text and the height it needs. The caller places the card.
        public void Write(string newText, string newButton)
        {
            text = Text = newText;
            button = newButton;
            int pad = Px(18), width = Math.Min(Px(look.Width), Area.Width), inside = width - 2 * pad;
            int buttonHeight = button == null ? 0 : small.Height + Px(12);
            int below = button == null ? 0 : buttonHeight + Px(12);
            int height = TextRenderer.MeasureText(text, font, new Size(inside, int.MaxValue), Wrap).Height;
            height = Math.Min(height, Area.Height - 2 * pad - below);
            textArea = new Rectangle(pad, pad, inside, height);
            if (button != null)
            {
                int buttonWidth = Math.Min(inside, TextRenderer.MeasureText(button, small).Width + Px(24));
                buttonArea = new Rectangle(width - pad - buttonWidth, textArea.Bottom + Px(12), buttonWidth, buttonHeight);
            }
            Size = new Size(width, height + 2 * pad + below);
            Invalidate();
        }

        public void Center() => Location = new Point(Area.X + (Area.Width - Width) / 2, Area.Y + (Area.Height - Height) / 2);

        protected override void OnPaint(PaintEventArgs e)
        {
            using var accent = new SolidBrush(look.Accent);
            e.Graphics.FillRectangle(accent, 0, 0, Px(5), Height);
            TextRenderer.DrawText(e.Graphics, text, font, textArea, ForeColor, Wrap | TextFormatFlags.EndEllipsis);
            if (button == null) return;
            e.Graphics.FillRectangle(accent, buttonArea);
            TextRenderer.DrawText(e.Graphics, button, small, buttonArea, look.ButtonText, Centered);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Clicked?.Invoke(button != null && buttonArea.Contains(e.Location));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { font.Dispose(); small.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
