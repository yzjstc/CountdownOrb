using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 悬浮球窗体：无边框、WS_EX_LAYERED 逐像素 alpha 圆形、直径可调、置顶可切换、
    /// 左键拖拽、鼠标进出切换闲时；显隐由编排层通过 SetShown 控制（托盘用）。
    /// 贴边隐藏（SetEdgeHide 打开时）：拖到屏幕外侧边缘附近松手就吸附到边上；鼠标移开一会儿后
    /// 缩进边缘只露一条（EdgeDock.VisiblePart），鼠标碰到露出的部分再滑出来。
    /// 「家」位置（HomeLocation）是完整显示时的位置，保存位置只存它，缩进时的位置不存。
    /// 只负责窗体行为与事件，内容绘制交给 BallRenderer，表面合成交给 LayeredWindowHelper，
    /// 业务编排交给 BallAppContext。
    /// </summary>
    public sealed class FloatingBallForm : Form
    {
        private const int SlideDuration = 160;
        private const int HideDelay = 700;
        private const int StartupHideDelay = 1500;
        private const int PeekHideDelay = 2500;

        private int _diameter;
        private CountdownResult _result;
        private DetailWidgetForm _hoverTip;
        private Timer _popupWatch;
        private int _popupMisses;
        private Timer _hoverTimer;
        private ContextMenuStrip _menu;
        private bool _dragging;
        private bool _keepActive;
        private bool _isIdle;
        private Point _dragOffset;
        private LayeredWindowHelper _surface;
        private byte _alpha;

        // 贴边隐藏
        private bool _edgeHide;
        private DockEdge _dock = DockEdge.None;
        private bool _hidden;
        private Point _home;
        private Timer _hideTimer;
        private Timer _slideTimer;
        private Point _slideFrom;
        private Point _slideTo;
        private DateTime _slideStart;

        private bool _hoverCardEnabled = true;
        private Point _downScreen;

        public event EventHandler<ValueEventArgs<bool>> IdleStateChanged;
        public event EventHandler<ValueEventArgs<Point>> MovedByUser;
        /// <summary>左键单击（按下到松开几乎没移动），不算拖拽。</summary>
        public event EventHandler Clicked;

        /// <summary>是否在悬停时弹出明细卡片（明细小组件常驻置顶时不需要）。</summary>
        public bool HoverCardEnabled
        {
            get { return _hoverCardEnabled; }
            set
            {
                _hoverCardEnabled = value;
                if (!value)
                {
                    DismissTip();
                }
            }
        }

        public int Diameter
        {
            get { return _diameter; }
        }

        /// <summary>完整显示时的位置；贴边缩进时窗口实际位置在屏幕外一部分，这个值不变。</summary>
        public Point HomeLocation
        {
            get { return _home; }
        }

        /// <summary>当前贴着哪条边（未开启贴边隐藏或没贴边时为 None）。</summary>
        public DockEdge DockedEdge
        {
            get { return _dock; }
        }

        /// <summary>是否正缩在边缘里（含正在缩进的动画）。</summary>
        public bool IsTucked
        {
            get { return _hidden; }
        }

        public FloatingBallForm()
        {
            _result = CountdownResult.Empty();
            _isIdle = true;
            _diameter = AppSettings.DefaultDiameter;
            BuildLayout();
        }

        private void BuildLayout()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Size(_diameter, _diameter);
            MinimumSize = Size;
            MaximumSize = Size;
            BackColor = BallRenderer.FillColor;
            Text = "悬浮球";

            // 句柄创建前先把表面准备好，OnHandleCreated 会做首次推送。
            _alpha = 255;
            _surface = new LayeredWindowHelper();
            _surface.Rebuild(_diameter, _result);

            // 分层窗口的像素全部由 UpdateLayeredWindow 提供，WinForms 的 WM_PAINT 不显示，
            // 因此不再用双缓冲 / ResizeRedraw，只抑制系统背景擦除。
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.Opaque, true);
            UpdateStyles();

            // 自绘提示窗 + 延时计时器，不依赖 WinForms ToolTip（非活动置顶窗口上不可靠）。
            _hoverTip = new DetailWidgetForm(true);
            _popupWatch = new Timer();
            _popupWatch.Interval = 100;
            _popupWatch.Tick += OnPopupWatch;
            _hoverTimer = new Timer();
            _hoverTimer.Interval = 350;
            _hoverTimer.Tick += OnHoverTick;

            _hideTimer = new Timer();
            _hideTimer.Tick += OnHideTick;
            _slideTimer = new Timer();
            _slideTimer.Interval = 15;
            _slideTimer.Tick += OnSlideTick;

            MouseDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseUp += OnMouseUp;
            MouseEnter += OnMouseEnter;
            MouseLeave += OnMouseLeave;
            ThemeManager.Changed += OnThemeChanged;
        }

        /// <summary>换配色：球面按新配色重画（悬停卡片自己订阅了同一事件）。</summary>
        private void OnThemeChanged(object sender, EventArgs e)
        {
            if (_surface == null)
            {
                return;
            }
            _surface.Rebuild(_diameter, _result);
            Push();
        }

        /// <summary>
        /// 圆形不再靠 Region 成形。WS_EX_LAYERED + UpdateLayeredWindow 才能提供
        /// 逐像素 alpha 的平滑边缘；alpha=0 的四角还会自动让鼠标消息穿透到下层窗口。
        /// </summary>
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Push();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 内容由 LayeredWindowHelper 推到窗口表面，这里不画任何东西。
        }

        /// <summary>
        /// 用缓存的表面刷新窗口。句柄未创建时只保留状态，等 OnHandleCreated 推送。
        /// </summary>
        private void Push()
        {
            if (_surface != null && IsHandleCreated)
            {
                _surface.Update(Handle, Location, _alpha);
            }
        }

        /// <summary>
        /// 调整直径：先解除尺寸限制再改 Size，避免被旧 MaximumSize 夹住；
        /// 同时重建分层表面并重推。保持左上角位置不变。
        /// </summary>
        public void SetDiameter(int value)
        {
            int d = value;
            if (d < AppSettings.MinDiameter)
            {
                d = AppSettings.MinDiameter;
            }
            if (d > AppSettings.MaxDiameter)
            {
                d = AppSettings.MaxDiameter;
            }
            if (d == _diameter)
            {
                return;
            }

            _diameter = d;
            MinimumSize = System.Drawing.Size.Empty;
            MaximumSize = System.Drawing.Size.Empty;
            Size = new Size(d, d);
            MinimumSize = Size;
            MaximumSize = Size;
            DismissTip();
            _surface.Rebuild(d, _result);
            // 贴着右边 / 下边时换直径，要重新贴齐那条边；缩进状态按新直径重算露出的部分。
            if (_dock != DockEdge.None)
            {
                _slideTimer.Stop();
                _home = EdgeDock.Snap(_dock, new Rectangle(_home, Size), WorkArea());
                Location = _hidden ? HiddenLocation() : _home;
            }
            Push();
        }

        // ---------------- 贴边隐藏 ----------------

        /// <summary>设置完整显示时的位置（启动时恢复保存的位置用），并按当前开关重新判断是否贴边。</summary>
        public void SetHome(Point location)
        {
            _slideTimer.Stop();
            _hideTimer.Stop();
            _hidden = false;
            _home = location;
            Location = location;
            Push();
            RefreshDock(StartupHideDelay);
        }

        /// <summary>开关贴边隐藏。关掉时缩着的球滑出来；打开时如果球正贴着边，稍后缩进去。</summary>
        public void SetEdgeHide(bool enabled)
        {
            _edgeHide = enabled;
            RefreshDock(StartupHideDelay);
        }

        /// <summary>球露出来让人看见，几秒后再缩回去（例如再次双击 exe 时）。</summary>
        public void Peek()
        {
            Reveal();
            ScheduleHide(PeekHideDelay);
        }

        private void RefreshDock(int hideDelay)
        {
            _hideTimer.Stop();
            if (!_edgeHide)
            {
                _dock = DockEdge.None;
                Reveal();
                return;
            }
            _dock = EdgeDock.Detect(new Rectangle(_home, Size), 2);
            if (_dock == DockEdge.None)
            {
                Reveal();
                return;
            }
            _home = EdgeDock.Snap(_dock, new Rectangle(_home, Size), WorkArea());
            if (!_hidden)
            {
                Location = _home;
                Push();
            }
            ScheduleHide(hideDelay);
        }

        private Rectangle WorkArea()
        {
            return Screen.FromRectangle(new Rectangle(_home, Size)).WorkingArea;
        }

        private Point HiddenLocation()
        {
            return EdgeDock.Hidden(_dock, new Rectangle(_home, Size), WorkArea());
        }

        private bool CursorOverBall()
        {
            return new Rectangle(Location, Size).Contains(Cursor.Position);
        }

        /// <summary>鼠标离开、菜单关闭后调用：贴着边且没人在用时，延时缩进。</summary>
        private void ScheduleHide(int delay)
        {
            _hideTimer.Stop();
            if (!_edgeHide || _dock == DockEdge.None || _hidden || _dragging || _keepActive)
            {
                return;
            }
            _hideTimer.Interval = Math.Max(1, delay);
            _hideTimer.Start();
        }

        private void OnHideTick(object sender, EventArgs e)
        {
            _hideTimer.Stop();
            if (!Visible || _dock == DockEdge.None || _hidden || _dragging || _keepActive || CursorOverBall())
            {
                return;
            }
            if (_hoverTip.Visible)
            {
                // 鼠标还在明细卡片上：等卡片收起后再缩进（OnPopupWatch 收起时会重新安排）。
                return;
            }
            DismissTip();
            SlideTo(HiddenLocation(), true);
        }

        private void Reveal()
        {
            if (_hidden)
            {
                SlideTo(_home, false);
            }
        }

        private void SlideTo(Point target, bool hidden)
        {
            _hidden = hidden;
            _slideFrom = Location;
            _slideTo = target;
            _slideStart = DateTime.Now;
            if (!Visible || !IsHandleCreated)
            {
                _slideTimer.Stop();
                Location = target;
                Push();
                return;
            }
            _slideTimer.Start();
        }

        private void OnSlideTick(object sender, EventArgs e)
        {
            double t = (DateTime.Now - _slideStart).TotalMilliseconds / SlideDuration;
            if (t >= 1)
            {
                t = 1;
                _slideTimer.Stop();
            }
            double eased = 1 - Math.Pow(1 - t, 3);
            Location = new Point(
                _slideFrom.X + (int)Math.Round((_slideTo.X - _slideFrom.X) * eased),
                _slideFrom.Y + (int)Math.Round((_slideTo.Y - _slideFrom.Y) * eased));
            Push();
        }

        /// <summary>
        /// 由编排层注入菜单引用。刻意不赋给 Form.ContextMenuStrip，
        /// 否则 WinForms 会在右键鼠标位置直接弹出，必然盖住球体。
        /// </summary>
        public void SetContextMenu(ContextMenuStrip menu)
        {
            _menu = menu;
        }

        /// <summary>
        /// 托盘显隐切换：隐藏时先收起悬停提示，显示后重推一次分层表面，
        /// 避免窗口在隐藏期间的位置/尺寸变化没有同步到 UpdateLayeredWindow。
        /// </summary>
        public void SetShown(bool shown)
        {
            if (shown)
            {
                Show();
                BringToFront();
                Push();
            }
            else
            {
                DismissTip();
                _hideTimer.Stop();
                Hide();
            }
        }

        /// <summary>
        /// 计算菜单屏幕坐标：优先球右侧，其次左侧、下方、上方；
        /// 选第一个「完全落在所在屏幕工作区内」且「与球体矩形不相交」的位置。
        /// </summary>
        private void ShowContextMenu()
        {
            if (_menu == null)
            {
                return;
            }
            DismissTip();

            Size menuSize = _menu.GetPreferredSize(System.Drawing.Size.Empty);
            if (menuSize.Width < 40 || menuSize.Height < 40)
            {
                menuSize = new Size(240, 340);
            }
            Rectangle ball = new Rectangle(PointToScreen(Point.Empty), Size);
            Rectangle area = Screen.FromRectangle(ball).WorkingArea;
            int gap = 6;

            int top = ball.Top;
            if (top + menuSize.Height > area.Bottom)
            {
                top = area.Bottom - menuSize.Height;
            }
            if (top < area.Top)
            {
                top = area.Top;
            }

            int right = ball.Right + gap;
            int left = ball.Left - menuSize.Width - gap;
            int below = Math.Max(area.Left,
                Math.Min(ball.Left, area.Right - menuSize.Width));
            int yBelow = ball.Bottom + gap;
            int yAbove = ball.Top - menuSize.Height - gap;

            Point[] candidates = new Point[]
            {
                new Point(right, top),
                new Point(left, top),
                new Point(below, yBelow),
                new Point(below, yAbove)
            };

            Point chosen = new Point(0, 0);
            bool found = false;
            foreach (Point candidate in candidates)
            {
                Rectangle rect = new Rectangle(candidate, menuSize);
                if (rect.Left < area.Left || rect.Right > area.Right ||
                    rect.Top < area.Top || rect.Bottom > area.Bottom)
                {
                    continue;
                }
                if (rect.IntersectsWith(ball))
                {
                    continue;
                }
                chosen = candidate;
                found = true;
                break;
            }

            if (!found)
            {
                int x = Math.Max(area.Left,
                    Math.Min(below, area.Right - menuSize.Width));
                int y = Math.Max(area.Top,
                    Math.Min(yBelow, area.Bottom - menuSize.Height));
                chosen = new Point(x, y);
            }

            _menu.Show(chosen);
        }

        private void StartHoverTimer()
        {
            if (!_hoverCardEnabled || _keepActive || _dragging || _hoverTip.Visible || _hoverTimer.Enabled)
            {
                return;
            }
            _hoverTimer.Start();
        }

        /// <summary>悬停弹出的明细卡片（和常驻小组件同一个类），编排层用它接图钉和添加事件。</summary>
        public DetailWidgetForm HoverCard
        {
            get { return _hoverTip; }
        }

        /// <summary>立即收起明细卡片（拖动、开菜单、缩进、改直径、编排层要求时）。</summary>
        public void DismissTip()
        {
            _hoverTimer.Stop();
            _popupWatch.Stop();
            _popupMisses = 0;
            _hoverTip.HidePopup();
        }

        /// <summary>
        /// 鼠标在球上、卡片上，或两者之间的那条通道里（球和卡片水平重叠的部分，竖向连通两者）就算没离开。
        /// </summary>
        public static bool KeepsPopupOpen(Point cursor, Rectangle ball, Rectangle card)
        {
            if (ball.Contains(cursor) || card.Contains(cursor))
            {
                return true;
            }
            int left = Math.Max(ball.Left, card.Left);
            int right = Math.Min(ball.Right, card.Right);
            if (right <= left)
            {
                return false;
            }
            int top = Math.Min(ball.Top, card.Top);
            int bottom = Math.Max(ball.Bottom, card.Bottom);
            return new Rectangle(left, top, right - left, bottom - top).Contains(cursor);
        }

        /// <summary>
        /// 卡片弹出后每 100ms 看一次鼠标：在球上或卡片上（含两者之间的空隙）就留着；
        /// 连续 3 次（约 0.3 秒）都不在就收起，留出从球移进卡片的时间。
        /// 按着卡片上的按钮时不收。收起后如果鼠标也不在球上，按贴边规则安排缩进。
        /// </summary>
        private void OnPopupWatch(object sender, EventArgs e)
        {
            if (!_hoverTip.Visible)
            {
                _popupWatch.Stop();
                return;
            }
            bool inside = _hoverTip.IsBusy ||
                          KeepsPopupOpen(Cursor.Position, new Rectangle(Location, Size), _hoverTip.CardScreenBounds);
            if (inside)
            {
                _popupMisses = 0;
                return;
            }
            _popupMisses++;
            if (_popupMisses >= 3)
            {
                DismissTip();
                if (!CursorOverBall() && !_dragging && !_keepActive)
                {
                    ScheduleHide(HideDelay);
                }
            }
        }

        /// <summary>
        /// 延时结束后再确认鼠标仍在球内，避免在球边缘一掠而过也弹提示。
        /// </summary>
        private void OnHoverTick(object sender, EventArgs e)
        {
            _hoverTimer.Stop();
            if (_dragging || _keepActive || _hidden)
            {
                return;
            }
            if (_slideTimer.Enabled)
            {
                // 还在滑出来，等停稳了再弹卡片，卡片位置才对。
                _hoverTimer.Start();
                return;
            }
            Rectangle ball = new Rectangle(PointToScreen(Point.Empty), Size);
            if (!ball.Contains(Cursor.Position))
            {
                return;
            }
            _hoverTip.ShowNear(ball);
            _popupMisses = 0;
            _popupWatch.Start();
        }

        private void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ShowContextMenu();
                return;
            }
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            DismissTip();
            // 拖动就离开边缘：停掉缩进 / 滑出，松手时再判断要不要贴边。
            _hideTimer.Stop();
            _slideTimer.Stop();
            _hidden = false;
            _dock = DockEdge.None;
            _dragging = true;
            _dragOffset = new Point(e.X, e.Y);
            _downScreen = Cursor.Position;
            Capture = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                Point screen = PointToScreen(new Point(e.X, e.Y));
                Location = new Point(screen.X - _dragOffset.X, screen.Y - _dragOffset.Y);
                // pptDst 是绝对屏幕坐标，位置变了就重推一次，保证表面与窗口同步。
                Push();
                return;
            }
            // 兜底：非活动窗口下 MouseEnter 偶尔不触发，鼠标移动也能启动延时。
            StartHoverTimer();
        }

        private void OnMouseUp(object sender, MouseEventArgs e)
        {
            if (!_dragging)
            {
                return;
            }
            _dragging = false;
            Capture = false;
            // 松手时把球收回所在屏幕的工作区，保证保存的位置下次启动仍然有效；
            // 开着贴边隐藏时，离外侧边缘够近就吸附过去。
            _home = Location;
            KeepOnScreen();
            if (_edgeHide)
            {
                _dock = EdgeDock.Detect(new Rectangle(_home, Size), EdgeDock.SnapDistance);
                if (_dock != DockEdge.None)
                {
                    _home = EdgeDock.Snap(_dock, new Rectangle(_home, Size), WorkArea());
                    Location = _home;
                    Push();
                }
            }
            EventHandler<ValueEventArgs<Point>> handler = MovedByUser;
            if (handler != null)
            {
                handler(this, new ValueEventArgs<Point>(_home));
            }
            Point up = Cursor.Position;
            if (Math.Abs(up.X - _downScreen.X) <= 3 && Math.Abs(up.Y - _downScreen.Y) <= 3)
            {
                EventHandler clicked = Clicked;
                if (clicked != null)
                {
                    clicked(this, EventArgs.Empty);
                }
            }
        }

        private void OnMouseEnter(object sender, EventArgs e)
        {
            _hideTimer.Stop();
            RaiseIdle(false);
            Reveal();
            StartHoverTimer();
        }

        private void OnMouseLeave(object sender, EventArgs e)
        {
            // 卡片已经弹出时不马上收：鼠标可能正移进卡片，由 OnPopupWatch 判断；还没弹出就取消计时。
            _hoverTimer.Stop();
            if (!_hoverTip.Visible)
            {
                DismissTip();
            }
            if (_dragging || _keepActive)
            {
                return;
            }
            RaiseIdle(true);
            ScheduleHide(HideDelay);
        }

        public void SetMenuOpen(bool open)
        {
            _keepActive = open;
            if (open)
            {
                DismissTip();
                _hideTimer.Stop();
            }
        }

        /// <summary>
        /// 按当前鼠标实际位置重新判定闲时，供菜单关闭后调用。
        /// </summary>
        public void EvaluateIdleState()
        {
            if (_keepActive)
            {
                RaiseIdle(false);
                return;
            }
            Rectangle bounds = new Rectangle(PointToScreen(Point.Empty), Size);
            bool outside = !bounds.Contains(Cursor.Position);
            RaiseIdle(outside);
            if (outside)
            {
                ScheduleHide(HideDelay);
            }
        }

        private void RaiseIdle(bool idle)
        {
            if (_isIdle == idle)
            {
                return;
            }
            _isIdle = idle;
            EventHandler<ValueEventArgs<bool>> handler = IdleStateChanged;
            if (handler != null)
            {
                handler(this, new ValueEventArgs<bool>(idle));
            }
        }

        public void SetOpacity(double value)
        {
            double v = value;
            if (v < 0.1)
            {
                v = 0.1;
            }
            if (v > 1.0)
            {
                v = 1.0;
            }
            // 不能用 Form.Opacity：它走 SetLayeredWindowAttributes，
            // 与 UpdateLayeredWindow 的逐像素 alpha 会互相覆盖。
            _alpha = (byte)Math.Round(v * 255.0);
            Push();
        }

        public void SetTopMost(bool value)
        {
            TopMost = value;
        }

        /// <summary>
        /// 把球（按完整显示时的位置）整体夹进它所在屏幕（与球重叠最多的那块屏）的工作区，
        /// 多显示器下各屏独立判断；贴着边时重新贴齐。缩在边缘里时窗口仍停在缩进位置。
        /// 位置有变化时返回 true。
        /// </summary>
        public bool KeepOnScreen()
        {
            Rectangle bounds = new Rectangle(_home, Size);
            Rectangle area = Screen.FromRectangle(bounds).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(bounds.Left, area.Right - bounds.Width));
            int y = Math.Max(area.Top, Math.Min(bounds.Top, area.Bottom - bounds.Height));
            Point home = new Point(x, y);
            if (_dock != DockEdge.None)
            {
                home = EdgeDock.Snap(_dock, new Rectangle(home, Size), area);
            }
            bool changed = home != _home;
            _home = home;
            if (!_slideTimer.Enabled)
            {
                Location = _hidden ? HiddenLocation() : _home;
                Push();
            }
            return changed;
        }

        /// <summary>球面和悬停卡片的内容都来自这次计算结果；明细表的组装见 DetailTable.From。</summary>
        public void SetResult(CountdownResult result)
        {
            _result = result ?? CountdownResult.Empty();
            _hoverTip.SetResult(_result);
            _surface.Rebuild(_diameter, _result);
            Push();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ThemeManager.Changed -= OnThemeChanged;
                _popupWatch.Dispose();
                _hideTimer.Dispose();
                _slideTimer.Dispose();
                if (_hoverTimer != null)
                {
                    _hoverTimer.Stop();
                    _hoverTimer.Dispose();
                    _hoverTimer = null;
                }
                if (_hoverTip != null)
                {
                    _hoverTip.Dispose();
                    _hoverTip = null;
                }
                if (_menu != null)
                {
                    _menu.Dispose();
                    _menu = null;
                }
                if (_surface != null)
                {
                    _surface.Dispose();
                    _surface = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
