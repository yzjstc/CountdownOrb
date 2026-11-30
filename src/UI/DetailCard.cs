using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>明细表的数据：表头、行、各行类别、当前目标所在行。</summary>
    public sealed class DetailTable
    {
        public static readonly string[] DefaultHeaders = new string[] { "目标", "日期", "自然日", "工作日", "周" };

        public string[] Headers { get; private set; }
        public string[][] Rows { get; private set; }
        public CountdownCategory[] Categories { get; private set; }
        public int Highlight { get; private set; }

        public DetailTable(string[] headers, string[][] rows, CountdownCategory[] categories, int highlight)
        {
            Headers = headers;
            Rows = rows;
            Categories = categories;
            Highlight = highlight;
        }

        public static DetailTable Placeholder()
        {
            return new DetailTable(DefaultHeaders,
                new string[][] { new string[] { "悬浮球", "--", "--", "--", "--" } },
                new CountdownCategory[] { CountdownCategory.TraditionalSolar }, -1);
        }

        /// <summary>
        /// 由计算结果组装：固定五列，已勾选节日与自定义目标按日期排序各占一行。
        /// 当前目标直接在清单里按「名称 + 日期」找出并高亮，不另外插行，
        /// 这样自定义目标也能留在它该在的日期位置（节日之间）；
        /// 只有清单里确实找不到时才兜底追加一行，避免同一目标出现两次。
        /// </summary>
        public static DetailTable From(CountdownResult result)
        {
            CountdownResult r = result ?? CountdownResult.Empty();
            List<string[]> rows = new List<string[]>();
            List<CountdownCategory> categories = new List<CountdownCategory>();
            int highlight = -1;

            if (r.EnabledHolidays != null)
            {
                foreach (HolidayCountdown item in r.EnabledHolidays)
                {
                    if (item == null)
                    {
                        continue;
                    }
                    rows.Add(new string[]
                    {
                        item.Name,
                        item.DateText,
                        item.NaturalDays.HasValue ? item.NaturalDays.Value.ToString(CultureInfo.InvariantCulture) : "--",
                        item.Workdays.HasValue ? item.Workdays.Value.ToString(CultureInfo.InvariantCulture) : "--",
                        FormatWeeks(item.NaturalDays)
                    });
                    categories.Add(item.Category);
                }
            }

            if (r.HasTarget)
            {
                string name;
                if (!r.IsCustom)
                {
                    name = r.HolidayName;
                }
                else if (string.IsNullOrEmpty(r.TargetAlias))
                {
                    // 别名留空时显示日期（计算层已把日期文案写进 TargetAlias，这里是兜底）。
                    name = string.IsNullOrEmpty(r.TargetDateText) ? "自定义目标" : r.TargetDateText;
                }
                else
                {
                    name = r.TargetAlias;
                }
                string date = string.IsNullOrEmpty(r.TargetDateText) ? "--" : r.TargetDateText;
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i][0] == name && rows[i][1] == date)
                    {
                        highlight = i;
                        break;
                    }
                }
                if (highlight < 0)
                {
                    rows.Add(new string[]
                    {
                        name, date,
                        r.NaturalDays.ToString(CultureInfo.InvariantCulture),
                        r.Workdays.ToString(CultureInfo.InvariantCulture),
                        FormatWeeks(r.NaturalDays)
                    });
                    categories.Add(r.TargetCategory);
                    highlight = rows.Count - 1;
                }
            }
            else if (rows.Count == 0)
            {
                rows.Add(new string[] { "未勾选任何可提示的节日", "--", "--", "--", "--" });
                categories.Add(CountdownCategory.TraditionalSolar);
            }
            return new DetailTable(DefaultHeaders, rows.ToArray(), categories.ToArray(), highlight);
        }

        /// <summary>
        /// 剩余周数 = 剩余自然日 / 7，四舍五入保留一位小数（AwayFromZero，Math.Round 默认是银行家舍入）；
        /// "0.0" 保证 14 天显示成 2.0。无日期时返回 "--"。
        /// </summary>
        public static string FormatWeeks(int? naturalDays)
        {
            if (!naturalDays.HasValue)
            {
                return "--";
            }
            double weeks = Math.Round(naturalDays.Value / 7.0, 1, MidpointRounding.AwayFromZero);
            return weeks.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }

    public enum DetailCardPart
    {
        None,
        Header,
        Row,
        Pin,
        Add
    }

    /// <summary>
    /// 明细卡片的测量与绘制，供 DetailWidgetForm（常驻小组件和悬停弹出两种用法）使用。
    /// 画出来是一整张带投影的位图（四周留 ShadowMargin），交给分层窗口推送；
    /// 位图坐标就是窗口坐标，PartAt / RowAt 用同一套坐标做命中判断。
    /// 小组件模式（WidgetChrome）多出：右上角图钉、悬停行突出显示、底部「添加自定义目标」。
    /// 行太多放不下时只画前面的行，末尾注明还有几项。
    /// </summary>
    public sealed class DetailCard
    {
        public const string DefaultTitle = "倒计时明细";
        public const int ShadowMargin = 16;

        private const int Radius = 12;
        private const int PadX = 16;
        private const int PadTop = 13;
        private const int PadBottom = 10;
        private const int TitleHeight = 24;
        private const int HeaderHeight = 22;
        private const int RowHeight = 25;
        private const int MoreHeight = 22;
        private const int FooterHeight = 40;
        private const int ColumnGap = 18;
        private const int DotSize = 7;
        private const int DotGap = 9;
        private const int PinSize = 24;
        private const string AddText = "添加自定义目标";

        /// <summary>放大镜：完全放大的行比平时高多少像素、字号放大多少倍。</summary>
        private const int MagnifyExtra = 9;
        private const float MagnifyScale = 1.2f;

        private string _title = DefaultTitle;
        private DetailTable _table = DetailTable.Placeholder();
        private int[] _colWidths = new int[0];
        private Size _cardSize;
        private int _visibleRows;
        private int _rowsTop;
        private float[] _zoom = new float[0];

        public DetailCard()
        {
            HoverRow = -1;
        }

        /// <summary>小组件模式：图钉、悬停行、底部添加按钮。</summary>
        public bool WidgetChrome { get; set; }
        public bool Pinned { get; set; }
        public int HoverRow { get; set; }
        public DetailCardPart HoverPart { get; set; }
        public DetailCardPart PressedPart { get; set; }

        public Size CardSize
        {
            get { return _cardSize; }
        }

        public Size WindowSize
        {
            get { return new Size(_cardSize.Width + ShadowMargin * 2, _cardSize.Height + ShadowMargin * 2); }
        }

        public int RowCount
        {
            get { return _table.Rows.Length; }
        }

        public int VisibleRows
        {
            get { return _visibleRows; }
        }

        /// <summary>
        /// 放大镜（仅小组件模式）：每个可见行的放大进度 0..1，由小组件逐帧推向目标（悬停行 1，其余 0）。
        /// 放大的行只往下长，上面的行不动；任何时刻所有行的进度之和不超过 1，
        /// 所以多出来的高度不超过 MagnifyExtra，卡片里预留了这一截，卡片尺寸始终不变。
        /// </summary>
        public float[] Zoom
        {
            get { return _zoom; }
        }

        private bool Magnify
        {
            get { return WidgetChrome; }
        }

        /// <summary>平滑曲线：起止都慢，中间快。</summary>
        private static float Ease(float z)
        {
            z = Math.Max(0f, Math.Min(1f, z));
            return z * z * (3f - 2f * z);
        }

        private float ZoomOf(int row)
        {
            return Magnify && row >= 0 && row < _zoom.Length ? Ease(_zoom[row]) : 0f;
        }

        private float RowTopF(int row)
        {
            float y = _rowsTop;
            for (int k = 0; k < row; k++)
            {
                y += RowHeight + MagnifyExtra * ZoomOf(k);
            }
            return y;
        }

        private float RowHeightF(int row)
        {
            return RowHeight + MagnifyExtra * ZoomOf(row);
        }

        public void SetData(string title, DetailTable table)
        {
            _title = title ?? "";
            _table = table ?? DetailTable.Placeholder();
        }

        private static Font BodyFont { get { return ThemeFonts.Ui(9f); } }
        private static Font BoldFont { get { return ThemeFonts.Ui(9f, FontStyle.Bold); } }
        private static Font NumberFont { get { return ThemeFonts.Number(9.5f); } }
        private static Font HeaderFont { get { return ThemeFonts.Ui(8f); } }
        private static Font TitleFont { get { return ThemeFonts.Ui(10f, FontStyle.Bold); } }

        private static Font CellFont(int column)
        {
            return column == 2 ? NumberFont : BodyFont;
        }

        /// <summary>按放大倍数取单元格字体；名称列在当前目标或放大过半时加粗。</summary>
        private static Font CellFont(int column, float scale, bool bold)
        {
            if (column == 2)
            {
                return ThemeFonts.Number((float)Math.Round(9.5f * scale, 2));
            }
            return ThemeFonts.Ui((float)Math.Round(9f * scale, 2), bold ? FontStyle.Bold : FontStyle.Regular);
        }

        private string Cell(int row, int c)
        {
            string[] cells = _table.Rows[row];
            return (cells != null && c < cells.Length) ? (cells[c] ?? "") : "";
        }

        private CountdownCategory CategoryOf(int row)
        {
            return _table.Categories != null && row < _table.Categories.Length
                ? _table.Categories[row] : CountdownCategory.TraditionalSolar;
        }

        private static string TodayText()
        {
            DateTime today = DateTime.Today;
            return today.Month + "月" + today.Day + "日 周" + "日一二三四五六"[(int)today.DayOfWeek];
        }

        private bool HasTitle
        {
            get { return !string.IsNullOrEmpty(_title); }
        }

        /// <summary>量出列宽和卡片尺寸。maxCardHeight 是卡片（不含投影）最多能占的高度，超出就少画几行。</summary>
        public void Measure(int maxCardHeight)
        {
            string[] headers = _table.Headers;
            int columns = headers.Length;
            _colWidths = new int[columns];
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(probe))
            {
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                // 小组件里任何一行都可能被放大，列宽按放大后的字号量，放大时不会挤出列外。
                float scale = Magnify ? MagnifyScale : 1f;
                for (int c = 0; c < columns; c++)
                {
                    _colWidths[c] = TextWidth(g, headers[c], HeaderFont);
                    for (int r = 0; r < _table.Rows.Length; r++)
                    {
                        _colWidths[c] = Math.Max(_colWidths[c], TextWidth(g, Cell(r, c), CellFont(c, scale, c == 0)));
                    }
                }
                if (columns > 0)
                {
                    _colWidths[0] += DotSize + DotGap;
                }
                int width = 0;
                foreach (int w in _colWidths)
                {
                    width += w;
                }
                width += ColumnGap * Math.Max(0, columns - 1);
                int titleWidth = HasTitle ? TextWidth(g, _title, TitleFont) + 24 + TextWidth(g, TodayText(), HeaderFont) : 0;
                if (WidgetChrome)
                {
                    titleWidth += PinSize + 6;
                    width = Math.Max(width, TextWidth(g, AddText, BodyFont) + 40);
                }
                width = Math.Max(width, titleWidth);

                int fixedHeight = PadTop + (HasTitle ? TitleHeight : 0) + HeaderHeight + PadBottom +
                                  (WidgetChrome ? FooterHeight : 0) + (Magnify ? MagnifyExtra : 0);
                int rows = _table.Rows.Length;
                int fit = Math.Max(1, (maxCardHeight - fixedHeight) / RowHeight);
                if (rows > fit)
                {
                    fit = Math.Max(1, (maxCardHeight - fixedHeight - MoreHeight) / RowHeight);
                    _visibleRows = Math.Min(rows, fit);
                }
                else
                {
                    _visibleRows = rows;
                }
                int height = fixedHeight + _visibleRows * RowHeight + (_visibleRows < rows ? MoreHeight : 0);
                _cardSize = new Size(width + PadX * 2, height);
                _rowsTop = ShadowMargin + PadTop + (HasTitle ? TitleHeight : 0) + HeaderHeight;
            }
            // 行数变了就重建放大进度，保留仍然存在的行的进度。
            if (_zoom.Length != _visibleRows)
            {
                float[] zoom = new float[_visibleRows];
                Array.Copy(_zoom, zoom, Math.Min(_zoom.Length, zoom.Length));
                _zoom = zoom;
            }
        }

        private static int TextWidth(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            return (int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width) + 1;
        }

        // ---------------- 命中区域（窗口坐标） ----------------

        private int InnerLeft
        {
            get { return ShadowMargin + PadX; }
        }

        private int InnerWidth
        {
            get { return _cardSize.Width - PadX * 2; }
        }

        public Rectangle PinRect
        {
            get { return new Rectangle(ShadowMargin + _cardSize.Width - PadX - PinSize + 5, ShadowMargin + PadTop - 4, PinSize, PinSize); }
        }

        public Rectangle AddRect
        {
            get
            {
                int top = ShadowMargin + _cardSize.Height - PadBottom - FooterHeight + 8;
                return new Rectangle(InnerLeft - 8, top, InnerWidth + 16, FooterHeight - 8);
            }
        }

        /// <summary>行的命中 / 底色区域，含放大后的高度。</summary>
        public Rectangle RowRect(int row)
        {
            float top = RowTopF(row);
            int y = (int)Math.Round(top);
            int bottom = (int)Math.Round(top + RowHeightF(row));
            return new Rectangle(InnerLeft - 8, y, InnerWidth + 16, bottom - y);
        }

        public int RowAt(Point p)
        {
            for (int r = 0; r < _visibleRows; r++)
            {
                if (RowRect(r).Contains(p))
                {
                    return r;
                }
            }
            return -1;
        }

        public DetailCardPart PartAt(Point p)
        {
            if (WidgetChrome && PinRect.Contains(p))
            {
                return DetailCardPart.Pin;
            }
            if (WidgetChrome && AddRect.Contains(p))
            {
                return DetailCardPart.Add;
            }
            if (RowAt(p) >= 0)
            {
                return DetailCardPart.Row;
            }
            Rectangle card = new Rectangle(ShadowMargin, ShadowMargin, _cardSize.Width, _cardSize.Height);
            return card.Contains(p) ? DetailCardPart.Header : DetailCardPart.None;
        }

        // ---------------- 绘制 ----------------

        /// <summary>整张卡片连同四周投影画成位图（未预乘 ARGB），调用方释放。</summary>
        public Bitmap Render(Theme t)
        {
            Bitmap bmp = new Bitmap(WindowSize.Width, WindowSize.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                Shapes.Smooth(g);
                RectangleF card = new RectangleF(ShadowMargin, ShadowMargin, _cardSize.Width, _cardSize.Height);
                DrawShadow(g, card, t);
                Shapes.FillRound(g, CardBack(t), card, Radius);
                Shapes.StrokeRound(g, t.Dark ? Color.FromArgb(48, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0),
                    1f, new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f), Radius);
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                DrawContent(g, t);
            }
            return bmp;
        }

        private static Color CardBack(Theme t)
        {
            return t.Dark ? Color.FromArgb(44, 44, 46) : Color.White;
        }

        /// <summary>多层逐渐收拢的半透明圆角矩形叠出柔和投影，略向下偏。</summary>
        private static void DrawShadow(Graphics g, RectangleF card, Theme t)
        {
            int layers = ShadowMargin - 2;
            int alpha = t.Dark ? 9 : 3;
            using (SolidBrush brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
            {
                for (int k = layers; k >= 1; k--)
                {
                    RectangleF r = new RectangleF(card.X - k, card.Y - k + 4f, card.Width + k * 2, card.Height + k * 2 - 2f);
                    using (GraphicsPath path = Shapes.RoundRect(r, Radius + k))
                    {
                        g.FillPath(brush, path);
                    }
                }
            }
        }

        private void DrawContent(Graphics g, Theme t)
        {
            StringFormat left = (StringFormat)StringFormat.GenericTypographic.Clone();
            left.LineAlignment = StringAlignment.Center;
            left.FormatFlags |= StringFormatFlags.NoWrap;
            left.Trimming = StringTrimming.EllipsisCharacter;
            StringFormat center = (StringFormat)left.Clone();
            center.Alignment = StringAlignment.Center;
            StringFormat right = (StringFormat)left.Clone();
            right.Alignment = StringAlignment.Far;
            try
            {
                Color back = CardBack(t);
                int x0 = InnerLeft;
                int innerWidth = InnerWidth;
                int y = ShadowMargin + PadTop;
                string[] headers = _table.Headers;

                if (HasTitle)
                {
                    PaintText(g, _title, TitleFont, t.Label, new RectangleF(x0, y, innerWidth, TitleHeight - 6), left);
                    int dateRight = WidgetChrome ? PinRect.Left - 4 : x0 + innerWidth;
                    PaintText(g, TodayText(), HeaderFont, t.SecondaryLabel, new RectangleF(x0, y, dateRight - x0, TitleHeight - 6), right);
                    if (WidgetChrome)
                    {
                        DrawPin(g, t, back);
                    }
                    y += TitleHeight;
                }

                int x = x0;
                for (int c = 0; c < headers.Length; c++)
                {
                    float cx = c == 0 ? x + DotSize + DotGap : x;
                    float cw = c == 0 ? _colWidths[c] - DotSize - DotGap : _colWidths[c];
                    PaintText(g, headers[c], HeaderFont, t.SecondaryLabel, new RectangleF(cx, y, cw, HeaderHeight), c >= 2 ? center : left);
                    x += _colWidths[c] + ColumnGap;
                }
                y += HeaderHeight;
                using (Pen line = new Pen(t.Separator))
                {
                    g.DrawLine(line, x0, y - 2, x0 + innerWidth, y - 2);
                }

                // 深色模式下高亮行底色较深，文字用提亮的强调色。
                Color currentText = t.Dark ? Theme.Blend(t.Accent, Color.White, 0.3) : t.Accent;
                Color hoverBack = Theme.Blend(back, t.Label, t.Dark ? 0.12 : 0.06);
                float rowY = _rowsTop;
                for (int r = 0; r < _visibleRows; r++)
                {
                    // 放大镜：e 是这一行的放大进度（0 平时，1 完全放大），行高、字号、圆点、底色都跟着它走。
                    float e = ZoomOf(r);
                    float h = RowHeightF(r);
                    float scale = 1f + (MagnifyScale - 1f) * e;
                    bool current = r == _table.Highlight;
                    float grow = 3f * e;
                    RectangleF rowBack = new RectangleF(x0 - 8 - grow, rowY + 1, innerWidth + 16 + grow * 2, h - 2);
                    if (current)
                    {
                        Shapes.FillRound(g, Theme.Blend(t.AccentSoft, t.Accent, 0.12 * e), rowBack, 7f + 2f * e);
                    }
                    else if (e > 0.01f)
                    {
                        Shapes.FillRound(g, Theme.Blend(back, hoverBack, e), rowBack, 7f + 2f * e);
                    }
                    using (SolidBrush brush = new SolidBrush(t.CategoryColor(CategoryOf(r))))
                    {
                        float size = DotSize + 2.5f * e;
                        g.FillEllipse(brush, x0 - (size - DotSize) / 2f, rowY + (h - size) / 2f, size, size);
                    }
                    x = x0;
                    for (int c = 0; c < headers.Length; c++)
                    {
                        string text = Cell(r, c);
                        Color color;
                        if (c == 1 || c == 4 || text == "--")
                        {
                            color = t.SecondaryLabel;
                        }
                        else
                        {
                            color = current ? currentText : t.Label;
                        }
                        float cx = c == 0 ? x + DotSize + DotGap : x;
                        float cw = c == 0 ? _colWidths[c] - DotSize - DotGap : _colWidths[c];
                        Font font = CellFont(c, scale, c == 0 && (current || e > 0.5f));
                        PaintText(g, text, font, color, new RectangleF(cx, rowY, cw + (c == 0 ? 4 : 0), h), c >= 2 ? center : left);
                        x += _colWidths[c] + ColumnGap;
                    }
                    rowY += h;
                }

                int hidden = _table.Rows.Length - _visibleRows;
                if (hidden > 0)
                {
                    PaintText(g, "还有 " + hidden + " 项没有显示", HeaderFont, t.TertiaryLabel,
                        new RectangleF(x0 + DotSize + DotGap, rowY, innerWidth, MoreHeight), left);
                }

                if (WidgetChrome)
                {
                    DrawFooter(g, t, back, left);
                }
            }
            finally
            {
                left.Dispose();
                center.Dispose();
                right.Dispose();
            }
        }

        /// <summary>图钉：未固定时灰色线框，固定（置顶）后强调色实心并带浅强调色底。</summary>
        private void DrawPin(Graphics g, Theme t, Color back)
        {
            Rectangle r = PinRect;
            if (Pinned)
            {
                Shapes.FillRound(g, t.AccentSoft, r, 7f);
            }
            else if (HoverPart == DetailCardPart.Pin)
            {
                Shapes.FillRound(g, Theme.Blend(back, t.Label, t.Dark ? 0.12 : 0.06), r, 7f);
            }
            Color color = Pinned ? t.Accent : (HoverPart == DetailCardPart.Pin ? t.Label : t.SecondaryLabel);
            GraphicsState state = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.RotateTransform(45f);
            using (GraphicsPath head = new GraphicsPath())
            {
                head.AddLine(-3.2f, -6.5f, 3.2f, -6.5f);
                head.AddLine(3.2f, -6.5f, 3.2f, -1.8f);
                head.AddLine(3.2f, -1.8f, 5.2f, 0.6f);
                head.AddLine(5.2f, 0.6f, -5.2f, 0.6f);
                head.AddLine(-5.2f, 0.6f, -3.2f, -1.8f);
                head.CloseFigure();
                if (Pinned)
                {
                    using (SolidBrush brush = new SolidBrush(color))
                    {
                        g.FillPath(brush, head);
                    }
                }
                using (Pen pen = new Pen(color, 1.3f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, head);
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 0f, 0.6f, 0f, 7f);
                }
            }
            g.Restore(state);
        }

        /// <summary>底部：分隔线 + 「＋ 添加自定义目标」，悬停时浅灰圆角底。</summary>
        private void DrawFooter(Graphics g, Theme t, Color back, StringFormat left)
        {
            Rectangle add = AddRect;
            using (Pen line = new Pen(t.Separator))
            {
                g.DrawLine(line, InnerLeft, add.Top - 5, InnerLeft + InnerWidth, add.Top - 5);
            }
            if (HoverPart == DetailCardPart.Add)
            {
                Color fill = Theme.Blend(back, t.Label, PressedPart == DetailCardPart.Add ? 0.12 : 0.06);
                Shapes.FillRound(g, fill, add, 7f);
            }
            float cx = InnerLeft + 7f;
            float cy = add.Top + add.Height / 2f;
            using (SolidBrush circle = new SolidBrush(t.Accent))
            {
                g.FillEllipse(circle, cx - 7f, cy - 7f, 14f, 14f);
            }
            using (Pen plus = new Pen(t.OnAccent, 1.6f))
            {
                plus.StartCap = LineCap.Round;
                plus.EndCap = LineCap.Round;
                g.DrawLine(plus, cx - 3.5f, cy, cx + 3.5f, cy);
                g.DrawLine(plus, cx, cy - 3.5f, cx, cy + 3.5f);
            }
            PaintText(g, AddText, BodyFont, t.Accent, new RectangleF(InnerLeft + 22, add.Top, InnerWidth, add.Height), left);
        }

        private static void PaintText(Graphics g, string text, Font font, Color color, RectangleF rect, StringFormat format)
        {
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.DrawString(text, font, brush, rect, format);
            }
        }
    }
}
