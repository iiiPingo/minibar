using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Minibar
{
    // Shared keyboard helper for all TextBox / text inputs in Minibar:
    // Ctrl+Backspace deletes previous word cleanly (suppressing 0x7F boxes and beeps), Ctrl+Delete deletes next word, Ctrl+A selects all.
    static class TextInputHelper
    {
        static readonly HashSet<int> attached = new HashSet<int>();

        static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        public static string DeletePrevWord(string text, int selStart, int selLength, out int newCaret)
        {
            text = text ?? "";
            int start = Math.Max(0, Math.Min(selStart, text.Length));
            int len = Math.Max(0, Math.Min(selLength, text.Length - start));
            if (len > 0)
            {
                newCaret = start;
                return text.Remove(start, len);
            }
            if (start <= 0)
            {
                newCaret = 0;
                return text;
            }
            int i = start;
            while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
            if (i > 0)
            {
                if (IsWordChar(text[i - 1]))
                    while (i > 0 && IsWordChar(text[i - 1])) i--;
                else
                    while (i > 0 && !char.IsWhiteSpace(text[i - 1]) && !IsWordChar(text[i - 1])) i--;
            }
            newCaret = i;
            return text.Remove(i, start - i);
        }

        public static string DeleteNextWord(string text, int selStart, int selLength, out int newCaret)
        {
            text = text ?? "";
            int start = Math.Max(0, Math.Min(selStart, text.Length));
            int len = Math.Max(0, Math.Min(selLength, text.Length - start));
            if (len > 0)
            {
                newCaret = start;
                return text.Remove(start, len);
            }
            if (start >= text.Length)
            {
                newCaret = text.Length;
                return text;
            }
            int i = start;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i < text.Length)
            {
                if (IsWordChar(text[i]))
                    while (i < text.Length && IsWordChar(text[i])) i++;
                else
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && !IsWordChar(text[i])) i++;
            }
            newCaret = start;
            return text.Remove(start, i - start);
        }

        public static void ApplyCtrlBackspace(TextBoxBase box)
        {
            if (box == null || box.ReadOnly) return;
            string next = DeletePrevWord(box.Text, box.SelectionStart, box.SelectionLength, out int caret);
            box.Text = next;
            box.SelectionStart = caret;
            box.SelectionLength = 0;
        }

        public static void ApplyCtrlDelete(TextBoxBase box)
        {
            if (box == null || box.ReadOnly) return;
            string next = DeleteNextWord(box.Text, box.SelectionStart, box.SelectionLength, out int caret);
            box.Text = next;
            box.SelectionStart = caret;
            box.SelectionLength = 0;
        }

        public static void Attach(TextBoxBase box)
        {
            if (box == null) return;
            int id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(box);
            if (!attached.Add(id)) return;
            box.Disposed += (o, e) => attached.Remove(id);
            box.KeyDown += (o, e) =>
            {
                if (e.Control && !e.Alt && e.KeyCode == Keys.Back)
                {
                    ApplyCtrlBackspace(box);
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                }
                else if (e.Control && !e.Alt && e.KeyCode == Keys.Delete)
                {
                    ApplyCtrlDelete(box);
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                }
                else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.A)
                {
                    box.SelectAll();
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                }
            };
            box.KeyPress += (o, e) =>
            {
                // Suppress 0x7F DEL box character & system beep
                if (e.KeyChar == '\x7f') e.Handled = true;
            };
        }

        public static void AttachAll(Control root)
        {
            if (root == null) return;
            if (root is TextBoxBase tb) Attach(tb);
            root.ControlAdded += (o, e) => AttachAll(e.Control);
            foreach (Control child in root.Controls) AttachAll(child);
        }
    }

    static class Ux
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        static readonly List<WeakReference> themed = new List<WeakReference>();
        public static void Dark(Control c)
        {
            themed.Add(new WeakReference(c));
            c.HandleCreated += (o, e) => ApplyScrollTheme(c);
        }
        static void ApplyScrollTheme(Control c)
        {
            try { if (c.IsHandleCreated) SetWindowTheme(c.Handle, Theme.IsLight ? "Explorer" : "DarkMode_Explorer", null); } catch { }
        }
        public static void Retheme()
        {
            themed.RemoveAll(w => !(w.Target is Control));
            foreach (var w in themed) if (w.Target is Control c) { ApplyScrollTheme(c); c.Invalidate(true); }
        }
        public static void Cue(TextBox b, string text) { try { if (b.IsHandleCreated) SendMessage(b.Handle, 0x1501, (IntPtr)1, text); } catch { } }
        public const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        public const TextFormatFlags R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        public const TextFormatFlags C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    }

    abstract class MbControl : Control
    {
        protected readonly float s;
        protected MbControl(float scale)
        {
            s = scale;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected int S(float v) => (int)Math.Round(v * s);
    }

    class DarkBox : Panel
    {
        public readonly TextBox Box;
        readonly float s;
        readonly TweenFloat focusRing = new TweenFloat(140f);
        readonly TweenFloat hoverRing = new TweenFloat(120f);
        bool hov;

        public DarkBox(float scale)
        {
            s = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Padding = new Padding(S(11), S(8), S(11), S(6));
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, Font = Theme.Ui(10f), Dock = DockStyle.Fill };
            TextInputHelper.Attach(Box);
            Box.GotFocus += (o, e) => Invalidate();
            Box.LostFocus += (o, e) => Invalidate();
            Box.MouseEnter += (o, e) => { hov = true; Invalidate(); };
            Box.MouseLeave += (o, e) => { hov = false; Invalidate(); };
            Controls.Add(Box);
        }

        int S(float v) => (int)Math.Round(v * s);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hov = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hov = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float ft = focusRing.Update(Box.Focused ? 1f : 0f, 140f, this);
            float ht = hoverRing.Update(hov ? 1f : 0f, 120f, this);
            float inset = Math.Max(2f, s * 2.2f);
            var r = new RectangleF(inset, inset, Width - inset * 2f - 0.5f, Height - inset * 2f - 0.5f);

            // Animated glowing accent focus halo
            if (ft > 0.01f)
            {
                var glow = new RectangleF(r.X - s * 1.8f, r.Y - s * 1.8f, r.Width + s * 3.6f, r.Height + s * 3.6f);
                Surface.StrokeRound(g, glow, Color.FromArgb((int)(52 * ft), Theme.Accent), S(7.5f), Math.Max(1.6f, s * 2f));
            }

            Surface.FillRound(g, r, Theme.Field, S(6));
            Color edge = Theme.Mix(Theme.Mix(Theme.Border, Theme.FocusEdge, ht * 0.6f), Theme.Accent, ft);
            Surface.StrokeRound(g, r, edge, S(6), Math.Max(1f, s * (1f + 0.25f * ft)));
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Box.Focus(); }
    }

    class Toggle : MbControl
    {
        bool on, hov, down;
        readonly SpringFloat posSpring = new SpringFloat(30f, 0.003f);
        readonly TweenFloat hoverAnim = new TweenFloat(130f);
        readonly TweenFloat pressAnim = new TweenFloat(80f);
        public event Action Changed;
        public string Hint;

        public Toggle(string text, float scale) : base(scale)
        {
            Text = text;
            Font = Theme.Ui(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Height = S(28);
            posSpring.Snap(0f);
        }

        public bool On
        {
            get => on;
            set
            {
                if (on == value) return;
                on = value;
                if (!Motion.CanAnimateOwner(this)) posSpring.Snap(on ? 1f : 0f);
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hov = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hov = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (down) { down = false; Invalidate(); } }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); if (!Enabled) return; On = !On; Changed?.Invoke(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { On = !On; Changed?.Invoke(); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float p = posSpring.Update(on ? 1f : 0f, this);
            float ht = hoverAnim.Update(hov && Enabled ? 1f : 0f, 130f, this);
            float pt = pressAnim.Update(down && Enabled ? 1f : 0f, 80f, this);

            int top = Hint != null ? S(3) : (Height - S(20)) / 2;
            var pill = new RectangleF(S(1), top, S(40), S(20));
            Surface.DrawSwitch(g, pill, p, ht, pt, Enabled, Focused, s);

            var tr = new Rectangle(S(52), (int)pill.Y - S(2), Width - S(52), S(24));
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? ForeColor : Theme.Dim, Ux.L);
            if (Hint != null)
                using (var f = Theme.Ui(8.75f))
                    TextRenderer.DrawText(g, Hint, f, new Rectangle(S(52), tr.Bottom, Width - S(52), Height - tr.Bottom), Theme.Dim,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }

    class FlatBtn : MbControl
    {
        public bool Primary;
        bool hover, down;
        readonly TweenFloat hoverAnim = new TweenFloat(130f);
        readonly TweenFloat pressAnim = new TweenFloat(80f);

        public FlatBtn(string text, float scale, bool primary = false) : base(scale)
        {
            Text = text;
            Primary = primary;
            Font = primary ? Theme.UiSemi(10f) : Theme.Ui(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Size = new Size(S(120), S(32));
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float ht = hoverAnim.Update(hover && Enabled ? 1f : 0f, 130f, this);
            float pt = pressAnim.Update(down && Enabled ? 1f : 0f, 80f, this);
            float bouncePx = pt * Math.Max(1f, s);

            var r = new RectangleF(0.5f, 0.5f + bouncePx, Width - 1.5f, Height - 1.5f - bouncePx);
            Color fg;

            if (!Enabled)
            {
                Surface.FillRound(g, r, Theme.CardSoft, S(6.5f));
                fg = Theme.Dim;
            }
            else if (Primary)
            {
                Surface.DrawAccentFill(g, r, S(6.5f), s, ht, pt);
                fg = Theme.OnAccent;
            }
            else
            {
                Surface.DrawSecondaryButton(g, r, S(6.5f), s, ht, pt, false, Theme.Card, Theme.CardHi,
                    Theme.Hairline != Color.Empty ? Theme.Hairline : Color.Empty);
                if (Focused)
                    Surface.StrokeRound(g, r, Theme.Sub, S(6.5f), Math.Max(1f, s));
                fg = Theme.Text;
            }

            var tr = new Rectangle(0, (int)Math.Round(bouncePx), Width, Height - (int)Math.Round(bouncePx));
            TextRenderer.DrawText(g, Text, Font, tr, fg, Ux.C);
        }
    }

    // Dark | OLED | Light: spring-sliding segmented pill picker
    class Segmented : MbControl
    {
        public readonly string[] Items;
        int index, hover = -1;
        readonly SpringFloat pillX = new SpringFloat(30f, 0.25f);
        readonly TweenFloat[] hoverAnims;
        public event Action<int> Picked;

        public Segmented(float scale, params string[] items) : base(scale)
        {
            Items = items;
            hoverAnims = new TweenFloat[items.Length];
            for (int i = 0; i < items.Length; i++) hoverAnims[i] = new TweenFloat(120f);
            Font = Theme.Ui(10f);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.Selectable, true);
            Size = new Size(S(96) * items.Length + S(8), S(36));
        }

        public int Index
        {
            get => index;
            set
            {
                value = Math.Max(0, Math.Min(Items.Length - 1, value));
                if (index != value)
                {
                    index = value;
                    if (!Motion.CanAnimateOwner(this)) pillX.Snap(Cell(index).X);
                    Invalidate();
                }
            }
        }

        Rectangle Cell(int i)
        {
            int w = (Width - S(8)) / Items.Length;
            return new Rectangle(S(4) + i * w, S(4), w, Height - S(8));
        }
        int Hit(Point p) { for (int i = 0; i < Items.Length; i++) if (Cell(i).Contains(p)) return i; return -1; }
        void Pick(int i) { if (i < 0 || i >= Items.Length) return; bool changed = i != index; Index = i; if (changed) Picked?.Invoke(i); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Focus(); if (e.Button == MouseButtons.Left) Pick(Hit(e.Location)); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { Pick(index - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { Pick(index + 1); e.Handled = true; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); pillX.Snap(Cell(index).X); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            var track = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Surface.FillRound(g, track, Theme.CardSoft, S(8));
            Surface.StrokeRound(g, track, Focused ? Theme.Sub : Theme.Border, S(8), Math.Max(1f, s));

            for (int i = 0; i < Items.Length; i++)
            {
                var c = Cell(i);
                float ht = hoverAnims[i].Update(i == hover && i != index ? 1f : 0f, 120f, this);
                if (ht > 0.02f)
                    Surface.FillRound(g, c, Color.FromArgb((int)(180 * ht), Theme.CardHi), S(6));
            }

            var targetCell = Cell(index);
            float px = pillX.Update(targetCell.X, this);
            var activeRect = new RectangleF(px, targetCell.Y, targetCell.Width, targetCell.Height);
            Surface.DrawCard(g, activeRect, S(6), s, 0f, false, Theme.Card, Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(26, 255, 255, 255));
            Surface.FillRound(g, new RectangleF(activeRect.X + activeRect.Width / 2f - S(8), activeRect.Bottom - S(4), S(16), S(2.5f)), Theme.Accent, S(1.25f));

            for (int i = 0; i < Items.Length; i++)
            {
                var c = Cell(i);
                bool sel = i == index;
                TextRenderer.DrawText(g, Items[i], sel ? Theme.UiSemi(10f) : Font, c, sel ? Theme.Text : i == hover ? Theme.Text : Theme.Sub, Ux.C);
            }
        }
    }

    // Hover-scaling accent swatches with animated spring selection ring
    class SwatchRow : MbControl
    {
        public Color Value = Theme.DefaultAccent;
        public event Action<Color> Picked;
        int hover = -1, down = -1;
        readonly Font fIcon;
        readonly SpringFloat[] scales;
        readonly SpringFloat ringX = new SpringFloat(30f, 0.25f);
        int Count => Theme.Presets.Length + 1;

        public SwatchRow(float scale) : base(scale)
        {
            Height = S(36);
            Cursor = Cursors.Hand;
            fIcon = new Font(Theme.IconFont, 10f);
            scales = new SpringFloat[Count];
            for (int i = 0; i < Count; i++) { scales[i] = new SpringFloat(32f, 0.004f); scales[i].Snap(1f); }
        }

        Rectangle Cell(int i) => new Rectangle(i * S(36), 0, S(36), S(36));
        int CustomIndex => Theme.Presets.Length;
        bool IsPreset => Array.Exists(Theme.Presets, p => p.ToArgb() == Value.ToArgb());
        int SelectedIndex
        {
            get
            {
                for (int i = 0; i < Theme.Presets.Length; i++)
                    if (Theme.Presets[i].ToArgb() == Value.ToArgb()) return i;
                return CustomIndex;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            int selIdx = SelectedIndex;
            var selCell = Cell(selIdx);
            float rx = ringX.Update(selCell.X + selCell.Width / 2f, this);
            float ry = selCell.Y + selCell.Height / 2f;

            // Animated gliding selection ring
            Theme.Disc(g, new PointF(rx, ry), S(15.2f), Theme.Text);
            Theme.Disc(g, new PointF(rx, ry), S(13.2f), BackColor);

            for (int i = 0; i < Count; i++)
            {
                var c = Cell(i);
                var center = new PointF(c.X + c.Width / 2f, c.Y + c.Height / 2f);
                bool custom = i == CustomIndex;
                Color col = custom ? (IsPreset ? Theme.Card : Value) : Theme.Presets[i];

                float targetScale = i == down ? 0.92f : (i == hover ? 1.15f : 1f);
                float sc = scales[i].Update(targetScale, this);

                if (i == hover && i != selIdx)
                {
                    Theme.Disc(g, center, S(14.5f), Theme.Border);
                    Theme.Disc(g, center, S(13.0f), BackColor);
                }

                float r = S(11f) * sc;
                Theme.Disc(g, center, r, col);
                // Subtle top catch-light on color disc
                g.DrawArc(Surface.Pen(Color.FromArgb(65, 255, 255, 255), Math.Max(1f, s)), center.X - r + 0.5f, center.Y - r + 0.5f, r * 2f - 1f, r * 2f - 1f, 200, 140);
                if (custom && IsPreset)
                {
                    g.DrawEllipse(Surface.Pen(Theme.Border, Math.Max(1f, s)), center.X - r, center.Y - r, r * 2f, r * 2f);
                    TextRenderer.DrawText(g, "\uE710", fIcon, c, i == hover ? Theme.Text : Theme.Sub, Ux.C);
                }
            }
        }

        int Hit(Point p) { for (int i = 0; i < Count; i++) if (Cell(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = Hit(e.Location); Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int d = down; down = -1;
            int h = Hit(e.Location);
            if (h < 0 || h != d || e.Button != MouseButtons.Left) { Invalidate(); return; }
            if (h < CustomIndex) { Value = Theme.Presets[h]; Invalidate(); Picked?.Invoke(Value); return; }
            using (var dlg = new ColorDialog { Color = Value, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                Value = Color.FromArgb(255, dlg.Color);
                Invalidate();
                Picked?.Invoke(Value);
            }
        }
    }
}

namespace Minibar
{
    // Momentum smooth scrolling + slim rounded auto-fading overlay scrollbar.
    // Touchpad pixel deltas follow 1:1; mouse wheel notches glide smoothly via Motion (0% CPU when idle).
    sealed class SmoothScroller : IDisposable
    {
        readonly Control owner;
        readonly Func<int> max;
        readonly SpringFloat posSpring = new SpringFloat(22f, 0.35f);
        readonly SpringFloat barWidth = new SpringFloat(28f, 0.08f);
        readonly TweenFloat barAlpha = new TweenFloat(200f);
        readonly Timer fadeOutTimer = new Timer { Interval = 900 };
        float target;
        bool barVisible;

        public event Action Scrolled;

        public SmoothScroller(Control c, Func<int> maxScroll)
        {
            owner = c;
            max = maxScroll;
            posSpring.Snap(0f);
            barWidth.Snap(3f);
            barAlpha.Snap(0f);
            fadeOutTimer.Tick += (o, e) =>
            {
                fadeOutTimer.Stop();
                if (!drag && !barHover)
                {
                    barVisible = false;
                    owner?.Invalidate();
                }
            };
        }

        public int Value => (int)Math.Round(posSpring.Value);

        float Clamp(float v) => Math.Max(0f, Math.Min(Math.Max(0, max()), v));

        void WakeBar()
        {
            if (!HasBar) return;
            barVisible = true;
            fadeOutTimer.Stop();
            if (!drag && !barHover && Motion.CanAnimateOwner(owner))
                fadeOutTimer.Start();
        }

        public void Wheel(int delta, float pixelsPerNotch)
        {
            WakeBar();
            if (!Motion.CanAnimateOwner(owner) || Math.Abs(delta) < 120)
            {
                // Touchpad pixel deltas or SmoothUi off: crisp 1:1 tracking
                target = Clamp(posSpring.Value - delta * pixelsPerNotch / 120f);
                posSpring.Snap(target);
                Scrolled?.Invoke();
                owner.Invalidate();
                owner.Update();
                return;
            }
            target = Clamp(target - delta * pixelsPerNotch / 120f);
            posSpring.Update(target, owner);
            Scrolled?.Invoke();
            owner.Invalidate();
        }

        public Func<float, int> S = v => (int)Math.Round(v);
        bool drag, barHover;
        int grab;
        public bool Dragging => drag;
        int ContentH => Math.Max(0, max()) + owner.Height;
        bool HasBar => max() > 0;
        Rectangle Zone => new Rectangle(owner.Width - S(12), 0, S(12), owner.Height);

        Rectangle Thumb()
        {
            int h = owner.Height, th = Math.Max(S(28), (int)((long)h * h / Math.Max(1, ContentH)));
            int ty = (int)((long)(h - th) * Value / Math.Max(1, max()));
            return new Rectangle(owner.Width - S(12), ty, S(12), th);
        }

        public void DrawBar(Graphics g)
        {
            // Keep spring target fed from OnPaint while gliding
            if (posSpring.IsAnimating)
            {
                posSpring.Update(target, owner);
                Scrolled?.Invoke();
            }

            if (!HasBar) return;
            bool active = drag || barHover || barVisible || posSpring.IsAnimating;
            float alpha = barAlpha.Update(active ? (drag || barHover ? 1f : 0.72f) : 0f, active ? 110f : 260f, owner);
            if (alpha <= 0.015f) return;

            var t = Thumb();
            bool big = drag || barHover;
            float w = barWidth.Update(big ? S(6f) : S(3.2f), owner);
            Color baseCol = big ? Theme.Sub : Theme.Mix(Theme.Border, Theme.Sub, 0.35f);
            Color col = Color.FromArgb((int)Math.Round(255 * alpha), baseCol);
            Surface.FillRound(g, new RectangleF(owner.Width - S(2) - w, t.Y + S(2), w, Math.Max(S(16), t.Height - S(4))), col, w / 2f);
        }

        void DragTo(int y)
        {
            var t = Thumb();
            float f = Math.Max(0f, Math.Min(1f, (y - grab) / (float)Math.Max(1, owner.Height - t.Height)));
            target = Clamp(f * max());
            posSpring.Snap(target);
            Scrolled?.Invoke();
            owner.Invalidate();
            owner.Update();
        }

        public bool MouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !HasBar || !Zone.Contains(e.Location)) return false;
            var t = Thumb();
            grab = t.Contains(e.Location) ? e.Y - t.Y : t.Height / 2;
            drag = true;
            WakeBar();
            owner.Capture = true;
            DragTo(e.Y);
            return true;
        }

        public bool MouseMove(MouseEventArgs e)
        {
            if (drag) { DragTo(e.Y); return true; }
            bool on = HasBar && Zone.Contains(e.Location);
            if (on != barHover)
            {
                barHover = on;
                if (on) { barVisible = true; fadeOutTimer.Stop(); }
                else if (barVisible && Motion.CanAnimateOwner(owner)) fadeOutTimer.Start();
                owner.Invalidate();
            }
            return on;
        }

        public bool MouseUp(MouseEventArgs e)
        {
            if (!drag) return false;
            drag = false;
            owner.Capture = false;
            barHover = HasBar && Zone.Contains(e.Location);
            if (!barHover && Motion.CanAnimateOwner(owner)) fadeOutTimer.Start();
            owner.Invalidate();
            return true;
        }

        public void Leave()
        {
            if (barHover && !drag)
            {
                barHover = false;
                if (barVisible && Motion.CanAnimateOwner(owner)) fadeOutTimer.Start();
                owner.Invalidate();
            }
        }

        public void CaptureLost() { if (drag && !owner.Capture) { drag = false; owner.Invalidate(); } }

        public void Fit()
        {
            float t = Clamp(target), p = Clamp(posSpring.Value);
            if (Math.Abs(t - target) > 0.01f || Math.Abs(p - posSpring.Value) > 0.01f)
            {
                target = t;
                posSpring.Snap(p);
                Scrolled?.Invoke();
                owner.Invalidate();
            }
        }

        public void JumpTo(int v)
        {
            target = Clamp(v);
            posSpring.Snap(target);
            Scrolled?.Invoke();
            owner.Invalidate();
        }

        public void Dispose()
        {
            fadeOutTimer.Stop();
            fadeOutTimer.Dispose();
            posSpring.Snap(target);
            barWidth.Snap(3f);
            barAlpha.Snap(0f);
        }
    }
}
