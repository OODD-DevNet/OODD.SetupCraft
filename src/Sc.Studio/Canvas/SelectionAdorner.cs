using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SetupCraft.Studio.Canvas
{
    /// <summary>
    /// 选中装饰层（Adorner）：在选中元素外画虚线框 + 8 个缩放手柄。
    /// 运行时安装器完全不存在这一层（W8：差异仅来自 Adorner）。
    /// 手柄命中由 StudioCanvas 通过 GetHandleAt 判定（Adorner 本身吞掉鼠标以便拖动）。
    /// </summary>
    public sealed class SelectionAdorner : Adorner
    {
        public enum Handle { None, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Move }

        private const double HandleSize = 8;
        private readonly FrameworkElement _adornerElement;
        private readonly VisualCollection _visuals;

        public SelectionAdorner(FrameworkElement adorned, FrameworkElement adornerElement)
            : base(adorned)
        {
            _adornerElement = adornerElement;
            _visuals = new VisualCollection(this);
            IsHitTestVisible = false; // 命中由 StudioCanvas 统一处理
        }

        protected override int VisualChildrenCount { get { return _visuals.Count; } }
        protected override Visual GetVisualChild(int index) { return _visuals[index]; }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _visuals.Clear();
            Pen pen = new Pen(Brushes.DodgerBlue, 1.5);
            pen.DashStyle = new DashStyle(new double[] { 4, 3 }, 0);

            Rectangle border = new Rectangle();
            border.Stroke = pen.Brush;
            border.StrokeThickness = pen.Thickness;
            border.StrokeDashArray = pen.DashStyle.Dashes;
            border.Width = finalSize.Width;
            border.Height = finalSize.Height;
            border.Arrange(new Rect(finalSize));
            _visuals.Add(border);

            foreach (Point p in HandlePoints(finalSize))
            {
                Rectangle h = new Rectangle();
                h.Width = HandleSize;
                h.Height = HandleSize;
                h.Fill = Brushes.White;
                h.Stroke = Brushes.DodgerBlue;
                h.StrokeThickness = 1;
                h.Arrange(new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize));
                _visuals.Add(h);
            }
            return finalSize;
        }

        /// <summary>8 个手柄在设计元素坐标系下的位置。</summary>
        public static Point[] HandlePoints(Size s)
        {
            return new Point[]
            {
                new Point(0, 0),            // TL
                new Point(s.Width / 2, 0),  // T
                new Point(s.Width, 0),      // TR
                new Point(s.Width, s.Height / 2), // R
                new Point(s.Width, s.Height),     // BR
                new Point(s.Width / 2, s.Height), // B
                new Point(0, s.Height),           // BL
                new Point(0, s.Height / 2)        // L
            };
        }

        /// <summary>
        /// 命中判定：点 p（相对被装饰元素左上角）落在哪个手柄上。
        /// tol 容忍像素（考虑画布缩放后用手柄半宽 + 容差）。
        /// </summary>
        public static Handle GetHandleAt(Size s, Point p, double tol)
        {
            Point[] pts = HandlePoints(s);
            double r = HandleSize / 2 + tol;
            for (int i = 0; i < pts.Length; i++)
            {
                if (Math.Abs(p.X - pts[i].X) <= r && Math.Abs(p.Y - pts[i].Y) <= r)
                    return (Handle)(i + 1); // 枚举顺序与 HandlePoints 对齐（TL=1 ... L=8）
            }
            return p.X >= 0 && p.Y >= 0 && p.X <= s.Width && p.Y <= s.Height
                ? Handle.Move : Handle.None;
        }
    }
}
