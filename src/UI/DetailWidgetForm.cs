using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 倒计时明细卡片（绘制见 DetailCard）。同一个类有两种用法，外观和功能完全一样：
    /// - 常驻小组件：放在桌面上，可拖动摆放；
    /// - 悬停弹出（popup 模式）：鼠标停在悬浮球上时弹在球旁边，鼠标可以移进去操作，离开后由悬浮球收起。
    ///   不能拖；点图钉发 PinHereRequested（编排层把常驻小组件固定在这个位置）。
    /// 共同功能：
    /// - 右上角图钉：固定后始终置顶（TopMost），否则和普通窗口一样会被盖住；
    /// - 放大镜：鼠标停在某一行，这一行放大突出显示；
    /// - 底部「添加自定义目标」：发 AddTargetRequested，由编排层打开自定义目标窗；
    /// - 透明度两档：鼠标不在上面时用 idle，停在上面（或拖动中）时用 active。
    /// 分层窗口（逐像素 alpha，圆角和投影由位图提供），不抢焦点、不进任务栏和 Alt+Tab。
    /// 只负责显示与事件，不直接改配置。
    /// </summary>
    public sealed class DetailWidgetForm : Form
    {
        private const int SWP_NOSIZE = 0x0001;
        private const int SWP_NOMOVE = 0x0002;
        private const int SWP_NOACTIVATE = 0x0010;
        private const int BallGap = 8;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);

        /// <summary>放大镜动画：每帧 15ms，每帧进度走 0.2，约 75ms 放大到位。</summary>
        private const float ZoomStep = 0.2f;

        private readonly DetailCard _card = new DetailCard();
        private readonly LayeredWindowHelper _surface = new LayeredWindowHelper();
        private readonly EventHandler _themeHandler;
        private readonly Timer _zoomTimer;
        private double _idleOpacity = 0.9;
        private double _activeOpacity = 1.0;
        private bool _mouseInside;
        private bool _dragging;
        private Point _dragOffset;
        private int _maxHeight;
        private readonly bool _popup;
        private Rectangle _anchor;

        public event EventHandler<ValueEventArgs<bool>> PinnedChanged;
        public event EventHandler AddTargetRequested;
        public event EventHandler<ValueEventArgs<Point>> MovedByUser;
        /// <summary>弹出模式下点了图钉：请求把常驻小组件固定在这个窗口位置。</summary>
        public event EventHandler<ValueEventArgs<Point>> PinHereRequested;

        public DetailWidgetForm()
            : this(false)
        {
        }

        /// <param name="popup">true 为悬停弹出模式。</param>
        public DetailWidgetForm(bool popup)
        {
            _popup = popup;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = popup;
            Text = "倒计时明细";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            _card.WidgetChrome = true;
            _card.SetData(DetailCard.DefaultTitle, DetailTable.Placeholder());
            _maxHeight = Screen.PrimaryScreen.WorkingArea.Height - 24;
            _card.Measure(_maxHeight);
            Size = _card.WindowSize;
            Render();
            _themeHandler = delegate(object s, EventArgs e) { Render(); Push(); };
            ThemeManager.Changed += _themeHandler;
            _zoomTimer = new Timer();
            _zoomTimer.Interval = 15;
            _zoomTimer.Tick += delegate(object s, EventArgs e) { StepZoom(); };
        }

        /// <summary>
        /// 放大镜走一帧：悬停行的进度往 1 走，其余往 0 走，步长相同，
        /// 所以所有行的进度之和不会超过 1（卡片里预留的高度够用，卡片尺寸不变）。全部到位后停表。
        /// </summary>
        public bool StepZoom()
        {
            float[] zoom = _card.Zoom;
            bool moving = false;
            for (int r = 0; r < zoom.Length; r++)
            {
                float target = r == _card.HoverRow ? 1f : 0f;
                if (zoom[r] < target)
                {
                    zoom[r] = Math.Min(target, zoom[r] + ZoomStep);
                }
                else if (zoom[r] > target)
                {
                    zoom[r] = Math.Max(target, zoom[r] - ZoomStep);
                }
                if (zoom[r] != target)
                {
                    moving = true;
                }
            }
            if (!moving)
            {
                _zoomTimer.Stop();
            }
            Render();
            Push();
            return moving;
        }

        private void StartZoom()
        {
            if (IsHandleCreated && Visible)
            {
                _zoomTimer.Start();
            }
            else
            {
                // 看不见时不播动画，直接到位。
                while (StepZoom())
                {
                }
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED;
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE：点击也不抢焦点
                return cp;
            }
        }

        public bool Pinned
        {
            get { return _card.Pinned; }
        }

        public bool IsPopup
        {
            get { return _popup; }
        }

        /// <summary>卡片（不含投影）在屏幕上的矩形。</summary>
        public Rectangle CardScreenBounds
        {
            get { return CardBounds(); }
        }

        /// <summary>按着图钉 / 添加按钮或正在拖动：这时不能收起。</summary>
        public bool IsBusy
        {
            get { return _dragging || _card.PressedPart != DetailCardPart.None; }
        }

        /// <summary>
        /// 弹出模式：按悬浮球的屏幕矩形定位，卡片在球下方居中，下方放不下改上方，最后夹进工作区；
        /// 行太多时按上下两侧较宽裕的那边能放下的高度少画几行。每次弹出都从「没有悬停行」开始。
        /// </summary>
        public void ShowNear(Rectangle ball)
        {
            _anchor = ball;
            bool wasVisible = Visible;
            if (!wasVisible)
            {
                _mouseInside = false;
                _card.HoverRow = -1;
                _card.HoverPart = DetailCardPart.None;
                _card.PressedPart = DetailCardPart.None;
                for (int i = 0; i < _card.Zoom.Length; i++)
                {
                    _card.Zoom[i] = 0f;
                }
            }
            Rectangle area = Screen.FromRectangle(ball).WorkingArea;
            _maxHeight = Math.Max(area.Bottom - ball.Bottom, ball.Top - area.Top) - BallGap - 4;
            _card.Measure(_maxHeight);
            Size card = _card.CardSize;
            int cx = ball.Left + (ball.Width - card.Width) / 2;
            cx = Math.Max(area.Left + 4, Math.Min(cx, area.Right - card.Width - 4));
            int cy = ball.Bottom + BallGap;
            if (cy + card.Height > area.Bottom)
            {
                cy = ball.Top - BallGap - card.Height;
            }
            if (cy < area.Top)
            {
                cy = area.Top;
            }
            Bounds = new Rectangle(new Point(cx - DetailCard.ShadowMargin, cy - DetailCard.ShadowMargin), _card.WindowSize);
            Render();
            if (!IsHandleCreated)
            {
                CreateHandle();
            }
            Push();
            if (!wasVisible)
            {
                Show();
                Push();
            }
        }

        /// <summary>弹出模式：收起。</summary>
        public void HidePopup()
        {
            _zoomTimer.Stop();
            _card.PressedPart = DetailCardPart.None;
            if (Visible)
            {
                Hide();
            }
        }

        public DetailCard Card
        {
            get { return _card; }
        }

        /// <summary>固定 = 始终置顶。由编排层按配置调用，不触发 PinnedChanged。</summary>
        public void SetPinned(bool pinned)
        {
            _card.Pinned = pinned;
            TopMost = pinned;
            Render();
            Push();
        }

        public void SetOpacity(double idle, double active)
        {
            _idleOpacity = Clamp(idle);
            _activeOpacity = Clamp(active);
            Push();
        }

        private static double Clamp(double v)
        {
            return Math.Max(0.1, Math.Min(1.0, v));
        }

        public void SetResult(CountdownResult result)
        {
            _card.SetData(DetailCard.DefaultTitle, DetailTable.From(result));
            Relayout();
        }

        /// <summary>重新测量（行数或所在屏幕变了），保持左上角不动并收回工作区；弹出模式按球重新定位。</summary>
        private void Relayout()
        {
            if (_popup)
            {
                if (Visible)
                {
                    ShowNear(_anchor);
                }
                else
                {
                    _card.Measure(_maxHeight > 0 ? _maxHeight : Screen.PrimaryScreen.WorkingArea.Height - 24);
                    Size = _card.WindowSize;
                    Render();
                }
                return;
            }
            Rectangle area = WorkArea();
            _maxHeight = area.Height - 24;
            _card.Measure(_maxHeight);
            if (_card.HoverRow >= _card.VisibleRows)
            {
                _card.HoverRow = -1;
            }
            Size = _card.WindowSize;
            Render();
            KeepOnScreen();
            Push();
        }

        /// <summary>放到指定位置（窗口左上角，含投影边距）并显示，不抢焦点。</summary>
        public void ShowAt(Point location)
        {
            Location = location;
            Relayout();
            if (!IsHandleCreated)
            {
                CreateHandle();
            }
            Push();
            if (!Visible)
            {
                Show();
                Push();
            }
        }

        /// <summary>提到其他普通窗口前面，但不激活（不抢键盘焦点）。</summary>
        public void BringToFrontQuietly()
        {
            if (IsHandleCreated && Visible)
            {
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        /// <summary>默认位置：主屏工作区右上角。</summary>
        public Point DefaultLocation()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            return new Point(area.Right - Width + DetailCard.ShadowMargin - 20, area.Top + 20 - DetailCard.ShadowMargin);
        }

        /// <summary>保存的位置能让卡片完整落在某块屏幕的工作区里才算有效。</summary>
        public bool IsValidLocation(Point location)
        {
            Rectangle card = new Rectangle(location.X + DetailCard.ShadowMargin, location.Y + DetailCard.ShadowMargin,
                _card.CardSize.Width, Math.Min(_card.CardSize.Height, 200));
            foreach (Screen screen in Screen.AllScreens)
            {
                if (screen.WorkingArea.Contains(card))
                {
                    return true;
                }
            }
            return false;
        }

        private Rectangle CardBounds()
        {
            return new Rectangle(Left + DetailCard.ShadowMargin, Top + DetailCard.ShadowMargin,
                _card.CardSize.Width, _card.CardSize.Height);
        }

        private Rectangle WorkArea()
        {
            return Screen.FromRectangle(CardBounds()).WorkingArea;
        }

        /// <summary>卡片（不含投影）整体夹进所在屏幕的工作区；有变化返回 true。</summary>
        public bool KeepOnScreen()
        {
            Rectangle card = CardBounds();
            Rectangle area = Screen.FromRectangle(card).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(card.Left, area.Right - card.Width));
            int y = Math.Max(area.Top, Math.Min(card.Top, area.Bottom - card.Height));
            if (x == card.Left && y == card.Top)
            {
                return false;
            }
            Location = new Point(x - DetailCard.ShadowMargin, y - DetailCard.ShadowMargin);
            Push();
            return true;
        }

        private void Render()
        {
            using (Bitmap bmp = _card.Render(ThemeManager.Current))
            {
                _surface.SetBitmap(bmp);
            }
        }

        private void Push()
        {
            if (IsHandleCreated)
            {
                double opacity = _mouseInside || _dragging ? _activeOpacity : _idleOpacity;
                _surface.Update(Handle, Location, (byte)Math.Round(opacity * 255));
            }
        }

        // ---------------- 鼠标 ----------------

        /// <summary>按鼠标位置更新悬停的行 / 按钮，有变化才重画。</summary>
        private void UpdateHover(Point p)
        {
            DetailCardPart part = _card.PartAt(p);
            int row = part == DetailCardPart.Row ? _card.RowAt(p) : -1;
            DetailCardPart hoverPart = part == DetailCardPart.Pin || part == DetailCardPart.Add ? part : DetailCardPart.None;
            Cursor = hoverPart != DetailCardPart.None ? Cursors.Hand : Cursors.Default;
            if (row == _card.HoverRow && hoverPart == _card.HoverPart)
            {
                return;
            }
            bool rowChanged = row != _card.HoverRow;
            _card.HoverRow = row;
            _card.HoverPart = hoverPart;
            if (rowChanged)
            {
                StartZoom();
            }
            else
            {
                Render();
                Push();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _mouseInside = true;
            Push();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragging)
            {
                return;
            }
            _mouseInside = false;
            _card.HoverRow = -1;
            _card.HoverPart = DetailCardPart.None;
            _card.PressedPart = DetailCardPart.None;
            StartZoom();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point screen = PointToScreen(e.Location);
                Location = new Point(screen.X - _dragOffset.X, screen.Y - _dragOffset.Y);
                Push();
                return;
            }
            if (!_mouseInside)
            {
                _mouseInside = true;
            }
            UpdateHover(e.Location);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            DetailCardPart part = _card.PartAt(e.Location);
            if (part == DetailCardPart.Pin || part == DetailCardPart.Add)
            {
                _card.PressedPart = part;
                Render();
                Push();
                return;
            }
            if (part == DetailCardPart.None || _popup)
            {
                return;
            }
            // 常驻小组件：卡片上除了两个按钮，哪里都能按住拖动（弹出的卡片不能拖）。
            _dragging = true;
            _dragOffset = e.Location;
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                KeepOnScreen();
                Relayout();
                EventHandler<ValueEventArgs<Point>> moved = MovedByUser;
                if (moved != null)
                {
                    moved(this, new ValueEventArgs<Point>(Location));
                }
                UpdateHover(PointToClient(Cursor.Position));
                return;
            }
            DetailCardPart pressed = _card.PressedPart;
            _card.PressedPart = DetailCardPart.None;
            if (pressed != DetailCardPart.None && pressed == _card.PartAt(e.Location))
            {
                if (pressed == DetailCardPart.Pin && _popup)
                {
                    // 弹出的卡片点图钉：把常驻小组件固定在这里，弹出的卡片随后由编排层收起。
                    Render();
                    Push();
                    EventHandler<ValueEventArgs<Point>> here = PinHereRequested;
                    if (here != null)
                    {
                        here(this, new ValueEventArgs<Point>(Location));
                    }
                    return;
                }
                if (pressed == DetailCardPart.Pin)
                {
                    SetPinned(!_card.Pinned);
                    EventHandler<ValueEventArgs<bool>> handler = PinnedChanged;
                    if (handler != null)
                    {
                        handler(this, new ValueEventArgs<bool>(_card.Pinned));
                    }
                }
                else if (pressed == DetailCardPart.Add)
                {
                    Render();
                    Push();
                    EventHandler handler = AddTargetRequested;
                    if (handler != null)
                    {
                        handler(this, EventArgs.Empty);
                    }
                    return;
                }
            }
            Render();
            Push();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ThemeManager.Changed -= _themeHandler;
                _zoomTimer.Dispose();
                _surface.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
