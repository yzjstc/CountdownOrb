using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 自定义目标管理窗。自上而下：目标列表 → 别名 + 重复 → 选日期（两种方式二选一，用分段控件切换）。
    /// - 「按日期选择」：历法（阳历 / 农历）+ 双显日历，选了农历才显示农历年月日选择器。
    ///   历法决定「每年重复」按哪种历法顺延，以及一次性目标选到过去日期时按哪种历法顺延一年。
    /// - 「按倒计天数」：输入 N 天（自然日）或 N 个工作日，换算成日期；这种方式添加的目标按公历保存。
    /// 当前选中的方式决定用哪种，两页各自保留输入、互不改写；存下来的永远是日期。
    /// 选到已过的日期（含今天）时：一次性目标按所选历法顺延到下一年再保存；每年重复的目标
    /// 保存所选日期本身（保留 2 月 29 日、农历三十这类信息），下次触发日照常顺延。
    /// 列表始终按下次触发日升序。已过的一次性目标默认不列出（仍保存在文件里），打开列表右上角「显示已过」才显示，灰字沉底。
    /// 表格里的别名可直接改，点确定才把列表交回编排层；调用方传入的是副本。
    /// 没有默认按钮：「确定」不会添加正在编辑的目标，所以输入框里按回车不能把窗口关掉。
    /// </summary>
    public sealed class CustomTargetsForm : Form
    {
        private const int LeftWidth = 448;
        private const int RightX = 484;
        private const int RightWidth = 276;

        private readonly List<CustomTarget> _targets;
        private readonly HolidayCalendar _holidays;
        private readonly EventHandler _themeHandler;
        private CardPanel _gridCard;
        private DataGridView _grid;
        private ThemedLabel _listSummary;
        private ThemedLabel _showExpiredLabel;
        private ToggleSwitch _showExpiredBox;
        private RoundedField _aliasBox;
        private SegmentedControl _repeatBox;
        private SegmentedControl _methodBox;
        private ThemedLabel _calendarLabel;
        private SegmentedControl _calendarBox;
        private CardPanel _datePage;
        private CardPanel _daysPage;
        private DualCalendarPicker _picker;
        private RoundedField _daysBox;
        private SegmentedControl _unitBox;
        private ThemedLabel _daysResult;
        private ThemedLabel _preview;
        private FlatButton _editButton;
        private FlatButton _deleteButton;
        // 添加 / 修改后由程序选中表格行，此时不把这一行回填到输入区。
        private bool _quietSelection;

        public CustomTargetsForm(List<CustomTarget> targets, HolidayCalendar holidays)
        {
            _targets = targets ?? new List<CustomTarget>();
            _holidays = holidays ?? new HolidayCalendar();
            BuildLayout();
            _picker.Holidays = _holidays;
            ReloadGrid();
            UpdatePreview();
            _themeHandler = delegate(object s, EventArgs e) { ApplyTheme(); };
            ThemeManager.Changed += _themeHandler;
            HandleCreated += delegate(object s, EventArgs e) { ApplyTheme(); };
            ApplyTheme();
            // DataGridView 首次显示会自动选中第一行并把它填进输入区；打开时应是空白的「新增」状态。
            Shown += delegate(object s, EventArgs e)
            {
                _grid.ClearSelection();
                ResetInputs();
                ActiveControl = _aliasBox.TextBox;
            };
        }

        /// <summary>确定后返回排好序的列表；调用方负责保存与重算。</summary>
        public List<CustomTarget> GetTargets()
        {
            SyncAliasesFromGrid();
            SortTargets();
            return _targets;
        }

        private static int MaxDays
        {
            get { return Math.Max(1, (DualCalendarPicker.MaxDate - DateTime.Today).Days); }
        }

        private void BuildLayout()
        {
            Text = "自定义目标";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            TopMost = true;
            ClientSize = new Size(780, 712);
            Font = ThemeFonts.Ui(9f);

            // 目标列表
            _gridCard = new CardPanel();
            _gridCard.SetBounds(20, 16, 740, 200);
            _grid = new DataGridView();
            _grid.SetBounds(8, 38, 724, 156);
            _grid.Font = ThemeFonts.Ui(9f);
            _grid.BorderStyle = BorderStyle.None;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            _grid.ColumnHeadersHeight = 30;
            _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            _grid.RowTemplate.Height = 30;
            _grid.RowHeadersVisible = false;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.AllowUserToResizeColumns = false;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.SelectionChanged += OnSelectionChanged;
            _grid.Paint += OnGridPaint;
            AddColumn("colAlias", "别名", 160, false);
            AddColumn("colCalendar", "历法", 56, true);
            AddColumn("colRepeat", "重复", 64, true);
            AddColumn("colRule", "日期", 240, true);
            AddColumn("colNext", "下次触发日", 100, true);
            _grid.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _gridCard.Controls.Add(_grid);

            // 列表头：条数 + 「显示已过」开关（默认关，已过的一次性目标不列出）。
            _listSummary = MakeLabel("", 16, 12, LabelTone.Secondary);
            _gridCard.Controls.Add(_listSummary);
            _showExpiredBox = new ToggleSwitch();
            _showExpiredBox.Location = new Point(740 - 16 - _showExpiredBox.Width, 8);
            _showExpiredBox.CheckedChanged += delegate(object s, EventArgs e)
            {
                SyncAliasesFromGrid();
                ReloadGrid();
            };
            _gridCard.Controls.Add(_showExpiredBox);
            _showExpiredLabel = MakeLabel("显示已过", 0, 12, LabelTone.Secondary);
            _showExpiredLabel.Left = _showExpiredBox.Left - 8 - _showExpiredLabel.PreferredWidth;
            _gridCard.Controls.Add(_showExpiredLabel);

            // 别名 + 重复：目标最基本的两项。
            CardPanel basics = new CardPanel();
            basics.SetBounds(20, 228, 740, 52);
            basics.Controls.Add(MakeLabel("别名", 16, 17, LabelTone.Primary));
            _aliasBox = new RoundedField();
            _aliasBox.SetBounds(56, 11, 320, 30);
            _aliasBox.Placeholder = "例如：妈妈生日（可留空，留空显示日期）";
            _aliasBox.TextBox.KeyPress += SwallowEnter;
            basics.Controls.Add(_aliasBox);
            basics.Controls.Add(MakeLabel("重复", 408, 17, LabelTone.Primary));
            _repeatBox = new SegmentedControl();
            _repeatBox.Items = new string[] { "一次性", "每年重复" };
            _repeatBox.SetBounds(448, 12, 180, 28);
            _repeatBox.SelectedIndexChanged += delegate(object s, EventArgs e) { UpdatePreview(); };
            basics.Controls.Add(_repeatBox);

            // 选日期的两种方式，二选一。
            _methodBox = new SegmentedControl();
            _methodBox.Items = new string[] { "按日期选择", "按倒计天数" };
            _methodBox.SetBounds(20, 294, 232, 30);
            _methodBox.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                ShowMethodPage();
                if (ByDays && Visible)
                {
                    _daysBox.TextBox.Focus();
                    _daysBox.TextBox.SelectAll();
                }
                UpdatePreview();
            };

            _calendarLabel = MakeLabel("历法", 20 + LeftWidth - 130 - 40, 300, LabelTone.Secondary);
            _calendarBox = new SegmentedControl();
            _calendarBox.Items = new string[] { "阳历", "农历" };
            _calendarBox.SetBounds(20 + LeftWidth - 130, 295, 130, 28);
            _calendarBox.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                _picker.ShowLunarSelector = _calendarBox.SelectedIndex == 1;
                UpdatePreview();
            };

            _datePage = new CardPanel();
            _picker = new DualCalendarPicker();
            _picker.Location = new Point(14, 12);
            _picker.SelectedDateChanged += delegate(object s, EventArgs e) { UpdatePreview(); };
            _picker.SizeChanged += delegate(object s, EventArgs e) { FitDatePage(); };
            _datePage.Controls.Add(_picker);
            FitDatePage();

            _daysPage = new CardPanel();
            _daysPage.SetBounds(20, 336, LeftWidth, 240);
            _daysPage.Controls.Add(MakeLabel("距今天", 16, 21, LabelTone.Primary));
            _daysBox = new RoundedField();
            _daysBox.NumbersOnly = true;
            _daysBox.TextAlign = HorizontalAlignment.Center;
            _daysBox.SetBounds(70, 14, 96, 30);
            _daysBox.Text = "30";
            _daysBox.TextBox.MaxLength = 6;
            _daysBox.TextChanged += delegate(object s, EventArgs e) { UpdatePreview(); };
            _daysBox.TextBox.KeyPress += SwallowEnter;
            _daysBox.TextBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
                {
                    StepDays(e.KeyCode == Keys.Up ? 1 : -1);
                    e.Handled = true;
                }
            };
            _daysPage.Controls.Add(_daysBox);
            Stepper stepper = new Stepper();
            stepper.SetBounds(172, 14, 64, 30);
            stepper.Increment += delegate(object s, EventArgs e) { StepDays(1); };
            stepper.Decrement += delegate(object s, EventArgs e) { StepDays(-1); };
            _daysPage.Controls.Add(stepper);
            _unitBox = new SegmentedControl();
            _unitBox.Items = new string[] { "自然日", "工作日" };
            _unitBox.SetBounds(LeftWidth - 16 - 160, 15, 160, 28);
            _unitBox.SelectedIndexChanged += delegate(object s, EventArgs e) { UpdatePreview(); };
            _daysPage.Controls.Add(_unitBox);

            _daysResult = MakeLabel("", 16, 62, LabelTone.Accent);
            _daysResult.AutoSize = false;
            _daysResult.Size = new Size(LeftWidth - 32, 26);
            _daysResult.Font = ThemeFonts.Ui(10.5f, FontStyle.Bold);
            _daysPage.Controls.Add(_daysResult);

            ThemedLabel daysNote = MakeLabel("", 16, 100, LabelTone.Secondary);
            daysNote.AutoSize = false;
            daysNote.Size = new Size(LeftWidth - 32, 124);
            daysNote.Text = "· 自然日：今天加 N 天，球上显示的天数就是 N。\r\n\r\n" +
                            "· 工作日：按法定放假和调休补班计算，目标日落在要上班的那一天，" +
                            "球上显示的工作日就是 N。\r\n\r\n" +
                            "· 保存的是换算出的公历日期；选「每年重复」时按公历月日重复。";
            _daysPage.Controls.Add(daysNote);

            // 右侧：预览与操作。
            CardPanel previewCard = new CardPanel();
            previewCard.SetBounds(RightX, 294, RightWidth, 196);
            previewCard.Controls.Add(MakeLabel("预览", 16, 12, LabelTone.Secondary));
            _preview = MakeLabel("", 16, 36, LabelTone.Primary);
            _preview.AutoSize = false;
            _preview.Size = new Size(RightWidth - 32, 150);
            previewCard.Controls.Add(_preview);

            FlatButton addButton = MakeButton("添加", ButtonKind.Primary, RightX, 504, RightWidth, OnAdd);
            addButton.Height = 34;
            _editButton = MakeButton("修改选中", ButtonKind.Secondary, RightX, 548, (RightWidth - 8) / 2, OnEdit);
            _deleteButton = MakeButton("删除选中", ButtonKind.Destructive, RightX + (RightWidth + 8) / 2, 548, (RightWidth - 8) / 2, OnDelete);

            ThemedLabel hint = MakeLabel("", RightX + 2, 594, LabelTone.Secondary);
            hint.AutoSize = false;
            hint.Size = new Size(RightWidth - 4, 56);
            hint.Font = ThemeFonts.Ui(8.5f);
            hint.Text = "选到已过的日期时，一次性目标自动顺延到下一年。点「确定」才写入文件，「取消」不做任何改动。";

            FlatButton cancel = MakeButton("取消", ButtonKind.Secondary, RightX, ClientSize.Height - 48, (RightWidth - 8) / 2, null);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            FlatButton ok = MakeButton("确定", ButtonKind.Primary, RightX + (RightWidth + 8) / 2, ClientSize.Height - 48, (RightWidth - 8) / 2, OnOk);

            Controls.Add(_gridCard);
            Controls.Add(basics);
            Controls.Add(_methodBox);
            Controls.Add(_calendarLabel);
            Controls.Add(_calendarBox);
            Controls.Add(_datePage);
            Controls.Add(_daysPage);
            Controls.Add(previewCard);
            Controls.Add(addButton);
            Controls.Add(_editButton);
            Controls.Add(_deleteButton);
            Controls.Add(hint);
            Controls.Add(cancel);
            Controls.Add(ok);
            ShowMethodPage();
        }

        private static void SwallowEnter(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == '\r')
            {
                e.Handled = true;
            }
        }

        /// <summary>日期卡片的高度随日历（是否显示农历行）变化。</summary>
        private void FitDatePage()
        {
            _datePage.SetBounds(20, 336, LeftWidth, _picker.Height + 24);
        }

        /// <summary>只显示当前方式的那一页；历法只对「按日期选择」有意义。</summary>
        private void ShowMethodPage()
        {
            bool byDays = ByDays;
            _datePage.Visible = !byDays;
            _calendarLabel.Visible = !byDays;
            _calendarBox.Visible = !byDays;
            _daysPage.Visible = byDays;
        }

        private void StepDays(int delta)
        {
            int days = ReadDays();
            if (days < 0)
            {
                days = 0;
            }
            days = Math.Max(0, Math.Min(MaxDays, days + delta));
            _daysBox.Text = days.ToString(CultureInfo.InvariantCulture);
            _daysBox.TextBox.SelectionStart = _daysBox.Text.Length;
        }

        private void ApplyTheme()
        {
            Theme t = ThemeManager.Current;
            ThemeUtil.Apply(this);
            _grid.BackgroundColor = t.CardBack;
            _grid.GridColor = t.Separator;
            DataGridViewCellStyle cell = _grid.DefaultCellStyle;
            cell.BackColor = t.CardBack;
            cell.ForeColor = t.Label;
            cell.SelectionBackColor = t.Accent;
            cell.SelectionForeColor = t.OnAccent;
            cell.Padding = new Padding(6, 0, 6, 0);
            DataGridViewCellStyle header = _grid.ColumnHeadersDefaultCellStyle;
            header.BackColor = t.CardBack;
            header.ForeColor = t.SecondaryLabel;
            header.SelectionBackColor = t.CardBack;
            header.SelectionForeColor = t.SecondaryLabel;
            header.Font = ThemeFonts.Ui(8.5f);
            header.Padding = new Padding(6, 0, 6, 0);
            ColorExpiredRows();
            foreach (Control child in _grid.Controls)
            {
                WindowChrome.ApplyScrollbars(child, t);
            }
            _grid.Invalidate();
        }

        private void ColorExpiredRows()
        {
            DateTime today = DateTime.Today;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                CustomTarget target = row.Tag as CustomTarget;
                if (target != null && !target.GetNextDate(today).HasValue)
                {
                    row.DefaultCellStyle.ForeColor = ThemeManager.Current.TertiaryLabel;
                }
            }
        }

        /// <summary>列表为空时在中间提示怎么添加。</summary>
        private void OnGridPaint(object sender, PaintEventArgs e)
        {
            if (_grid.Rows.Count > 0)
            {
                return;
            }
            Rectangle area = new Rectangle(0, _grid.ColumnHeadersHeight, _grid.Width, _grid.Height - _grid.ColumnHeadersHeight);
            string text = _targets.Count == 0
                ? "还没有自定义目标。在下方填好别名和日期，点「添加」。"
                : "已过的目标都隐藏了，打开右上角「显示已过」可以查看。";
            TextRenderer.DrawText(e.Graphics, text, _grid.Font, area,
                ThemeManager.Current.SecondaryLabel, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        private void AddColumn(string name, string header, int width, bool readOnly)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn();
            column.Name = name;
            column.HeaderText = header;
            column.Width = width;
            column.ReadOnly = readOnly;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(column);
        }

        private static FlatButton MakeButton(string text, ButtonKind kind, int x, int y, int width, EventHandler onClick)
        {
            FlatButton button = new FlatButton();
            button.Text = text;
            button.Kind = kind;
            button.SetBounds(x, y, width, 32);
            if (onClick != null)
            {
                button.Click += onClick;
            }
            return button;
        }

        private static ThemedLabel MakeLabel(string text, int x, int y, LabelTone tone)
        {
            ThemedLabel label = new ThemedLabel();
            label.Text = text;
            label.Tone = tone;
            label.Location = new Point(x, y);
            return label;
        }

        /// <summary>空白的「新增」状态。</summary>
        private void ResetInputs()
        {
            _aliasBox.Text = "";
            _repeatBox.SelectedIndex = 0;
            _calendarBox.SelectedIndex = 0;
            _picker.SelectedDate = DateTime.Today;
            _unitBox.SelectedIndex = 0;
            _daysBox.Text = "30";
            _methodBox.SelectedIndex = 0;
            UpdateButtons();
            UpdatePreview();
        }

        private bool ByDays
        {
            get { return _methodBox.SelectedIndex == 1; }
        }

        /// <summary>按天数添加的目标一律按公历；按日期选择时看历法。</summary>
        private TargetCalendar CurrentCalendar()
        {
            return !ByDays && _calendarBox.SelectedIndex == 1 ? TargetCalendar.Lunar : TargetCalendar.Solar;
        }

        /// <summary>当前选项卡给出的日期；天数换算不出日期时为 null。</summary>
        private DateTime? PickedDate()
        {
            return ByDays ? DateFromDays(ReadDays()) : _picker.SelectedDate;
        }

        /// <summary>天数框里正在输入的数字（不必等提交）；不是数字返回 -1。</summary>
        private int ReadDays()
        {
            long n;
            if (!long.TryParse(_daysBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n))
            {
                return -1;
            }
            return n > int.MaxValue ? int.MaxValue : (int)n;
        }

        /// <summary>自然日：今天 + N；工作日：见 HolidayCalculator.DateAfterWorkdays。</summary>
        private DateTime? DateFromDays(int days)
        {
            if (days < 0 || days > MaxDays)
            {
                return null;
            }
            DateTime today = DateTime.Today;
            DateTime? date = _unitBox.SelectedIndex == 1
                ? HolidayCalculator.DateAfterWorkdays(today, days, _holidays)
                : (days >= 1 ? today.AddDays(days) : (DateTime?)null);
            if (date.HasValue && date.Value > DualCalendarPicker.MaxDate)
            {
                return null;
            }
            return date;
        }

        private string DaysError()
        {
            int days = ReadDays();
            if (days < 0)
            {
                return "请输入天数。";
            }
            if (_unitBox.SelectedIndex == 0 && days < 1)
            {
                return "自然日至少输入 1 天。";
            }
            if (_unitBox.SelectedIndex == 1 && days == 0)
            {
                return "今天要上班，0 个工作日就是今天，请至少输入 1。";
            }
            return "换算出的日期超出可选范围（最晚 " + Format(DualCalendarPicker.MaxDate) + "）。";
        }

        private void OnAdd(object sender, EventArgs e)
        {
            SyncAliasesFromGrid();
            CustomTarget target;
            string error;
            if (!TryBuildTarget(out target, out error))
            {
                MessageBox.Show(this, error, "自定义目标",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _targets.Add(target);
            ReloadGrid();
            SelectByTarget(target);
        }

        private void OnEdit(object sender, EventArgs e)
        {
            CustomTarget selected = SelectedTarget();
            if (selected == null)
            {
                return;
            }
            SyncAliasesFromGrid();
            CustomTarget replacement;
            string error;
            if (!TryBuildTarget(out replacement, out error))
            {
                MessageBox.Show(this, error, "自定义目标",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            int index = _targets.IndexOf(selected);
            if (index >= 0)
            {
                _targets[index] = replacement;
            }
            ReloadGrid();
            SelectByTarget(replacement);
        }

        private void OnDelete(object sender, EventArgs e)
        {
            CustomTarget selected = SelectedTarget();
            if (selected == null)
            {
                return;
            }
            SyncAliasesFromGrid();
            _targets.Remove(selected);
            ReloadGrid();
        }

        private void OnOk(object sender, EventArgs e)
        {
            SyncAliasesFromGrid();
            for (int i = 0; i < _targets.Count; i++)
            {
                if (!_targets[i].GetDate().HasValue)
                {
                    MessageBox.Show(this, "第 " + (i + 1) + " 条目标的日期无效，请修改。",
                        "自定义目标", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            SortTargets();
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>
        /// 点选表格行：把它填进输入区。已存的目标都是日期，所以切回「按日期选择」。
        /// 程序选中（添加 / 修改之后）不回填，输入区保持原样。
        /// </summary>
        private void OnSelectionChanged(object sender, EventArgs e)
        {
            CustomTarget selected = SelectedTarget();
            if (selected != null && !_quietSelection)
            {
                _aliasBox.Text = selected.Alias ?? "";
                _repeatBox.SelectedIndex = selected.Repeat == TargetRepeat.Yearly ? 1 : 0;
                _calendarBox.SelectedIndex = selected.Calendar == TargetCalendar.Lunar ? 1 : 0;
                DateTime? date = selected.GetDate();
                if (date.HasValue)
                {
                    _picker.SelectedDate = date.Value;
                }
                _methodBox.SelectedIndex = 0;
            }
            UpdateButtons();
            UpdatePreview();
        }

        /// <summary>
        /// 把当前输入组装成一条目标。一次性目标保证存的是未来日期（已过就按历法顺延一年），
        /// 每年重复的目标存所选日期本身。
        /// </summary>
        private bool TryBuildTarget(out CustomTarget target, out string error)
        {
            target = new CustomTarget();
            error = "";
            DateTime today = DateTime.Today;
            target.Alias = _aliasBox.Text.Trim();
            target.Repeat = _repeatBox.SelectedIndex == 1 ? TargetRepeat.Yearly : TargetRepeat.Once;
            target.Calendar = CurrentCalendar();

            DateTime? picked = PickedDate();
            if (!picked.HasValue)
            {
                error = DaysError();
                return false;
            }
            DateTime? stored = picked;
            if (target.Repeat == TargetRepeat.Once)
            {
                stored = CustomTarget.FirstFutureDate(picked.Value, target.Calendar, today);
            }
            if (!stored.HasValue)
            {
                error = "这个日期无法换算到下一年，请换一天。";
                return false;
            }
            target.DateText = Format(stored.Value);
            if (!target.GetNextDate(today).HasValue)
            {
                error = "这个日期没有未来的触发日，请换一天。";
                return false;
            }
            return true;
        }

        private void UpdatePreview()
        {
            if (_preview == null || _picker == null || _daysResult == null || _methodBox == null ||
                _calendarBox == null || _unitBox == null || _repeatBox == null)
            {
                return;
            }
            DateTime today = DateTime.Today;

            DateTime? daysDate = DateFromDays(ReadDays());
            _daysResult.Text = daysDate.HasValue
                ? "对应日期：" + Format(daysDate.Value) + " " + WeekName(daysDate.Value)
                : DaysError();
            _daysResult.Tone = daysDate.HasValue ? LabelTone.Accent : LabelTone.Red;

            DateTime? picked = PickedDate();
            if (!picked.HasValue)
            {
                _preview.Text = DaysError();
                return;
            }
            TargetCalendar calendar = CurrentCalendar();
            string text = "已选：" + Format(picked.Value) + " " + WeekName(picked.Value) + "\r\n";
            if (calendar == TargetCalendar.Lunar)
            {
                string lunar = Lunar.FormatSolar(picked.Value);
                text += "农历：" + (lunar.Length > 0 ? lunar : "超出范围") + "\r\n";
            }
            text += "\r\n";

            CustomTarget target;
            string error;
            if (!TryBuildTarget(out target, out error))
            {
                _preview.Text = text + error;
                return;
            }
            text += "规则：" + RuleText(target) + "\r\n";
            if (target.Repeat == TargetRepeat.Once && target.DateText != Format(picked.Value))
            {
                text += "（所选日期已过，已按" +
                        (target.Calendar == TargetCalendar.Lunar ? "农历" : "公历") +
                        "顺延一年）\r\n";
            }
            DateTime next = target.GetNextDate(today).Value;
            text += "下次：" + Format(next) + " " + WeekName(next) + "\r\n" +
                    "倒计：" + (next - today).Days.ToString(CultureInfo.InvariantCulture) + " 天 · " +
                    HolidayCalculator.CountWorkdays(today, next, _holidays)
                        .ToString(CultureInfo.InvariantCulture) + " 个工作日";
            _preview.Text = text;
        }

        private static string Format(DateTime date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string WeekName(DateTime date)
        {
            return "周" + "日一二三四五六"[(int)date.DayOfWeek];
        }

        /// <summary>表格「日期」列与预览共用的规则文案。</summary>
        private static string RuleText(CustomTarget target)
        {
            DateTime? date = target.GetDate();
            if (!date.HasValue)
            {
                return target.DateText ?? "";
            }
            string lunar = Lunar.FormatSolar(date.Value);
            if (target.Repeat == TargetRepeat.Once)
            {
                return target.Calendar == TargetCalendar.Lunar && lunar.Length > 0
                    ? Format(date.Value) + "（农历" + lunar + "）"
                    : Format(date.Value);
            }
            if (target.Calendar == TargetCalendar.Lunar && lunar.Length > 0)
            {
                return "每年农历" + lunar;
            }
            string monthDay = date.Value.ToString("MM-dd", CultureInfo.InvariantCulture);
            return monthDay == "02-29" ? "每年 02-29（平年 02-28）" : "每年 " + monthDay;
        }

        private static string NextText(CustomTarget target, DateTime today)
        {
            DateTime? next = target.GetNextDate(today);
            if (!next.HasValue)
            {
                return "已过 · 不再提示";
            }
            return Format(next.Value) + "（" +
                (next.Value - today).Days.ToString(CultureInfo.InvariantCulture) + " 天后）";
        }

        private CustomTarget SelectedTarget()
        {
            if (_grid.SelectedRows.Count != 1)
            {
                return null;
            }
            return _grid.SelectedRows[0].Tag as CustomTarget;
        }

        private void SelectByTarget(CustomTarget target)
        {
            _quietSelection = true;
            try
            {
                _grid.ClearSelection();
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    if (row.Tag == target)
                    {
                        row.Selected = true;
                        return;
                    }
                }
            }
            finally
            {
                _quietSelection = false;
            }
        }

        private void UpdateButtons()
        {
            bool has = SelectedTarget() != null;
            _editButton.Enabled = has;
            _deleteButton.Enabled = has;
        }

        /// <summary>
        /// 按下次触发日重排并重建表格。已过的一次性目标默认不列出（仍在列表里、照常保存），
        /// 打开「显示已过」才显示，灰字沉底。
        /// </summary>
        private void ReloadGrid()
        {
            SortTargets();
            _grid.Rows.Clear();
            DateTime today = DateTime.Today;
            int expired = 0;
            foreach (CustomTarget target in _targets)
            {
                if (!target.GetNextDate(today).HasValue)
                {
                    expired++;
                    if (!_showExpiredBox.Checked)
                    {
                        continue;
                    }
                }
                string calendarText = target.Calendar == TargetCalendar.Lunar ? "农历" : "阳历";
                string repeatText = target.Repeat == TargetRepeat.Yearly ? "每年" : "一次性";
                int index = _grid.Rows.Add(target.Alias ?? "", calendarText, repeatText,
                    RuleText(target), NextText(target, today));
                _grid.Rows[index].Tag = target;
                if (!target.GetNextDate(today).HasValue)
                {
                    _grid.Rows[index].DefaultCellStyle.ForeColor = ThemeManager.Current.TertiaryLabel;
                }
            }
            _listSummary.Text = "共 " + _targets.Count + " 个目标" + (expired > 0 ? "，" + expired + " 个已过" : "");
            _showExpiredLabel.Text = "显示已过（" + expired + "）";
            _showExpiredLabel.Left = _showExpiredBox.Left - 8 - _showExpiredLabel.PreferredWidth;
            _showExpiredBox.Enabled = expired > 0 || _showExpiredBox.Checked;
            _grid.ClearSelection();
            _grid.Invalidate();
            UpdateButtons();
        }

        private void SyncAliasesFromGrid()
        {
            // 单元格还在编辑中时先提交，否则刚输入的别名会丢。
            _grid.EndEdit();
            foreach (DataGridViewRow row in _grid.Rows)
            {
                CustomTarget target = row.Tag as CustomTarget;
                if (target == null)
                {
                    continue;
                }
                string alias = row.Cells[0].Value as string;
                target.Alias = alias == null ? "" : alias.Trim();
            }
        }

        private void SortTargets()
        {
            DateTime today = DateTime.Today;
            _targets.Sort(delegate(CustomTarget a, CustomTarget b)
            {
                DateTime? da = a == null ? null : a.GetNextDate(today);
                DateTime? db = b == null ? null : b.GetNextDate(today);
                if (!da.HasValue && !db.HasValue)
                {
                    return 0;
                }
                if (!da.HasValue)
                {
                    return 1;
                }
                if (!db.HasValue)
                {
                    return -1;
                }
                int byDate = da.Value.CompareTo(db.Value);
                if (byDate != 0)
                {
                    return byDate;
                }
                return string.CompareOrdinal(a.DisplayName ?? "", b.DisplayName ?? "");
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ThemeManager.Changed -= _themeHandler;
            }
            base.Dispose(disposing);
        }
    }
}