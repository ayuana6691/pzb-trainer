using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PBZTrainer.Models;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    /// <summary>快捷键设置：唤出/隐藏修改器、以及各热键入口的集中管理。</summary>
    public sealed class HotkeyPickerView : Grid
    {
        private readonly StateStore _state;
        private readonly IEnumerable<FeatureVm> _features;
        private readonly Action _onChanged;
        private readonly Action<bool> _onCapture;

        private readonly StackPanel _bindings = new();
        public Action<FeatureVm> ChangeFeatureKey { get; set; }
        public Func<string> AssistantKeys { get; set; }

        private readonly TextBlock _panelValue = Ui.Text("", 13, "Text", true);
        private readonly TextBlock _spawnValue = Ui.Sub("", 11.5, wrap: true);
        private readonly WrapPanel _picker = new() { Visibility = Visibility.Collapsed };
        private readonly Border _captureLayer = new()
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x0B, 0x0E)),
            CornerRadius = new CornerRadius(8),
            Visibility = Visibility.Collapsed,
            Focusable = true
        };
        private readonly TextBlock _captureHint = new()
        {
            Text = "请按下要绑定的组合键…",
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        private bool _capturing;
        private bool _bindPanelHotkey = true;

        private static readonly string[] Presets =
        {
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
            "Ctrl+F1", "Ctrl+F2", "Ctrl+Shift+F1", "Insert", "Home"
        };

        public HotkeyPickerView(StateStore state, Action onChanged, Action<bool> onCapture,
            IEnumerable<FeatureVm> features = null)
        {
            _state = state;
            _features = features ?? Array.Empty<FeatureVm>();
            _onChanged = onChanged;
            _onCapture = onCapture;

            Margin = new Thickness(20, 10, 20, 10);
            BuildPicker();
            _picker.Margin = new Thickness(0, 8, 0, 0);
            var shortcuts = Ui.Col(12, Ui.Text("快捷键", 19, "Text", true),
                Ui.Panel(Ui.Col(4, BuildRow("显示或隐藏修改器", "在游戏中也可以唤出。", _panelValue, TogglePanelPicker), _picker)),
                Ui.Panel(Ui.Col(10, Ui.Text("功能热键", 14, "Text", true), _bindings)),
                Ui.Panel(BuildRow("一键生成怪物", "在「怪物与招式」选择怪物后绑定。", _spawnValue, null)));
            Children.Add(Ui.Scroller(shortcuts));

            // 捕获遮罩
            _captureLayer.Child = _captureHint;
            Panel.SetZIndex(_captureLayer, 99);
            _captureLayer.PreviewKeyDown += OnCaptureKeyDown;
            _captureLayer.MouseLeftButtonDown += (_, __) => EndCapture();
            Unloaded += (_, __) => EndCapture();
            Children.Add(_captureLayer);

            Refresh();
        }

        private FrameworkElement BuildRow(string title, string hint, TextBlock value, Action onPick)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = Ui.Col(2, Ui.Text(title, 13, "Text", true), Ui.Sub(hint, 11.5, wrap: true));
            left.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(left);

            value.VerticalAlignment = VerticalAlignment.Center;
            value.Margin = new Thickness(8, 0, 12, 0);
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);

            if (onPick != null)
            {
                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                btns.Children.Add(Ui.Button("选择热键", onPick, "Ghost", 28, 88, 11.5));
                var clear = Ui.Button("清除", () => ClearPanelHotkey(), "Ghost", 28, 56, 11.5);
                clear.Margin = new Thickness(6, 0, 0, 0);
                btns.Children.Add(clear);
                Grid.SetColumn(btns, 2);
                grid.Children.Add(btns);
            }
            return grid;
        }

        private void BuildPicker()
        {
            _picker.Children.Clear();
            foreach (var combo in Presets)
            {
                var b = Ui.Button(combo, () => Pick(combo), "Ghost", 26, 76, 11);
                b.Margin = new Thickness(0, 0, 6, 6);
                _picker.Children.Add(b);
            }
            var custom = Ui.Button("自定义…", () => StartCapture(_bindPanelHotkey), "AccentBtn", 26, 80, 11);
            custom.Margin = new Thickness(0, 0, 6, 6);
            _picker.Children.Add(custom);
        }

        public void Refresh()
        {
            if (_state == null) return;
            _bindings.Children.Clear();
            _bindings.Children.Add(Ui.Sub("Ctrl+K  全局搜索       Ctrl+F  页内搜索       Alt+←  返回上一页", wrap:true));
            _bindings.Children.Add(Ui.Text(AssistantKeys?.Invoke() ?? "",13,"Jade",wrap:true));
            var bound = _features.Where(f => f.HasToggle && f.HasHotkey).ToArray();
            if (bound.Length == 0)
                _bindings.Children.Add(Ui.Sub("点击常用面板或功能库里的键盘图标，就能为开关绑定热键。", wrap:true));
            foreach (var vm in bound)
            {
                var row = new DockPanel();
                var button = Ui.Button(vm.Hotkey, () => ChangeFeatureKey?.Invoke(vm), width:150);
                button.ToolTip = "点击重新绑定，按退格键清除";
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                row.Children.Add(Ui.Text(vm.Title,13));
                _bindings.Children.Add(row);
            }
            foreach (FrameworkElement child in _bindings.Children) child.Margin = new Thickness(0,4,0,5);
            _panelValue.Text = string.IsNullOrEmpty(_state.PanelToggleHotkey)
                ? "未绑定"
                : _state.PanelToggleHotkey;
            var parts = new List<string>();
            int n = 0;
            foreach (var kv in _state.SpawnBindings)
            {
                if (string.IsNullOrEmpty(kv.Value?.Hotkey)) continue;
                n++;
                if (parts.Count < 5) parts.Add($"{kv.Value.Hotkey} {kv.Value.Name}");
            }
            _spawnValue.Text = n == 0
                ? "未绑定"
                : $"已绑定 {n} 个：{string.Join("、", parts)}" + (n > 5 ? " 等" : "");
        }

        private void TogglePanelPicker()
        {
            _bindPanelHotkey = true;
            _picker.Visibility = _picker.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void Pick(string combo)
        {
            _picker.Visibility = Visibility.Collapsed;
            if (_bindPanelHotkey) ApplyPanelHotkey(combo);
        }

        private void StartCapture(bool panelHotkey)
        {
            _bindPanelHotkey = panelHotkey;
            _capturing = true;
            _picker.Visibility = Visibility.Collapsed;
            _captureHint.Text = "请按下要绑定的组合键…\n（Esc 或点击空白处取消）";
            _captureLayer.Visibility = Visibility.Visible;
            _onCapture?.Invoke(true);

            Focusable = true;
            Keyboard.Focus(this);
            _captureLayer.Focus();
        }

        private void EndCapture()
        {
            if (!_capturing) return;
            _capturing = false;
            _captureLayer.Visibility = Visibility.Collapsed;
            _onCapture?.Invoke(false);
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturing) return;
            e.Handled = true;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { EndCapture(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return;

            var mods = Keyboard.Modifiers;
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(HotkeyService.KeyName(KeyInterop.VirtualKeyFromKey(key)));

            string combo = string.Join("+", parts);
            EndCapture();
            if (_bindPanelHotkey) ApplyPanelHotkey(combo);
        }

        private void ApplyPanelHotkey(string combo)
        {
            if (_state == null) { return; }

            string owner = _state.FindHotkeyOwner(combo, _features, exceptPanel: true);
            if (owner != null)
            {
                MessageBox.Show(Window.GetWindow(this),
                    $"「{combo}」已被「{owner}」占用，请换一个组合键。",
                    "热键冲突", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _state.PanelToggleHotkey = combo;
            Refresh();
            _onChanged?.Invoke();
        }

        private void ClearPanelHotkey()
        {
            if (_state == null) return;
            _state.PanelToggleHotkey = "";
            Refresh();
            _onChanged?.Invoke();
        }
    }
}
