using System;
using System.Windows.Forms;

namespace FloatingBall.App
{
    /// <summary>
    /// 重算调度：每日跨 0 点自动触发（30 秒轮询，休眠唤醒后也能补上），
    /// 勾选节日等操作通过 RequestRefresh 立即触发。
    /// </summary>
    public sealed class RefreshScheduler : IDisposable
    {
        private readonly Timer _timer;
        private DateTime _lastDay;
        private bool _disposed;

        public event EventHandler RefreshRequired;

        public RefreshScheduler()
        {
            _lastDay = DateTime.Today;
            _timer = new Timer();
            _timer.Interval = 30000;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void OnTick(object sender, EventArgs e)
        {
            DateTime today = DateTime.Today;
            if (today != _lastDay)
            {
                _lastDay = today;
                Raise();
            }
        }

        public void RequestRefresh()
        {
            _lastDay = DateTime.Today;
            Raise();
        }

        private void Raise()
        {
            EventHandler handler = RefreshRequired;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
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
}
