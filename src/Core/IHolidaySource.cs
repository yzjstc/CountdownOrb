namespace FloatingBall.Core
{
    /// <summary>
    /// 节假日数据源抽象。当前实现是 HolidayFileSource（读 exe 旁 holidays 目录下的数据文件）。
    /// </summary>
    public interface IHolidaySource
    {
        /// <summary>返回已合并的全部年份数据；没有任何数据时返回空日历，不返回 null。</summary>
        HolidayCalendar GetCalendar();
    }
}
