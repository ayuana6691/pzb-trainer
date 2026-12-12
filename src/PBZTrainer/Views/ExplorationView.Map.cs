using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PBZTrainer.Views
{
    public sealed partial class ExplorationView
    {
        // 使用游戏提供的点位绘制等比例示意图，不把小地图 UV 与世界坐标混合。
        private sealed class MapSurface : FrameworkElement
        {
            private List<Marker> _dots = new();
            private Point? _player;
            private Marker _selected;
            private Point _center, _drag;
            private Vector _pan, _initialPan;
            private double _scale = 1, _zoom = 1;
            private readonly Pen _grid = new(Ui.Brush("Border"), 1);
            private readonly Pen _outline = new(Ui.Brush("Text"), 1.5);
            public Action<Marker> Select;

            public MapSurface()
            {
                ClipToBounds = true;
                Cursor = Cursors.Hand;
                MouseLeftButtonDown += (_, e) =>
                {
                    _drag = e.GetPosition(this);
                    _initialPan = _pan;
                    CaptureMouse();
                };
                MouseLeftButtonUp += (_, e) =>
                {
                    if (!IsMouseCaptured) return;
                    ReleaseMouseCapture();
                    var pt = e.GetPosition(this);
                    if ((pt - _drag).Length < 4 && Hit(pt) is Marker m) Select(m);
                };
                MouseMove += (_, e) =>
                {
                    var pt = e.GetPosition(this);
                    if (IsMouseCaptured)
                    {
                        _pan = _initialPan + (pt - _drag);
                        InvalidateVisual();
                    }
                    else ToolTip = Hit(pt)?.Label;
                };
                MouseWheel += (_, e) =>
                {
                    var zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.3 : 1 / 1.3), 1, 32);
                    _pan += (e.GetPosition(this) - Midpoint - _pan) * (1 - zoom / _zoom);
                    _zoom = zoom;
                    InvalidateVisual();
                    e.Handled = true;
                };
            }

            public void Reset()
            {
                _pan = default;
                _zoom = 1;
                InvalidateVisual();
            }

            public void Update(List<Marker> dots, Point? player, Marker selection)
            {
                _dots = dots;
                _player = player;
                _selected = selection;
                InvalidateVisual();
            }

            private Point Midpoint => new(ActualWidth / 2, ActualHeight / 2);
            private Point Project(Point point) => Midpoint + _pan +
                new Vector(point.X - _center.X, _center.Y - point.Y) * (_scale * _zoom);

            private Marker Hit(Point cursor)
            {
                var closest = _dots.MinBy(m => (Project(m.Point.Value) - cursor).LengthSquared);
                return closest != null && (Project(closest.Point.Value) - cursor).Length <= 10 ? closest : null;
            }

            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                if (ActualWidth <= 0 || ActualHeight <= 0) return;
                dc.DrawRoundedRectangle(Ui.Brush("Bg2"), null, new Rect(RenderSize), 6, 6);
                for (double x = Midpoint.X % 36; x < ActualWidth; x += 36)
                    dc.DrawLine(_grid, new Point(x, 0), new Point(x, ActualHeight));
                for (double y = Midpoint.Y % 36; y < ActualHeight; y += 36)
                    dc.DrawLine(_grid, new Point(0, y), new Point(ActualWidth, y));

                var points = _dots.Select(m => m.Point.Value).ToList();
                if (_player.HasValue) points.Add(_player.Value);
                if (points.Count == 0 || _dots.Count == 0)
                {
                    var text = new FormattedText("暂无可绘制的目标", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface("Microsoft YaHei UI"), 12, Ui.Brush("SubText"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    dc.DrawText(text, Midpoint - new Vector(text.Width / 2, text.Height / 2));
                    return;
                }
                double left = points.Min(p => p.X), bottom = points.Min(p => p.Y);
                double width = points.Max(p => p.X) - left, height = points.Max(p => p.Y) - bottom;
                _center = new Point(left + width / 2, bottom + height / 2);
                _scale = Math.Min(Math.Max(1, ActualWidth - 44) / Math.Max(1e-7, width),
                    Math.Max(1, ActualHeight - 44) / Math.Max(1e-7, height));
                var done = Ui.Brush("SubText");
                var todo = Ui.Brush("Warn");
                var other = Ui.Brush("Jade");
                foreach (var m in _dots)
                {
                    Brush color = m.Collected switch { true => done, false => todo, null => other };
                    dc.DrawEllipse(color, null, Project(m.Point.Value), 4, 4);
                }
                if (_player != null)
                {
                    var p = Project(_player.Value);
                    dc.PushTransform(new RotateTransform(45, p.X, p.Y));
                    dc.DrawRectangle(Ui.Brush("ControlFocus"), _outline, new Rect(p.X - 4, p.Y - 4, 8, 8));
                    dc.Pop();
                }
                if (_selected?.Point is Point selected)
                    dc.DrawEllipse(null, _outline, Project(selected), 9, 9);
            }
        }
    }
}
