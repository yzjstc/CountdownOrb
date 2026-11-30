using System;
using System.Drawing;
using System.Windows.Forms;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 右键菜单只放最常用的几项：隐藏 / 显示悬浮球、自定义目标、设置、退出。
    /// 透明度、直径、置顶、显示自定义日期、外观、节日提示都在设置窗（SettingsForm）里。
    /// 生成的 ContextMenuStrip 同时挂到悬浮球右键与托盘图标，共用一份。
    /// 外观跟随当前配色：圆角（Windows 11）、悬停项强调色圆角底白字。
    /// 只负责 UI 与事件转发，不直接改配置或窗体。
    /// </summary>
    public sealed class ContextMenuFactory : IDisposable
    {
        public event EventHandler<ValueEventArgs<bool>> MenuVisibilityChanged;
        public event EventHandler ToggleBallVisibilityRequested;
        public event EventHandler EditCustomTargetsRequested;
        public event EventHandler OpenSettingsRequested;
        public event EventHandler ExitRequested;

        private readonly ContextMenuStrip _menu;
        private readonly EventHandler _themeHandler;
        private ToolStripMenuItem _visibilityItem;
        private ToolStripMenuItem _customItem;

        public ContextMenuFactory()
        {
            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = false;
            _menu.Renderer = new FlatMenuRenderer();
            _menu.Font = ThemeFonts.Ui(9f);
            _menu.Padding = new Padding(0, 5, 0, 5);
            _menu.Opened += delegate(object s, EventArgs e) { RaiseVisibility(true); };
            _menu.Closed += delegate(object s, ToolStripDropDownClosedEventArgs e) { RaiseVisibility(false); };
            _menu.HandleCreated += delegate(object s, EventArgs e)
            {
                WindowChrome.ApplyPopup(_menu.Handle, ThemeManager.Current, WindowChrome.CornerRound);
            };
            _themeHandler = delegate(object s, EventArgs e) { ApplyTheme(); };
            ThemeManager.Changed += _themeHandler;
            ApplyTheme();
        }

        public ContextMenuStrip Build()
        {
            _menu.Items.Clear();

            // 同一个菜单实例同时供球体右键与托盘右键使用，显示/隐藏项的文字由编排层回写。
            _visibilityItem = Item("隐藏悬浮球", delegate { Fire(ToggleBallVisibilityRequested); });
            _customItem = Item("自定义目标…", delegate { Fire(EditCustomTargetsRequested); });
            _menu.Items.Add(_visibilityItem);
            _menu.Items.Add(_customItem);
            _menu.Items.Add(Item("设置…", delegate { Fire(OpenSettingsRequested); }));
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Item("退出", delegate { Fire(ExitRequested); }));
            return _menu;
        }

        /// <summary>由编排层在悬浮球显隐切换后回写首项文字。</summary>
        public void SetBallVisible(bool visible)
        {
            if (_visibilityItem != null)
            {
                _visibilityItem.Text = visible ? "隐藏悬浮球" : "显示悬浮球";
            }
        }

        /// <summary>菜单入口上显示当前自定义目标条数，编辑后由编排层回写。</summary>
        public void SetCustomTargetCount(int count)
        {
            if (_customItem != null)
            {
                _customItem.Text = "自定义目标（" + count.ToString() + "）…";
            }
        }

        private void ApplyTheme()
        {
            Theme t = ThemeManager.Current;
            _menu.BackColor = FlatMenuRenderer.MenuBack(t);
            _menu.ForeColor = t.Label;
            if (_menu.IsHandleCreated)
            {
                WindowChrome.ApplyPopup(_menu.Handle, t, WindowChrome.CornerRound);
            }
            _menu.Invalidate();
        }

        private static ToolStripMenuItem Item(string text, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Padding = new Padding(10, 4, 26, 4);
            item.Margin = new Padding(0, 1, 0, 1);
            item.Click += onClick;
            return item;
        }

        private void Fire(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void RaiseVisibility(bool open)
        {
            EventHandler<ValueEventArgs<bool>> handler = MenuVisibilityChanged;
            if (handler != null)
            {
                handler(this, new ValueEventArgs<bool>(open));
            }
        }

        public void Dispose()
        {
            ThemeManager.Changed -= _themeHandler;
        }
    }

    /// <summary>菜单绘制：纯色底、细分隔线，悬停项是左右各缩进 5px 的强调色圆角块。</summary>
    internal sealed class FlatMenuRenderer : ToolStripRenderer
    {
        public static Color MenuBack(Theme t)
        {
            return t.Dark ? Color.FromArgb(44, 44, 46) : Color.FromArgb(252, 252, 253);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(MenuBack(ThemeManager.Current));
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            // Windows 11 由 DWM 画圆角边框；更早的系统自己画一圈细线。
            if (WindowChrome.IsWindows11)
            {
                return;
            }
            Theme t = ThemeManager.Current;
            using (Pen pen = new Pen(t.Dark ? Color.FromArgb(70, 70, 74) : Color.FromArgb(210, 210, 215)))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled)
            {
                return;
            }
            // 绘图坐标以菜单项左上角为原点；高亮块按整个菜单的宽度左右各缩进 6px，不依赖菜单项自己的宽度。
            int left = 6 - e.Item.Bounds.X;
            int right = e.ToolStrip.Width - 6 - e.Item.Bounds.X;
            Shapes.Smooth(e.Graphics);
            Shapes.FillRound(e.Graphics, ThemeManager.Current.Accent,
                new RectangleF(left, 0, right - left, e.Item.Height), 5f);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Theme t = ThemeManager.Current;
            if (!e.Item.Enabled)
            {
                e.TextColor = t.TertiaryLabel;
            }
            else
            {
                e.TextColor = e.Item.Selected ? t.OnAccent : t.Label;
            }
            // 文字离高亮块左缘留出和上下差不多的空隙（右侧有 Padding 余量，不会被截断）。
            if (e.Item is ToolStripMenuItem)
            {
                Rectangle r = e.TextRectangle;
                e.TextRectangle = new Rectangle(r.X + 8, r.Y, r.Width, r.Height);
            }
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(ThemeManager.Current.Separator))
            {
                e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
            }
        }
    }
}
