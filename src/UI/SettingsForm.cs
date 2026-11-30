using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 设置窗（右键菜单「设置…」打开），左侧边栏分三页，改动即时生效：每项改动都发事件，
    /// 由编排层改配置、保存并重算，本窗不直接改配置或球体。
    /// - 外观：外观模式（跟随系统 / 浅色 / 深色）、强调色、球面（强调色 / 中性），附预览。
    /// - 悬浮球：闲时 / 非闲时透明度、直径、窗口置顶、显示自定义日期、贴边隐藏，附预览。
    /// - 明细小组件：显示开关、固定置顶（与小组件上的图钉同步，见 SetWidgetTopMost）、两档透明度。
    /// - 节日提示：法定节假日（来自节假日数据文件，默认全勾，附「立即更新」），其下是
    ///   二十四节气（按季节四行）和传统节日两组，默认不勾，各带全选 / 全不选。
    /// 节假日数据更新后，编排层调用 SetHolidayData 重建法定节假日这一组；重算后调用 SetPreview 刷新预览。
    /// </summary>
    public sealed class SettingsForm : Form
    {
        public event EventHandler<ValueEventArgs<double>> IdleOpacityChanged;
        public event EventHandler<ValueEventArgs<double>> ActiveOpacityChanged;
        public event EventHandler<ValueEventArgs<int>> BallDiameterChanged;
        public event EventHandler<ValueEventArgs<bool>> TopMostChanged;
        public event EventHandler<ValueEventArgs<bool>> ShowCustomDatesChanged;
        public event EventHandler<ValueEventArgs<bool>> EdgeHideChanged;
        public event EventHandler<ValueEventArgs<ThemeMode>> ThemeModeChanged;
        public event EventHandler<ValueEventArgs<string>> AccentChanged;
        public event EventHandler<ValueEventArgs<BallStyle>> BallStyleChanged;
        public event EventHandler<ValueEventArgs<bool>> WidgetEnabledChanged;
        public event EventHandler<ValueEventArgs<bool>> WidgetTopMostChanged;
        public event EventHandler<ValueEventArgs<double>> WidgetOpacityChanged;
        public event EventHandler<ValueEventArgs<double>> WidgetActiveOpacityChanged;
        public event EventHandler<HolidayToggleEventArgs> HolidayToggled;
        public event EventHandler UpdateHolidayDataRequested;

        private const int SidebarWidth = 184;
        private const int PageWidth = 576;
        private const int PageMargin = 24;
        private const int CardWidth = PageWidth - PageMargin * 2;
        private const int RowHeight = 54;
        private const int CardPad = 16;
        private const int PillHeight = 28;
        private const int PillGap = 8;
        private const int PillRow = 36;
        private static readonly string[] Seasons = new string[] { "春", "夏", "秋", "冬" };
        private static readonly string[] PageNames = new string[] { "外观", "悬浮球", "明细小组件", "节日提示", "施舍小码哥" };
        // 侧边栏图标：0 外观，1 悬浮球，2 节日提示（日历），3 明细小组件（列表），4 施舍小码哥（爱心）。
        private static readonly int[] PageIcons = new int[] { 0, 1, 3, 2, 4 };

        private readonly AppSettings _settings;
        private readonly ToolTip _tips;
        private readonly EventHandler _themeHandler;
        private HolidayCalendar _calendar;

        private SidebarPanel _sidebar;
        private readonly List<SidebarItem> _navItems = new List<SidebarItem>();
        private readonly List<Panel> _pages = new List<Panel>();
        private int _page;

        // 外观
        private SegmentedControl _themeBox;
        private AccentPicker _accentBox;
        private ThemedLabel _accentName;
        private SegmentedControl _ballStyleBox;

        // 悬浮球
        private FlatSlider _idleBar;
        private ThemedLabel _idleValue;
        private FlatSlider _activeBar;
        private ThemedLabel _activeValue;
        private FlatSlider _diameterBar;
        private ThemedLabel _diameterValue;
        private ToggleSwitch _topMostBox;
        private ToggleSwitch _showCustomBox;
        private ToggleSwitch _edgeHideBox;
        private readonly List<BallPreview> _previews = new List<BallPreview>();

        // 明细小组件
        private ToggleSwitch _widgetBox;
        private ToggleSwitch _widgetTopMostBox;
        private FlatSlider _widgetIdleBar;
        private ThemedLabel _widgetIdleValue;
        private FlatSlider _widgetActiveBar;
        private ThemedLabel _widgetActiveValue;
        private bool _syncing;

        // 节日提示
        private Panel _holidayPage;
        private CardPanel _statutoryCard;
        private ThemedLabel _statutoryCount;
        private ThemedLabel _dataInfo;
        private FlatButton _updateButton;
        private readonly List<PillToggle> _statutoryBoxes = new List<PillToggle>();
        private CardPanel _termCard;
        private ThemedLabel _termCount;
        private readonly List<PillToggle> _termBoxes = new List<PillToggle>();
        private CardPanel _festivalCard;
        private ThemedLabel _festivalCount;
        private readonly List<PillToggle> _festivalBoxes = new List<PillToggle>();
        private ThemedLabel _hint;

        public SettingsForm(AppSettings settings, HolidayCalendar calendar, string holidayDataInfo)
        {
            _settings = settings ?? AppSettings.CreateDefault();
            _calendar = calendar ?? new HolidayCalendar();
            _tips = new ToolTip();

            Text = "设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            TopMost = true;
            Font = ThemeFonts.Ui(9f);
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            _sidebar = new SidebarPanel();
            Controls.Add(_sidebar);
            for (int i = 0; i < PageNames.Length; i++)
            {
                SidebarItem item = new SidebarItem();
                item.Text = PageNames[i];
                item.IconKind = PageIcons[i];
                item.SetBounds(10, 14 + i * 38, SidebarWidth - 20, 34);
                int index = i;
                item.Click += delegate(object s, EventArgs e) { ShowPage(index); };
                _sidebar.Controls.Add(item);
                _navItems.Add(item);
            }

            _pages.Add(BuildAppearancePage());
            _pages.Add(BuildBallPage());
            _pages.Add(BuildWidgetPage());
            _holidayPage = BuildHolidayPage();
            _pages.Add(_holidayPage);
            _pages.Add(BuildSupportPage());
            foreach (Panel page in _pages)
            {
                Controls.Add(page);
            }

            SetHolidayData(_calendar, holidayDataInfo);
            ShowPage(0);

            _themeHandler = delegate(object s, EventArgs e) { ApplyTheme(); };
            ThemeManager.Changed += _themeHandler;
            HandleCreated += delegate(object s, EventArgs e) { ApplyTheme(); };
            ApplyTheme();
        }

        /// <summary>节假日数据更新后重建法定节假日勾选组，并刷新数据年份。</summary>
        public void SetHolidayData(HolidayCalendar calendar, string info)
        {
            _calendar = calendar ?? new HolidayCalendar();
            _dataInfo.Text = info ?? "";
            foreach (PillToggle old in _statutoryBoxes)
            {
                _statutoryCard.Controls.Remove(old);
                old.Dispose();
            }
            _statutoryBoxes.Clear();
            foreach (KeyValuePair<string, string> kind in _calendar.HolidayKinds())
            {
                PillToggle box = MakeHolidayPill(_statutoryCard, kind.Key, kind.Value, 64);
                _tips.SetToolTip(box, StatutoryTip(kind.Key));
                _statutoryBoxes.Add(box);
            }
            LayoutHolidayPage();
        }

        /// <summary>预览用的倒计时结果（球上显示的那一项）。</summary>
        public void SetPreview(CountdownResult result)
        {
            foreach (BallPreview preview in _previews)
            {
                preview.Result = result;
            }
        }

        // ---------------- 页面 ----------------

        private void ShowPage(int index)
        {
            _page = index;
            for (int i = 0; i < _pages.Count; i++)
            {
                _pages[i].Visible = i == index;
                _navItems[i].Selected = i == index;
            }
        }

        private Panel NewPage(string title)
        {
            Panel page = new Panel();
            page.Location = new Point(SidebarWidth, 0);
            page.Width = PageWidth;
            ThemedLabel heading = new ThemedLabel();
            heading.Text = title;
            heading.Font = ThemeFonts.Ui(15f, FontStyle.Bold);
            heading.Location = new Point(PageMargin - 2, 18);
            page.Controls.Add(heading);
            return page;
        }

        private Panel BuildAppearancePage()
        {
            Panel page = NewPage("外观");
            CardPanel card = NewCard(page, 64, RowHeight * 3);

            _themeBox = new SegmentedControl();
            _themeBox.Items = new string[] { "跟随系统", "浅色", "深色" };
            _themeBox.Size = new Size(228, 28);
            _themeBox.SelectedIndex = (int)_settings.ThemeMode;
            _themeBox.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                Raise(ThemeModeChanged, (ThemeMode)_themeBox.SelectedIndex);
            };
            AddRow(card, 0, "外观模式", "「跟随系统」随 Windows 的浅色 / 深色切换", _themeBox);

            _accentBox = new AccentPicker();
            _accentBox.SelectedKey = _settings.Accent;
            _accentBox.SelectedKeyChanged += delegate(object s, EventArgs e)
            {
                _accentName.Text = Theme.FindAccent(_accentBox.SelectedKey).Name;
                Raise(AccentChanged, _accentBox.SelectedKey);
            };
            _accentName = AddRow(card, 1, "强调色", Theme.FindAccent(_settings.Accent).Name, _accentBox);

            _ballStyleBox = new SegmentedControl();
            _ballStyleBox.Items = new string[] { "强调色", "中性" };
            _ballStyleBox.Size = new Size(150, 28);
            _ballStyleBox.SelectedIndex = (int)_settings.BallStyle;
            _ballStyleBox.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                Raise(BallStyleChanged, (BallStyle)_ballStyleBox.SelectedIndex);
            };
            AddRow(card, 2, "球面", "强调色填充，或白 / 深灰底配强调色数字", _ballStyleBox);

            AddPreviewCard(page, 64 + RowHeight * 3 + 16);
            page.Height = 64 + RowHeight * 3 + 16 + 150 + PageMargin;
            return page;
        }

        private Panel BuildBallPage()
        {
            Panel page = NewPage("悬浮球");
            int y = 64;
            AddPreviewCard(page, y);
            y += 150 + 16;

            CardPanel sliders = NewCard(page, y, RowHeight * 3);
            _idleBar = MakeSlider(10, 100, 5, (int)Math.Round(_settings.IdleOpacity * 100.0));
            _idleValue = AddSliderRow(sliders, 0, "闲时透明度", "鼠标不在球上时", _idleBar, _idleBar.Value + "%");
            _idleBar.ValueChanged += delegate(object s, EventArgs e)
            {
                _idleValue.Text = _idleBar.Value + "%";
                UpdatePreviews();
                Raise(IdleOpacityChanged, _idleBar.Value / 100.0);
            };

            _activeBar = MakeSlider(10, 100, 5, (int)Math.Round(_settings.ActiveOpacity * 100.0));
            _activeValue = AddSliderRow(sliders, 1, "非闲时透明度", "鼠标停在球上、菜单打开时", _activeBar, _activeBar.Value + "%");
            _activeBar.ValueChanged += delegate(object s, EventArgs e)
            {
                _activeValue.Text = _activeBar.Value + "%";
                UpdatePreviews();
                Raise(ActiveOpacityChanged, _activeBar.Value / 100.0);
            };

            _diameterBar = MakeSlider(AppSettings.MinDiameter, AppSettings.MaxDiameter, 5, _settings.BallDiameter);
            _diameterValue = AddSliderRow(sliders, 2, "直径", AppSettings.MinDiameter + "–" + AppSettings.MaxDiameter + " px",
                _diameterBar, _diameterBar.Value + " px");
            _diameterBar.ValueChanged += delegate(object s, EventArgs e)
            {
                _diameterValue.Text = _diameterBar.Value + " px";
                UpdatePreviews();
                Raise(BallDiameterChanged, _diameterBar.Value);
            };
            y += RowHeight * 3 + 16;

            CardPanel switches = NewCard(page, y, RowHeight * 3);
            _topMostBox = new ToggleSwitch();
            _topMostBox.Checked = _settings.TopMost;
            _topMostBox.CheckedChanged += delegate(object s, EventArgs e) { Raise(TopMostChanged, _topMostBox.Checked); };
            AddRow(switches, 0, "窗口置顶", "始终显示在其他窗口上面", _topMostBox);

            _showCustomBox = new ToggleSwitch();
            _showCustomBox.Checked = _settings.ShowCustomDates;
            _showCustomBox.CheckedChanged += delegate(object s, EventArgs e) { Raise(ShowCustomDatesChanged, _showCustomBox.Checked); };
            AddRow(switches, 1, "显示自定义日期", "关掉后只显示勾选的节日，自定义目标仍然保留", _showCustomBox);

            _edgeHideBox = new ToggleSwitch();
            _edgeHideBox.Checked = _settings.EdgeHide;
            _edgeHideBox.CheckedChanged += delegate(object s, EventArgs e) { Raise(EdgeHideChanged, _edgeHideBox.Checked); };
            AddRow(switches, 2, "贴边隐藏", "拖到屏幕边缘松手，鼠标移开后缩进去只露一条，碰到再滑出来", _edgeHideBox);
            y += RowHeight * 3;

            page.Height = y + PageMargin;
            UpdatePreviews();
            return page;
        }

        private Panel BuildWidgetPage()
        {
            Panel page = NewPage("明细小组件");
            int y = 64;
            CardPanel switches = NewCard(page, y, RowHeight * 2);
            _widgetBox = new ToggleSwitch();
            _widgetBox.Checked = _settings.WidgetEnabled;
            _widgetBox.CheckedChanged += delegate(object s, EventArgs e)
            {
                if (!_syncing)
                {
                    Raise(WidgetEnabledChanged, _widgetBox.Checked);
                }
            };
            AddRow(switches, 0, "显示明细小组件", "在桌面上常驻显示倒计时明细，按住卡片可以拖动摆放", _widgetBox);
            _widgetTopMostBox = new ToggleSwitch();
            _widgetTopMostBox.Checked = _settings.WidgetTopMost;
            _widgetTopMostBox.CheckedChanged += delegate(object s, EventArgs e)
            {
                if (!_syncing)
                {
                    Raise(WidgetTopMostChanged, _widgetTopMostBox.Checked);
                }
            };
            AddRow(switches, 1, "固定置顶", "始终显示在其他窗口上面；小组件右上角的图钉也能切换", _widgetTopMostBox);
            y += RowHeight * 2 + 16;

            CardPanel sliders = NewCard(page, y, RowHeight * 2);
            _widgetIdleBar = MakeSlider(10, 100, 5, (int)Math.Round(_settings.WidgetOpacity * 100.0));
            _widgetIdleValue = AddSliderRow(sliders, 0, "透明度", "鼠标不在小组件上时", _widgetIdleBar, _widgetIdleBar.Value + "%");
            _widgetIdleBar.ValueChanged += delegate(object s, EventArgs e)
            {
                _widgetIdleValue.Text = _widgetIdleBar.Value + "%";
                Raise(WidgetOpacityChanged, _widgetIdleBar.Value / 100.0);
            };
            _widgetActiveBar = MakeSlider(10, 100, 5, (int)Math.Round(_settings.WidgetActiveOpacity * 100.0));
            _widgetActiveValue = AddSliderRow(sliders, 1, "聚焦透明度", "鼠标停在小组件上、拖动时", _widgetActiveBar, _widgetActiveBar.Value + "%");
            _widgetActiveBar.ValueChanged += delegate(object s, EventArgs e)
            {
                _widgetActiveValue.Text = _widgetActiveBar.Value + "%";
                Raise(WidgetActiveOpacityChanged, _widgetActiveBar.Value / 100.0);
            };
            y += RowHeight * 2 + 12;

            ThemedLabel hint = new ThemedLabel();
            hint.Tone = LabelTone.Secondary;
            hint.AutoSize = false;
            hint.Font = ThemeFonts.Ui(8.5f);
            hint.SetBounds(PageMargin + 2, y, CardWidth - 4, 56);
            hint.Text = "悬停悬浮球弹出的明细卡片就是这个小组件（总用聚焦透明度），点它的图钉会把小组件固定在那个位置。" +
                        "没有固定置顶时，单击悬浮球可以把小组件提到最前；固定置顶后，悬停悬浮球不再弹出卡片。";
            page.Controls.Add(hint);
            page.Height = y + 56 + PageMargin;
            return page;
        }

        /// <summary>在弹出卡片上点图钉开启了小组件后，同步这里的开关（不再发事件）。</summary>
        public void SetWidgetEnabled(bool value)
        {
            _syncing = true;
            try
            {
                _widgetBox.Checked = value;
            }
            finally
            {
                _syncing = false;
            }
        }

        /// <summary>小组件上点了图钉后，同步这里的开关（不再发事件）。</summary>
        public void SetWidgetTopMost(bool value)
        {
            _syncing = true;
            try
            {
                _widgetTopMostBox.Checked = value;
            }
            finally
            {
                _syncing = false;
            }
        }

        /// <summary>
        /// 「施舍小码哥」：左边微信收款码（嵌在 exe 里的资源，见 build.bat 的 /resource），右边几句话。
        /// 和其他页一样放在一张卡片里，窗口高度不因这一页变化。
        /// </summary>
        private Panel BuildSupportPage()
        {
            Panel page = NewPage("施舍小码哥");
            const int imageWidth = 300;
            Image qr = SupportImage.Load();
            int imageHeight = qr == null ? 400 : (int)Math.Round(qr.Height * (imageWidth / (double)qr.Width));
            CardPanel card = NewCard(page, 64, imageHeight + CardPad * 2);

            SupportImage picture = new SupportImage(qr);
            picture.SetBounds(CardPad, CardPad, imageWidth, imageHeight);
            card.Controls.Add(picture);

            int textX = CardPad + imageWidth + 20;
            int textWidth = CardWidth - textX - CardPad;
            ThemedLabel heading = new ThemedLabel();
            heading.Text = "给小码哥加个鸡腿";
            heading.Font = ThemeFonts.Ui(12f, FontStyle.Bold);
            heading.Location = new Point(textX, CardPad + 6);
            card.Controls.Add(heading);

            ThemedLabel body = new ThemedLabel();
            body.AutoSize = false;
            body.Tone = LabelTone.Secondary;
            body.Font = ThemeFonts.Ui(9.5f);
            body.SetBounds(textX, CardPad + 44, textWidth, imageHeight - 60);
            body.Text = "如果这个小工具帮你记住了某个重要的日子，或者让你更期待下一个假期，" +
                        "欢迎用微信扫一扫，请小码哥加个鸡腿。\r\n\r\n" +
                        "金额随意，心意最重要。\r\n\r\n" +
                        "不打赏也完全不影响使用，所有功能都是免费的。\r\n\r\n" +
                        "有问题或想法，欢迎到 GitHub 提 Issue：\r\nyzjstc/CountdownOrb\r\n\r\n" +
                        "谢谢你的支持！";
            card.Controls.Add(body);

            page.Height = 64 + imageHeight + CardPad * 2 + PageMargin;
            return page;
        }

        private Panel BuildHolidayPage()
        {
            Panel page = NewPage("节日提示");

            _statutoryCard = NewCard(page, 64, 100);
            _statutoryCount = AddCardHeader(_statutoryCard, "法定节假日");
            _updateButton = new FlatButton();
            _updateButton.Text = "立即更新";
            _updateButton.Size = new Size(84, 28);
            _updateButton.Location = new Point(CardWidth - CardPad - 84, 12);
            _tips.SetToolTip(_updateButton, "联网拉取今年和明年的法定节假日安排（每年 12 月 1 日 6 点也会自动拉取下一年）。");
            _updateButton.Click += delegate(object s, EventArgs e)
            {
                EventHandler handler = UpdateHolidayDataRequested;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            };
            _statutoryCard.Controls.Add(_updateButton);
            _dataInfo = new ThemedLabel();
            _dataInfo.Tone = LabelTone.Secondary;
            _dataInfo.AutoSize = false;
            _dataInfo.TextAlign = ContentAlignment.MiddleRight;
            _dataInfo.SetBounds(_updateButton.Left - 168, 12, 160, 28);
            _statutoryCard.Controls.Add(_dataInfo);

            _termCard = NewCard(page, 0, 100);
            _termCount = AddCardHeader(_termCard, "二十四节气");
            AddSelectAll(_termCard, _termBoxes);
            for (int row = 0; row < Seasons.Length; row++)
            {
                ThemedLabel season = new ThemedLabel();
                season.Text = Seasons[row];
                season.Tone = LabelTone.Secondary;
                season.Location = new Point(CardPad, 50 + row * PillRow + 6);
                _termCard.Controls.Add(season);
            }
            DateTime today = DateTime.Today;
            int index = 0;
            foreach (KeyValuePair<string, string> kind in Observances.SolarTermKinds())
            {
                PillToggle box = MakeHolidayPill(_termCard, kind.Key, kind.Value, 64);
                box.Location = new Point(CardPad + 28 + (index % 6) * (64 + PillGap), 50 + (index / 6) * PillRow);
                Holiday next = Observances.Next(kind.Key, today);
                if (next != null)
                {
                    DateTime moment = SolarTerms.MomentOf(next.Date.Year, SolarTerms.IndexOf(kind.Value));
                    _tips.SetToolTip(box, "下次：" + moment.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                        " 交节（北京时间），" + DaysText(next.Date, today));
                }
                _termBoxes.Add(box);
                index++;
            }

            _festivalCard = NewCard(page, 0, 100);
            _festivalCount = AddCardHeader(_festivalCard, "传统节日");
            AddSelectAll(_festivalCard, _festivalBoxes);
            index = 0;
            foreach (KeyValuePair<string, string> kind in Observances.FestivalKinds())
            {
                PillToggle box = MakeHolidayPill(_festivalCard, kind.Key, kind.Value, 55);
                box.Location = new Point(CardPad + index * (55 + 7), 50);
                Holiday next = Observances.Next(kind.Key, today);
                _tips.SetToolTip(box, "农历" + Observances.FestivalRule(kind.Key) +
                    (next == null ? "" : "，下次：" + Format(next.Date) + "，" + DaysText(next.Date, today)));
                _festivalBoxes.Add(box);
                index++;
            }

            _hint = new ThemedLabel();
            _hint.Tone = LabelTone.Secondary;
            _hint.AutoSize = false;
            _hint.Font = ThemeFonts.Ui(8.5f);
            _hint.Text = "勾选的节日和自定义目标一起参与「最近目标」：球上显示最近的一项，悬停卡片列出全部。" +
                         "节气按天文算法计算（北京时间），传统节日按农历由系统日历换算。鼠标停在选项上可看下次日期。";
            page.Controls.Add(_hint);
            return page;
        }

        /// <summary>法定节假日的个数随数据变化，所以这一页每次重建后都从上往下重排，窗口高度跟着变。</summary>
        private void LayoutHolidayPage()
        {
            int perRow = 7;
            for (int i = 0; i < _statutoryBoxes.Count; i++)
            {
                _statutoryBoxes[i].Location = new Point(CardPad + (i % perRow) * (64 + PillGap), 50 + (i / perRow) * PillRow);
            }
            int rows = Math.Max(1, (_statutoryBoxes.Count + perRow - 1) / perRow);
            int y = 64;
            _statutoryCard.SetBounds(PageMargin, y, CardWidth, 50 + rows * PillRow + 6);
            y += _statutoryCard.Height + 16;
            _termCard.SetBounds(PageMargin, y, CardWidth, 50 + Seasons.Length * PillRow + 6);
            y += _termCard.Height + 16;
            _festivalCard.SetBounds(PageMargin, y, CardWidth, 50 + PillRow + 6);
            y += _festivalCard.Height + 12;
            _hint.SetBounds(PageMargin + 2, y, CardWidth - 4, 38);
            y += 38;
            _holidayPage.Height = y + PageMargin;
            UpdateCounts();

            int height = 0;
            foreach (Panel page in _pages)
            {
                height = Math.Max(height, page.Height);
            }
            if (_pages.Count < PageNames.Length)
            {
                height = Math.Max(height, _holidayPage.Height);
            }
            foreach (Panel page in _pages)
            {
                page.Height = height;
            }
            _sidebar.SetBounds(0, 0, SidebarWidth, height);
            ClientSize = new Size(SidebarWidth + PageWidth, height);
        }

        private void UpdateCounts()
        {
            _statutoryCount.Text = CountText(_statutoryBoxes);
            _termCount.Text = CountText(_termBoxes);
            _festivalCount.Text = CountText(_festivalBoxes);
        }

        private static string CountText(List<PillToggle> boxes)
        {
            int on = 0;
            foreach (PillToggle box in boxes)
            {
                if (box.Checked)
                {
                    on++;
                }
            }
            return on + "/" + boxes.Count;
        }

        private void ApplyTheme()
        {
            ThemeUtil.Apply(this);
            foreach (BallPreview preview in _previews)
            {
                preview.Invalidate();
            }
        }

        private void UpdatePreviews()
        {
            if (_idleBar == null || _activeBar == null || _diameterBar == null)
            {
                return;
            }
            foreach (BallPreview preview in _previews)
            {
                preview.IdleOpacity = _idleBar.Value / 100.0;
                preview.ActiveOpacity = _activeBar.Value / 100.0;
                preview.Diameter = _diameterBar.Value;
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        // ---------------- 控件工厂 ----------------

        private static CardPanel NewCard(Panel page, int y, int height)
        {
            CardPanel card = new CardPanel();
            card.SetBounds(PageMargin, y, CardWidth, height);
            for (int i = 1; i * RowHeight < height && height % RowHeight == 0; i++)
            {
                card.Separators.Add(i * RowHeight);
            }
            page.Controls.Add(card);
            return card;
        }

        /// <summary>卡片里的一行：左边标题 + 灰色说明，右边控件垂直居中。返回说明文字的标签。</summary>
        private static ThemedLabel AddRow(CardPanel card, int row, string title, string detail, Control right)
        {
            int y = row * RowHeight;
            ThemedLabel name = new ThemedLabel();
            name.Text = title;
            name.Location = new Point(CardPad, y + 9);
            card.Controls.Add(name);
            ThemedLabel note = new ThemedLabel();
            note.Text = detail;
            note.Tone = LabelTone.Secondary;
            note.Font = ThemeFonts.Ui(8f);
            note.Location = new Point(CardPad, y + 29);
            card.Controls.Add(note);
            right.Location = new Point(CardWidth - CardPad - right.Width, y + (RowHeight - right.Height) / 2);
            card.Controls.Add(right);
            return note;
        }

        private static ThemedLabel AddSliderRow(CardPanel card, int row, string title, string detail, FlatSlider slider, string value)
        {
            ThemedLabel valueLabel = new ThemedLabel();
            valueLabel.AutoSize = false;
            valueLabel.Size = new Size(52, 20);
            valueLabel.TextAlign = ContentAlignment.MiddleRight;
            valueLabel.Text = value;
            valueLabel.Location = new Point(CardWidth - CardPad - 52, row * RowHeight + (RowHeight - 20) / 2);
            card.Controls.Add(valueLabel);
            slider.Width = 230;
            AddRow(card, row, title, detail, slider);
            slider.Left = valueLabel.Left - 10 - slider.Width;
            return valueLabel;
        }

        private static ThemedLabel AddCardHeader(CardPanel card, string title)
        {
            ThemedLabel name = new ThemedLabel();
            name.Text = title;
            name.Font = ThemeFonts.Ui(9.5f, FontStyle.Bold);
            name.Location = new Point(CardPad, 17);
            card.Controls.Add(name);
            ThemedLabel count = new ThemedLabel();
            count.Tone = LabelTone.Secondary;
            count.Location = new Point(CardPad + TextRenderer.MeasureText(title, name.Font).Width + 2, 18);
            card.Controls.Add(count);
            return count;
        }

        private void AddSelectAll(CardPanel card, List<PillToggle> boxes)
        {
            FlatButton none = new FlatButton();
            none.Kind = ButtonKind.Plain;
            none.Text = "全不选";
            none.Size = new Size(60, 28);
            none.Location = new Point(CardWidth - CardPad - 60 + 6, 12);
            none.Click += delegate(object s, EventArgs e) { SetAll(boxes, false); };
            card.Controls.Add(none);
            FlatButton all = new FlatButton();
            all.Kind = ButtonKind.Plain;
            all.Text = "全选";
            all.Size = new Size(48, 28);
            all.Location = new Point(none.Left - 50, 12);
            all.Click += delegate(object s, EventArgs e) { SetAll(boxes, true); };
            card.Controls.Add(all);
        }

        private void AddPreviewCard(Panel page, int y)
        {
            CardPanel card = NewCard(page, y, 150);
            BallPreview preview = new BallPreview();
            preview.SetBounds(CardPad, CardPad, CardWidth - CardPad * 2, 150 - CardPad * 2);
            card.Controls.Add(preview);
            _previews.Add(preview);
        }

        private PillToggle MakeHolidayPill(CardPanel card, string key, string name, int width)
        {
            PillToggle box = new PillToggle();
            box.Text = name;
            box.Size = new Size(width, PillHeight);
            box.Checked = _settings.IsHolidayEnabled(key);
            string captured = key;
            box.CheckedChanged += delegate(object s, EventArgs e)
            {
                UpdateCounts();
                EventHandler<HolidayToggleEventArgs> handler = HolidayToggled;
                if (handler != null)
                {
                    handler(this, new HolidayToggleEventArgs(captured, box.Checked));
                }
            };
            card.Controls.Add(box);
            return box;
        }

        private static FlatSlider MakeSlider(int min, int max, int step, int value)
        {
            FlatSlider bar = new FlatSlider();
            bar.Minimum = min;
            bar.Maximum = max;
            bar.Step = step;
            bar.Value = Math.Max(min, Math.Min(max, value));
            return bar;
        }

        private static void SetAll(List<PillToggle> boxes, bool value)
        {
            foreach (PillToggle box in boxes)
            {
                box.Checked = value;
            }
        }

        // ---------------- 文案 ----------------

        private string StatutoryTip(string key)
        {
            DateTime today = DateTime.Today;
            Holiday next = null;
            foreach (Holiday h in _calendar.Holidays)
            {
                if (h.Key == key && h.Date >= today && (next == null || h.Date < next.Date))
                {
                    next = h;
                }
            }
            if (next == null)
            {
                return "今天之后暂无放假安排数据。";
            }
            string range = next.EndDate > next.Date
                ? Format(next.Date) + " 至 " + Format(next.EndDate)
                : Format(next.Date);
            return "下次放假：" + range + "，" + DaysText(next.Date, today);
        }

        private static string DaysText(DateTime date, DateTime today)
        {
            int days = (date - today).Days;
            return days == 0 ? "就是今天" : "还有 " + days + " 天";
        }

        private static string Format(DateTime date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private void Raise<T>(EventHandler<ValueEventArgs<T>> handler, T value)
        {
            if (handler != null)
            {
                handler(this, new ValueEventArgs<T>(value));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ThemeManager.Changed -= _themeHandler;
                _tips.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>设置窗左侧边栏的底板（侧栏色 + 右侧细分隔线）。</summary>
    internal sealed class SidebarPanel : Panel, IThemed
    {
        public SidebarPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.Current.SidebarBack;
        }

        public void ApplyTheme(Theme theme)
        {
            BackColor = theme.SidebarBack;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            using (Pen pen = new Pen(ThemeManager.Current.Separator))
            {
                e.Graphics.DrawLine(pen, Width - 1, 0, Width - 1, Height);
            }
        }
    }

    /// <summary>侧边栏的一项：彩色圆角方块图标 + 文字，选中时整项强调色底。</summary>
    internal sealed class SidebarItem : FlatControl
    {
        private bool _selected;

        public SidebarItem()
        {
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        /// <summary>0 外观，1 悬浮球，2 节日提示，3 明细小组件，4 施舍小码哥。</summary>
        public int IconKind { get; set; }

        public bool Selected
        {
            get { return _selected; }
            set { _selected = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            RectangleF r = new RectangleF(0, 0, Width, Height);
            if (_selected)
            {
                Shapes.FillRound(g, t.Accent, r, 7f);
            }
            else if (IsHover)
            {
                Shapes.FillRound(g, Theme.Blend(BackColor, t.Label, 0.07), r, 7f);
            }
            RectangleF icon = new RectangleF(8, (Height - 22) / 2f, 22, 22);
            Color[] colors = new Color[]
            {
                Color.FromArgb(88, 86, 214), Color.FromArgb(0, 122, 255),
                Color.FromArgb(255, 59, 48), Color.FromArgb(48, 176, 199), Color.FromArgb(255, 45, 85)
            };
            Shapes.FillRound(g, colors[Math.Max(0, Math.Min(colors.Length - 1, IconKind))], icon, 6f);
            DrawGlyph(g, icon);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(40, 0, Width - 44, Height), _selected ? t.OnAccent : t.Label,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        private void DrawGlyph(Graphics g, RectangleF icon)
        {
            float cx = icon.X + icon.Width / 2f;
            float cy = icon.Y + icon.Height / 2f;
            using (SolidBrush white = new SolidBrush(Color.White))
            using (Pen pen = new Pen(Color.White, 1.6f))
            {
                if (IconKind == 0)
                {
                    g.DrawEllipse(pen, cx - 6f, cy - 6f, 12f, 12f);
                    g.FillPie(white, cx - 6f, cy - 6f, 12f, 12f, 90, 180);
                }
                else if (IconKind == 1)
                {
                    g.FillEllipse(white, cx - 6f, cy - 6f, 12f, 12f);
                }
                else if (IconKind == 4)
                {
                    // 爱心
                    using (System.Drawing.Drawing2D.GraphicsPath heart = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        heart.AddBezier(cx, cy + 5.5f, cx - 7.5f, cy, cx - 6.5f, cy - 6.5f, cx, cy - 3f);
                        heart.AddBezier(cx, cy - 3f, cx + 6.5f, cy - 6.5f, cx + 7.5f, cy, cx, cy + 5.5f);
                        heart.CloseFigure();
                        g.FillPath(white, heart);
                    }
                }
                else if (IconKind == 3)
                {
                    // 列表：三行「圆点 + 横线」
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    for (int i = -1; i <= 1; i++)
                    {
                        float ly = cy + i * 4.5f;
                        g.FillEllipse(white, cx - 6.5f, ly - 1.3f, 2.6f, 2.6f);
                        g.DrawLine(pen, cx - 2f, ly, cx + 6f, ly);
                    }
                }
                else
                {
                    RectangleF body = new RectangleF(cx - 6.5f, cy - 5.5f, 13f, 12f);
                    Shapes.StrokeRound(g, Color.White, 1.5f, body, 2.5f);
                    g.FillRectangle(white, body.X, body.Y, body.Width, 3.5f);
                    g.FillEllipse(white, cx - 3.6f, cy + 1f, 2.6f, 2.6f);
                    g.FillEllipse(white, cx + 1f, cy + 1f, 2.6f, 2.6f);
                }
            }
        }
    }

    /// <summary>
    /// 「施舍小码哥」页的收款码图片：从 exe 内嵌资源读取，高质量缩放、圆角裁切。
    /// 资源缺失（比如没用 build.bat 编译）时显示一句提示。
    /// </summary>
    internal sealed class SupportImage : FlatControl
    {
        public const string ResourceName = "FloatingBall.WechatPay.png";
        private static Image _cached;
        private readonly Image _image;

        public SupportImage(Image image)
        {
            _image = image;
            TabStop = false;
        }

        /// <summary>读一次内嵌资源并缓存（拷成独立位图，不依赖资源流）；没有资源返回 null。</summary>
        public static Image Load()
        {
            if (_cached != null)
            {
                return _cached;
            }
            try
            {
                using (System.IO.Stream stream = typeof(SupportImage).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (stream == null)
                    {
                        return null;
                    }
                    using (Image raw = Image.FromStream(stream))
                    {
                        _cached = new Bitmap(raw);
                    }
                }
            }
            catch (Exception)
            {
                _cached = null;
            }
            return _cached;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            if (_image == null)
            {
                Shapes.FillRound(g, Fill(false), r, 10f);
                TextRenderer.DrawText(g, "收款码图片没有打包进程序", Font, Rectangle.Round(r), T.SecondaryLabel, CenterText);
                return;
            }
            // 先高质量缩放成控件大小的位图，再用它当纹理填圆角路径：圆角边缘是抗锯齿的（SetClip 会是硬边）。
            if (_scaled == null || _scaled.Size != Size)
            {
                if (_scaled != null)
                {
                    _scaled.Dispose();
                }
                _scaled = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
                using (Graphics sg = Graphics.FromImage(_scaled))
                {
                    sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    sg.DrawImage(_image, new Rectangle(0, 0, _scaled.Width, _scaled.Height));
                }
            }
            using (GraphicsPath path = Shapes.RoundRect(r, 10f))
            using (TextureBrush brush = new TextureBrush(_scaled))
            {
                g.FillPath(brush, path);
            }
        }

        private Bitmap _scaled;

        protected override void Dispose(bool disposing)
        {
            if (disposing && _scaled != null)
            {
                _scaled.Dispose();
                _scaled = null;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 设置窗里的预览：一块渐变「桌面」上并排画两个球，左边是非闲时透明度，右边是闲时透明度，
    /// 下方注明透明度。球面用当前配色和真实的倒计时结果。
    /// </summary>
    internal sealed class BallPreview : FlatControl
    {
        private CountdownResult _result;
        private int _diameter = AppSettings.DefaultDiameter;
        private double _idle = 0.3;
        private double _active = 0.7;

        public CountdownResult Result
        {
            get { return _result; }
            set { _result = value; Invalidate(); }
        }

        public int Diameter
        {
            get { return _diameter; }
            set { _diameter = value; Invalidate(); }
        }

        public double IdleOpacity
        {
            get { return _idle; }
            set { _idle = value; Invalidate(); }
        }

        public double ActiveOpacity
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Shapes.Smooth(g);
            Theme t = T;
            RectangleF area = new RectangleF(0, 0, Width, Height);
            Color a = t.Dark ? Color.FromArgb(38, 52, 96) : Color.FromArgb(120, 160, 230);
            Color b = t.Dark ? Color.FromArgb(78, 44, 88) : Color.FromArgb(200, 150, 220);
            using (LinearGradientBrush wall = new LinearGradientBrush(area, a, b, 20f))
            using (GraphicsPath path = Shapes.RoundRect(area, 8f))
            {
                g.FillPath(wall, path);
            }

            int d = Math.Max(AppSettings.MinDiameter, Math.Min(Height - 28, _diameter));
            CountdownResult result = _result ?? CountdownResult.Empty();
            using (Bitmap ball = BallRenderer.CreateImage(d, result, t))
            {
                float gap = Width / 4f;
                DrawBall(g, ball, Width / 2f - gap, (Height - 20) / 2f, _active, "非闲时 " + Percent(_active));
                DrawBall(g, ball, Width / 2f + gap, (Height - 20) / 2f, _idle, "闲时 " + Percent(_idle));
            }
        }

        private void DrawBall(Graphics g, Bitmap ball, float cx, float cy, double opacity, string caption)
        {
            ColorMatrix matrix = new ColorMatrix();
            matrix.Matrix33 = (float)opacity;
            using (ImageAttributes attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(matrix);
                Rectangle dest = new Rectangle((int)(cx - ball.Width / 2f), (int)(cy - ball.Height / 2f), ball.Width, ball.Height);
                g.DrawImage(ball, dest, 0, 0, ball.Width, ball.Height, GraphicsUnit.Pixel, attributes);
            }
            TextRenderer.DrawText(g, caption, ThemeFonts.Ui(8f), new Rectangle((int)cx - 60, Height - 22, 120, 18),
                Color.FromArgb(240, 255, 255, 255), CenterText);
        }

        private static string Percent(double value)
        {
            return ((int)Math.Round(value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
        }
    }
}
