using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PBZTrainer.Models;
using PBZTrainer.Services;

namespace PBZTrainer.Views;

public partial class MainWindow
{
    private SaveBackupView _backups;
    private ExplorationView _exploration;
    private PracticeView _practice;
    private ExplorationView Exploration => _exploration ??= new(_bridge, _state.Directory, s => ShowToast(s), _overlay);
    private PracticeView Practice => _practice ??= new(_bridge, _state.Directory, s => ShowToast(s),
        () => ApplyPresetAsync("首领练习", BuiltIn("首领练习")));
    private GameEnvironment _environment;
    private readonly DispatcherTimer _backupClock = new() { Interval = TimeSpan.FromMinutes(5) };
    private TextBlock _compat, _detail, _history, _headline, _versionStatus, _modStatus, _bindingInfo;
    private TextBlock _places, _enabledCount, _supportedCount;
    private DateTime _nextProgress;
    private bool _readingProgress;
    private WrapPanel _releaseRow;
    private bool _switchingPreset, _checking, _downloading;
    private JsonObject _undoPreset;
    private string _releaseMessage = "尚未检查更新";
    private List<TrainerRelease> _releases = new();

    private void InitializeAssistant()
    {
        if (!_state.FavoritesInitialized && !_all.Any(x => x.IsFavorite))
        {
            foreach (var vm in _all.Where(f => f.Id is "health" or "shachi" or "move_speed" or "game_speed" or "auto_deflect" or "auto_dodge"))
                vm.IsFavorite = true;
        }
        _state.FavoritesInitialized = true;
        _environment = GameEnvironment.Inspect();
        _photoClock.Tick += (_, _) => UpdatePanels();
        SwitchTheme(_state.Theme);
        _backups = new SaveBackupView(_state.Directory, s => ShowToast(s));
        _backupClock.Tick += async (_, _) => await _backups.AutoBackupAsync();
        _backupClock.Start();
        _ = _backups.AutoBackupAsync();
        if (_state.CheckUpdates) _ = CheckUpdatesAsync();
    }

    private void CloseAssistant()
    {
        _closed = true;
        _backupClock.Stop();
        _photoClock.Stop();
        _quick?.Close();
        _guide?.Close();
    }

    private static WrapPanel Flow(params FrameworkElement[] elements)
    {
        var row = new WrapPanel();
        foreach (var e in elements)
        {
            e.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(e);
        }
        return row;
    }

    private static FrameworkElement AssistantPage(params UIElement[] parts)
    {
        var page = Ui.Scroller(Ui.Col(10, parts));
        page.Margin = new Thickness(18, 4, 18, 0);
        return page;
    }

    private static TextBlock Heading(string title) => Ui.Text(title, 15, "Text", true);

    private readonly List<(JsonObject Data, Button Full, Button Compact)> _presetButtons = new();
    private StackPanel _presetList;
    private WrapPanel _presetStrip;
    private ItemsControl _favorites;
    private TextBlock _dashboardEmpty, _starCount;
    private Button _favoriteButton, _activeButton, _undoButton, _compactUndo;
    private bool _activeOnly;

    private FrameworkElement BuildDashboard()
    {
        var host = new Grid { Margin = new Thickness(20,10,20,10) };
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1,GridUnitType.Star) });
        var hero = new Grid { Height = 104, Margin = new Thickness(0,0,0,16) };
        hero.Children.Add(new InkLandscape { IsHitTestVisible = false });
        _headline = Ui.Text("常用面板",23,"Text",true);
        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6,4,0,0) };
        void Metric(string label, out TextBlock number, Action action)
        {
            number = Ui.Text("—",13,"Text",true);
            var b = Ui.Button("",action,"Btn",30);
            b.Content = Ui.Row(6,Ui.Sub(label,12),number);
            b.Padding = new Thickness(5,0,2,0);
            b.Margin = new Thickness(0,0,6,0);
            status.Children.Add(b);
        }
        Metric("已开启",out _enabledCount,() => SetHomeList(true));
        Metric("可用功能",out _supportedCount,() => SelectTab("updates"));
        Metric("已解锁地点",out _places,() => SelectTab("explore"));
        hero.Children.Add(new StackPanel { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Left,
            Margin=new Thickness(22,0,0,0), Children = { _headline, status } });
        host.Children.Add(hero);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
        Grid.SetRow(body,1);
        host.Children.Add(body);

        var left = new DockPanel();
        _favoriteButton = Ui.Button("我的常用",() => SetHomeList(false),"Btn",32,fontSize:13);
        _activeButton = Ui.Button("已开启",() => SetHomeList(true),"Btn",32,fontSize:13);
        _starCount = Ui.Sub("");
        var more = Ui.Button("管理常用  →",() => SelectTab("cat:全部"),"Btn",32);
        more.Foreground = Ui.Brush("ControlFocus");
        more.ToolTip = "在功能库中点击星标，添加或移除常用功能";
        var toolbar = new DockPanel { Margin = new Thickness(10,9,8,9) };
        DockPanel.SetDock(more,Dock.Right);
        toolbar.Children.Add(more);
        toolbar.Children.Add(Ui.Row(6,_favoriteButton,_activeButton,_starCount));
        DockPanel.SetDock(toolbar,Dock.Top);
        left.Children.Add(toolbar);
        var list = new Grid();
        _favorites = new ItemsControl { ItemTemplate = (DataTemplate)Resources["FeatureRow"] };
        list.Children.Add(new ScrollViewer { Content = _favorites, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _dashboardEmpty = Ui.EmptyHint("");
        list.Children.Add(_dashboardEmpty);
        left.Children.Add(list);
        var controlPanel = Ui.Panel(left,new Thickness(0));
        var leftBox = new DockPanel();
        body.Children.Add(leftBox);

        void Undo()
        {
            if (_undoPreset != null) _ = ApplyPresetAsync("还原", _undoPreset);
        }
        _undoButton = Ui.Button("撤销",Undo,"Ghost",28);
        _compactUndo = Ui.Button("撤销",Undo,"Ghost",30);
        _undoButton.ToolTip = _compactUndo.ToolTip = "撤销本次连接上一次套用的预设";
        var head = new DockPanel { Margin = new Thickness(14,12,12,6) };
        DockPanel.SetDock(_undoButton,Dock.Right);
        head.Children.Add(_undoButton);
        head.Children.Add(Heading("玩法预设"));
        _presetList = new StackPanel();
        _presetStrip = new WrapPanel();
        var name = Ui.Input("", double.NaN,30);
        name.MaxLength = 24;
        var editor = new DockPanel { Margin = new Thickness(0,8,0,0), Visibility = Visibility.Collapsed };
        name.ToolTip = "输入预设名称，回车保存";
        void SavePreset()
        {
            var title = name.Text.Trim();
            if (title.Length == 0 || BuiltInNames.Contains(title)) { ShowToast("请为自定义预设填写其他名称"); return; }
            if (!_bridge.IsConnected || !_bridge.Ready || _switchingPreset || _restoring || _all.Any(x => x.IsBusy))
            { ShowToast("请等角色和各项开关就绪后再保存"); return; }
            var snapshot = CapturePreset(_all);
            if (snapshot.Count == 0) { ShowToast("暂无可保存的开关"); return; }
            if (_state.Presets.ContainsKey(title) && MessageBox.Show(this, $"覆盖预设「{title}」？", "保存预设",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            _state.Presets[title] = snapshot;
            SaveState();
            RenderPresets();
            name.Clear();
            editor.Visibility = Visibility.Collapsed;
            ShowToast(_state.WriteFailed ? "预设仅在本次运行可用，保存失败" : $"已保存「{title}」 · {snapshot.Count} 项");
        }
        void ToggleEditor()
        {
            editor.Visibility = editor.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (editor.Visibility == Visibility.Visible) name.Focus();
        }
        var save = Ui.Button("保存",SavePreset,"AccentBtn",30);
        save.Margin = new Thickness(6,0,0,0);
        DockPanel.SetDock(save,Dock.Right);
        editor.Children.Add(save);
        editor.Children.Add(name);
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { SavePreset(); e.Handled = true; }
            if (e.Key == Key.Escape) { ToggleEditor(); e.Handled = true; }
        };
        var newButton = Ui.Button("＋   保存当前配置",ToggleEditor,"Ghost",32);
        newButton.ToolTip = "保存可用开关和数值，不包含一次性操作";
        var editArea = new StackPanel { Margin = new Thickness(12,8,12,12), Children = {newButton,editor} };
        var shelf = new StackPanel { Children = { head, _presetList, editArea } };
        var presetPanel = Ui.Panel(shelf,new Thickness(0));
        var menu = Ui.DropMenu();
        var shortcuts = new UniformGrid { Columns = 2, Margin = new Thickness(-4,4,-4,-4) };
        void Shortcut(string icon,string label,Action action)
        {
            var b = Ui.Button("",action,"Ghost",42);
            b.Content = Ui.Row(6,Glyph(icon,14),Ui.Text(label,12));
            b.Margin = new Thickness(4);
            b.Padding = new Thickness(2);
            shortcuts.Children.Add(b);
            var shortcut = new MenuItem { Header = label };
            shortcut.Click += (_,_) => action();
            menu.Items.Add(shortcut);
        }
        Shortcut("\uE74E","立即备份",() => _ = _backups.BackupNowAsync());
        Shortcut("\uE707","记录位置",() => _ = Exploration.SaveCurrentAsync(""));
        Shortcut("\uE916","练习计时",() => Practice.ToggleTimer());
        Shortcut("\uE8A7","快捷面板",ToggleQuick);
        var quick = Ui.Panel(Ui.Col(3,Heading("快捷操作"),shortcuts),new Thickness(14,14,14,10));
        quick.Margin = new Thickness(0,14,0,0);
        var side = new StackPanel { Children = {presetPanel,quick} };
        var rail = new ScrollViewer { Content = side, Width = 278, Margin = new Thickness(16,0,0,0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(rail,1);
        body.Children.Add(rail);

        var compact = new StackPanel { Margin = new Thickness(0,0,0,8) };
        var compactHead = new DockPanel();
        var add = Ui.Button("＋ 存预设",ToggleEditor,"Ghost",30);
        DockPanel.SetDock(add,Dock.Right);
        DockPanel.SetDock(_compactUndo,Dock.Right);
        compactHead.Children.Add(add);
        compactHead.Children.Add(_compactUndo);
        var compactActions = Ui.Button("快捷操作 ▾", null, "Btn", 30);
        compactActions.Click += (_,_) => { menu.PlacementTarget = compactActions; menu.IsOpen = true; };
        DockPanel.SetDock(compactActions,Dock.Right);
        compactHead.Children.Add(compactActions);
        compactHead.Children.Add(new ScrollViewer { Content = _presetStrip, MaxHeight = 74, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        compact.Children.Add(compactHead);
        DockPanel.SetDock(compact,Dock.Top);
        leftBox.Children.Add(compact);
        leftBox.Children.Add(controlPanel);
        bool? small = null;
        void Resize()
        {
            bool narrow = body.ActualWidth < 795;
            if (narrow == small) return;
            small = narrow;
            rail.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            compact.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
            hero.Height = narrow ? 80 : 104;
            hero.Margin = new Thickness(0,0,0,narrow ? 10 : 16);
            if (narrow) { editArea.Children.Remove(editor); compact.Children.Add(editor); }
            else { compact.Children.Remove(editor); if (!editArea.Children.Contains(editor)) editArea.Children.Add(editor); }
        }
        body.SizeChanged += (_,_) => Resize();
        RenderPresets();
        SetHomeList(_activeOnly);
        return host;
    }

    private void SetHomeList(bool active)
    {
        _activeOnly = active;
        if (_favorites == null) return;
        _favoriteButton.Style = Ui.Style(active ? "Btn" : "Ghost");
        _activeButton.Style = Ui.Style(active ? "Ghost" : "Btn");
        _favoriteButton.Foreground = Ui.Brush(active ? "SubText" : "Text");
        _activeButton.Foreground = Ui.Brush(active ? "Text" : "SubText");
        RefreshFavorites();
    }

    private async Task ReadDashboardProgressAsync()
    {
        if (_readingProgress || DateTime.UtcNow < _nextProgress || !_bridge.CatalogReady) return;
        int session = _connectionVersion;
        _readingProgress = true;
        _nextProgress = DateTime.UtcNow.AddMinutes(1);
        try
        {
            var reply = await _bridge.CatalogAsync("locations");
            if (session != _connectionVersion || !_bridge.IsConnected) return;
            if (reply.Flag("ok") && reply["items"] is JsonArray items)
            {
                var known = items.OfType<JsonObject>().Where(x => x.Str("owned") is "0" or "1").ToList();
                _places.Text = known.Count == 0 ? "暂无状态" : $"{known.Count(x => x.Flag("owned"))} / {known.Count}";
            }
            else _places.Text = "暂无状态";
        }
        catch { _places.Text = "读取失败"; }
        finally { _readingProgress = false; }
    }

    private void RefreshAssistant()
    {
        if (_environment == null) return;
        string health = GameEnvironment.Compatibility(_bridge, _all);
        var problem = _all.Where(x => !_bridge.FeatureStates.ContainsKey(x.Id) || !x.IsSupported || x.ShowNotApplied).ToArray();
        if (_bridge.IsConnected && _bridge.Ready && _bridge.FeatureStates.Count > 0 &&
            _environment.Pid == _bridge.TargetPid && _environment.Version != "未知")
        {
            string key = $"{_environment.Version} · v{ReleaseService.Current}";
            string value = DateTime.Today.ToString("yyyy-MM-dd") + "  " + health;
            var history = _state.CompatibilityHistory;
            if (history[key]?.ToString() != value)
            {
                history[key] = value;
                while (history.Count > 12) history.Remove(history.First().Key);
                ScheduleSave();
            }
        }
        if (_headline != null)
        {
            bool ready = _bridge.IsConnected && _bridge.Ready;
            _undoButton.IsEnabled = _compactUndo.IsEnabled = ready && _undoPreset != null && !_switchingPreset;
            if (_activeOnly && _tab == "home") RefreshFavorites();
            _enabledCount.Text = ready ? _all.Count(x => x.HasToggle && x.IsEnabled).ToString() : "—";
            _supportedCount.Text = ready ? $"{_all.Count(x => _bridge.FeatureStates.ContainsKey(x.Id) && x.IsSupported)} / {_all.Count}" : "—";
            if (!ready) { _places.Text = "—"; _nextProgress = DateTime.MinValue; }
            else if (_tab == "home") _ = ReadDashboardProgressAsync();
            _supportedCount.ToolTip = health + " · 点击查看兼容性";
        }
        if (_tab == "home") UpdatePresetIndicators();
        if (_compat != null)
        {
            _compat.Text = $"修改器 v{ReleaseService.Current}    /    游戏 {_environment.Version}\n{health}";
            _detail.Text = _bridge.IsConnected && _bridge.Ready && problem.Length > 0
                ? "缺失、不支持或未生效：" + string.Join("、", problem.Select(x => x.Title))
                : "兼容记录依据连接与功能回读生成，实际效果以游戏内表现为准。";
            _history.Text = _state.CompatibilityHistory.Count == 0 ? "暂无已验证的连接记录" :
                string.Join("\n", _state.CompatibilityHistory.Reverse().Select(p => p.Key + "    " + p.Value));
            string key = _environment.MenuKey;
            string owner = _state.FindHotkeyOwner(key, _all);
            _modStatus.Text = _environment.ModReport + (owner == null ? "" : $"\n快捷键冲突：{owner} 也使用 {key}。");
        }
        _quick?.Refresh();
    }

    private IEnumerable<FeatureVm> QuickItems()
    {
        return _all.Where(f => f.HasToggle && f.IsFavorite);
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FeatureVm vm) return;
        vm.IsFavorite = !vm.IsFavorite;
        if (_activeOnly) _quick?.SetItems(QuickItems());
        RefreshFavorites();
        ShowToast(vm.IsFavorite ? "已加入常用开关" : "已从常用开关移除");
    }

    private void RefreshFavorites()
    {
        var favorites = QuickItems().ToList();
        if (!_activeOnly) _quick?.SetItems(favorites);
        if (_favorites == null) return;
        var items = _activeOnly ? _all.Where(f => f.HasToggle && f.IsEnabled && _bridge.IsConnected).ToList() : favorites;
        if (_favorites.ItemsSource is not List<FeatureVm> prior || !items.SequenceEqual(prior))
            _favorites.ItemsSource = items;
        _starCount.Text = items.Count + " 项";
        _dashboardEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _dashboardEmpty.Text = _activeOnly ? "当前没有已开启的功能" : "到功能库点亮星标，即可在这里直接调节。";
    }

    internal Grid QuickRow(FeatureVm vm)
    {
        var grid = new Grid { DataContext = vm };
        grid.SetBinding(ToolTipProperty, new Binding(nameof(vm.Tooltip)));
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var title = Ui.Text(vm.Title + (vm.HasHotkey ? "  ·  " + vm.Hotkey : ""), 13, "Text", true);
        var status = Ui.Sub("");
        status.SetBinding(TextBlock.TextProperty, new Binding(nameof(vm.StateText)));
        grid.Children.Add(Ui.Col(2, title, status));
        if (vm.HasValue)
        {
            grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var input = Ui.Input(vm.ValueDraft,52,28);
            input.Padding = new Thickness(2,0,2,0);
            input.TextAlignment = TextAlignment.Center;
            input.SetBinding(TextBox.TextProperty, new Binding(nameof(vm.ValueDraft)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            input.SetBinding(TextBox.IsReadOnlyProperty, new Binding(nameof(vm.IsBusy)));
            input.GotKeyboardFocus += ValueBox_GotKeyboardFocus;
            input.KeyDown += ValueBox_KeyDown;
            input.LostKeyboardFocus += ValueBox_LostKeyboardFocus;
            Button adjust(string label, bool increase)
            {
                var button = Ui.Button(label, null, "IconBtn", 28, 24, 14);
                button.Padding = new Thickness(0);
                button.Name = increase ? "StepUp" : "StepDown";
                button.SetBinding(IsEnabledProperty,new Binding(nameof(vm.CanApply)));
                button.Click += (s,_) => Step(s,increase);
                return button;
            }
            var controls = Ui.Row(0,adjust("−", false),input,adjust("+", true));
            controls.Margin = new Thickness(0,0,8,0);
            Grid.SetColumn(controls,1);
            grid.Children.Add(controls);
        }
        var toggle = Ui.Switch(false);
        toggle.Name = "FeatureSwitch";
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(vm.ToggleChecked)) { Mode = BindingMode.TwoWay });
        toggle.SetBinding(IsEnabledProperty, new Binding(nameof(vm.CanApply)));
        Grid.SetColumn(toggle, grid.ColumnDefinitions.Count - 1);
        grid.Children.Add(toggle);
        return grid;
    }

    private static readonly string[] BuiltInNames = { "休闲剧情", "首领练习", "自由探索" };

    private static JsonObject BuiltIn(string name) => new()
    {
        ["health"] = Setting(name != "自由探索"),
        ["shachi"] = Setting(name == "休闲剧情"),
        ["enemy_speed"] = Setting(name == "首领练习", name == "首领练习" ? "0.75" : null),
        ["move_speed"] = Setting(name == "自由探索", name == "自由探索" ? "1.35" : null),
        ["fall_damage"] = Setting(name == "自由探索")
    };

    private static JsonObject Setting(bool enabled, string value = null) => new() { ["on"] = enabled, ["value"] = value };

    private JsonObject CapturePreset(IEnumerable<FeatureVm> items)
    {
        var data = new JsonObject();
        foreach (var vm in items.Where(v => v.HasToggle && v.IsSupported && !v.Info.IsCollection && !v.HasValueError))
        {
            if (!_bridge.FeatureStates.TryGetValue(vm.Id, out var state)) continue;
            string value = vm.HasValue && vm.IsEnabled && NumericInput.TryParse(state.Str("value"), out var n)
                ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : vm.ValueText;
            data[vm.Id] = Setting(vm.IsEnabled, value);
        }
        return data;
    }

    private void RenderPresets()
    {
        if (_presetList == null) return;
        _presetButtons.Clear();
        _presetList.Children.Clear();
        _presetStrip.Children.Clear();
        void Add(string name, JsonObject data, string description, string glyph, string color, bool custom = false)
        {
            string hint = string.Join("\n",_all.Where(f => data[f.Id] is JsonObject).Select(f =>
                f.Title + "   " + (data[f.Id].Flag("on") ? (f.HasValue ? data[f.Id].Str("value") : "开启") : "关闭")));
            void Apply() => _ = ApplyPresetAsync(name,data);
            void Delete()
            {
                if (MessageBox.Show(this,$"删除预设「{name}」？","删除预设",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes) return;
                _state.Presets.Remove(name);
                SaveState();
                RenderPresets();
            }
            var compact = Ui.Button(name,Apply,"Ghost",31);
            compact.Margin = new Thickness(0,0,6,4);
            compact.MaxWidth = 145;
            compact.ToolTip = hint;
            _presetStrip.Children.Add(compact);

            var button = Ui.Button("",Apply,"Btn",64);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(9,0,6,0);
            button.ToolTip = hint;
            _presetButtons.Add((data,button,compact));
            var content = new DockPanel();
            var icon = Glyph(glyph,16);
            icon.Foreground = Ui.Brush(color);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var box = new Border { Width=34, Height=34, Background=Ui.Brush("Chip"), CornerRadius=new CornerRadius(9),
                Child=icon, Margin = new Thickness(0,0,11,0) };
            content.Children.Add(box);
            if (!custom)
            {
                var arrow = Glyph("\uE76C",11);
                DockPanel.SetDock(arrow,Dock.Right);
                content.Children.Add(arrow);
            }
            var labels = Ui.Col(3,Ui.Text(name,13.5,"Text",true),Ui.Sub(description,11.5));
            labels.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(labels);
            button.Content = content;
            var row = new DockPanel { Margin = new Thickness(4,0,8,0) };
            if (custom)
            {
                var remove = Ui.Button("×",Delete,"IconBtn",28,28,16);
                remove.Padding = new Thickness(0);
                remove.ToolTip = "删除预设";
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                var menu = Ui.DropMenu();
                var action = new MenuItem { Header = "删除预设" };
                action.Click += (_,_) => Delete();
                menu.Items.Add(action);
                compact.ContextMenu = menu;
            }
            row.Children.Add(button);
            _presetList.Children.Add(row);
        }
        Add("休闲剧情",BuiltIn("休闲剧情"),"无限生命与杀气","\uE82D","Warn");
        Add("首领练习",BuiltIn("首领练习"),"无限生命 · 敌人 0.75 倍速","\uE7C1","ControlFocus");
        Add("自由探索",BuiltIn("自由探索"),"移速 1.35 倍 · 坠落免疫","\uE707","Jade");
        foreach (var pair in _state.Presets)
            if (pair.Value is JsonObject obj) Add(pair.Key,obj,$"自定义 · {obj.Count} 项","\uE8D2","Text",true);
    }

    private void UpdatePresetIndicators()
    {
        // 只有逐项回读确认且仍然匹配时才突出显示，手动调整后立即失效。
        foreach (var (data, full, compact) in _presetButtons)
        {
            bool active = _bridge.IsConnected && _bridge.Ready && data.Count > 0 && data.All(item =>
            {
                var vm = _all.FirstOrDefault(f => f.Id == item.Key);
                if (vm == null || !vm.HasToggle || vm.IsBusy || !vm.IsSupported || !_bridge.FeatureStates.ContainsKey(vm.Id) ||
                    item.Value is not JsonObject entry || entry["on"] is not JsonValue on ||
                    !on.TryGetValue<bool>(out bool expected) || expected != vm.IsEnabled) return false;
                if (!expected) return true;
                if (!vm.IsApplied || vm.IsSuspended || vm.RestoreFailure.Length > 0) return false;
                if (!vm.HasValue) return true;
                var actual = _bridge.FeatureStates[vm.Id].Str("value") ?? vm.ValueText;
                return NumericInput.TryParse(entry.Str("value"),out double desired) &&
                       NumericInput.TryParse(actual,out double current) && Math.Abs(desired-current) < 0.00001;
            });
            full.BorderBrush = compact.BorderBrush = active ? Ui.Brush("ControlFocus") : Brushes.Transparent;
            full.Background = active ? Ui.Brush("Chip") : Brushes.Transparent;
        }
    }

    private async Task ApplyPresetAsync(string name, JsonObject data)
    {
        if (_switchingPreset || _connecting || _restoring || _all.Any(v => v.IsBusy)) { ShowToast("有操作进行中，请稍后再试"); return; }
        if (!_bridge.IsConnected || !_bridge.Ready) { ShowToast("请进入存档并等待游戏就绪"); return; }
        int session = _connectionVersion;
        var targets = _all.Where(v => v.HasToggle && !v.Info.IsCollection && data[v.Id] is JsonObject).ToList();
        _switchingPreset = true;
        int skipped = 0, applied = 0;
        var undo = CapturePreset(targets);
        var attempted = new List<FeatureVm>();
        var errors = new List<string>();
        try
        {
            foreach (var vm in targets)
            {
                if (session != _connectionVersion || !_bridge.IsConnected || !_bridge.Ready) throw new InvalidOperationException("连接已变化");
                var item = data[vm.Id];
                if (!undo.ContainsKey(vm.Id) || item["on"] is not JsonValue on || !on.TryGetValue<bool>(out var target))
                { skipped++; continue; }
                string value = item.Str("value") ?? (target ? null : vm.ValueText);
                if (vm.HasValue && !NumericInput.TryParse(value, out _)) { skipped++; continue; }
                if (!target && !vm.IsEnabled && (!vm.HasValue || vm.ValueText == value))
                {
                    if (vm.DesiredEnabled == true) vm.DesiredEnabled = false;
                    continue;
                }
                vm.SetApplyState(true, target);
                attempted.Add(vm);
                if (attempted.Count == 1) _undoPreset = new JsonObject();
                _undoPreset[vm.Id] = undo[vm.Id].DeepClone();
                var old = vm.ValueText;
                if (vm.HasValue) vm.ValueText = value;
                try
                {
                    if (target || vm.IsEnabled)
                    {
                        var reply = await _bridge.ApplyFeatureAsync(vm, target, restoring:true);
                        if (!reply.Flag("ok")) { vm.ValueText = old; errors.Add(vm.Title); continue; }
                    }
                    vm.DesiredEnabled = target;
                    vm.RestoreFailure = "";
                }
                catch { vm.ValueText = old; throw; }
            }
            if (attempted.Count > 0 && session == _connectionVersion)
            {
                var result = await _bridge.RefreshAsync();
                _bridge.ApplyStates(attempted);
                foreach (var vm in attempted.Where(v => !errors.Contains(v.Title)))
                {
                    if (RestoreConfirmed(vm, result)) applied++;
                    else { errors.Add(vm.Title); vm.RestoreFailure = "预设未确认，请核对游戏内效果"; }
                }
            }
            ShowToast($"{name} · 已确认 {applied} 项，跳过 {skipped} 项" +
                (errors.Count == 0 ? "" : "，未确认：" + string.Join("、", errors)), 4);
        }
        catch (Exception ex) { ShowToast("预设中断，可撤销上次预设 · " + ex.Message, 5); }
        finally
        {
            foreach (var vm in attempted) vm.SetApplyState(false);
            _switchingPreset = false;
            RefreshAssistant();
        }
    }
}
