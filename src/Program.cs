using System;
using System.Threading;
using System.Windows.Forms;
using FloatingBall.App;

namespace FloatingBall
{
    internal static class Program
    {
        private const string MutexName = @"Global\FloatingBall.SingleInstance";
        private const string ActivateName = @"Global\FloatingBall.Activate";

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // 已有实例在运行：通知它把悬浮球显示出来，然后本进程退出。
                    SignalRunningInstance();
                    return;
                }

                EventWaitHandle activate = CreateActivateSignal();
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new BallAppContext(activate));
                }
                finally
                {
                    if (activate != null)
                    {
                        activate.Close();
                    }
                }
                GC.KeepAlive(mutex);
            }
        }

        private static EventWaitHandle CreateActivateSignal()
        {
            try
            {
                return new EventWaitHandle(false, EventResetMode.AutoReset, ActivateName);
            }
            catch (Exception)
            {
                // 拿不到命名事件只是少了「再次启动唤起」，不影响主功能。
                return null;
            }
        }

        private static void SignalRunningInstance()
        {
            try
            {
                using (EventWaitHandle handle = EventWaitHandle.OpenExisting(ActivateName))
                {
                    handle.Set();
                }
            }
            catch (Exception)
            {
                // 旧版本实例没有这个事件，或权限不足，静默退出即可。
            }
        }
    }
}
