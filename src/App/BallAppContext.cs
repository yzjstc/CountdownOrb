using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using FloatingBall.Core;
using FloatingBall.UI;

namespace FloatingBall.App
{
    /// <summary>
    /// 应用编排层：装配配置 / 自定义目标 / 节假日数据 / 计算器 / 窗体 / 菜单 / 调度器 / 数据更新器，
    /// 统一处理「启动、每日 0 点、勾选节日、改自定义目标、节假日数据更新」这些重算时机，
    /// 并管理托盘图标、悬浮球显隐和「再次启动时唤起已运行实例」。
    /// </summary>
    public sealed class BallAppContext : ApplicationContext
    {
        private readonly SettingsStore _store;
        private readonly AppSettings _settings;
        private readonly CustomTargetStore _targetStore;
        private List<CustomTarget> _targets;
        private readonly HolidayFileSource _source;
        private readonly HolidayCalculator _calculator;
        private readonly RefreshScheduler _scheduler;
        private readonly HolidayUpdater _updater;
        private readonly FloatingBallForm _ball;
        private readonly DetailWidgetForm _widget;
        private readonly ContextMenuFactory _menuFactory;
        private SettingsForm _settingsForm;
        private readonly SynchronizationContext _ui;
        private RegisteredWaitHandle _activateWait;
        private NotifyIcon _trayIcon;
        private Icon _trayIconImage;
        private bool _ownsTrayIconImage;
        private bool _isIdle;
        /// <summary>启动自检没能下载到的年份（0 表示没有）；之后的重试补上时再提示一次。</summary>
        private int _selfCheckMissingYear;
        /// <summary>最近一次重算的结果，设置窗的预览用。</summary>
        private CountdownResult _lastResult;

        public BallAppContext(EventWaitHandle activateSignal)
        {
            _store = new SettingsStore();
            _settings = _store.Load();
            // 配色要在创建任何窗体之前就位，球面和菜单第一次绘制就用对的颜色。
            ThemeManager.Configure(_settings.ThemeMode, _settings.Accent, _settings.BallStyle);

            // 自定义目标只认 customtargets.json。文件还不存在时（首次升级）从旧版设置里迁移一次，
            // 随后立刻重写 appsettings.json 去掉旧字段，此后两边不再有任何关联。
            _targetStore = new CustomTargetStore();
            if (_targetStore.Exists)
            {
                _targets = _targetStore.Load();
            }
            else
            {
                _targets = new List<CustomTarget>(_store.LegacyCustomTargets);
                _targetStore.Save(_targets);
                _store.Save(_settings);
            }

            _source = new HolidayFileSource(DataFiles.HolidayDirectory);
            _calculator = new HolidayCalculator(_source);

            _scheduler = new RefreshScheduler();
            _scheduler.RefreshRequired += delegate(object s, EventArgs e)
            {
                Recalculate();
            };

            _ball = new FloatingBallForm();
            MainForm = _ball;
            // 创建过窗体后 WinForms 同步上下文才就位，后台线程靠它回到 UI 线程。
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            // 同步上下文就位后再订阅系统事件，「跟随系统」切换浅色 / 深色时回调才在 UI 线程。
            ThemeManager.WatchSystem();
            _ball.SetDiameter(_settings.BallDiameter);
            _ball.SetTopMost(_settings.TopMost);
            RestorePosition();
            _ball.SetEdgeHide(_settings.EdgeHide);
            _ball.IdleStateChanged += OnIdleStateChanged;
            _ball.MovedByUser += OnMovedByUser;
            _ball.Clicked += delegate(object s, EventArgs e)
            {
                // 小组件没置顶时可能被别的窗口盖住，单击球把它提到前面。
                if (_settings.WidgetEnabled)
                {
                    _widget.BringToFrontQuietly();
                }
            };

            _widget = new DetailWidgetForm();
            _widget.SetOpacity(_settings.WidgetOpacity, _settings.WidgetActiveOpacity);
            _widget.SetPinned(_settings.WidgetTopMost);
            _widget.PinnedChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.WidgetTopMost = e.Value;
                _store.Save(_settings);
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.SetWidgetTopMost(e.Value);
                }
                UpdateHoverCard();
            };
            _widget.AddTargetRequested += delegate(object s, EventArgs e) { EditCustomTargets(); };

            // 悬停弹出的明细卡片和常驻小组件是同一个东西：同样的外观、放大镜、添加按钮和图钉。
            // 弹出的卡片总是用「聚焦透明度」；点它的图钉 = 把常驻小组件开启、固定置顶并放在这个位置。
            DetailWidgetForm popup = _ball.HoverCard;
            popup.SetOpacity(_settings.WidgetActiveOpacity, _settings.WidgetActiveOpacity);
            popup.AddTargetRequested += delegate(object s, EventArgs e)
            {
                _ball.DismissTip();
                EditCustomTargets();
            };
            popup.PinHereRequested += delegate(object s, ValueEventArgs<Point> e) { PinWidgetAt(e.Value); };
            _widget.MovedByUser += delegate(object s, ValueEventArgs<Point> e)
            {
                _settings.WidgetX = e.Value.X;
                _settings.WidgetY = e.Value.Y;
                _settings.HasWidgetPosition = true;
                _store.Save(_settings);
            };
            UpdateHoverCard();

            _menuFactory = new ContextMenuFactory();
            ContextMenuStrip menu = _menuFactory.Build();
            _menuFactory.SetCustomTargetCount(_targets.Count);
            _ball.SetContextMenu(menu);
            CreateTrayIcon(menu);
            WireMenuEvents();

            _updater = new HolidayUpdater(DataFiles.HolidayDirectory, _settings.HolidayUrlTemplate);
            _updater.Completed += OnHolidayUpdateCompleted;

            if (activateSignal != null)
            {
                _activateWait = ThreadPool.RegisterWaitForSingleObject(activateSignal,
                    delegate(object state, bool timedOut)
                    {
                        _ui.Post(delegate(object s) { ShowFromSecondLaunch(); }, null);
                    }, null, Timeout.Infinite, false);
            }

            _isIdle = true;
            _ball.Show();
            ApplyOpacity();
            _scheduler.RequestRefresh();
            ApplyWidgetVisibility();
            _updater.Start();
        }

        /// <summary>
        /// 按开关显示 / 隐藏明细小组件。第一次显示时恢复保存的位置；保存的位置已不在任何屏幕上
        /// （例如副屏拔掉了）就放到主屏右上角。
        /// </summary>
        private void ApplyWidgetVisibility()
        {
            if (!_settings.WidgetEnabled)
            {
                if (_widget.Visible)
                {
                    _widget.Hide();
                }
                return;
            }
            if (_widget.Visible)
            {
                return;
            }
            Point location = new Point(_settings.WidgetX, _settings.WidgetY);
            if (!_settings.HasWidgetPosition || !_widget.IsValidLocation(location))
            {
                location = _widget.DefaultLocation();
            }
            _widget.ShowAt(location);
        }

        /// <summary>
        /// 弹出卡片上点了图钉：开启常驻小组件、固定置顶、放到弹出卡片所在的位置并保存；
        /// 弹出卡片收起，设置窗（若开着）的两个开关同步。之后悬停悬浮球不再弹卡片。
        /// </summary>
        private void PinWidgetAt(Point location)
        {
            _settings.WidgetEnabled = true;
            _settings.WidgetTopMost = true;
            _settings.WidgetX = location.X;
            _settings.WidgetY = location.Y;
            _settings.HasWidgetPosition = true;
            _store.Save(_settings);
            _ball.DismissTip();
            _widget.SetPinned(true);
            _widget.ShowAt(location);
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.SetWidgetEnabled(true);
                _settingsForm.SetWidgetTopMost(true);
            }
            UpdateHoverCard();
        }

        /// <summary>小组件开着并且置顶时，明细一直看得见，悬停悬浮球就不再弹同样的卡片。</summary>
        private void UpdateHoverCard()
        {
            _ball.HoverCardEnabled = !(_settings.WidgetEnabled && _settings.WidgetTopMost);
        }

        /// <summary>
        /// 托盘图标直接取 exe 内嵌图标（build.bat 的 /win32icon），无需额外拷贝 ico；
        /// 菜单与球体右键共用同一实例，避免控件出现两套状态。
        /// </summary>
        private void CreateTrayIcon(ContextMenuStrip menu)
        {
            _trayIconImage = null;
            _ownsTrayIconImage = false;
            try
            {
                _trayIconImage = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                _ownsTrayIconImage = _trayIconImage != null;
            }
            catch (Exception)
            {
                _trayIconImage = null;
            }
            if (_trayIconImage == null)
            {
                // 提取失败不能阻断启动，退回系统自带图标；该图标不是 ours，退出时不释放。
                _trayIconImage = SystemIcons.Application;
                _ownsTrayIconImage = false;
            }

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _trayIconImage;
            _trayIcon.Text = "悬浮球倒计时";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += OnTrayDoubleClick;
            _trayIcon.Visible = true;
        }

        private void OnTrayDoubleClick(object sender, EventArgs e)
        {
            ToggleBallVisibility();
        }

        private void ToggleBallVisibility()
        {
            SetBallShown(!_ball.Visible);
        }

        private void SetBallShown(bool show)
        {
            _ball.SetShown(show);
            _menuFactory.SetBallVisible(show);
            if (show)
            {
                ApplyOpacity();
            }
        }

        /// <summary>用户再次双击 exe：已隐藏就显示出来，并提到最前。</summary>
        private void ShowFromSecondLaunch()
        {
            if (_ball == null || _ball.IsDisposed)
            {
                return;
            }
            SetBallShown(true);
            _ball.KeepOnScreen();
            _ball.Peek();
        }

        private void DisposeTrayIcon()
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.DoubleClick -= OnTrayDoubleClick;
                _trayIcon.ContextMenuStrip = null;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayIconImage != null && _ownsTrayIconImage)
            {
                _trayIconImage.Dispose();
            }
            _trayIconImage = null;
            _ownsTrayIconImage = false;
        }

        /// <summary>
        /// 打开独立设置窗管理多条自定义目标。传副本进去，取消时原数据不动；
        /// 确定后整份写回 customtargets.json，再刷新菜单条数并重算球体与提示窗。
        /// </summary>
        private void EditCustomTargets()
        {
            List<CustomTarget> copy = new List<CustomTarget>();
            foreach (CustomTarget item in _targets)
            {
                if (item != null)
                {
                    copy.Add(item.Clone());
                }
            }

            using (CustomTargetsForm form = new CustomTargetsForm(copy, _source.GetCalendar()))
            {
                if (form.ShowDialog() != DialogResult.OK)
                {
                    return;
                }
                _targets = form.GetTargets();
                if (!_targetStore.Save(_targets))
                {
                    MessageBox.Show("自定义目标保存失败，请检查程序目录是否可写：\r\n" +
                        DataFiles.CustomTargetsPath, "悬浮球倒计时",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                _menuFactory.SetCustomTargetCount(_targets.Count);
                _scheduler.RequestRefresh();
            }
        }

        private void WireMenuEvents()
        {
            _menuFactory.EditCustomTargetsRequested += delegate(object s, EventArgs e)
            {
                EditCustomTargets();
            };
            _menuFactory.OpenSettingsRequested += delegate(object s, EventArgs e)
            {
                OpenSettings();
            };
            _menuFactory.MenuVisibilityChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _ball.SetMenuOpen(e.Value);
                _ball.EvaluateIdleState();
            };
            _menuFactory.ExitRequested += delegate(object s, EventArgs e)
            {
                Exit();
            };
            _menuFactory.ToggleBallVisibilityRequested += delegate(object s, EventArgs e)
            {
                ToggleBallVisibility();
            };
        }

        /// <summary>
        /// 设置窗只开一个，已开着就提到前面。改动即时生效：透明度、直径马上作用到球上，
        /// 勾选节日马上重算；关窗时再保存一次（拖滑块时不逐格写文件）。
        /// </summary>
        private void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Activate();
                return;
            }
            SettingsForm form = new SettingsForm(_settings, _source.GetCalendar(), DescribeHolidayData());
            form.IdleOpacityChanged += delegate(object s, ValueEventArgs<double> e)
            {
                _settings.IdleOpacity = e.Value;
                if (_isIdle)
                {
                    ApplyOpacity();
                }
            };
            form.ActiveOpacityChanged += delegate(object s, ValueEventArgs<double> e)
            {
                _settings.ActiveOpacity = e.Value;
                if (!_isIdle)
                {
                    ApplyOpacity();
                }
            };
            form.BallDiameterChanged += delegate(object s, ValueEventArgs<int> e)
            {
                _settings.BallDiameter = e.Value;
                _ball.SetDiameter(e.Value);
                // 变大后可能伸出屏幕边缘，收回工作区并记下新位置，重启后仍在原处。
                _ball.KeepOnScreen();
                SavePosition(_ball.HomeLocation);
            };
            form.EdgeHideChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.EdgeHide = e.Value;
                _store.Save(_settings);
                _ball.SetEdgeHide(e.Value);
            };
            form.TopMostChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.TopMost = e.Value;
                _ball.SetTopMost(e.Value);
                _store.Save(_settings);
            };
            form.ShowCustomDatesChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.ShowCustomDates = e.Value;
                _store.Save(_settings);
                _scheduler.RequestRefresh();
            };
            form.WidgetEnabledChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.WidgetEnabled = e.Value;
                _store.Save(_settings);
                ApplyWidgetVisibility();
                UpdateHoverCard();
            };
            form.WidgetTopMostChanged += delegate(object s, ValueEventArgs<bool> e)
            {
                _settings.WidgetTopMost = e.Value;
                _store.Save(_settings);
                _widget.SetPinned(e.Value);
                UpdateHoverCard();
            };
            form.WidgetOpacityChanged += delegate(object s, ValueEventArgs<double> e)
            {
                _settings.WidgetOpacity = e.Value;
                _widget.SetOpacity(_settings.WidgetOpacity, _settings.WidgetActiveOpacity);
            };
            form.WidgetActiveOpacityChanged += delegate(object s, ValueEventArgs<double> e)
            {
                _settings.WidgetActiveOpacity = e.Value;
                _widget.SetOpacity(_settings.WidgetOpacity, _settings.WidgetActiveOpacity);
                _ball.HoverCard.SetOpacity(_settings.WidgetActiveOpacity, _settings.WidgetActiveOpacity);
            };
            form.ThemeModeChanged += delegate(object s, ValueEventArgs<ThemeMode> e)
            {
                _settings.ThemeMode = e.Value;
                ApplyTheme();
            };
            form.AccentChanged += delegate(object s, ValueEventArgs<string> e)
            {
                _settings.Accent = e.Value;
                ApplyTheme();
            };
            form.BallStyleChanged += delegate(object s, ValueEventArgs<BallStyle> e)
            {
                _settings.BallStyle = e.Value;
                ApplyTheme();
            };
            form.HolidayToggled += delegate(object s, HolidayToggleEventArgs e)
            {
                _settings.SetHolidayEnabled(e.Key, e.Enabled);
                _store.Save(_settings);
                _scheduler.RequestRefresh();
            };
            form.UpdateHolidayDataRequested += delegate(object s, EventArgs e)
            {
                if (!_updater.UpdateNow())
                {
                    ShowBalloon("节假日数据正在更新，请稍候。", ToolTipIcon.Info);
                }
            };
            form.FormClosed += delegate(object s, FormClosedEventArgs e)
            {
                // 非模态窗口关闭后由 WinForms 自行释放。
                _store.Save(_settings);
                _settingsForm = null;
            };
            _settingsForm = form;
            form.SetPreview(_lastResult);
            form.Show();
        }

        /// <summary>外观改动：保存并换配色，球、悬停卡片、菜单和打开着的窗口各自响应 ThemeManager.Changed。</summary>
        private void ApplyTheme()
        {
            _store.Save(_settings);
            ThemeManager.Configure(_settings.ThemeMode, _settings.Accent, _settings.BallStyle);
        }

        /// <summary>
        /// 有年份更新成功就重读数据文件、重建设置窗里的法定节假日组（若开着）并重算。
        /// 托盘气泡报告：手动更新的结果；启动自检的结果；
        /// 启动自检没下载到的那一年，之后由定时重试补上时再报一次（重试失败不再提示）。
        /// </summary>
        private void OnHolidayUpdateCompleted(object sender, HolidayUpdateEventArgs e)
        {
            if (e.UpdatedYears.Count > 0)
            {
                _source.Reload();
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.SetHolidayData(_source.GetCalendar(), DescribeHolidayData());
                }
                _scheduler.RequestRefresh();
            }
            bool ok;
            string text = UpdateNotice(e, ref _selfCheckMissingYear, out ok);
            if (text != null)
            {
                ShowBalloon(text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
            }
        }

        /// <summary>
        /// 一次更新结果要不要弹气泡、弹什么；返回 null 表示不提示。
        /// missingYear 记着启动自检没下载到的年份（0 表示没有），由这里维护。
        /// </summary>
        private static string UpdateNotice(HolidayUpdateEventArgs e, ref int missingYear, out bool ok)
        {
            List<string> lines = new List<string>();
            ok = e.UpdatedYears.Count > 0;
            switch (e.Trigger)
            {
                case HolidayUpdateTrigger.SelfCheck:
                    int year = e.RequestedYears[0];
                    ok = e.UpdatedYears.Contains(year);
                    missingYear = ok ? 0 : year;
                    lines.Add("启动自检：本地没有 " + year.ToString(CultureInfo.InvariantCulture) + " 年的节假日数据。");
                    if (e.UpdatedYears.Count > 0)
                    {
                        lines.Add("已下载 " + JoinYears(e.UpdatedYears) + " 年节假日数据。");
                    }
                    lines.AddRange(e.Errors);
                    if (!ok)
                    {
                        lines.Add("每 " + ((int)HolidayUpdater.MissingRetryInterval.TotalMinutes).ToString(CultureInfo.InvariantCulture) +
                                  " 分钟自动重试，也可以在「设置」里点「立即更新」。");
                    }
                    break;

                case HolidayUpdateTrigger.Scheduled:
                    // 平时的定时更新不打扰；只有启动自检缺的那一年后来补上了才报一次，重试失败不再提示。
                    if (missingYear == 0 || !e.UpdatedYears.Contains(missingYear))
                    {
                        return null;
                    }
                    missingYear = 0;
                    lines.Add("已下载 " + JoinYears(e.UpdatedYears) + " 年节假日数据。");
                    break;

                default:
                    if (missingYear != 0 && e.UpdatedYears.Contains(missingYear))
                    {
                        missingYear = 0;
                    }
                    if (e.UpdatedYears.Count > 0)
                    {
                        lines.Add("已更新 " + JoinYears(e.UpdatedYears) + " 年节假日数据。");
                    }
                    lines.AddRange(e.Errors);
                    break;
            }
            return string.Join("\r\n", lines.ToArray());
        }

        private static string JoinYears(List<int> years)
        {
            List<string> parts = new List<string>();
            foreach (int year in years)
            {
                parts.Add(year.ToString(CultureInfo.InvariantCulture));
            }
            return string.Join("、", parts.ToArray());
        }

        private void ShowBalloon(string text, ToolTipIcon icon)
        {
            if (_trayIcon == null || string.IsNullOrEmpty(text))
            {
                return;
            }
            _trayIcon.ShowBalloonTip(5000, "节假日数据", text, icon);
        }

        private string DescribeHolidayData()
        {
            List<int> years = _source.GetCalendar().Years;
            if (years.Count == 0)
            {
                return "暂无数据";
            }
            if (years.Count == 1)
            {
                return "已有 " + years[0].ToString(CultureInfo.InvariantCulture);
            }
            return "已有 " + years[0].ToString(CultureInfo.InvariantCulture) + "–" +
                   years[years.Count - 1].ToString(CultureInfo.InvariantCulture);
        }

        private void Recalculate()
        {
            CountdownResult result = _calculator.Calculate(DateTime.Today, _settings, _targets);
            _lastResult = result;
            _ball.SetResult(result);
            _widget.SetResult(result);
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.SetPreview(result);
            }
        }

        private void ApplyOpacity()
        {
            double value = _isIdle ? _settings.IdleOpacity : _settings.ActiveOpacity;
            _ball.SetOpacity(value);
        }

        private void OnIdleStateChanged(object sender, ValueEventArgs<bool> e)
        {
            _isIdle = e.Value;
            ApplyOpacity();
        }

        private void OnMovedByUser(object sender, ValueEventArgs<Point> e)
        {
            SavePosition(e.Value);
        }

        private void SavePosition(Point location)
        {
            _settings.WindowX = location.X;
            _settings.WindowY = location.Y;
            _settings.HasSavedPosition = true;
            _store.Save(_settings);
        }

        /// <summary>
        /// 保存的位置只要完整落在任意一块屏幕的工作区内就恢复（副屏坐标可以是负数）；
        /// 否则（例如副屏已拔掉）放到主屏右上角。
        /// </summary>
        private void RestorePosition()
        {
            Rectangle saved = new Rectangle(_settings.WindowX, _settings.WindowY,
                _ball.Diameter, _ball.Diameter);
            bool valid = false;
            if (_settings.HasSavedPosition)
            {
                foreach (Screen screen in Screen.AllScreens)
                {
                    if (screen.WorkingArea.Contains(saved))
                    {
                        valid = true;
                        break;
                    }
                }
            }
            if (valid)
            {
                _ball.SetHome(saved.Location);
                return;
            }
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            _ball.SetHome(new Point(area.Right - _ball.Diameter - 20, area.Top + 20));
        }

        private void Exit()
        {
            if (_activateWait != null)
            {
                _activateWait.Unregister(null);
                _activateWait = null;
            }
            DisposeTrayIcon();
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Close();
            }
            _widget.Close();
            _store.Save(_settings);
            _updater.Dispose();
            _scheduler.Dispose();
            ThemeManager.StopWatching();
            _menuFactory.Dispose();
            ExitThread();
        }
    }
}
