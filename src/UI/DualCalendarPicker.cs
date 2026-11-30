using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 公历 + 农历双显日历。格子同时显示公历日与农历（初一显示月名），法定放假 / 调休补班日标「休」「班」，
    /// 假期首日显示节日名。
    /// 所有选择器都跟着「选中日期」走：改任何一个都会改选中日期，其余的随之同步，日历总显示选中日期所在的月。
    /// - 公历行：年、月下拉（换到该年月的同一天，没有这一天就取月末）和「今天」；
    /// - 农历行（ShowLunarSelector 为 true 时才显示）：农历年、月（含当年的闰月）、日；
    /// - 日历左右两侧的箭头、鼠标滚轮、PageUp / PageDown：前后一个月；方向键：前后一天 / 一周。
    /// 农历信息全部取自系统日历（见 Lunar），本控件只负责展示与选取。
    /// </summary>
    public sealed class DualCalendarPicker : Control
    {
        private const int CellWidth = 52;
        private const int CellHeight = 40;
        private const int ArrowWidth = 28;
        private const int RowHeight = 34;
        private const int WeekHeight = 26;
        private const int FirstYear = 1902;
        private const int LastYear = 2100;
        private const int FirstLunarYear = 1901;
        private const int LastLunarYear = 2100;

        private struct LunarMonthItem
        {
            public int Month;
            public bool Leap;
        }

        private static readonly string[] WeekNames = new string[]
        {
            "一", "二", "三", "四", "五", "六", "日"
        };

        private readonly ChevronButton _prev;
        private readonly ChevronButton _next;
        private readonly FlatButton _today;
        private readonly ThemedComboBox _year;
        private readonly ThemedComboBox _month;
        private readonly ThemedLabel _lunarLabel;
        private readonly ThemedComboBox _lunarYear;
        private readonly ThemedComboBox _lunarMonth;
        private readonly ThemedComboBox _lunarDay;
        private readonly List<LunarMonthItem> _lunarMonthItems = new List<LunarMonthItem>();
        private DateTime _selected;
        private HolidayCalendar _holidays;
        private Dictionary<DateTime, string> _holidayStarts;
        private bool _showLunar;
        private bool _syncing;
        private int _lunarItemsYear;   // _lunarMonth 里装的是哪一农历年的月份
        private int _lunarDayCount;    // _lunarDay 里有几天

        public event EventHandler SelectedDateChanged;

        public DualCalendarPicker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Font = ThemeFonts.Ui(9f);
            _holidayStarts = new Dictionary<DateTime, string>();

            // 两行选择器的列对齐：年 / 月 / 「今天」或农历日。
            MakeLabel("公历", 0);
            _year = MakeCombo(38, 0, 112);
            for (int y = FirstYear; y <= LastYear; y++)
            {
                _year.Items.Add(y.ToString(CultureInfo.InvariantCulture) + "年");
            }
            _month = MakeCombo(156, 0, 76);
            for (int m = 1; m <= 12; m++)
            {
                _month.Items.Add(m.ToString(CultureInfo.InvariantCulture) + "月");
            }
            _today = new FlatButton();
            _today.Text = "今天";
            _today.Kind = ButtonKind.Plain;
            _today.TabStop = false;
            _today.SetBounds(ArrowWidth + 238, 3, 64, 28);
            Controls.Add(_today);

            _lunarLabel = MakeLabel("农历", 1);
            _lunarYear = MakeCombo(38, 1, 112);
            for (int y = FirstLunarYear; y <= LastLunarYear; y++)
            {
                _lunarYear.Items.Add(y.ToString(CultureInfo.InvariantCulture) + " " + Lunar.YearName(y) + "年");
            }
            _lunarMonth = MakeCombo(156, 1, 76);
            _lunarDay = MakeCombo(238, 1, 72);

            _prev = MakeArrow(-1);
            _next = MakeArrow(1);

            _prev.Click += delegate(object s, EventArgs e) { SetSelected(_selected.AddMonths(-1)); };
            _next.Click += delegate(object s, EventArgs e) { SetSelected(_selected.AddMonths(1)); };
            _today.Click += delegate(object s, EventArgs e) { SetSelected(DateTime.Today); };
            _year.SelectedIndexChanged += OnSolarBoxChanged;
            _month.SelectedIndexChanged += OnSolarBoxChanged;
            _lunarYear.SelectedIndexChanged += OnLunarBoxChanged;
            _lunarMonth.SelectedIndexChanged += OnLunarBoxChanged;
            _lunarDay.SelectedIndexChanged += OnLunarBoxChanged;

            _selected = DateTime.Today;
            SetLunarVisible(false);
            LayoutParts();
            SyncSelectors();
        }

        public DateTime SelectedDate
        {
            get { return _selected; }
            set { SetSelected(value); }
        }

        /// <summary>可选的最晚日期，更晚的值会被收到这一天。</summary>
        public static DateTime MaxDate
        {
            get { return new DateTime(LastYear, 12, 31); }
        }

        /// <summary>是否显示农历年月日选择器。隐藏时日历上移，控件变矮一行。</summary>
        public bool ShowLunarSelector
        {
            get { return _showLunar; }
            set
            {
                if (_showLunar == value)
                {
                    return;
                }
                SetLunarVisible(value);
                LayoutParts();
                Invalidate();
            }
        }

        /// <summary>用于标注「休 / 班」与假期首日名称，可为 null。</summary>
        public HolidayCalendar Holidays
        {
            get { return _holidays; }
            set
            {
                _holidays = value;
                _holidayStarts = new Dictionary<DateTime, string>();
                if (value != null)
                {
                    foreach (Holiday h in value.Holidays)
                    {
                        if (!_holidayStarts.ContainsKey(h.Date))
                        {
                            _holidayStarts.Add(h.Date, h.Name);
                        }
                    }
                }
                Invalidate();
            }
        }

        private int GridLeft
        {
            get { return ArrowWidth; }
        }

        private int ToolbarHeight
        {
            get { return _showLunar ? RowHeight * 2 : RowHeight; }
        }

        private int GridTop
        {
            get { return ToolbarHeight + WeekHeight; }
        }

        private ThemedLabel MakeLabel(string text, int row)
        {
            ThemedLabel label = new ThemedLabel();
            label.Text = text;
            label.Tone = LabelTone.Secondary;
            label.AutoSize = false;
            label.Location = new Point(ArrowWidth + 2, row * RowHeight + 9);
            label.Size = new Size(34, 20);
            Controls.Add(label);
            return label;
        }

        private ThemedComboBox MakeCombo(int x, int row, int width)
        {
            ThemedComboBox box = new ThemedComboBox();
            box.Location = new Point(ArrowWidth + x, row * RowHeight + 3);
            box.Width = width;
            Controls.Add(box);
            return box;
        }

        private ChevronButton MakeArrow(int direction)
        {
            ChevronButton button = new ChevronButton();
            button.Direction = direction;
            Controls.Add(button);
            return button;
        }

        private void SetLunarVisible(bool visible)
        {
            _showLunar = visible;
            _lunarLabel.Visible = visible;
            _lunarYear.Visible = visible;
            _lunarMonth.Visible = visible;
            _lunarDay.Visible = visible;
        }

        /// <summary>箭头贴在日历左右两侧，与星期栏和格子同高；控件高度随农历行显隐变化。</summary>
        private void LayoutParts()
        {
            int height = WeekHeight + CellHeight * 6;
            _prev.SetBounds(0, ToolbarHeight + WeekHeight, ArrowWidth - 2, CellHeight * 6);
            _next.SetBounds(GridLeft + CellWidth * 7 + 2, ToolbarHeight + WeekHeight, ArrowWidth - 2, CellHeight * 6);
            Size = new Size(GridLeft + CellWidth * 7 + ArrowWidth, ToolbarHeight + height + 2);
        }

        private void OnSolarBoxChanged(object sender, EventArgs e)
        {
            if (_syncing || _year.SelectedIndex < 0 || _month.SelectedIndex < 0)
            {
                return;
            }
            int year = FirstYear + _year.SelectedIndex;
            int month = _month.SelectedIndex + 1;
            SetSelected(new DateTime(year, month, Math.Min(_selected.Day, DateTime.DaysInMonth(year, month))));
        }

        /// <summary>农历年 / 月 / 日任一改动：按新的农历年月日换算成公历并选中，换算不了就退回原样。</summary>
        private void OnLunarBoxChanged(object sender, EventArgs e)
        {
            if (_syncing)
            {
                return;
            }
            LunarDate current;
            if (!Lunar.TryFromSolar(_selected, out current) || _lunarYear.SelectedIndex < 0 ||
                _lunarMonth.SelectedIndex < 0 || _lunarDay.SelectedIndex < 0)
            {
                SyncSelectors();
                return;
            }
            int year = FirstLunarYear + _lunarYear.SelectedIndex;
            int month = current.Month;
            bool leap = current.IsLeap;
            if (sender == _lunarMonth)
            {
                LunarMonthItem item = _lunarMonthItems[_lunarMonth.SelectedIndex];
                month = item.Month;
                leap = item.Leap;
            }
            int day = _lunarDay.SelectedIndex + 1;
            DateTime date;
            if (Lunar.TryToSolar(year, month, leap, day, out date))
            {
                SetSelected(date);
            }
            else
            {
                SyncSelectors();
            }
        }

        private void SetSelected(DateTime value)
        {
            DateTime d = Clamp(value.Date);
            bool changed = d != _selected;
            _selected = d;
            SyncSelectors();
            Invalidate();
            if (changed)
            {
                EventHandler handler = SelectedDateChanged;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }
        }

        private static DateTime Clamp(DateTime d)
        {
            DateTime min = new DateTime(FirstYear, 1, 1);
            DateTime max = MaxDate;
            return d < min ? min : (d > max ? max : d);
        }

        /// <summary>让公历、农历两组选择器都显示选中日期；农历月份列表按当年是否有闰月重建。</summary>
        private void SyncSelectors()
        {
            _syncing = true;
            try
            {
                _year.SelectedIndex = _selected.Year - FirstYear;
                _month.SelectedIndex = _selected.Month - 1;

                LunarDate lunar;
                if (Lunar.TryFromSolar(_selected, out lunar))
                {
                    _lunarYear.SelectedIndex = lunar.Year - FirstLunarYear;
                    if (_lunarItemsYear != lunar.Year)
                    {
                        _lunarItemsYear = lunar.Year;
                        _lunarMonthItems.Clear();
                        _lunarMonth.Items.Clear();
                        int leapMonth = Lunar.LeapMonthOf(lunar.Year);
                        for (int m = 1; m <= 12; m++)
                        {
                            AddLunarMonth(m, false);
                            if (m == leapMonth)
                            {
                                AddLunarMonth(m, true);
                            }
                        }
                    }
                    for (int i = 0; i < _lunarMonthItems.Count; i++)
                    {
                        if (_lunarMonthItems[i].Month == lunar.Month && _lunarMonthItems[i].Leap == lunar.IsLeap)
                        {
                            _lunarMonth.SelectedIndex = i;
                            break;
                        }
                    }
                    int days = Lunar.DaysInLunarMonth(_selected);
                    if (_lunarDayCount != days)
                    {
                        _lunarDayCount = days;
                        _lunarDay.Items.Clear();
                        for (int d = 1; d <= days; d++)
                        {
                            _lunarDay.Items.Add(Lunar.DayName(d));
                        }
                    }
                    _lunarDay.SelectedIndex = lunar.Day - 1;
                }
            }
            finally
            {
                _syncing = false;
            }
            DateTime first = new DateTime(_selected.Year, _selected.Month, 1);
            _prev.Enabled = first > new DateTime(FirstYear, 1, 1);
            _next.Enabled = first < new DateTime(LastYear, 12, 1);
        }

        private void AddLunarMonth(int month, bool leap)
        {
            LunarMonthItem item = new LunarMonthItem();
            item.Month = month;
            item.Leap = leap;
            _lunarMonthItems.Add(item);
            _lunarMonth.Items.Add(Lunar.MonthName(month, leap));
        }

        private DateTime GridStart()
        {
            DateTime first = new DateTime(_selected.Year, _selected.Month, 1);
            int offset = ((int)first.DayOfWeek + 6) % 7;
            return first.AddDays(-offset);
        }

        private DateTime? HitTest(Point p)
        {
            int x = p.X - GridLeft;
            if (p.Y < GridTop || x < 0 || x >= CellWidth * 7)
            {
                return null;
            }
            int row = (p.Y - GridTop) / CellHeight;
            int col = x / CellWidth;
            if (row < 0 || row >= 6)
            {
                return null;
            }
            return GridStart().AddDays(row * 7 + col);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left)
            {
                return;
            }
            DateTime? date = HitTest(e.Location);
            if (date.HasValue)
            {
                SetSelected(date.Value);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            SetSelected(_selected.AddMonths(e.Delta > 0 ? -1 : 1));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: SetSelected(_selected.AddDays(-1)); break;
                case Keys.Right: SetSelected(_selected.AddDays(1)); break;
                case Keys.Up: SetSelected(_selected.AddDays(-7)); break;
                case Keys.Down: SetSelected(_selected.AddDays(7)); break;
                case Keys.PageUp: SetSelected(_selected.AddMonths(-1)); break;
                case Keys.PageDown: SetSelected(_selected.AddMonths(1)); break;
                default: return;
            }
            e.Handled = true;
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = ThemeManager.Current;

            int top = ToolbarHeight;
            Font weekFont = ThemeFonts.Ui(8.5f);
            for (int c = 0; c < 7; c++)
            {
                Rectangle rect = new Rectangle(GridLeft + c * CellWidth, top, CellWidth, WeekHeight);
                TextRenderer.DrawText(g, WeekNames[c], weekFont, rect,
                    c >= 5 ? Theme.Blend(t.Red, BackColor, 0.15) : t.SecondaryLabel, Centered());
            }
            using (Pen line = new Pen(t.Separator))
            {
                g.DrawLine(line, GridLeft + 4, top + WeekHeight - 1, GridLeft + CellWidth * 7 - 4, top + WeekHeight - 1);
            }

            DateTime start = GridStart();
            DateTime today = DateTime.Today;
            for (int i = 0; i < 42; i++)
            {
                DateTime date = start.AddDays(i);
                Rectangle cell = new Rectangle(GridLeft + (i % 7) * CellWidth,
                    GridTop + (i / 7) * CellHeight, CellWidth, CellHeight);
                DrawCell(g, cell, date, today, t);
            }
        }

        /// <summary>
        /// 一格：公历日 + 农历（初一显示月名，假期首日显示节日名），右上角「休 / 班」。
        /// 选中格强调色圆角块；今天强调色字 + 外圈；放假日淡红底，调休补班日淡灰底；已过的日子变淡。
        /// </summary>
        private void DrawCell(Graphics g, Rectangle cell, DateTime date, DateTime today, Theme t)
        {
            bool inMonth = date.Year == _selected.Year && date.Month == _selected.Month;
            bool selected = date == _selected;
            bool isToday = date == today;
            bool past = date < today;
            bool weekend = date.DayOfWeek == DayOfWeek.Saturday ||
                           date.DayOfWeek == DayOfWeek.Sunday;
            bool off = false;
            bool hasOverride = _holidays != null && _holidays.DayOverrides.TryGetValue(date, out off);
            bool rest = (hasOverride && off) || (!hasOverride && weekend);

            RectangleF inner = new RectangleF(cell.X + 2.5f, cell.Y + 1.5f, cell.Width - 5f, cell.Height - 3f);
            if (selected)
            {
                Shapes.FillRound(g, Focused ? t.Accent : Theme.Blend(t.Accent, BackColor, 0.2), inner, 8f);
            }
            else if (hasOverride && inMonth)
            {
                Color back = off ? Theme.Blend(BackColor, t.Red, t.Dark ? 0.18 : 0.08) : t.ControlFill;
                Shapes.FillRound(g, back, inner, 8f);
            }
            if (isToday && !selected)
            {
                Shapes.StrokeRound(g, Theme.WithAlpha(t.Accent, 200), 1.5f,
                    new RectangleF(inner.X + 0.75f, inner.Y + 0.75f, inner.Width - 1.5f, inner.Height - 1.5f), 7.5f);
            }

            Color dayColor;
            if (selected)
            {
                dayColor = t.OnAccent;
            }
            else if (!inMonth)
            {
                dayColor = t.TertiaryLabel;
            }
            else if (isToday)
            {
                dayColor = t.Accent;
            }
            else
            {
                dayColor = rest ? t.Red : t.Label;
            }
            if (past && !selected && inMonth)
            {
                dayColor = Fade(dayColor);
            }

            string holidayName;
            bool isHolidayStart = _holidayStarts.TryGetValue(date, out holidayName);
            string lunar = isHolidayStart ? holidayName : Lunar.CellText(date);
            LunarDate ld;
            bool lunarFirst = !isHolidayStart && Lunar.TryFromSolar(date, out ld) && ld.Day == 1;
            Color lunarColor;
            if (selected)
            {
                lunarColor = Theme.Blend(t.OnAccent, t.Accent, 0.18);
            }
            else if (!inMonth)
            {
                lunarColor = t.TertiaryLabel;
            }
            else if (isHolidayStart)
            {
                lunarColor = t.Red;
            }
            else if (lunarFirst)
            {
                lunarColor = t.Accent;
            }
            else
            {
                lunarColor = t.SecondaryLabel;
            }
            if (past && !selected && inMonth)
            {
                lunarColor = Fade(lunarColor);
            }

            Rectangle dayRect = new Rectangle(cell.X, cell.Y + 3, cell.Width, 20);
            Rectangle lunarRect = new Rectangle(cell.X + 1, cell.Y + 22, cell.Width - 2, 15);
            TextRenderer.DrawText(g, date.Day.ToString(CultureInfo.InvariantCulture), ThemeFonts.Number(10.5f),
                dayRect, dayColor, Centered());
            TextRenderer.DrawText(g, lunar, ThemeFonts.Ui(7.5f), lunarRect, lunarColor,
                Centered() | TextFormatFlags.EndEllipsis);

            if (hasOverride && inMonth)
            {
                Rectangle badge = new Rectangle(cell.Right - 17, cell.Y + 3, 13, 13);
                Color badgeColor = selected ? t.OnAccent : (off ? t.Red : t.SecondaryLabel);
                TextRenderer.DrawText(g, off ? "休" : "班", ThemeFonts.Ui(6.5f, FontStyle.Bold), badge, badgeColor, Centered());
            }
        }

        /// <summary>已过的日子：往底色方向褪一半。</summary>
        private Color Fade(Color c)
        {
            return Theme.Blend(c, BackColor, 0.5);
        }

        private static TextFormatFlags Centered()
        {
            return TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                   TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        }

    }
}
