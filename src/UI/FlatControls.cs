using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FloatingBall.UI
{
    /// <summary>
    /// 自绘扁平控件的基类：双缓冲、跟踪悬停 / 按下、底色沿用父容器（卡片或窗口）。
    /// 颜色一律在绘制时取 ThemeManager.Current，换配色只需重绘。
    /// </summary>
    public abstract class FlatControl : Control
    {
        private bool _hover;
        private bool _pressed;

        protected FlatControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = ThemeFonts.Ui(9f);
        }

        protected bool IsHover
        {
            get { return _hover; }
        }

        protected bool IsPressed
        {
            get { return _pressed; }
        }

        protected static Theme T
        {
            get { return ThemeManager.Current; }
        }

        /// <summary>有键盘焦点且系统要求显示焦点提示时画焦点环。</summary>
        protected bool ShowFocusRing
        {
            get { return Focused && ShowFocusCues; }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                if (CanFocus && GetStyle(ControlStyles.Selectable))
                {
                    Focus();
                }
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        /// <summary>
        /// 控件的灰色填充：由所在底色往正文色方向加深一点，放在白色卡片上和放在窗口底色上都看得出。
        /// </summary>
        protected Color Fill(bool hover)
        {
            Theme t = T;
            double k = t.Dark ? (hover ? 0.21 : 0.13) : (hover ? 0.115 : 0.065);
            return Theme.Blend(BackColor, t.Label, k);
        }

        /// <summary>禁用时把颜色往底色方向褪 55%。</summary>
        protected Color Dim(Color c)
        {
            return Enabled ? c : Theme.Blend(c, BackColor, 0.55);
        }

        protected void DrawFocusRing(Graphics g, RectangleF r, float radius)
        {
            if (ShowFocusRing)
            {
                Shapes.StrokeRound(g, Theme.WithAlpha(T.Accent, 150), 2f,
                    new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), radius);
            }
        }

        protected static TextFormatFlags CenterText
        {
            get
            {
                return TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                       TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            }
        }
    }

    public enum ButtonKind
    {
        /// <summary>强调色填充，白字。</summary>
        Primary,
        /// <summary>浅灰填充，正文色字。</summary>
        Secondary,
        /// <summary>浅灰填充，红字（删除）。</summary>
        Destructive,
        /// <summary>无填充，强调色字（文字链接）。</summary>
        Plain
    }

    /// <summary>圆角扁平按钮，可作窗体的 AcceptButton / CancelButton。</summary>
    public sealed class FlatButton : FlatControl, IButtonControl
    {
        private ButtonKind _kind = ButtonKind.Secondary;
        private DialogResult _dialogResult = DialogResult.None;

        public FlatButton()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(100, 30);
            Cursor = Cursors.Hand;
        }

        public ButtonKind Kind
        {
            get { return _kind; }
            set { _kind = value; Invalidate(); }
        }

        public DialogResult DialogResult
        {
            get { return _dialogResult; }
            set { _dialogResult = value; }
        }

        public void NotifyDefault(bool value)
        {
        }

        public void PerformClick()
        {
            if (Enabled && Visible)
            {
                OnClick(EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Form form = FindForm();
            if (form != null && _dialogResult != DialogResult.None)
            {
                form.DialogResult = _dialogResult;
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Enter || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                PerformClick();
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space)
            {
                e.Handled = true;
                PerformClick();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Theme t = T;
            Color fill;
            Color text;
            switch (_kind)
            {
                case ButtonKind.Primary:
                    fill = IsPressed ? t.AccentPressed : (IsHover ? t.AccentHover : t.Accent);
                    text = t.OnAccent;
                    break;
                case ButtonKind.Plain:
                    fill = IsPressed ? Fill(true) : (IsHover ? Fill(false) : BackColor);
                    text = t.Accent;
                    break;
                default:
                    fill = IsPressed ? Theme.Blend(Fill(true), t.Label, 0.06) : Fill(IsHover);
                    text = _kind == ButtonKind.Destructive ? t.Red : t.Label;
                    break;
            }
            if (fill != BackColor)
            {
                Shapes.FillRound(g, Dim(fill), r, 7f);
            }
            DrawFocusRing(g, r, 7f);
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), Dim(text), CenterText);
        }
    }

    /// <summary>iOS 风格开关。</summary>
    public sealed class ToggleSwitch : FlatControl
    {
        private bool _checked;
        private float _position;
        private readonly Timer _animation;

        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(40, 24);
            Cursor = Cursors.Hand;
            _animation = new Timer();
            _animation.Interval = 15;
            _animation.Tick += delegate(object s, EventArgs e)
            {
                float target = _checked ? 1f : 0f;
                float step = 0.2f;
                _position = Math.Abs(target - _position) <= step ? target : _position + (target > _position ? step : -step);
                if (_position == target)
                {
                    _animation.Stop();
                }
                Invalidate();
            };
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value)
                {
                    return;
                }
                _checked = value;
                if (IsHandleCreated && Visible)
                {
                    _animation.Start();
                }
                else
                {
                    _position = value ? 1f : 0f;
                    Invalidate();
                }
                EventHandler handler = CheckedChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Checked = !Checked;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space)
            {
                Checked = !Checked;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color off = t.Dark ? Color.FromArgb(72, 72, 76) : Color.FromArgb(222, 222, 226);
            Shapes.FillRound(g, Dim(Theme.Blend(off, t.Accent, _position)), track, track.Height / 2f);
            DrawFocusRing(g, track, track.Height / 2f);

            float knob = Height - 5f;
            float x = 2.5f + _position * (Width - 5f - knob);
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
            {
                g.FillEllipse(shadow, x, 3.2f, knob, knob);
            }
            using (SolidBrush brush = new SolidBrush(Dim(Color.White)))
            {
                g.FillEllipse(brush, x, 2.5f, knob, knob);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animation.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>可勾选的胶囊标签：勾选时强调色填充白字，未勾选时浅灰底。用于节日多选。</summary>
    public sealed class PillToggle : FlatControl
    {
        private bool _checked;

        public event EventHandler CheckedChanged;

        public PillToggle()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(64, 28);
            Cursor = Cursors.Hand;
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value)
                {
                    return;
                }
                _checked = value;
                Invalidate();
                EventHandler handler = CheckedChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Checked = !Checked;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space)
            {
                Checked = !Checked;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color fill = _checked ? (IsHover ? t.AccentHover : t.Accent) : Fill(IsHover);
            Shapes.FillRound(g, Dim(fill), r, r.Height / 2f);
            DrawFocusRing(g, r, r.Height / 2f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height),
                Dim(_checked ? t.OnAccent : t.Label), CenterText);
        }
    }

    /// <summary>扁平滑块：细轨道，左侧强调色，白色圆形滑钮。</summary>
    public sealed class FlatSlider : FlatControl
    {
        private const float Knob = 20f;
        private int _minimum;
        private int _maximum = 100;
        private int _value;
        private int _step = 1;
        private bool _dragging;

        public event EventHandler ValueChanged;

        public FlatSlider()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(240, 26);
        }

        public int Minimum
        {
            get { return _minimum; }
            set { _minimum = value; Value = _value; Invalidate(); }
        }

        public int Maximum
        {
            get { return _maximum; }
            set { _maximum = value; Value = _value; Invalidate(); }
        }

        /// <summary>取值按 Minimum 起每 Step 一格对齐，键盘和滚轮也按 Step 走。</summary>
        public int Step
        {
            get { return _step; }
            set { _step = Math.Max(1, value); }
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int v = Math.Max(_minimum, Math.Min(_maximum, value));
                v = _minimum + (int)Math.Round((v - _minimum) / (double)_step) * _step;
                v = Math.Min(_maximum, v);
                if (v == _value)
                {
                    return;
                }
                _value = v;
                Invalidate();
                EventHandler handler = ValueChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        private float Ratio
        {
            get { return _maximum <= _minimum ? 0f : (_value - _minimum) / (float)(_maximum - _minimum); }
        }

        private void SetFromX(int x)
        {
            float left = Knob / 2f;
            float width = Width - Knob;
            float ratio = width <= 0 ? 0f : Math.Max(0f, Math.Min(1f, (x - left) / width));
            Value = _minimum + (int)Math.Round(ratio * (_maximum - _minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                Capture = true;
                SetFromX(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                SetFromX(e.X);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            Capture = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Value += e.Delta > 0 ? _step : -_step;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Down:
                    Value -= _step;
                    break;
                case Keys.Right:
                case Keys.Up:
                    Value += _step;
                    break;
                case Keys.PageDown:
                    Value -= _step * 5;
                    break;
                case Keys.PageUp:
                    Value += _step * 5;
                    break;
                case Keys.Home:
                    Value = _minimum;
                    break;
                case Keys.End:
                    Value = _maximum;
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            float cy = Height / 2f;
            float left = Knob / 2f;
            float width = Width - Knob;
            float x = left + Ratio * width;
            Color track = t.Dark ? Color.FromArgb(72, 72, 76) : Color.FromArgb(222, 222, 226);
            Shapes.FillRound(g, Dim(track), new RectangleF(left, cy - 2f, width, 4f), 2f);
            Shapes.FillRound(g, Dim(t.Accent), new RectangleF(left, cy - 2f, x - left, 4f), 2f);

            RectangleF knob = new RectangleF(x - Knob / 2f, cy - Knob / 2f, Knob, Knob);
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(t.Dark ? 90 : 45, 0, 0, 0)))
            {
                g.FillEllipse(shadow, knob.X, knob.Y + 1f, knob.Width, knob.Height);
            }
            using (SolidBrush brush = new SolidBrush(Dim(Color.White)))
            {
                g.FillEllipse(brush, knob);
            }
            if (!t.Dark)
            {
                using (Pen pen = new Pen(Color.FromArgb(30, 0, 0, 0), 0.8f))
                {
                    g.DrawEllipse(pen, knob);
                }
            }
            if (ShowFocusRing)
            {
                using (Pen ring = new Pen(Theme.WithAlpha(t.Accent, 150), 2f))
                {
                    g.DrawEllipse(ring, knob.X - 1.5f, knob.Y - 1.5f, knob.Width + 3f, knob.Height + 3f);
                }
            }
        }
    }

    /// <summary>分段控件：灰色轨道 + 选中段白色滑块（深色模式为灰色）。</summary>
    public sealed class SegmentedControl : FlatControl
    {
        private string[] _items = new string[0];
        private int _selected;
        private int _hoverIndex = -1;

        public event EventHandler SelectedIndexChanged;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Size = new Size(200, 28);
        }

        public string[] Items
        {
            get { return _items; }
            set
            {
                _items = value ?? new string[0];
                if (_selected >= _items.Length)
                {
                    _selected = 0;
                }
                Invalidate();
            }
        }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int v = Math.Max(0, Math.Min(_items.Length - 1, value));
                if (v == _selected)
                {
                    return;
                }
                _selected = v;
                Invalidate();
                EventHandler handler = SelectedIndexChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        private int IndexAt(int x)
        {
            if (_items.Length == 0)
            {
                return -1;
            }
            return Math.Max(0, Math.Min(_items.Length - 1, x * _items.Length / Math.Max(1, Width)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexAt(e.X);
            if (index != _hoverIndex)
            {
                _hoverIndex = index;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left)
            {
                int index = IndexAt(e.X);
                if (index >= 0)
                {
                    SelectedIndex = index;
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left)
            {
                SelectedIndex = _selected - 1;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right)
            {
                SelectedIndex = _selected + 1;
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            RectangleF track = new RectangleF(0, 0, Width, Height);
            Color trackColor = Fill(false);
            Shapes.FillRound(g, Dim(trackColor), track, 8f);
            int n = _items.Length;
            if (n == 0)
            {
                return;
            }
            float w = Width / (float)n;
            for (int i = 0; i < n; i++)
            {
                RectangleF seg = new RectangleF(i * w + 2f, 2f, w - 4f, Height - 4f);
                if (i == _selected)
                {
                    if (!t.Dark)
                    {
                        Shapes.FillRound(g, Color.FromArgb(28, 0, 0, 0), new RectangleF(seg.X, seg.Y + 0.8f, seg.Width, seg.Height), 6.5f);
                    }
                    Shapes.FillRound(g, Dim(t.Thumb), seg, 6.5f);
                }
                else if (i == _hoverIndex && Enabled)
                {
                    Shapes.FillRound(g, Fill(true), seg, 6.5f);
                }
                else if (i > 0 && i - 1 != _selected && i - 1 != _hoverIndex)
                {
                    using (Pen pen = new Pen(Theme.Blend(trackColor, t.SecondaryLabel, 0.35)))
                    {
                        g.DrawLine(pen, i * w, Height * 0.28f, i * w, Height * 0.72f);
                    }
                }
                TextRenderer.DrawText(g, _items[i], Font, Rectangle.Round(new RectangleF(i * w, 0, w, Height)),
                    Dim(t.Label), CenterText);
            }
            DrawFocusRing(g, track, 8f);
        }
    }

    /// <summary>强调色色板：一排圆点，选中的带白色内点和外圈。</summary>
    public sealed class AccentPicker : FlatControl
    {
        private const int Dot = 20;
        private const int Gap = 12;
        private string _selected = Theme.Accents[0].Key;
        private int _hoverIndex = -1;
        private readonly ToolTip _tip = new ToolTip();

        public event EventHandler SelectedKeyChanged;

        public AccentPicker()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(Theme.Accents.Length * (Dot + Gap) - Gap + 8, Dot + 10);
        }

        public string SelectedKey
        {
            get { return _selected; }
            set
            {
                string key = Theme.FindAccent(value).Key;
                if (key == _selected)
                {
                    return;
                }
                _selected = key;
                Invalidate();
                EventHandler handler = SelectedKeyChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        private int IndexAt(Point p)
        {
            for (int i = 0; i < Theme.Accents.Length; i++)
            {
                if (DotRect(i).Contains(p.X, p.Y))
                {
                    return i;
                }
            }
            return -1;
        }

        private RectangleF DotRect(int i)
        {
            return new RectangleF(4 + i * (Dot + Gap), (Height - Dot) / 2f, Dot, Dot);
        }

        private int SelectedIndex
        {
            get
            {
                for (int i = 0; i < Theme.Accents.Length; i++)
                {
                    if (Theme.Accents[i].Key == _selected)
                    {
                        return i;
                    }
                }
                return 0;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexAt(e.Location);
            if (index != _hoverIndex)
            {
                _hoverIndex = index;
                _tip.SetToolTip(this, index >= 0 ? Theme.Accents[index].Name : "");
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverIndex = -1;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int index = IndexAt(e.Location);
            if (index >= 0)
            {
                SelectedKey = Theme.Accents[index].Key;
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int n = Theme.Accents.Length;
            if (e.KeyCode == Keys.Left)
            {
                SelectedKey = Theme.Accents[(SelectedIndex + n - 1) % n].Key;
            }
            else if (e.KeyCode == Keys.Right)
            {
                SelectedKey = Theme.Accents[(SelectedIndex + 1) % n].Key;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            for (int i = 0; i < Theme.Accents.Length; i++)
            {
                Color c = t.Dark ? Theme.Accents[i].Dark : Theme.Accents[i].Light;
                RectangleF r = DotRect(i);
                bool selected = Theme.Accents[i].Key == _selected;
                if (selected || i == _hoverIndex)
                {
                    using (Pen ring = new Pen(selected ? c : Theme.WithAlpha(c, 110), 2f))
                    {
                        g.DrawEllipse(ring, r.X - 3f, r.Y - 3f, r.Width + 6f, r.Height + 6f);
                    }
                }
                using (SolidBrush brush = new SolidBrush(c))
                {
                    g.FillEllipse(brush, r);
                }
                if (selected)
                {
                    using (SolidBrush dot = new SolidBrush(Color.White))
                    {
                        g.FillEllipse(dot, r.X + r.Width / 2f - 3.5f, r.Y + r.Height / 2f - 3.5f, 7f, 7f);
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 圆角卡片容器。自身底色是卡片色，子控件默认沿用；圆角外露出父容器的底色。
    /// Separators 里的 y 坐标处画一条细分隔线（左侧缩进 SeparatorInset）。
    /// </summary>
    public class CardPanel : Panel, IThemed
    {
        private readonly List<int> _separators = new List<int>();

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Radius = 10;
            SeparatorInset = 16;
            BackColor = ThemeManager.Current.CardBack;
        }

        public int Radius { get; set; }
        public int SeparatorInset { get; set; }

        public List<int> Separators
        {
            get { return _separators; }
        }

        public virtual void ApplyTheme(Theme theme)
        {
            BackColor = theme.CardBack;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : ThemeManager.Current.WindowBack);
            Shapes.Smooth(g);
            Shapes.FillRound(g, BackColor, new RectangleF(0, 0, Width, Height), Radius);
            using (Pen pen = new Pen(ThemeManager.Current.Separator))
            {
                foreach (int y in _separators)
                {
                    g.DrawLine(pen, SeparatorInset, y, Width - SeparatorInset, y);
                }
            }
        }
    }

    public enum LabelTone
    {
        Primary,
        Secondary,
        Tertiary,
        Accent,
        Red
    }

    /// <summary>文字色按语气取当前配色，换配色只需重绘。底色沿用父容器。</summary>
    public sealed class ThemedLabel : Label
    {
        private LabelTone _tone = LabelTone.Primary;

        public ThemedLabel()
        {
            UseMnemonic = false;
            AutoSize = true;
        }

        public LabelTone Tone
        {
            get { return _tone; }
            set { _tone = value; Invalidate(); }
        }

        public override Color ForeColor
        {
            get
            {
                Theme t = ThemeManager.Current;
                switch (_tone)
                {
                    case LabelTone.Secondary: return t.SecondaryLabel;
                    case LabelTone.Tertiary: return t.TertiaryLabel;
                    case LabelTone.Accent: return t.Accent;
                    case LabelTone.Red: return t.Red;
                    default: return t.Label;
                }
            }
            set { base.ForeColor = value; }
        }
    }

    /// <summary>圆角输入框：浅灰填充、无边框，获得焦点时显示强调色外环。内部是一个无边框 TextBox。</summary>
    public sealed class RoundedField : FlatControl, IThemed
    {
        private const int EM_SETCUEBANNER = 0x1501;
        private readonly TextBox _box;
        private string _placeholder = "";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam);

        public RoundedField()
        {
            Size = new Size(200, 30);
            Cursor = Cursors.IBeam;
            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.Font = ThemeFonts.Ui(9.5f);
            _box.GotFocus += delegate(object s, EventArgs e) { Invalidate(); };
            _box.LostFocus += delegate(object s, EventArgs e) { Invalidate(); };
            _box.TextChanged += delegate(object s, EventArgs e) { OnTextChanged(e); };
            _box.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (NumbersOnly && !char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                {
                    e.Handled = true;
                }
            };
            _box.HandleCreated += delegate(object s, EventArgs e) { ApplyPlaceholder(); };
            Controls.Add(_box);
            ApplyTheme(ThemeManager.Current);
        }

        public TextBox TextBox
        {
            get { return _box; }
        }

        /// <summary>只允许输入数字。</summary>
        public bool NumbersOnly { get; set; }

        public override string Text
        {
            get { return _box == null ? "" : _box.Text; }
            set { if (_box != null) { _box.Text = value; } }
        }

        public string Placeholder
        {
            get { return _placeholder; }
            set { _placeholder = value ?? ""; ApplyPlaceholder(); }
        }

        public HorizontalAlignment TextAlign
        {
            get { return _box.TextAlign; }
            set { _box.TextAlign = value; }
        }

        private void ApplyPlaceholder()
        {
            if (_box.IsHandleCreated)
            {
                SendMessage(_box.Handle, EM_SETCUEBANNER, (IntPtr)1, _placeholder);
            }
        }

        public void ApplyTheme(Theme theme)
        {
            _box.BackColor = theme.ControlFill;
            _box.ForeColor = theme.Label;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (_box != null)
            {
                _box.SetBounds(10, Math.Max(0, (Height - _box.Height) / 2), Math.Max(10, Width - 20), _box.Height);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _box.Focus();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            _box.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Shapes.FillRound(g, T.ControlFill, r, 7f);
            if (_box.Focused)
            {
                Shapes.StrokeRound(g, Theme.WithAlpha(T.Accent, 170), 2f,
                    new RectangleF(1, 1, Width - 2, Height - 2), 6.5f);
            }
        }
    }

    /// <summary>步进器：「−」「+」两段。</summary>
    public sealed class Stepper : FlatControl
    {
        private int _hoverHalf = -1;

        public event EventHandler Increment;
        public event EventHandler Decrement;

        public Stepper()
        {
            Size = new Size(64, 30);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int half = e.X < Width / 2 ? 0 : 1;
            if (half != _hoverHalf)
            {
                _hoverHalf = half;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverHalf = -1;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            EventHandler handler = e.X < Width / 2 ? Decrement : Increment;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            Shapes.FillRound(g, Fill(false), new RectangleF(0, 0, Width, Height), 7f);
            float half = Width / 2f;
            if (_hoverHalf >= 0)
            {
                Shapes.FillRound(g, IsPressed ? Theme.Blend(Fill(true), t.Label, 0.06) : Fill(true),
                    new RectangleF(_hoverHalf * half + 2f, 2f, half - 4f, Height - 4f), 5.5f);
            }
            using (Pen divider = new Pen(Theme.Blend(Fill(false), t.SecondaryLabel, 0.35)))
            {
                g.DrawLine(divider, half, Height * 0.28f, half, Height * 0.72f);
            }
            using (Pen pen = new Pen(t.Label, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cy = Height / 2f;
                float c1 = half / 2f;
                float c2 = half + half / 2f;
                g.DrawLine(pen, c1 - 5f, cy, c1 + 5f, cy);
                g.DrawLine(pen, c2 - 5f, cy, c2 + 5f, cy);
                g.DrawLine(pen, c2, cy - 5f, c2, cy + 5f);
            }
        }
    }

    /// <summary>
    /// 扁平下拉框：收起时整块自绘（圆角浅灰底 + 文字 + 下箭头），下拉列表逐项自绘，
    /// 选中项强调色底白字；列表的滚动条跟随深浅色。
    /// </summary>
    public sealed class ThemedComboBox : ComboBox, IThemed
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMBOBOXINFO
        {
            public int cbSize;
            public RECT rcItem;
            public RECT rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndItem;
            public IntPtr hwndList;
        }

        [DllImport("user32.dll")]
        private static extern bool GetComboBoxInfo(IntPtr hwnd, ref COMBOBOXINFO info);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        private bool _hover;

        public ThemedComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            Font = ThemeFonts.Ui(9f);
            ItemHeight = 22;
            MaxDropDownItems = 14;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ApplyTheme(ThemeManager.Current);
        }

        public void ApplyTheme(Theme theme)
        {
            BackColor = theme.CardBack;
            ForeColor = theme.Label;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnDropDown(EventArgs e)
        {
            base.OnDropDown(e);
            try
            {
                COMBOBOXINFO info = new COMBOBOXINFO();
                info.cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO));
                if (GetComboBoxInfo(Handle, ref info) && info.hwndList != IntPtr.Zero)
                {
                    SetWindowTheme(info.hwndList, ThemeManager.Current.Dark ? "DarkMode_Explorer" : "Explorer", null);
                }
            }
            catch (Exception)
            {
            }
            Invalidate();
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme t = ThemeManager.Current;
            g.Clear(Parent != null ? Parent.BackColor : t.CardBack);
            Shapes.Smooth(g);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Color fill = _hover || DroppedDown ? t.ControlFillHover : t.ControlFill;
            if (!Enabled)
            {
                fill = Theme.Blend(fill, t.CardBack, 0.5);
            }
            Shapes.FillRound(g, fill, r, 7f);
            if (Focused && ShowFocusCues)
            {
                Shapes.StrokeRound(g, Theme.WithAlpha(t.Accent, 150), 2f, new RectangleF(1, 1, Width - 2, Height - 2), 6.5f);
            }
            string text = SelectedIndex >= 0 ? GetItemText(SelectedItem) : "";
            TextRenderer.DrawText(g, text, Font, new Rectangle(9, 0, Width - 30, Height),
                Enabled ? t.Label : t.TertiaryLabel,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            Shapes.Chevron(g, Enabled ? t.SecondaryLabel : t.TertiaryLabel,
                new PointF(Width - 14f, Height / 2f + 0.5f), 8f, 2, 1.6f);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0)
            {
                return;
            }
            Theme t = ThemeManager.Current;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush back = new SolidBrush(selected ? t.Accent : t.CardBack))
            {
                e.Graphics.FillRectangle(back, e.Bounds);
            }
            Rectangle text = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 10, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text,
                selected ? t.OnAccent : t.Label,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>左右翻页的 V 形小按钮，悬停时出现圆角浅灰底。</summary>
    public sealed class ChevronButton : FlatControl
    {
        public ChevronButton()
        {
            Size = new Size(28, 28);
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        /// <summary>-1 向左，1 向右。</summary>
        public int Direction { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            if (IsHover && Enabled)
            {
                Shapes.FillRound(g, Fill(IsPressed), new RectangleF(1, 1, Width - 2, Height - 2), 8f);
            }
            Shapes.Chevron(g, Enabled ? t.Accent : t.TertiaryLabel,
                new PointF(Width / 2f, Height / 2f), 12f, Direction < 0 ? -1 : 1, 2f);
        }
    }
}
