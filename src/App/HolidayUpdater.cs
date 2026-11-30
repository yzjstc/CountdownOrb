using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using FloatingBall.Core;

namespace FloatingBall.App
{
    /// <summary>
    /// 节假日数据自动更新。地址模板来自 appsettings.json 的 holidayUrlTemplate（{year} 换成年份）。
    /// 何时拉取（每分钟检查一次，错过时间点会在下次运行时补上）：
    ///   1) 启动自检：「今年」的数据文件不存在或解析不出记录时，立即拉取今年和明年
    ///      （例如新装机、文件被删或损坏、整个 12 月都没开机）。结果以 SelfCheck 通知，由编排层用气泡报告。
    ///      没拿到今年的数据时每 5 分钟再拉一次今年和明年（开机时网络往往还没连上）。
    ///   2) 每年 12 月 1 日 06:00 起，拉取「下一年」数据；本地文件在当天 06:00 之后写过就算已更新。
    ///      失败（断网、尚未发布、内容不合法）1 小时后重试。
    /// 任何失败都不写文件。下载在后台线程进行，结果回到 UI 线程通过 Completed 通知。
    /// </summary>
    public sealed class HolidayUpdater : IDisposable
    {
        private static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

        /// <summary>今年的数据缺失时的重试间隔。</summary>
        public static readonly TimeSpan MissingRetryInterval = TimeSpan.FromMinutes(5);

        private readonly string _directory;
        private readonly string _urlTemplate;
        private readonly SynchronizationContext _ui;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Dictionary<int, DateTime> _lastAttempt = new Dictionary<int, DateTime>();
        private readonly Dictionary<int, DateTime> _usableStamp = new Dictionary<int, DateTime>();
        private bool _busy;
        private bool _disposed;

        public event EventHandler<HolidayUpdateEventArgs> Completed;

        static HolidayUpdater()
        {
            try
            {
                // 未声明目标框架的 exe 默认只开 TLS 1.0，CDN 要求 TLS 1.2。
                ServicePointManager.SecurityProtocol |=
                    (SecurityProtocolType)3072 | (SecurityProtocolType)768;
            }
            catch (NotSupportedException)
            {
            }
        }

        /// <summary>需在 UI 线程、且已创建过窗体之后构造，以便拿到 WinForms 同步上下文。</summary>
        public HolidayUpdater(string directory, string urlTemplate)
        {
            _directory = directory;
            _urlTemplate = string.IsNullOrEmpty(urlTemplate)
                ? AppSettings.DefaultHolidayUrlTemplate : urlTemplate;
            _ui = SynchronizationContext.Current ??
                  new System.Windows.Forms.WindowsFormsSynchronizationContext();
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 60000;
            _timer.Tick += OnTick;
        }

        /// <summary>启动定时检查，并立即做一次启动自检。</summary>
        public void Start()
        {
            _timer.Start();
            CheckDue(true);
        }

        /// <summary>手动更新：立即拉取今年和明年。明年尚未发布不算失败。</summary>
        public bool UpdateNow()
        {
            if (_busy || _disposed)
            {
                return false;
            }
            int year = DateTime.Now.Year;
            Fetch(new int[] { year, year + 1 }, HolidayUpdateTrigger.Manual);
            return true;
        }

        private void OnTick(object sender, EventArgs e)
        {
            CheckDue(false);
        }

        /// <summary>startup 为 true 时是启动自检，拉取结果以 SelfCheck 通知。</summary>
        private void CheckDue(bool startup)
        {
            if (_busy || _disposed)
            {
                return;
            }
            DateTime now = DateTime.Now;
            int year = now.Year;

            // 今年没有可用数据：今年和明年一起拉。明年的文件即使已有也重拉一次，失败不会覆盖它。
            if (!HasUsableFile(year))
            {
                if (startup || CanRetry(year, now, MissingRetryInterval))
                {
                    Fetch(new int[] { year, year + 1 },
                        startup ? HolidayUpdateTrigger.SelfCheck : HolidayUpdateTrigger.Scheduled);
                }
                return;
            }

            DateTime yearlyRun = new DateTime(year, 12, 1, 6, 0, 0);
            if (now >= yearlyRun)
            {
                string next = PathOf(year + 1);
                bool fresh = File.Exists(next) && File.GetLastWriteTime(next) >= yearlyRun;
                if (!fresh && CanRetry(year + 1, now, RetryInterval))
                {
                    Fetch(new int[] { year + 1 }, HolidayUpdateTrigger.Scheduled);
                }
            }
        }

        private bool CanRetry(int year, DateTime now, TimeSpan interval)
        {
            DateTime last;
            return !_lastAttempt.TryGetValue(year, out last) || now - last >= interval;
        }

        /// <summary>
        /// 文件存在、且能按 HolidayFileSource 的规则解析出该年份的记录，才算有数据。
        /// 解析成功的结果按文件修改时间缓存，每分钟的检查不必重读文件。
        /// </summary>
        private bool HasUsableFile(int year)
        {
            string path = PathOf(year);
            try
            {
                FileInfo info = new FileInfo(path);
                if (!info.Exists)
                {
                    return false;
                }
                DateTime stamp = info.LastWriteTimeUtc;
                DateTime known;
                if (_usableStamp.TryGetValue(year, out known) && known == stamp)
                {
                    return true;
                }
                List<HolidayFileSource.HolidayDay> days;
                if (!HolidayFileSource.TryParse(File.ReadAllText(path, Encoding.UTF8), year, out days))
                {
                    return false;
                }
                _usableStamp[year] = stamp;
                return true;
            }
            catch (Exception)
            {
                // 读不了（被占用、无权限、内容异常）和缺失一样处理，重新下载会原子替换掉它。
                return false;
            }
        }

        private string PathOf(int year)
        {
            return Path.Combine(_directory, year.ToString(CultureInfo.InvariantCulture) + ".json");
        }

        private string UrlOf(int year)
        {
            return _urlTemplate.Replace("{year}", year.ToString(CultureInfo.InvariantCulture));
        }

        private void Fetch(int[] years, HolidayUpdateTrigger trigger)
        {
            _busy = true;
            DateTime now = DateTime.Now;
            foreach (int year in years)
            {
                _lastAttempt[year] = now;
            }
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                HolidayUpdateEventArgs args = new HolidayUpdateEventArgs(trigger, years);
                foreach (int year in years)
                {
                    string error = FetchYear(year);
                    if (error == null)
                    {
                        args.UpdatedYears.Add(year);
                    }
                    else
                    {
                        args.Errors.Add(year.ToString(CultureInfo.InvariantCulture) + " 年：" + error);
                    }
                }
                _ui.Post(delegate(object s)
                {
                    _busy = false;
                    if (_disposed)
                    {
                        return;
                    }
                    EventHandler<HolidayUpdateEventArgs> handler = Completed;
                    if (handler != null)
                    {
                        handler(this, args);
                    }
                }, null);
            });
        }

        /// <summary>下载并校验一个年份，成功返回 null，失败返回原因。在后台线程运行。</summary>
        private string FetchYear(int year)
        {
            string text;
            try
            {
                text = Download(UrlOf(year));
            }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotFound)
                {
                    return "尚未发布";
                }
                return "网络错误（" + ex.Message + "）";
            }
            catch (Exception ex)
            {
                return "下载失败（" + ex.Message + "）";
            }

            List<HolidayFileSource.HolidayDay> days;
            if (!HolidayFileSource.TryParse(text, year, out days))
            {
                return "数据为空或格式不对";
            }
            try
            {
                DataFiles.WriteAllTextAtomic(PathOf(year), text);
            }
            catch (Exception ex)
            {
                return "写入失败（" + ex.Message + "）";
            }
            return null;
        }

        private static string Download(string url)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = 20000;
            request.ReadWriteTimeout = 20000;
            request.UserAgent = "FloatingBall";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer.Dispose();
        }
    }

    public enum HolidayUpdateTrigger
    {
        /// <summary>定时检查：12 月 1 日拉明年，或今年缺数据时的重试。</summary>
        Scheduled = 0,
        /// <summary>设置窗里的「立即更新」。</summary>
        Manual = 1,
        /// <summary>启动自检发现今年没有可用数据。</summary>
        SelfCheck = 2
    }

    public sealed class HolidayUpdateEventArgs : EventArgs
    {
        public HolidayUpdateTrigger Trigger { get; private set; }
        /// <summary>本次请求的年份，按请求顺序；启动自检时第一个是今年。</summary>
        public int[] RequestedYears { get; private set; }
        public List<int> UpdatedYears { get; private set; }
        public List<string> Errors { get; private set; }

        public HolidayUpdateEventArgs(HolidayUpdateTrigger trigger, int[] requestedYears)
        {
            Trigger = trigger;
            RequestedYears = requestedYears;
            UpdatedYears = new List<int>();
            Errors = new List<string>();
        }
    }
}
