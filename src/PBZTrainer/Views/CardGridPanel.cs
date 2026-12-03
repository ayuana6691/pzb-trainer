using System;
using System.Windows;
using System.Windows.Controls;

namespace PBZTrainer.Views
{
    /// <summary>
    /// 功能卡片面板：按可用宽度自动决定列数（1 ~ MaxColumns），
    /// 每一行的高度只取该行最高的那张卡片。
    /// 相比 UniformGrid：不再让整页所有卡片等高，也不再把行拉伸到填满视口（少量卡片时每张会被撑到几百像素高）。
    /// </summary>
    public sealed class CardGridPanel : Panel
    {
        public static readonly DependencyProperty MinColumnWidthProperty =
            DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(CardGridPanel),
                new FrameworkPropertyMetadata(380d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty MaxColumnsProperty =
            DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(CardGridPanel),
                new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

        /// <summary>单列的最小宽度：可用宽度除以它决定列数。</summary>
        public double MinColumnWidth
        {
            get => (double)GetValue(MinColumnWidthProperty);
            set => SetValue(MinColumnWidthProperty, value);
        }

        public int MaxColumns
        {
            get => (int)GetValue(MaxColumnsProperty);
            set => SetValue(MaxColumnsProperty, value);
        }

        private int _columns = 1;
        private double[] _rowHeights = Array.Empty<double>();

        protected override Size MeasureOverride(Size availableSize)
        {
            int count = InternalChildren.Count;
            if (count == 0)
            {
                _columns = 1;
                _rowHeights = Array.Empty<double>();
                return new Size(0, 0);
            }

            double width = double.IsInfinity(availableSize.Width) ? MinColumnWidth : availableSize.Width;
            _columns = Math.Clamp((int)Math.Floor(width / Math.Max(1d, MinColumnWidth)), 1, Math.Max(1, MaxColumns));
            int rows = (count + _columns - 1) / _columns;
            if (_rowHeights.Length != rows) _rowHeights = new double[rows];

            double columnWidth = width / _columns;
            int index = 0;
            for (int row = 0; row < rows; row++)
            {
                double rowHeight = 0;
                for (int col = 0; col < _columns && index < count; col++, index++)
                {
                    UIElement child = InternalChildren[index];
                    child.Measure(new Size(columnWidth, double.PositiveInfinity));
                    rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                }
                _rowHeights[row] = rowHeight;
            }

            double height = 0;
            foreach (double h in _rowHeights) height += h;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            int count = InternalChildren.Count;
            if (count == 0) return finalSize;

            double columnWidth = finalSize.Width / _columns;
            int index = 0;
            double y = 0;
            foreach (double rowHeight in _rowHeights)
            {
                for (int col = 0; col < _columns && index < count; col++, index++)
                    InternalChildren[index].Arrange(new Rect(col * columnWidth, y, columnWidth, rowHeight));
                y += rowHeight;
            }
            // 必须返回 finalSize：返回更小的尺寸时 WPF 会把面板按 Stretch 退化规则居中，卡片会整块掉到内容区中间
            return finalSize;
        }
    }
}
