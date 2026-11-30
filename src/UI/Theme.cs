using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>一种强调色：浅色与深色模式各一份（取自 Apple 系统色）。</summary>
    public sealed class AccentOption
    {
        public string Key { get; private set; }
        public string Name { get; private set; }
        public Color Light { get; private set; }
        public Color Dark { get; private set; }

        public AccentOption(string key, string name, Color light, Color dark)
        {
            Key = key;
            Name = name;
            Light = light;
            Dark = dark;
        }
    }

    /// <summary>
    /// 一套配色。扁平风格，颜色取自 Apple 的系统色和分组列表配色：
    /// 窗口底色 + 白色（深色模式为深灰）圆角卡片，控件用浅灰填充，选中和主按钮用强调色。
    /// 实例不可变，由 ThemeManager 按「外观模式 + 强调色 + 球面」生成。
    /// </summary>
    public sealed class Theme
    {
        public static readonly AccentOption[] Accents = new AccentOption[]
        {
            new AccentOption("blue", "蓝色", Color.FromArgb(0, 122, 255), Color.FromArgb(10, 132, 255)),
            new AccentOption("indigo", "靛蓝", Color.FromArgb(88, 86, 214), Color.FromArgb(94, 92, 230)),
            new AccentOption("purple", "紫色", Color.FromArgb(175, 82, 222), Color.FromArgb(191, 90, 242)),
            new AccentOption("pink", "粉色", Color.FromArgb(255, 45, 85), Color.FromArgb(255, 55, 95)),
            new AccentOption("red", "红色", Color.FromArgb(255, 59, 48), Color.FromArgb(255, 69, 58)),
            new AccentOption("orange", "橙色", Color.FromArgb(255, 149, 0), Color.FromArgb(255, 159, 10)),
            new AccentOption("green", "绿色", Color.FromArgb(52, 199, 89), Color.FromArgb(48, 209, 88)),
            new AccentOption("graphite", "石墨", Color.FromArgb(142, 142, 147), Color.FromArgb(152, 152, 157))
        };

        public bool Dark { get; private set; }
        public string AccentKey { get; private set; }
        public BallStyle BallStyle { get; private set; }

        public Color Accent { get; private set; }
        /// <summary>强调色上的文字。</summary>
        public Color OnAccent { get; private set; }
        /// <summary>悬停 / 按下时的强调色。</summary>
        public Color AccentHover { get; private set; }
        public Color AccentPressed { get; private set; }
        /// <summary>卡片上的浅强调色底，用于高亮行。</summary>
        public Color AccentSoft { get; private set; }

        public Color WindowBack { get; private set; }
        public Color SidebarBack { get; private set; }
        public Color CardBack { get; private set; }
        /// <summary>分段控件轨道、未选中的标签、输入框的填充色。</summary>
        public Color ControlFill { get; private set; }
        public Color ControlFillHover { get; private set; }
        /// <summary>分段控件里选中段的滑块。</summary>
        public Color Thumb { get; private set; }
        public Color Separator { get; private set; }
        public Color Label { get; private set; }
        public Color SecondaryLabel { get; private set; }
        public Color TertiaryLabel { get; private set; }

        public Color Red { get; private set; }
        public Color Orange { get; private set; }
        public Color Green { get; private set; }
        public Color Teal { get; private set; }
        public Color Blue { get; private set; }
        public Color Indigo { get; private set; }
        public Color Purple { get; private set; }
        public Color Pink { get; private set; }

        public Theme(bool dark, string accentKey, BallStyle ballStyle)
        {
            Dark = dark;
            AccentOption accent = FindAccent(accentKey);
            AccentKey = accent.Key;
            BallStyle = ballStyle;

            Accent = dark ? accent.Dark : accent.Light;
            OnAccent = Color.White;
            AccentHover = Blend(Accent, dark ? Color.White : Color.Black, 0.08);
            AccentPressed = Blend(Accent, dark ? Color.White : Color.Black, 0.18);

            if (dark)
            {
                WindowBack = Color.FromArgb(28, 28, 30);
                SidebarBack = Color.FromArgb(36, 36, 38);
                CardBack = Color.FromArgb(44, 44, 46);
                ControlFill = Color.FromArgb(58, 58, 60);
                ControlFillHover = Color.FromArgb(70, 70, 73);
                Thumb = Color.FromArgb(99, 99, 102);
                Separator = Color.FromArgb(61, 61, 65);
                Label = Color.FromArgb(245, 245, 247);
                SecondaryLabel = Color.FromArgb(161, 161, 166);
                TertiaryLabel = Color.FromArgb(99, 99, 102);
                Red = Color.FromArgb(255, 69, 58);
                Orange = Color.FromArgb(255, 159, 10);
                Green = Color.FromArgb(48, 209, 88);
                Teal = Color.FromArgb(64, 200, 224);
                Blue = Color.FromArgb(10, 132, 255);
                Indigo = Color.FromArgb(94, 92, 230);
                Purple = Color.FromArgb(191, 90, 242);
                Pink = Color.FromArgb(255, 55, 95);
            }
            else
            {
                WindowBack = Color.FromArgb(242, 242, 247);
                SidebarBack = Color.FromArgb(232, 232, 237);
                CardBack = Color.White;
                ControlFill = Color.FromArgb(238, 238, 240);
                ControlFillHover = Color.FromArgb(226, 226, 230);
                Thumb = Color.White;
                Separator = Color.FromArgb(229, 229, 234);
                Label = Color.FromArgb(29, 29, 31);
                SecondaryLabel = Color.FromArgb(110, 110, 115);
                TertiaryLabel = Color.FromArgb(174, 174, 178);
                Red = Color.FromArgb(255, 59, 48);
                Orange = Color.FromArgb(255, 149, 0);
                Green = Color.FromArgb(52, 199, 89);
                Teal = Color.FromArgb(48, 176, 199);
                Blue = Color.FromArgb(0, 122, 255);
                Indigo = Color.FromArgb(88, 86, 214);
                Purple = Color.FromArgb(175, 82, 222);
                Pink = Color.FromArgb(255, 45, 85);
            }
            AccentSoft = Blend(CardBack, Accent, dark ? 0.26 : 0.13);
        }

        public static AccentOption FindAccent(string key)
        {
            foreach (AccentOption option in Accents)
            {
                if (option.Key == key)
                {
                    return option;
                }
            }
            return Accents[0];
        }

        /// <summary>悬停表、列表里各类目标的标识色。</summary>
        public Color CategoryColor(CountdownCategory category)
        {
            switch (category)
            {
                case CountdownCategory.TraditionalLunar: return Red;
                case CountdownCategory.CustomSolarYearly: return Blue;
                case CountdownCategory.CustomSolarOnce: return Teal;
                case CountdownCategory.CustomLunarYearly: return Indigo;
                case CountdownCategory.CustomLunarOnce: return Pink;
                case CountdownCategory.SolarTerm: return Green;
                default: return Orange;
            }
        }

        /// <summary>a 到 b 之间按 t（0..1）线性混合，alpha 取 a 的。</summary>
        public static Color Blend(Color a, Color b, double t)
        {
            if (t < 0)
            {
                t = 0;
            }
            if (t > 1)
            {
                t = 1;
            }
            return Color.FromArgb(a.A,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }
    }

    /// <summary>
    /// 当前配色的唯一来源。编排层按设置调用 Configure；外观模式为「跟随系统」时，
    /// 系统切换浅色 / 深色会重新生成配色。配色变化时触发 Changed，
    /// 各窗体、菜单、悬浮球自行订阅并重绘，释放时取消订阅。
    /// </summary>
    public static class ThemeManager
    {
        private static ThemeMode _mode = ThemeMode.System;
        private static string _accent = AppSettings.DefaultAccent;
        private static BallStyle _ballStyle = BallStyle.Accent;
        private static Theme _current;
        private static bool _watching;

        public static event EventHandler Changed;

        public static Theme Current
        {
            get
            {
                if (_current == null)
                {
                    _current = new Theme(ResolveDark(_mode), _accent, _ballStyle);
                }
                return _current;
            }
        }

        public static ThemeMode Mode
        {
            get { return _mode; }
        }

        public static void Configure(ThemeMode mode, string accent, BallStyle ballStyle)
        {
            _mode = mode;
            _accent = string.IsNullOrEmpty(accent) ? AppSettings.DefaultAccent : accent;
            _ballStyle = ballStyle;
            Rebuild();
        }

        /// <summary>开始监听系统浅色 / 深色切换。需在 UI 线程、建过窗体之后调用，回调才会回到 UI 线程。</summary>
        public static void WatchSystem()
        {
            if (_watching)
            {
                return;
            }
            _watching = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        public static void StopWatching()
        {
            if (!_watching)
            {
                return;
            }
            _watching = false;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_mode == ThemeMode.System)
            {
                Rebuild();
            }
        }

        private static void Rebuild()
        {
            Theme next = new Theme(ResolveDark(_mode), _accent, _ballStyle);
            Theme old = _current;
            _current = next;
            if (old != null && old.Dark == next.Dark && old.AccentKey == next.AccentKey &&
                old.BallStyle == next.BallStyle)
            {
                return;
            }
            EventHandler handler = Changed;
            if (handler != null)
            {
                handler(null, EventArgs.Empty);
            }
        }

        private static bool ResolveDark(ThemeMode mode)
        {
            if (mode == ThemeMode.Dark)
            {
                return true;
            }
            if (mode == ThemeMode.Light)
            {
                return false;
            }
            return SystemUsesDark();
        }

        /// <summary>系统「应用模式」是否为深色。读不到（如 Windows 7）按浅色。</summary>
        public static bool SystemUsesDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return value is int && (int)value == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>界面字体。中文用微软雅黑 UI，大号数字用 Segoe UI Semibold；缺字体时退回微软雅黑。</summary>
    public static class ThemeFonts
    {
        private static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();
        private static HashSet<string> _families;

        public static Font Ui(float size)
        {
            return Ui(size, FontStyle.Regular);
        }

        public static Font Ui(float size, FontStyle style)
        {
            return Get(UiFamily, size, style);
        }

        /// <summary>数字字体（倒计时天数、日期格）。</summary>
        public static Font Number(float size)
        {
            return Has("Segoe UI Semibold") ? Get("Segoe UI Semibold", size, FontStyle.Regular)
                : Get(UiFamily, size, FontStyle.Bold);
        }

        public static string UiFamily
        {
            get { return Has("Microsoft YaHei UI") ? "Microsoft YaHei UI" : "Microsoft YaHei"; }
        }

        public static string NumberFamily
        {
            get { return Has("Segoe UI Semibold") ? "Segoe UI Semibold" : UiFamily; }
        }

        private static Font Get(string family, float size, FontStyle style)
        {
            string key = family + "|" + size.ToString("0.##") + "|" + (int)style;
            Font font;
            if (!Cache.TryGetValue(key, out font))
            {
                font = new Font(family, size, style);
                Cache[key] = font;
            }
            return font;
        }

        public static bool Has(string family)
        {
            if (_families == null)
            {
                _families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (InstalledFontCollection installed = new InstalledFontCollection())
                {
                    foreach (FontFamily f in installed.Families)
                    {
                        _families.Add(f.Name);
                    }
                }
            }
            return _families.Contains(family);
        }
    }

    /// <summary>绘制小工具：圆角矩形路径、高质量绘图设置。</summary>
    public static class Shapes
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, RectangleF r, float radius)
        {
            using (GraphicsPath path = RoundRect(r, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void StrokeRound(Graphics g, Color color, float width, RectangleF r, float radius)
        {
            using (GraphicsPath path = RoundRect(r, radius))
            using (Pen pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        /// <summary>画一个 V 形箭头。direction：-1 向左，1 向右，2 向下。</summary>
        public static void Chevron(Graphics g, Color color, PointF center, float size, int direction, float width)
        {
            PointF[] points;
            float h = size / 2f;
            if (direction == 2)
            {
                points = new PointF[]
                {
                    new PointF(center.X - h, center.Y - h / 2f),
                    new PointF(center.X, center.Y + h / 2f),
                    new PointF(center.X + h, center.Y - h / 2f)
                };
            }
            else
            {
                float s = direction < 0 ? 1f : -1f;
                points = new PointF[]
                {
                    new PointF(center.X + s * h / 2f, center.Y - h),
                    new PointF(center.X - s * h / 2f, center.Y),
                    new PointF(center.X + s * h / 2f, center.Y + h)
                };
            }
            using (Pen pen = new Pen(color, width))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, points);
            }
        }
    }

    /// <summary>
    /// 窗口外框跟随配色（Windows 10 1809+ / 11）：深色标题栏、标题栏颜色与窗口底色一致、圆角。
    /// 旧系统不支持的属性调用会静默失败，不影响使用。
    /// </summary>
    public static class WindowChrome
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;

        public const int CornerRound = 2;
        public const int CornerRoundSmall = 3;

        private static int _build = -1;

        /// <summary>系统内部版本号 ≥ 22000 即 Windows 11（exe 没有兼容性清单，Environment.OSVersion 不可靠）。</summary>
        public static bool IsWindows11
        {
            get
            {
                if (_build < 0)
                {
                    _build = 0;
                    try
                    {
                        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        {
                            int build;
                            object value = key == null ? null : key.GetValue("CurrentBuildNumber");
                            if (value != null && int.TryParse(value.ToString(), out build))
                            {
                                _build = build;
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                return _build >= 22000;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        /// <summary>对话框 / 设置窗：深浅色标题栏，标题栏底色与窗口底色一致。</summary>
        public static void ApplyFrame(Form form, Theme theme)
        {
            if (form == null || !form.IsHandleCreated)
            {
                return;
            }
            IntPtr hwnd = form.Handle;
            int dark = theme.Dark ? 1 : 0;
            if (Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark) != 0)
            {
                Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, dark);
            }
            Set(hwnd, DWMWA_CAPTION_COLOR, ColorRef(theme.WindowBack));
            Set(hwnd, DWMWA_TEXT_COLOR, ColorRef(theme.Label));
        }

        /// <summary>弹出窗（菜单）：圆角，边框颜色跟随配色。</summary>
        public static void ApplyPopup(IntPtr hwnd, Theme theme, int corner)
        {
            if (hwnd == IntPtr.Zero)
            {
                return;
            }
            Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, corner);
            Set(hwnd, DWMWA_BORDER_COLOR, ColorRef(theme.Dark ? Color.FromArgb(70, 70, 74) : Color.FromArgb(210, 210, 215)));
        }

        /// <summary>滚动条等系统部件用深色 / 浅色主题绘制。</summary>
        public static void ApplyScrollbars(Control control, Theme theme)
        {
            if (control == null || !control.IsHandleCreated)
            {
                return;
            }
            try
            {
                SetWindowTheme(control.Handle, theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch (Exception)
            {
            }
        }

        private static int Set(IntPtr hwnd, int attribute, int value)
        {
            try
            {
                return DwmSetWindowAttribute(hwnd, attribute, ref value, 4);
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static int ColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }
    }

    /// <summary>需要在换配色时改颜色属性的控件（宿主了系统控件，不能只靠重绘）。</summary>
    public interface IThemed
    {
        void ApplyTheme(Theme theme);
    }

    public static class ThemeUtil
    {
        /// <summary>整窗换配色：外框、底色、文字色，逐个通知 IThemed 控件，最后整体重绘。</summary>
        public static void Apply(Form form)
        {
            Theme theme = ThemeManager.Current;
            form.BackColor = theme.WindowBack;
            form.ForeColor = theme.Label;
            WindowChrome.ApplyFrame(form, theme);
            Walk(form, theme);
            form.Invalidate(true);
        }

        private static void Walk(Control parent, Theme theme)
        {
            foreach (Control child in parent.Controls)
            {
                IThemed themed = child as IThemed;
                if (themed != null)
                {
                    themed.ApplyTheme(theme);
                }
                Walk(child, theme);
            }
        }
    }
}
