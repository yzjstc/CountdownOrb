using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FloatingBall.UI
{
    public enum DockEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 3,
        Bottom = 4
    }

    /// <summary>
    /// 贴边隐藏的几何计算（不碰窗体，便于测试）。
    /// 只有「外侧」的边可以贴：工作区的这条边就是屏幕边（任务栏那一侧不行，否则球会缩进任务栏），
    /// 而且缩进去的部分不会落到相邻的另一块屏幕上。
    /// </summary>
    public static class EdgeDock
    {
        /// <summary>拖拽松手时离边缘这么近就吸附过去。</summary>
        public const int SnapDistance = 24;

        /// <summary>缩进后露在屏幕里的宽度。</summary>
        public static int VisiblePart(int diameter)
        {
            return Math.Max(10, diameter / 4);
        }

        /// <summary>按球所在的屏幕判断贴哪条边；threshold 是离边多近算贴边。</summary>
        public static DockEdge Detect(Rectangle ball, int threshold)
        {
            Screen screen = Screen.FromRectangle(ball);
            List<Rectangle> others = new List<Rectangle>();
            foreach (Screen s in Screen.AllScreens)
            {
                if (s.Bounds != screen.Bounds)
                {
                    others.Add(s.Bounds);
                }
            }
            return Detect(ball, threshold, screen.WorkingArea, screen.Bounds, others.ToArray());
        }

        public static DockEdge Detect(Rectangle ball, int threshold, Rectangle work, Rectangle bounds, Rectangle[] others)
        {
            DockEdge best = DockEdge.None;
            int bestDistance = int.MaxValue;
            Consider(DockEdge.Left, ball.Left - work.Left, threshold, ball, work, bounds, others, ref best, ref bestDistance);
            Consider(DockEdge.Right, work.Right - ball.Right, threshold, ball, work, bounds, others, ref best, ref bestDistance);
            Consider(DockEdge.Top, ball.Top - work.Top, threshold, ball, work, bounds, others, ref best, ref bestDistance);
            Consider(DockEdge.Bottom, work.Bottom - ball.Bottom, threshold, ball, work, bounds, others, ref best, ref bestDistance);
            return best;
        }

        private static void Consider(DockEdge edge, int distance, int threshold, Rectangle ball, Rectangle work,
                                     Rectangle bounds, Rectangle[] others, ref DockEdge best, ref int bestDistance)
        {
            if (distance < 0 || distance > threshold || distance >= bestDistance)
            {
                return;
            }
            if (!CanHide(edge, ball, work, bounds, others))
            {
                return;
            }
            best = edge;
            bestDistance = distance;
        }

        public static bool CanHide(DockEdge edge, Rectangle ball, Rectangle work, Rectangle bounds, Rectangle[] others)
        {
            Rectangle outside;
            switch (edge)
            {
                case DockEdge.Left:
                    if (work.Left != bounds.Left)
                    {
                        return false;
                    }
                    outside = new Rectangle(work.Left - ball.Width, ball.Top, ball.Width, ball.Height);
                    break;
                case DockEdge.Right:
                    if (work.Right != bounds.Right)
                    {
                        return false;
                    }
                    outside = new Rectangle(work.Right, ball.Top, ball.Width, ball.Height);
                    break;
                case DockEdge.Top:
                    if (work.Top != bounds.Top)
                    {
                        return false;
                    }
                    outside = new Rectangle(ball.Left, work.Top - ball.Height, ball.Width, ball.Height);
                    break;
                case DockEdge.Bottom:
                    if (work.Bottom != bounds.Bottom)
                    {
                        return false;
                    }
                    outside = new Rectangle(ball.Left, work.Bottom, ball.Width, ball.Height);
                    break;
                default:
                    return false;
            }
            if (others != null)
            {
                foreach (Rectangle other in others)
                {
                    if (other.IntersectsWith(outside))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>紧贴这条边、完整显示时的位置。</summary>
        public static Point Snap(DockEdge edge, Rectangle ball, Rectangle work)
        {
            switch (edge)
            {
                case DockEdge.Left: return new Point(work.Left, ball.Top);
                case DockEdge.Right: return new Point(work.Right - ball.Width, ball.Top);
                case DockEdge.Top: return new Point(ball.Left, work.Top);
                case DockEdge.Bottom: return new Point(ball.Left, work.Bottom - ball.Height);
                default: return ball.Location;
            }
        }

        /// <summary>缩进边缘、只露 VisiblePart 时的位置。home 是贴边完整显示时的矩形。</summary>
        public static Point Hidden(DockEdge edge, Rectangle home, Rectangle work)
        {
            int visible = VisiblePart(Math.Min(home.Width, home.Height));
            switch (edge)
            {
                case DockEdge.Left: return new Point(work.Left - home.Width + visible, home.Top);
                case DockEdge.Right: return new Point(work.Right - visible, home.Top);
                case DockEdge.Top: return new Point(home.Left, work.Top - home.Height + visible);
                case DockEdge.Bottom: return new Point(home.Left, work.Bottom - visible);
                default: return home.Location;
            }
        }
    }
}
