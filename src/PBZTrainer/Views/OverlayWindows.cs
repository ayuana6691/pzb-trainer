using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    /// <summary>贴在游戏画面上的透明悬浮层基类（默认点击穿透、不抢焦点）。</summary>
    public abstract class OverlayBase : Window
    {
        protected readonly Canvas Root = new();
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        private static readonly IntPtr HWND_TOPMOST = new(-1);
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private bool _clickThrough = true;
        private double _dpiScaleX = 1, _dpiScaleY = 1;
        private int _lastX = int.MinValue, _lastY, _lastW, _lastH;

        protected OverlayBase()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Focusable = false;
            Content = Root;
            SourceInitialized += (_, __) => ApplyClickThrough();
        }

        public bool ClickThrough
        {
            get => _clickThrough;
            set { if (_clickThrough == value) return; _clickThrough = value; ApplyClickThrough(); }
        }

        private void ApplyClickThrough()
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            int style = GetWindowLong(h, GWL_EXSTYLE) | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            style = _clickThrough ? (style | WS_EX_TRANSPARENT) : (style & ~WS_EX_TRANSPARENT);
            SetWindowLong(h, GWL_EXSTYLE, style);
        }

        /// <summary>把窗口贴到游戏客户区；坐标按物理像素处理（内部用 1/dpi 缩放对齐）。</summary>
        protected void PlaceOverGame(int pid, int offsetX = 0, int offsetY = 0, int width = 0, int height = 0,
                                     bool fromRight = false, bool onlyGame = false)
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint fgPid);
            if (onlyGame && fgPid != (uint)pid)
            {
                if (IsVisible) Hide();
                return;
            }
            var rect = GameWindow.ClientRect(pid);
            if (rect == null) return;

            int w = width > 0 ? width : rect.Value.Width;
            int h = height > 0 ? height : rect.Value.Height;
            int x = fromRight ? rect.Value.Left + rect.Value.Width - w - offsetX : rect.Value.Left + offsetX;
            int y = rect.Value.Top + offsetY;

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            // 位置没变就不重复调 SetWindowPos（每 150~350ms 一次，省掉无意义的窗口消息）
            if (x != _lastX || y != _lastY || w != _lastW || h != _lastH)
            {
                _lastX = x; _lastY = y; _lastW = w; _lastH = h;
                SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }

            // 自己窗口在前台时先藏起来，别挡住修改器界面
            bool ownFront = fgPid == (uint)Environment.ProcessId;
            if (ownFront && IsVisible) Hide();
            else if (!ownFront && !IsVisible) Show();

            Root.Width = w;
            Root.Height = h;
            var dpi = VisualTreeHelper.GetDpi(this);
            if (Math.Abs(dpi.DpiScaleX - _dpiScaleX) > 0.001 || Math.Abs(dpi.DpiScaleY - _dpiScaleY) > 0.001)
            {
                _dpiScaleX = dpi.DpiScaleX;
                _dpiScaleY = dpi.DpiScaleY;
                Root.RenderTransform = new ScaleTransform(1.0 / _dpiScaleX, 1.0 / _dpiScaleY);
                Root.RenderTransformOrigin = new Point(0, 0);
            }
        }
    }

    internal sealed class MinimapOverlayWindow : OverlayBase
    {
        private readonly MinimapSurface _surface = new();
        private MinimapScene _scene;
        private string _hint;
        private DateTime _hintUntil;
        public event Action<string, double, double> TravelRequested;

        public MinimapOverlayWindow()
        {
            Width = Height = MinimapSurface.Side;
            Root.Children.Add(_surface);
            _surface.MouseLeftButtonDown += (_, e) =>
            {
                if (ClickThrough || _scene == null) return;
                var hit = _surface.Hit(e.GetPosition(_surface));
                if (hit == null) { SetHint("请点击实时标记"); return; }
                SetHint("正在传送 · " + hit.Title);
                TravelRequested?.Invoke(hit.Id,hit.U,hit.V);
            };
        }

        public void SetHint(string text)
        {
            _hint = text;
            _hintUntil = DateTime.UtcNow.AddSeconds(3);
            _surface.Update(_scene,text);
        }

        public void Render(MinimapScene scene, int pid)
        {
            _scene = scene;
            if (scene == null) { _surface.Update(null,""); Hide(); return; }
            PlaceOverGame(pid,24,84,(int)MinimapSurface.Side,(int)MinimapSurface.Side,fromRight:true,onlyGame:true);
            string mode = scene.Painted ? "手绘地图" : "雷达";
            _surface.Update(scene,DateTime.UtcNow < _hintUntil ? _hint :
                mode + (ClickThrough ? "  ·  鼠标穿透" : "  ·  点击标记传送"));
        }
    }

    /// <summary>透视悬浮层：按目标屏幕坐标画方框 / 点标记，逐帧插值让移动跟手。</summary>
    public sealed class EspOverlayWindow : OverlayBase
    {
        private sealed class Visual
        {
            public FrameworkElement Shape;
            public Line[] Corners;          // 框样式 2：四角标记
            public TextBlock Label;
            public double X, Y, W, H;      // 当前显示位置
            public double TX, TY, TW, TH;  // 目标位置
            public long LastSeen;
            public bool Point;
        }

        private readonly Canvas _canvas = new();
        private readonly TextBlock _watermark = new();
        private readonly Dictionary<string, Visual> _visuals = new();
        private bool _hooked;

        // 外观参数：由透视页设置。桥接只给坐标和标签，画法在这里
        private double _fontSize = 15;
        private double _thickness = 2.2;
        private double _opacity = 1;
        private int _palette = 1;
        private int _boxStyle = 0;

        private static readonly SolidColorBrush LabelBackground = FreezeColor(Color.FromArgb(0xB4, 0x00, 0x00, 0x00));
        private static readonly SolidColorBrush PaletteRed = FreezeColor(Color.FromRgb(0xE0, 0x4B, 0x3A));
        private static readonly SolidColorBrush PaletteJade = FreezeColor(Color.FromRgb(0x57, 0xC7, 0xB4));
        private static readonly SolidColorBrush PaletteAmber = FreezeColor(Color.FromRgb(0xE0, 0xB0, 0x4C));
        private static readonly SolidColorBrush CatEnemy = PaletteRed;
        private static readonly SolidColorBrush CatBoss = FreezeColor(Color.FromRgb(0xFF, 0x6B, 0x35));
        private static readonly SolidColorBrush CatNpc = FreezeColor(Color.FromRgb(0x5A, 0xA9, 0xF0));
        private static readonly SolidColorBrush CatChest = PaletteAmber;
        private static readonly SolidColorBrush CatPickup = PaletteJade;
        private static readonly SolidColorBrush CatInteract = FreezeColor(Color.FromRgb(0x9C, 0x7C, 0xF0));
        private static readonly SolidColorBrush CatDefault = FreezeColor(Color.FromRgb(0xC0, 0x39, 0x2B));

        private static SolidColorBrush FreezeColor(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public EspOverlayWindow()
        {
            _canvas.IsHitTestVisible = false;
            Root.Children.Add(_canvas);
            _watermark.Text = "";
            _watermark.FontSize = 15;
            _watermark.FontWeight = FontWeights.SemiBold;
            _watermark.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD9, 0xC8));
            _watermark.Background = new SolidColorBrush(Color.FromArgb(0xC0, 0xC0, 0x39, 0x2B));
            _watermark.Padding = new Thickness(8, 2, 8, 2);
            _watermark.VerticalAlignment = VerticalAlignment.Top;
            _watermark.HorizontalAlignment = HorizontalAlignment.Left;
            _watermark.Margin = new Thickness(12, 8, 0, 0);
            Root.Children.Add(_watermark);
            ClickThrough = true;

            Loaded += (_, __) =>
            {
                if (_hooked) return;
                _hooked = true;
                CompositionTarget.Rendering += OnFrame;
            };
            Closed += (_, __) => CompositionTarget.Rendering -= OnFrame;
        }

        /// <summary>套用透视页的外观设置；样式变了就清掉现有图元，下一帧按新样式重建。</summary>
        public void ApplySettings(System.Text.Json.Nodes.JsonObject settings)
        {
            if (settings == null) return;
            _fontSize = Math.Clamp(settings["font"].Num(16), 9, 40);
            _thickness = Math.Clamp(settings["thickness"].Num(1.5), 0.5, 6);
            _opacity = Math.Clamp(settings["opacity"].Num(1), 0.1, 1);
            _palette = (int)settings["color"].Num(1);
            _boxStyle = (int)settings["boxstyle"].Num(0);

            foreach (var v in _visuals.Values) Remove(v);
            _visuals.Clear();
        }

        private void Remove(Visual v)
        {
            if (v.Shape != null) _canvas.Children.Remove(v.Shape);
            if (v.Corners != null) foreach (var line in v.Corners) _canvas.Children.Remove(line);
            if (v.Label != null) _canvas.Children.Remove(v.Label);
        }

        public void Render(List<EspBox> boxes, int pid)
        {
            PlaceOverGame(pid);
            long now = Environment.TickCount64;

            foreach (var b in boxes)
            {
                string key = string.IsNullOrEmpty(b.Id) ? (b.Category + b.Label) : b.Id;
                if (!_visuals.TryGetValue(key, out var v))
                {
                    v = Create(b);
                    v.X = b.Left; v.Y = b.Top; v.W = b.Right - b.Left; v.H = b.Bottom - b.Top;
                    v.TX = v.X; v.TY = v.Y; v.TW = v.W; v.TH = v.H;
                    _visuals[key] = v;
                    Apply(v);
                }
                v.TX = b.Left; v.TY = b.Top;
                v.TW = Math.Max(3, b.Right - b.Left); v.TH = Math.Max(3, b.Bottom - b.Top);
                v.LastSeen = now;

                if (v.Label != null && !string.IsNullOrEmpty(b.Label) && v.Label.Text != b.Label)
                    v.Label.Text = b.Label;
            }

            var stale = _visuals.Where(kv => now - kv.Value.LastSeen > 1200).Select(kv => kv.Key).ToList();
            foreach (var key in stale)
            {
                Remove(_visuals[key]);
                _visuals.Remove(key);
            }

            // 每 150ms 一次：文本没变就不重新排版
            string stamp = _visuals.Count > 0 ? $"ESP · {_visuals.Count} 个目标 · KuugaOOO" : "ESP 已开启 · 视野内暂无目标 · KuugaOOO";
            if (_watermark.Text != stamp) _watermark.Text = stamp;
        }

        private Visual Create(EspBox b)
        {
            var brush = ColorFor(b.Category);
            var v = new Visual { Point = b.IsPoint };

            if (b.IsPoint)
            {
                double r = Math.Max(5, b.Radius);
                v.Shape = new Ellipse
                {
                    Width = r * 2,
                    Height = r * 2,
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    Fill = Brushes.Transparent,
                    Opacity = _opacity
                };
                _canvas.Children.Add(v.Shape);
            }
            else if (_boxStyle == 2)
            {
                v.Corners = new Line[8];
                for (int i = 0; i < v.Corners.Length; i++)
                {
                    v.Corners[i] = new Line
                    {
                        Stroke = brush,
                        StrokeThickness = Math.Max(1.5, _thickness + 0.4),
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round,
                        Opacity = _opacity
                    };
                    _canvas.Children.Add(v.Corners[i]);
                }
            }
            else
            {
                v.Shape = new Rectangle
                {
                    Stroke = brush,
                    StrokeThickness = _thickness,
                    Fill = Brushes.Transparent,
                    Opacity = _opacity,
                    RadiusX = _boxStyle == 1 ? 6 : 0,
                    RadiusY = _boxStyle == 1 ? 6 : 0
                };
                _canvas.Children.Add(v.Shape);
            }

            if (!string.IsNullOrEmpty(b.Label))
            {
                v.Label = new TextBlock
                {
                    Text = b.Label,
                    FontSize = _fontSize,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = brush,
                    Background = LabelBackground,
                    Padding = new Thickness(4, 1, 4, 1),
                    IsHitTestVisible = false,
                    Opacity = _opacity
                };
                _canvas.Children.Add(v.Label);
            }
            return v;
        }

        private void Apply(Visual v)
        {
            if (v.Shape is Ellipse e)
            {
                double r = Math.Max(v.W, v.H) / 2;
                e.Width = r * 2;
                e.Height = r * 2;
                Canvas.SetLeft(e, v.X + v.W / 2 - r);
                Canvas.SetTop(e, v.Y + v.H / 2 - r);
            }
            else if (v.Shape != null)
            {
                v.Shape.Width = v.W;
                v.Shape.Height = v.H;
                Canvas.SetLeft(v.Shape, v.X);
                Canvas.SetTop(v.Shape, v.Y);
            }
            if (v.Corners != null)
            {
                double len = Math.Clamp(Math.Min(v.W, v.H) * 0.3, 4, 22);
                double x0 = v.X, y0 = v.Y, x1 = v.X + v.W, y1 = v.Y + v.H;
                SetLine(v.Corners[0], x0, y0, x0 + len, y0);
                SetLine(v.Corners[1], x0, y0, x0, y0 + len);
                SetLine(v.Corners[2], x1, y0, x1 - len, y0);
                SetLine(v.Corners[3], x1, y0, x1, y0 + len);
                SetLine(v.Corners[4], x0, y1, x0 + len, y1);
                SetLine(v.Corners[5], x0, y1, x0, y1 - len);
                SetLine(v.Corners[6], x1, y1, x1 - len, y1);
                SetLine(v.Corners[7], x1, y1, x1, y1 - len);
            }
            if (v.Label != null)
            {
                Canvas.SetLeft(v.Label, v.X);
                Canvas.SetTop(v.Label, Math.Max(0, v.Y - _fontSize - 8));
            }
        }

        private static void SetLine(Line line, double x1, double y1, double x2, double y2)
        {
            line.X1 = x1; line.Y1 = y1; line.X2 = x2; line.Y2 = y2;
        }

        private void OnFrame(object sender, EventArgs e)
        {
            if (_visuals.Count == 0) return;
            const double k = 0.32;
            foreach (var v in _visuals.Values)
            {
                double dx = v.TX - v.X, dy = v.TY - v.Y;
                double dw = v.TW - v.W, dh = v.TH - v.H;
                if (Math.Abs(dx) < 0.3 && Math.Abs(dy) < 0.3 && Math.Abs(dw) < 0.3 && Math.Abs(dh) < 0.3)
                {
                    if (v.X == v.TX && v.Y == v.TY) continue;
                    v.X = v.TX; v.Y = v.TY; v.W = v.TW; v.H = v.TH;
                }
                else
                {
                    v.X += dx * k; v.Y += dy * k; v.W += dw * k; v.H += dh * k;
                }
                Apply(v);
            }
        }

        /// <summary>配色：0 朱砂红 / 1 按目标类别（默认）/ 2 青玉 / 3 琥珀。</summary>
        private Brush ColorFor(string category) => _palette switch
        {
            0 => PaletteRed,
            2 => PaletteJade,
            3 => PaletteAmber,
            _ => CategoryColor(category)
        };

        private static Brush CategoryColor(string category) => category switch
        {
            "enemies" => CatEnemy,
            "bosses" => CatBoss,
            "npcs" => CatNpc,
            "chests" => CatChest,
            "pickups" => CatPickup,
            "interactables" => CatInteract,
            _ => CatDefault
        };
    }

    internal static class GameWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);

        public static (int Left, int Top, int Width, int Height)? ClientRect(int pid)
        {
            try
            {
                var p = Process.GetProcessById(pid);
                IntPtr h = p.MainWindowHandle;
                if (h == IntPtr.Zero) return null;
                if (!GetClientRect(h, out var r)) return null;
                var pt = new POINT { X = 0, Y = 0 };
                if (!ClientToScreen(h, ref pt)) return null;
                int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                if (w <= 0 || ht <= 0) return null;
                return (pt.X, pt.Y, w, ht);
            }
            catch { return null; }
        }
    }
}
