using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PBZTrainer.Models;

namespace PBZTrainer.Views;

internal sealed class QuickPanel : Window
{
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status = Ui.Sub("", wrap:true), _message = Ui.Text("", 11.5, "Jade", wrap:true);
    private readonly Func<string> _summary;
    private readonly Func<FeatureVm, Grid> _buildRow;
    private readonly Slider _scale;
    private readonly Border _body;

    public QuickPanel(Func<string> summary, Action toggle, Action<string> preset, Action save, Action point, Action timer, Action shot, Action home, Func<FeatureVm,Grid> buildRow)
    {
        _summary = summary;
        _buildRow = buildRow;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        var work = SystemParameters.WorkArea;
        Left = work.Left + 22;
        Top = work.Top + 34;
        var title = Ui.Text("影之刃零  /  快捷控制", 15, "Text", true);
        var close = Ui.Button("×", toggle, width:28, fontSize:16);
        close.Padding = new Thickness(0);
        var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);
        head.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        var opacity = Slider(.45, 1, .95);
        opacity.ValueChanged += (_, _) => Opacity = opacity.Value;
        Opacity = opacity.Value;
        _scale = Slider(.75, 1.4, 1);
        var scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 270 };
        var inner = Ui.Col(8, head, _status,
            Ui.Row(6, Ui.Button("休闲剧情", () => preset("休闲剧情")), Ui.Button("首领练习", () => preset("首领练习")),
                Ui.Button("自由探索", () => preset("自由探索"))), scroll,
            Ui.Row(6, Ui.Button("存档快照", save), Ui.Button("记位置", point), Ui.Button("计时 / 暂停", timer)),
            Ui.Row(6, Ui.Button("拍照", shot), Ui.Button("打开助手", home)),
            Ui.Row(7, Ui.Sub("透明度"), opacity, Ui.Sub("缩放"), _scale), _message);
        _message.MaxHeight = 42;
        _body = Ui.Panel(inner);
        _body.Width = 344;
        Content = _body;
        _scale.ValueChanged += (_, _) =>
        {
            _body.LayoutTransform = new ScaleTransform(_scale.Value, _scale.Value);
            scroll.MaxHeight = Math.Clamp((work.Height - 60) / _scale.Value - 245, 72, 270);
            KeepOnScreen();
        };
        SizeChanged += (_, _) => KeepOnScreen();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) toggle(); };
    }

    private void KeepOnScreen()
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    private static Slider Slider(double min, double max, double value) =>
        new() { Minimum = min, Maximum = max, Value = value, Width = 81, VerticalAlignment = VerticalAlignment.Center };

    public void SetItems(IEnumerable<FeatureVm> items)
    {
        _rows.Children.Clear();
        foreach (var item in items)
        {
            var row = _buildRow(item);
            row.Margin = new Thickness(0, 4, 8, 4);
            _rows.Children.Add(row);
        }
        if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Sub("在功能库里点亮星标，即可在此调节。", wrap:true));
    }

    public void Refresh() => _status.Text = _summary();
    public void Notify(string message) { if (IsVisible) _message.Text = message; }
}

internal sealed class CompositionGuide : OverlayBase
{
    public void Update(int pid)
    {
        PlaceOverGame(pid);
        if (!double.IsFinite(Root.Width) || !double.IsFinite(Root.Height)) return;
        Root.Children.Clear();
        for (int i = 1; i <= 2; i++)
        {
            double x = Root.Width * i / 3, y = Root.Height * i / 3;
            Line(x, 0, x, Root.Height);
            Line(0, y, Root.Width, y);
        }
    }

    private void Line(double x1, double y1, double x2, double y2) =>
        Root.Children.Add(new System.Windows.Shapes.Line { X1=x1, Y1=y1, X2=x2, Y2=y2, Stroke=Brushes.White, Opacity=.45 });
}
