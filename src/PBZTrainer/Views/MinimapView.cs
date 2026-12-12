using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    /// <summary>小地图设置、截图校准和实时预览。</summary>
    public sealed class MinimapView : Grid
    {
        private readonly OverlayService _overlay;
        private readonly TextBlock _status = Ui.Sub("小地图未开启");
        private readonly TextBox _log = Ui.LogBox(80);
        private readonly ToggleButton _enable;
        private readonly ToggleButton _click;
        private readonly MinimapSurface _preview = new() { IsHitTestVisible = false };
        private readonly TextBlock _coverage = Ui.Sub("",wrap:true);
        private readonly Button _import;
        private readonly ToggleButton _art;
        private bool _busy, _importing;
        private bool _syncing;
        private Action _sync;
        private bool _hooked;

        public MinimapView(OverlayService overlay)
        {
            _overlay = overlay;
            Margin = new Thickness(20, 10, 20, 8);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(Ui.Text("小地图", 19, "Text", true));

            _enable = new ToggleButton { Style = Ui.Style("Switch") };
            _enable.Checked += (_, __) => _ = ToggleAsync(true);
            _enable.Unchecked += (_, __) => _ = ToggleAsync(false);
            _click = Ui.Chip("点击标记可传送", _overlay.MapClicks, null, 11.5);
            _click.Click += (_, __) =>
            {
                if (_overlay.MinimapEnabled) _ = ToggleAsync(true, applyingSettings: true);
            };
            var right = Ui.Row(8, Ui.Sub("开启"), _enable, _click);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 1);
            header.Children.Add(right);
            Children.Add(header);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
            var preview = new DockPanel();
            _status.TextWrapping = TextWrapping.Wrap;
            _status.Margin = new Thickness(4,10,4,4);
            DockPanel.SetDock(_status,Dock.Bottom);
            preview.Children.Add(_status);
            preview.Children.Add(new Viewbox { Child=_preview, StretchDirection=StretchDirection.DownOnly });
            var left = Ui.Panel(preview,new Thickness(10));
            left.Margin = new Thickness(0,0,12,0);
            body.Children.Add(left);

            _art = Ui.Chip("手绘底图",overlay.MapArtwork, on =>
            {
                overlay.MapArtwork = on;
                overlay.RedrawMap();
            });
            var collected = Ui.Chip("显示已收集",overlay.MapCollected, on =>
            {
                overlay.MapCollected = on;
                overlay.RedrawMap();
            });
            var zoom = new Slider { Minimum=.65, Maximum=3, Value=overlay.MapZoom, TickFrequency=.05,
                IsSnapToTickEnabled=true, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(8,0,10,0) };
            var percent = Ui.Text(zoom.Value.ToString("P0"),12,"Jade",true);
            percent.Width = 48;
            zoom.ValueChanged += (_,_) =>
            {
                percent.Text = zoom.Value.ToString("P0");
                overlay.MapZoom = zoom.Value;
                overlay.RedrawMap();
            };
            var zoomRow = new DockPanel();
            var reset = Ui.Button("重置",()=>zoom.Value=1);
            DockPanel.SetDock(reset,Dock.Right);
            DockPanel.SetDock(percent,Dock.Right);
            zoomRow.Children.Add(reset);
            zoomRow.Children.Add(percent);
            zoomRow.Children.Add(Ui.Sub("缩放"));
            zoomRow.Children.Add(zoom);

            _import = Ui.Button("导入游戏地图截图",async ()=>await ImportAsync(),"AccentBtn",32);
            var mapControls = Ui.Panel(Ui.Col(10,Ui.Text("地图显示",15,"Text",true),Ui.Row(7,_art,collected),
                zoomRow,_coverage,_import,
                Ui.Sub("进入当前区域并开启小地图。打开游戏地图，移开十字光标，按 Ctrl+F11 截图。导入同一楼层的原图，至少保留三个分散的铃铛。",wrap:true),
                Ui.Sub("可同时导入全景和局部图。无覆盖时自动使用雷达，关闭手绘底图也可切回。截图里的原有图标不会随游戏更新。",wrap:true)));
            var legend = Ui.Panel(Ui.Col(6,
                LegendRow("▲", "#ED6250", "玩家位置与朝向"),
                LegendRow("●", "#DFB87A", "铃铛 · 灰色为已收集"),
                LegendRow("●", "#53E0C1", "收集点"),
                LegendRow("●", "#CD87FA", "挑战"),
                LegendRow("●", "#F4523C", "敌人 · 远处目标显示在边缘"),
                Ui.Sub("默认鼠标穿透。开启点击传送后，仅实时标记可点击。",wrap:true)));
            var side = new ScrollViewer { Content=Ui.Col(10,mapControls,legend,_log),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            Grid.SetColumn(side,1);
            body.Children.Add(side);

            Grid.SetRow(body, 1);
            Children.Add(body);

            // 订阅跟着页面的加载/卸载走：重连时主窗口会丢掉旧页面，不退订会越攒越多
            _sync = () => Dispatcher.BeginInvoke(new Action(Sync));
            Loaded += (_, __) => { if (!_hooked) { _hooked = true; _overlay.Changed += _sync; } Sync(); };
            Unloaded += (_, __) => { if (_hooked) { _hooked = false; _overlay.Changed -= _sync; } };
        }

        private async Task ImportAsync()
        {
            var scene = _overlay.Scene;
            if (_importing || scene == null || !scene.Area.Valid) return;
            var pick = new OpenFileDialog
            {
                Title = "选择" + scene.Area.Label + "的游戏地图截图",
                Filter = "地图截图|*.png;*.jpg;*.jpeg",
                Multiselect = true,
                InitialDirectory = Directory.Exists(GamePhoto.Folder) ? GamePhoto.Folder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            };
            if (pick.ShowDialog(Window.GetWindow(this)) != true) return;
            if (_overlay.Scene?.Area != scene.Area) { Ui.Log(_log,"区域已切换，请重新选择截图。"); return; }
            var bells = scene.Marks.Where(m=>m.Category=="bells").Select(m=>new Point(m.U,m.V)).ToArray();
            _importing = true;
            _import.IsEnabled = false;
            _import.Content = "正在校准…";
            int added = 0;
            try
            {
                foreach (var file in pick.FileNames)
                {
                    try
                    {
                        var fit = await Task.Run(()=>_overlay.Atlas.Import(file,scene.Area,bells));
                        added++;
                        Ui.Log(_log,$"{scene.Area.Label} · 已匹配 {fit.Matches} 个铃铛，误差 {fit.Error:F1} 像素");
                    }
                    catch (Exception ex)
                    {
                        string reason = ex is InvalidOperationException or InvalidDataException ? ex.Message : "无法读取截图或保存底图。";
                        Ui.Log(_log,reason);
                    }
                }
                if (added > 0)
                {
                    _overlay.Atlas.Reset();
                    _art.IsChecked = _overlay.MapArtwork = true;
                }
            }
            finally
            {
                _importing = false;
                _import.Content = added > 0 ? $"已导入 {added} 张 · 继续导入" : "未匹配到地图 · 重试";
                Sync();
            }
        }

        private UIElement LegendRow(string dot, string color, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(new TextBlock
            {
                Text = dot,
                Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(color),
                FontSize = 13,
                Margin = new Thickness(0, 0, 8, 0)
            });
            row.Children.Add(Ui.Sub(text));
            return row;
        }

        private void Sync()
        {
            if (_busy) return;
            _status.Text = _overlay.MinimapStatus;
            var scene = _overlay.Scene;
            _preview.Update(scene, scene == null ? "开启后显示实时预览" : scene.Painted ? "手绘地图" : "雷达");
            _coverage.Text = scene == null ? "开启小地图后可导入当前区域的截图。" :
                $"{scene.Area.Label} · 已载入 {scene.Sheets.Count} 张底图";
            _import.IsEnabled = !_importing && scene?.Area.Valid == true;
            if (_overlay.MinimapEnabled) _click.IsChecked = _overlay.MapClicks;
            if (_overlay.MinimapEnabled != (_enable.IsChecked == true))
                SyncSwitch(_overlay.MinimapEnabled);
        }

        private void SyncSwitch(bool on)
        {
            _syncing = true;
            try { _enable.IsChecked = on; }
            finally { _syncing = false; }
        }

        private async Task ToggleAsync(bool enabled, bool applyingSettings = false)
        {
            if (_busy || _syncing) return;
            _busy = true;
            SwitchFeedback.SetIsLoading(_enable, true);
            _enable.IsEnabled = _click.IsEnabled = false;
            _status.Text = applyingSettings ? "正在应用…" : enabled ? "正在开启…" : "正在关闭…";
            try
            {
                await _overlay.SetMinimapAsync(enabled, _click.IsChecked == true);
                _status.Text = _overlay.MinimapStatus;
                Ui.Log(_log, _overlay.MinimapStatus);
            }
            catch (Exception ex)
            {
                _status.Text = "小地图操作失败：" + ex.Message;
                Ui.Log(_log, _status.Text);
            }
            finally
            {
                SyncSwitch(_overlay.MinimapEnabled);
                SwitchFeedback.SetIsLoading(_enable, false);
                _busy = false;
                Sync();
                _enable.IsEnabled = _click.IsEnabled = true;
            }
        }
    }
}
