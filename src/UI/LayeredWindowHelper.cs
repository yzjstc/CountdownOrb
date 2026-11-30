using System;
using System.Drawing;
using FloatingBall.Core;

namespace FloatingBall.UI
{
    /// <summary>
    /// 分层窗口（WS_EX_LAYERED）的逐像素 alpha 表面，悬浮球和悬停卡片共用。
    /// 位图是未预乘的 32 位 ARGB；Bitmap.GetHbitmap 生成 GDI 位图时会自行预乘，
    /// 正是 UpdateLayeredWindow 需要的格式，这里不能再预乘一次（否则半透明边缘发暗）。
    /// 整体透明度走 BLENDFUNCTION.SourceConstantAlpha，不用 Form.Opacity
    /// （后者走 SetLayeredWindowAttributes，与逐像素 alpha 冲突）。
    /// </summary>
    internal sealed class LayeredWindowHelper : IDisposable
    {
        private IntPtr _hBitmap = IntPtr.Zero;
        private int _width;
        private int _height;

        public Size Size
        {
            get { return new Size(_width, _height); }
        }

        /// <summary>按当前直径、倒计时结果和配色重建球面。允许在窗口句柄创建之前调用。</summary>
        public void Rebuild(int diameter, CountdownResult result)
        {
            using (Bitmap content = BallRenderer.CreateImage(diameter, result, ThemeManager.Current))
            {
                SetBitmap(content);
            }
        }

        /// <summary>换上一张新表面（未预乘 ARGB）。位图由调用方释放。</summary>
        public void SetBitmap(Bitmap bitmap)
        {
            // GetHbitmap 复制出独立的 GDI 位图，托管位图释放后依然有效，由 ReleaseBitmap / Dispose 负责 DeleteObject。
            IntPtr newBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            ReleaseBitmap();
            _hBitmap = newBitmap;
            _width = bitmap.Width;
            _height = bitmap.Height;
        }

        /// <summary>
        /// 把缓存的表面推到窗口。location 是屏幕坐标，alpha 是 0..255 的整体不透明度。
        /// pptDst 同时决定窗口位置，所以拖拽时传新的 Location 就能保持一致。
        /// </summary>
        public bool Update(IntPtr hwnd, Point location, byte alpha)
        {
            if (_hBitmap == IntPtr.Zero || hwnd == IntPtr.Zero)
            {
                return false;
            }

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return false;
            }
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                return false;
            }

            IntPtr oldBitmap = NativeMethods.SelectObject(memDc, _hBitmap);
            try
            {
                NativeMethods.POINT dst = new NativeMethods.POINT(location.X, location.Y);
                NativeMethods.SIZE size = new NativeMethods.SIZE(_width, _height);
                NativeMethods.POINT src = new NativeMethods.POINT(0, 0);
                NativeMethods.BLENDFUNCTION blend = new NativeMethods.BLENDFUNCTION();
                blend.BlendOp = NativeMethods.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = alpha;
                blend.AlphaFormat = NativeMethods.AC_SRC_ALPHA;

                return NativeMethods.UpdateLayeredWindow(hwnd, screenDc, ref dst, ref size,
                    memDc, ref src, 0u, ref blend, NativeMethods.ULW_ALPHA);
            }
            finally
            {
                NativeMethods.SelectObject(memDc, oldBitmap);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseBitmap()
        {
            if (_hBitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_hBitmap);
                _hBitmap = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            ReleaseBitmap();
        }
    }
}
