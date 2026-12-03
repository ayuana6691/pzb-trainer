using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PBZTrainer.Models;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public sealed class CatalogRow
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Desc { get; set; }
        public double Owned { get; set; }
        public double MaxValue { get; set; }
        public bool Editable { get; set; }
        public bool CanDelete { get; set; }
        public bool Equipped { get; set; }
        public bool Available { get; set; } = true;
        public string Reason { get; set; } = "";
        public string Snapshot { get; set; } = "";
        public string ClassPath { get; set; } = "";
        public double[] Position { get; set; }
        public JsonObject Raw { get; set; }

        public string OwnedText => Owned > 0 ? Owned.ToString("0.##") : "";
        public string StateColumn { get; set; } = "";
        public string StateText => Available ? (Owned > 0 ? "已持有 " + Owned.ToString("0.##") : "未持有") : (Reason ?? "暂不可用");
    }

    public enum CatalogMode { Grant, Inventory, Spawn, Travel, Revive }

    internal static class CatalogSelection
    {
        public static void BindRows(ListView list, List<CatalogRow> rows, bool refreshed)
        {
            var previous = list.SelectedItem as CatalogRow;
            CatalogRow selection = null;
            if (previous != null && rows.Contains(previous))
                selection = previous;
            else if (refreshed && !string.IsNullOrEmpty(previous?.Id) &&
                     list.Items.OfType<CatalogRow>().Count(row => row.Id == previous.Id) == 1)
            {
                var matches = rows.Where(row => row.Id == previous.Id).Take(2).ToArray();
                if (matches.Length == 1) selection = matches[0];
            }

            list.ItemsSource = rows;
            list.SelectedItem = selection;
        }
    }

    /// <summary>目录类页面：物品 / 背包 / 生成怪物 / 探索地图，共用一套浏览+操作界面。</summary>
    public sealed class CatalogView : Grid, ISearchablePage
    {
        private readonly BridgeClient _bridge;
        private readonly CatalogMode _mode;
        private readonly string _loadType;

        private readonly List<CatalogRow> _all = new();
        private readonly ListView _list = new();
        private readonly TextBox _search = Ui.Input("", 200);
        TextBox ISearchablePage.SearchBox => _search;
        private readonly StackPanel _categoryBar = new() { Orientation = Orientation.Horizontal };
        private readonly TextBlock _spawnHotkeyLabel = Ui.Sub("");
        private readonly WrapPanel _spawnHotkeyPicker = new() { Visibility = Visibility.Collapsed };
        private readonly WrapPanel _hotkeyButtons = new();
        private StateStore _state;
        internal IEnumerable<FeatureVm> FeatureBindings { get; set; } = Array.Empty<FeatureVm>();
        /// <summary>由主窗口注入：用于持久化「一键生成」热键。</summary>
        public StateStore State
        {
            get => _state;
            set
            {
                _state = value;
                RefreshHotkeyLabel();
            }
        }
        /// <summary>热键变更后通知主窗口重新注册全局热键。</summary>
        public Action OnSpawnHotkeyChanged { get; set; }
        /// <summary>捕获自定义热键时暂停/恢复全局热键，避免按键被立刻触发。</summary>
        public Action<bool> OnHotkeyCapture { get; set; }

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
        private ScrollViewer _catScroll;
        private string _categoryValue = "全部";
        private readonly TextBlock _count = Ui.Sub("尚未读取目录");
        private readonly TextBlock _detailTitle = Ui.Text("选择左侧条目", 16, "Text", true);
        private readonly TextBlock _detailMeta = Ui.Sub("");
        private readonly TextBlock _owned = Ui.Text("", 12.5, "Jade");
        private readonly TextBox _desc = new()
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Ui.Brush("SubText"),
            FontSize = 11.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 84
        };
        private readonly TextBox _log = Ui.LogBox(104);
        private readonly TextBlock _empty = Ui.EmptyHint("");
        private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal };
        private readonly TextBox _countBox = Ui.Input("1", 76);
        private readonly TextBox _distBox = Ui.Input("800", 76);
        private readonly ToggleButton _friendly = new() { Content = "友军", Style = Ui.Style("ChipStyle"), FontSize = 11.5, Padding = new Thickness(10, 4, 10, 4) };
        private readonly Button _primary;
        private readonly Button _delete;
        private readonly Button _record;
        private readonly Button _back;
        private readonly Button _assist;
        private readonly TextBlock _warn = Ui.Sub("");
        private readonly TextBlock _status2 = Ui.Sub("");
        private Grid _catRow;
        private bool _assistOn;
        private readonly Button _restoreAll;

        private CatalogRow _selected => _list.SelectedItem as CatalogRow;
        private bool _running;
        private double[] _savedPosition;
        private string _savedWorld;

        public CatalogView(BridgeClient bridge, CatalogMode mode, string title, string subtitle, string loadType)
        {
            _bridge = bridge;
            _mode = mode;
            _loadType = loadType;

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Margin = new Thickness(22, 4, 22, 0);

            // 标题行
            var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleStack = Ui.Col(2, Ui.Text(title, 17, "Text", true), Ui.Sub(subtitle, 11.5, wrap: true));
            titleStack.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(titleStack);

            var right = Ui.Row(8);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(_count);
            var searchHost = Ui.SearchHost(_search, "搜索名称 / 分类 / 代号");
            searchHost.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(searchHost);
            var refresh = Ui.Button("刷新目录", () => _ = LoadAsync(), "AccentBtn", 28, 86, 11.5);
            refresh.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(refresh);
            Grid.SetColumn(right, 1);
            header.Children.Add(right);
            Children.Add(header);

            _primary = Ui.Button(PrimaryLabel, () => _ = PrimaryAsync(), "AccentBtn", 30, 104, 12);
            _delete = Ui.Button("删除", () => _ = DeleteAsync(), "Ghost", 30, 76, 12);
            _record = Ui.Button("记录当前位置", () => _ = RecordAsync(), "Ghost", 30, 116, 12);
            _back = Ui.Button("传回记录点", () => _ = BackAsync(), "Ghost", 30, 108, 12);
            _assist = Ui.Button("开启助战预设", () => _ = AssistAsync(), "AccentBtn", 30, 116, 12);
            _restoreAll = Ui.Button("还原全部修改", () => _ = RestoreAllAsync(), "Ghost", 30, 112, 12);

            // 分类栏：左右箭头 + 滚轮横向滚动（长分类列表不再「划不过去」）
            _catScroll = new ScrollViewer
            {
                Content = _categoryBar,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Center
            };
            _catScroll.PreviewMouseWheel += (_, e) =>
            {
                _catScroll.ScrollToHorizontalOffset(_catScroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            };

            var catPrev = Ui.Button("‹", () => ScrollCats(-260), "Ghost", 26, 26, 14);
            catPrev.ToolTip = "向左滚动分类（也可直接滚鼠标滚轮）";
            var catNext = Ui.Button("›", () => ScrollCats(260), "Ghost", 26, 26, 14);
            catNext.ToolTip = "向右滚动分类（也可直接滚鼠标滚轮）";
            AutomationProperties.SetName(catPrev, "向左滚动分类");
            AutomationProperties.SetName(catNext, "向右滚动分类");
            catPrev.VerticalAlignment = VerticalAlignment.Center;
            catNext.VerticalAlignment = VerticalAlignment.Center;
            catPrev.Padding = new Thickness(0);
            catNext.Padding = new Thickness(0);
            catPrev.Margin = new Thickness(0, 0, 6, 0);
            catNext.Margin = new Thickness(6, 0, 0, 0);

            _catRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            _catRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _catRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _catRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _catRow.Children.Add(catPrev);
            Grid.SetColumn(_catScroll, 1);
            _catRow.Children.Add(_catScroll);
            Grid.SetColumn(catNext, 2);
            _catRow.Children.Add(catNext);
            Grid.SetRow(_catRow, 1);
            _catRow.Visibility = Visibility.Collapsed;   // 读到目录后按需显示
            Children.Add(_catRow);

            // 主体
            var body = new ListDetailGrid(BuildList(), BuildDetail(), preferredDetailWidth: 470);
            ShowDetail(null);
            Grid.SetRow(body, 2);
            Children.Add(body);

            _search.TextChanged += (_, __) => ApplyFilter();

            // 自定义热键捕获遮罩：盖住整页，Esc 或点击取消
            _captureLayer.Child = _captureHint;
            Grid.SetRow(_captureLayer, 0);
            Grid.SetRowSpan(_captureLayer, 3);
            Grid.SetColumnSpan(_captureLayer, 2);
            Panel.SetZIndex(_captureLayer, 99);
            _captureLayer.PreviewKeyDown += OnCaptureKeyDown;
            _captureLayer.MouseLeftButtonDown += (_, __) => EndCapture();
            Unloaded += (_, __) => EndCapture();
            Children.Add(_captureLayer);

            Loaded += (_, __) => { if (_all.Count == 0) _ = LoadAsync(); };
        }

        private string PrimaryLabel => _mode switch
        {
            CatalogMode.Grant => "添加",
            CatalogMode.Inventory => "修改数量",
            CatalogMode.Spawn => "生成",
            CatalogMode.Travel => "前往",
            CatalogMode.Revive => "复活",
            _ => "执行"
        };

        private Border BuildList()
        {
            var panel = Ui.Panel(null, new Thickness(0));
            var gv = new GridView();
            var nameColumn = new GridViewColumn { Header = "名称", DisplayMemberBinding = new Binding("Name"), Width = 210 };
            gv.Columns.Add(nameColumn);
            gv.Columns.Add(new GridViewColumn { Header = "分类", DisplayMemberBinding = new Binding("Category"), Width = 110 });
            string head = _mode switch
            {
                CatalogMode.Inventory => "持有",
                CatalogMode.Spawn => "可生成",
                CatalogMode.Revive => "可复活",
                CatalogMode.Travel => "状态",
                _ => "状态"
            };
            gv.Columns.Add(new GridViewColumn
            {
                Header = head,
                DisplayMemberBinding = new Binding("StateColumn"),
                Width = 120
            });
            Ui.FitNameColumn(_list, nameColumn, 230);
            _list.View = gv;
            _list.Background = Ui.Brush("Card");
            _list.Foreground = Ui.Brush("Text");
            _list.BorderThickness = new Thickness(0);
            _list.FontSize = 12;
            _list.Margin = new Thickness(10, 8, 10, 10);
            _list.Resources[SystemColors.HighlightBrushKey] = Ui.Brush("Accent");
            _list.Resources[SystemColors.HighlightTextBrushKey] = Brushes.White;
            _list.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = Ui.Brush("Accent");
            _list.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brushes.White;
            _list.Resources[SystemColors.WindowBrushKey] = Ui.Brush("Card");
            _list.Resources[SystemColors.ControlBrushKey] = Ui.Brush("Card");
            var hs = new Style(typeof(GridViewColumnHeader));
            hs.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Brush("Chip")));
            hs.Setters.Add(new Setter(Control.ForegroundProperty, Ui.Brush("SubText")));
            hs.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            hs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
            hs.Setters.Add(new Setter(FrameworkElement.HeightProperty, 30.0));
            _list.Resources[typeof(GridViewColumnHeader)] = hs;

            _list.ItemContainerStyle = Ui.Style("GridViewRow");
            _list.SelectionChanged += (_, __) => ShowDetail(_selected);
            var listHost = new Grid();
            listHost.Children.Add(_list);
            listHost.Children.Add(_empty);
            panel.Child = listHost;
            return panel;
        }

        private Border BuildDetail()
        {
            var stack = new StackPanel();
            stack.Children.Add(Ui.Row(8, _detailTitle));
            stack.Children.Add(_detailMeta);
            stack.Children.Add(new Border { Height = 1, Background = Ui.Brush("Divider"), Margin = new Thickness(0, 8, 0, 8) });
            stack.Children.Add(_desc);

            // 通用：参数行用 WrapPanel，窗口再窄也会换行而不是被裁掉
            var paramRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            switch (_mode)
            {
                case CatalogMode.Grant:
                    AddParam(paramRow, "数量", _countBox);
                    break;
                case CatalogMode.Inventory:
                    AddParam(paramRow, "目标数量", _countBox);
                    break;
                case CatalogMode.Spawn:
                case CatalogMode.Revive:
                    _countBox.Text = "1";
                    AddParam(paramRow, "数量", _countBox);
                    AddParam(paramRow, "距离", _distBox);
                    _friendly.Margin = new Thickness(0, 0, 10, 6);
                    _friendly.VerticalAlignment = VerticalAlignment.Center;
                    paramRow.Children.Add(_friendly);
                    break;
            }
            if (paramRow.Children.Count > 0) stack.Children.Add(paramRow);

            // 主操作：独占一行、拉满宽度，永远可见
            _primary.HorizontalAlignment = HorizontalAlignment.Stretch;
            _primary.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(_primary);

            // 次要操作：自动换行
            var extra = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (_mode == CatalogMode.Inventory)
            {
                extra.Children.Add(_delete);
            }
            else if (_mode == CatalogMode.Spawn || _mode == CatalogMode.Revive)
            {
                extra.Children.Add(_assist);
                extra.Children.Add(_restoreAll);
                extra.Children.Add(_record);
                extra.Children.Add(_back);
            }
            else if (_mode == CatalogMode.Travel)
            {
                extra.Children.Add(_record);
                extra.Children.Add(_back);
            }
            if (extra.Children.Count > 0)
            {
                foreach (UIElement child in extra.Children)
                    if (child is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 8, 6);
                stack.Children.Add(extra);
            }

            // 生成热键：标题 / 当前值 / 按钮 三段式，纵向排列，任何长度都不会挤掉按钮
            if (_mode == CatalogMode.Spawn || _mode == CatalogMode.Revive)
            {
                var hkTitle = Ui.Text("生成热键", 12, "SubText");
                hkTitle.Margin = new Thickness(0, 6, 0, 4);
                stack.Children.Add(hkTitle);

                _spawnHotkeyLabel.TextWrapping = TextWrapping.Wrap;
                _spawnHotkeyLabel.TextTrimming = TextTrimming.None;
                _spawnHotkeyLabel.Margin = new Thickness(0, 0, 0, 6);
                _spawnHotkeyLabel.ToolTip = "当前怪物绑定的热键（每个怪物各自独立）";
                stack.Children.Add(_spawnHotkeyLabel);

                _hotkeyButtons.Children.Add(Ui.Button("选择热键", ToggleHotkeyPicker, "Ghost", 28, 92, 11.5));
                var clearHk = Ui.Button("清除本怪物的热键", ClearSpawnHotkey, "Ghost", 28, 132, 11.5);
                clearHk.Margin = new Thickness(8, 0, 0, 0);
                _hotkeyButtons.Children.Add(clearHk);
                stack.Children.Add(_hotkeyButtons);

                _spawnHotkeyPicker.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(_spawnHotkeyPicker);
                BuildHotkeyPicker();
                RefreshHotkeyLabel();
            }

            if (_mode == CatalogMode.Spawn || _mode == CatalogMode.Revive)
            {
                _warn.Margin = new Thickness(0, 8, 0, 0);
                _warn.TextWrapping = TextWrapping.Wrap;
                stack.Children.Add(_warn);
                _status2.Margin = new Thickness(0, 4, 0, 0);
                _status2.TextWrapping = TextWrapping.Wrap;
                stack.Children.Add(_status2);
            }
            stack.Children.Add(_owned);
            stack.Children.Add(new Border { Height = 1, Background = Ui.Brush("Divider"), Margin = new Thickness(0, 10, 0, 8) });
            stack.Children.Add(Ui.Sub("操作记录"));
            stack.Children.Add(_log);

            var panel = Ui.Panel(new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            return panel;
        }

        /// <summary>「标签 + 输入框」成对放进 WrapPanel，宽度不够时整对换行。</summary>
        private static void AddParam(WrapPanel row, string label, FrameworkElement box)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 6), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Ui.Sub(label));
            box.Margin = new Thickness(6, 0, 0, 0);
            sp.Children.Add(box);
            row.Children.Add(sp);
        }

        // ---------- 数据 ----------

        public async Task LoadAsync()
        {
            if (!_bridge.IsConnected)
            {
                Ui.SetCount(_count, "请先连接游戏", true);
                _empty.Text = "请先连接游戏，再点「刷新目录」";
                _empty.Visibility = Visibility.Visible;
                return;
            }
            Ui.SetCount(_count, "正在读取目录…");
            try
            {
                var r = await _bridge.CatalogAsync(_loadType);
                if (!r.Flag("ok", false))
                {
                    Ui.SetCount(_count, r.Str("message") ?? "目录读取失败", true);
                    return;
                }
                var items = r["items"] as JsonArray;
                bool firstLoad = _all.Count == 0;
                _all.Clear();
                if (items != null)
                {
                    foreach (var node in items.OfType<JsonObject>())
                    {
                        var row = new CatalogRow
                        {
                            Id = node["id"].Str() ?? "",
                            Name = node["name"].Str() ?? "",
                            Category = node["category"].Str() ?? "",
                            Desc = node["description"].Str() ?? "",
                            Owned = node["owned"].Num(),
                            MaxValue = node["maxValue"].Num(0),
                            Editable = node["editable"].Flag(true),
                            CanDelete = node["canDelete"].Flag(true),
                            Equipped = node["equipped"].Flag(false),
                            Available = node["available"].Flag(true),
                            Reason = node["reason"].Str() ?? "",
                            Snapshot = node["snapshot"].Str() ?? "",
                            ClassPath = node["classPath"].Str() ?? "",
                            Raw = node
                        };
                        if (node["position"] is JsonArray pos && pos.Count >= 3)
                            row.Position = pos.Select(p => p.Num()).ToArray();
                        row.StateColumn = _mode switch
                        {
                            CatalogMode.Inventory => row.OwnedText,
                            CatalogMode.Travel => row.Available ? "可前往" : (string.IsNullOrEmpty(row.Reason) ? "不可用" : row.Reason),
                            CatalogMode.Spawn => row.Available ? "可生成" : (string.IsNullOrEmpty(row.Reason) ? "不可用" : row.Reason),
                            CatalogMode.Revive => row.Available ? "可复活" : (string.IsNullOrEmpty(row.Reason) ? "不可用" : row.Reason),
                            _ => row.Owned > 0 ? "已持有 " + row.Owned.ToString("0.##") : "未持有"
                        };
                        _all.Add(row);
                    }
                }

                if (_mode == CatalogMode.Spawn || _mode == CatalogMode.Revive) _ = SyncAssistStateAsync();
                RebuildCategories();   // 生成/复活页需要「全部 · 普通敌人 · 首领」这类筛选
                ApplyFilter(refreshed: true);
                if (firstLoad && _list.Items.Count > 0)
                    _list.SelectedIndex = 0;
                Ui.Log(_log, $"已读取目录：{_all.Count} 项");
            }
            catch (Exception ex)
            {
                Ui.SetCount(_count, "目录读取失败", true);
                Ui.Log(_log, "读取失败：" + ex.Message);
            }
        }

        private static readonly string[] HotkeyChoices = { "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+4", "Ctrl+5" };

        private void BuildHotkeyPicker()
        {
            _spawnHotkeyPicker.Children.Clear();
            foreach (var combo in HotkeyChoices)
            {
                var b = Ui.Button(combo, () => BindSpawnHotkey(combo), "Ghost", 24, 62, 11);
                b.Margin = new Thickness(0, 0, 6, 6);
                _spawnHotkeyPicker.Children.Add(b);
            }
            var custom = Ui.Button("自定义…", StartCapture, "AccentBtn", 24, 74, 11);
            custom.Margin = new Thickness(0, 0, 6, 6);
            _spawnHotkeyPicker.Children.Add(custom);
            var none = Ui.Button("不绑定", ClearSpawnHotkey, "Ghost", 24, 62, 11);
            none.Margin = new Thickness(0, 0, 6, 6);
            _spawnHotkeyPicker.Children.Add(none);
        }

        private void ToggleHotkeyPicker()
        {
            _spawnHotkeyPicker.Visibility = _spawnHotkeyPicker.Visibility == Visibility.Visible
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void StartCapture()
        {
            if (_state == null) { Ui.Log(_log, "热键不可用：请先连接游戏"); return; }
            if (_selected == null) { Ui.Log(_log, "请先在左侧列表里选中一个怪物，再绑定热键"); return; }

            _capturing = true;
            _spawnHotkeyPicker.Visibility = Visibility.Collapsed;
            _captureHint.Text = "请按下要绑定的组合键…\n（Esc 或点击空白处取消）";
            _captureLayer.Visibility = Visibility.Visible;
            OnHotkeyCapture?.Invoke(true);

            Focusable = true;
            Keyboard.Focus(this);
            _captureLayer.Focus();
        }

        private void EndCapture()
        {
            if (!_capturing) return;
            _capturing = false;
            _captureLayer.Visibility = Visibility.Collapsed;
            OnHotkeyCapture?.Invoke(false);
        }

        private void OnCaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturing) return;
            e.Handled = true;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { EndCapture(); return; }

            // 只按修饰键时不结束，继续等主键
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
            BindSpawnHotkey(combo);
        }

        private void BindSpawnHotkey(string combo)
        {
            if (_state == null) { Ui.Log(_log, "热键不可用：请先连接游戏"); return; }
            if (_selected == null) { Ui.Log(_log, "请先在左侧列表里选中一个怪物，再绑定热键"); return; }

            string owner = _state.FindHotkeyOwner(combo, FeatureBindings, exceptSpawnId: _selected.Id);
            if (owner != null)
            {
                Warn($"「{combo}」已被「{owner}」占用，请换一个组合键。");
                Ui.Log(_log, $"绑定失败：{combo} 已被「{owner}」占用");
                return;
            }

            int count = int.TryParse(_countBox.Text, out var c) ? Math.Clamp(c, 1, 10) : 1;
            int distance = int.TryParse(_distBox.Text, out var d) ? d : 800;

            _state.SpawnBindings[_selected.Id] = new SpawnBinding
            {
                Hotkey = combo,
                Name = _selected.Name,
                Count = count,
                Distance = distance,
                Friendly = _friendly.IsChecked == true
            };

            _spawnHotkeyPicker.Visibility = Visibility.Collapsed;
            RefreshHotkeyLabel();
            OnSpawnHotkeyChanged?.Invoke();
            Ui.Log(_log, $"已为「{_selected.Name}」绑定 {combo}（{count} 只，距离 {distance}）；" +
                         $"当前共 {CountBindings()} 个怪物热键");
        }

        private void ClearSpawnHotkey()
        {
            if (_state == null) return;
            if (_selected == null) { Ui.Log(_log, "请先选中要清除热键的怪物"); return; }

            if (_state.SpawnBindings.Remove(_selected.Id))
                Ui.Log(_log, $"已清除「{_selected.Name}」的热键；当前共 {CountBindings()} 个怪物热键");
            else
                Ui.Log(_log, "该怪物还没有绑定热键");

            _spawnHotkeyPicker.Visibility = Visibility.Collapsed;
            RefreshHotkeyLabel();
            OnSpawnHotkeyChanged?.Invoke();
        }

        private int CountBindings()
        {
            if (_state == null) return 0;
            int n = 0;
            foreach (var kv in _state.SpawnBindings)
                if (!string.IsNullOrEmpty(kv.Value.Hotkey)) n++;
            return n;
        }

        private void Warn(string text)
        {
            var owner = Window.GetWindow(this);
            if (owner != null)
                MessageBox.Show(owner, text, "热键冲突", MessageBoxButton.OK, MessageBoxImage.Warning);
            else
                MessageBox.Show(text, "热键冲突", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void RefreshHotkeyLabel()
        {
            if (_state == null)
            {
                _spawnHotkeyLabel.Text = "（连接后可用）";
                return;
            }

            int total = CountBindings();
            if (_selected == null)
            {
                _spawnHotkeyLabel.Text = total > 0
                    ? $"已为 {total} 个怪物绑定热键 · 选中可继续绑"
                    : "选中怪物后可为它单独绑热键";
                return;
            }

            if (_state.SpawnBindings.TryGetValue(_selected.Id, out var b) && !string.IsNullOrEmpty(b.Hotkey))
            {
                _spawnHotkeyLabel.Text = $"{b.Hotkey} → {_selected.Name} ×{b.Count}" +
                    (b.Friendly ? "（友军）" : "") +
                    (total > 1 ? $"　（共 {total} 个）" : "");
                return;
            }

            _spawnHotkeyLabel.Text = total > 0
                ? $"本怪物未绑定　（已有 {total} 个怪物热键）"
                : "本怪物未绑定";
        }


        private void ScrollCats(double delta)
        {
            if (_catScroll == null) return;
            _catScroll.ScrollToHorizontalOffset(_catScroll.HorizontalOffset + delta);
        }

        private void RebuildCategories()
        {
            _categoryBar.Children.Clear();
            var cats = new List<string> { "全部" };
            cats.AddRange(_all.Select(x => x.Category).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x => x));
            if (!cats.Contains(_categoryValue)) _categoryValue = "全部";
            foreach (var c in cats)
            {
                var btn = Ui.Chip(c, c == _categoryValue, on =>
                {
                    _categoryValue = c;
                    foreach (var child in _categoryBar.Children.OfType<ToggleButton>())
                        child.IsChecked = (string)child.Content == _categoryValue;
                    ApplyFilter();
                }, 11.5);
                btn.VerticalAlignment = VerticalAlignment.Center;
                if (c != _categoryValue) btn.IsChecked = false;
                _categoryBar.Children.Add(btn);
            }
            // 只有「全部」时没有可滚的分类，箭头行整行收起来
            _catRow.Visibility = cats.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyFilter(bool refreshed = false)
        {
            string q = (_search.Text ?? "").Trim();
            string cat = _categoryValue ?? "全部";
            var terms = q.Split(new[] { ' ', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);

            var rows = new List<CatalogRow>();
            if (terms.Length == 0)
            {
                foreach (var r in _all)
                    if (cat == "全部" || r.Category == cat) rows.Add(r);
            }
            else
            {
                var scored = new List<(CatalogRow Row, int Score)>();
                foreach (var r in _all)
                {
                    if (cat != "全部" && r.Category != cat) continue;
                    int worst = 0;
                    bool ok = true;
                    foreach (var t in terms)
                    {
                        int sc = MatchScore(r, t);
                        if (sc < 0) { ok = false; break; }
                        worst = Math.Max(worst, sc);
                    }
                    if (ok) scored.Add((r, worst));
                }
                foreach (var x in scored.OrderBy(x => x.Score).ThenBy(x => x.Row.Name)) rows.Add(x.Row);
            }

            CatalogSelection.BindRows(_list, rows, refreshed);
            Ui.SetCount(_count, rows.Count == _all.Count ? $"{rows.Count} 项" : $"{rows.Count} / {_all.Count} 项");
            _empty.Text = _all.Count == 0 ? "目录还是空的：连接游戏并进入存档后点「刷新目录」" : "没有匹配的条目，试试其他关键词";
            _empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>匹配打分：0 完全相等、1 前缀、2 名称包含、3 代号包含、4 说明包含、5 松散子序列，-1 不匹配。</summary>
        private static int MatchScore(CatalogRow r, string term)
        {
            string name = r.Name ?? "";
            string id = r.Id ?? "";
            if (name.Equals(term, StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.StartsWith(term, StringComparison.OrdinalIgnoreCase)) return 1;
            if (name.Contains(term, StringComparison.OrdinalIgnoreCase)) return 2;
            if (id.Contains(term, StringComparison.OrdinalIgnoreCase)) return 3;
            if ((r.Desc ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)) return 4;
            if ((r.Category ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)) return 4;
            if (IsSubsequence(name, term)) return 5;
            if (IsSubsequence(id, term)) return 5;
            return -1;
        }

        /// <summary>子序列匹配：查询字符按顺序出现即可（例如「反腕」命中「反击护腕」）。</summary>
        private static bool IsSubsequence(string text, string term)
        {
            if (string.IsNullOrEmpty(text) || term.Length < 2) return false;
            int i = 0;
            foreach (char c in text)
            {
                if (i < term.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(term[i])) i++;
                if (i == term.Length) return true;
            }
            return false;
        }

        private void ShowDetail(CatalogRow row)
        {
            UpdateRowActions();
            RefreshHotkeyLabel();
            if (row == null)
            {
                _detailTitle.Text = "选择左侧条目";
                _detailMeta.Text = _desc.Text = _owned.Text = _warn.Text = "";
                _desc.Visibility = Visibility.Collapsed;
                if (_mode == CatalogMode.Inventory) _countBox.Clear();
                _spawnHotkeyPicker.Visibility = Visibility.Collapsed;
                EndCapture();
                return;
            }
            _detailTitle.Text = row.Name;
            _detailMeta.Text = $"{row.Category}  ·  {row.Id}";
            _desc.Text = string.IsNullOrWhiteSpace(row.Desc) ? "" : row.Desc;
            // 没有说明时把这块固定高度的空白收起来
            _desc.Visibility = string.IsNullOrWhiteSpace(_desc.Text) ? Visibility.Collapsed : Visibility.Visible;
            if (_mode == CatalogMode.Inventory)
            {
                _owned.Text = $"当前持有 {row.Owned:0.##}" + (row.MaxValue > 0 ? $" / 上限 {row.MaxValue:0}" : "") + (row.Equipped ? "  · 已装备" : "");
                _countBox.Text = ((int)row.Owned).ToString();
            }
            else if (_mode == CatalogMode.Travel)
            {
                _owned.Text = row.Available ? "可前往" : (string.IsNullOrEmpty(row.Reason) ? "暂不可前往" : row.Reason);
            }
            else
            {
                _owned.Text = row.Available ? "" : (string.IsNullOrEmpty(row.Reason) ? "暂不可操作" : row.Reason);
                if (_mode == CatalogMode.Spawn || _mode == CatalogMode.Revive)
                {
                    _warn.Text = row.Category == "首领"
                        ? "⚠ 剧情首领带阶段机制：血量见底后可能不再下降（需要过场/阶段推进）。建议改生成「普通敌人」，或先点「开启助战预设」再打；打完记得用「传回记录点」脱战。"
                        : "";
                }
            }
        }

        private void UpdateRowActions()
        {
            var row = _selected;
            _primary.IsEnabled = !_running && row != null && (_mode == CatalogMode.Inventory ? row.Editable : row.Available);
            _delete.IsEnabled = !_running && row?.CanDelete == true;
            _hotkeyButtons.IsEnabled = row != null;
        }

        // ---------- 操作 ----------

        private async Task PrimaryAsync()
        {
            if (!_primary.IsEnabled || _selected == null) return;
            if (!_bridge.IsConnected) { Ui.Log(_log, "请先连接游戏"); return; }
            var row = _selected;
            _running = true;
            UpdateRowActions();
            try
            {
                switch (_mode)
                {
                    case CatalogMode.Grant:
                    {
                        int count = ParseInt(_countBox.Text, 1, 9999, 1);
                        Ui.Log(_log, $"添加 {row.Name} × {count}");
                        var r = await _bridge.GrantAsync(new[] { row.Id }, count);
                        LogResults(r, row);
                        break;
                    }
                    case CatalogMode.Inventory:
                    {
                        int value = ParseInt(_countBox.Text, 0, 999999, (int)row.Owned);
                        Ui.Log(_log, $"设置 {row.Name} 数量 {row.Owned:0.##} → {value}");
                        var r = await _bridge.InventoryChangeAsync(row.Id, row.Snapshot, false, value);
                        Ui.Log(_log, r.Flag("ok") ? $"已修改，回读 {r["value"].Num():0.##}" : ("失败：" + (r.Str("message") ?? "")));
                        break;
                    }
                    case CatalogMode.Spawn:
                    case CatalogMode.Revive:
                    {
                        int count = ParseInt(_countBox.Text, 1, 10, 1);
                        int dist = ParseInt(_distBox.Text, 0, 200000, 800);
                        bool friendly = _friendly.IsChecked == true;
                        Ui.Log(_log, $"{(_mode == CatalogMode.Spawn ? "生成" : "复活")} {row.Name} × {count}，距离 {dist}{(friendly ? "，友军" : "")}");
                        var r = _mode == CatalogMode.Spawn
                            ? await _bridge.SpawnAsync(row.Id, count, dist, friendly)
                            : await _bridge.ReviveAsync(row.Id, count, dist, friendly);
                        Ui.Log(_log, r.Str("message") ?? (r.Flag("ok") ? "已提交" : "失败"));
                        string batch = r["batch"].Str();
                        if (!string.IsNullOrEmpty(batch)) await PollBatchAsync(batch, _mode == CatalogMode.Spawn);
                        break;
                    }
                    case CatalogMode.Travel:
                    {
                        Ui.Log(_log, "前往：" + row.Name);
                        var r = await _bridge.TravelAsync(row.Id);
                        Ui.Log(_log, r.Flag("ok") ? ("已传送 · " + (r.Str("message") ?? "")) : ("失败：" + (r.Str("message") ?? "")));
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Ui.Log(_log, "操作异常：" + ex.Message);
            }
            finally
            {
                if (_mode != CatalogMode.Spawn && _mode != CatalogMode.Revive && _mode != CatalogMode.Travel)
                    await LoadAsync();
                _running = false;
                UpdateRowActions();
            }
        }

        private async Task PollBatchAsync(string batch, bool isSpawn)
        {
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(600);
                JsonObject s;
                try
                {
                    s = isSpawn ? await _bridge.SpawnStatusAsync(batch) : await _bridge.ReviveStatusAsync(batch);
                }
                catch (Exception ex) { Ui.Log(_log, "查询状态失败：" + ex.Message); return; }

                string msg = s.Str("message") ?? "";
                if (!string.IsNullOrEmpty(msg)) Ui.Log(_log, msg);
                if (!s.Flag("pending")) return;
            }
            Ui.Log(_log, "生成仍在处理中，请先核对场景，勿重复提交");
        }

        private static readonly (string Id, string Name, double Value)[] AssistPreset =
        {
            ("damage", "伤害倍率", 5),
            ("fast_break", "快速破防", 100000),
            ("never_break", "玩家不被破防", 1),
            ("auto_deflect", "自动完美格挡", 1),
            ("auto_qte", "自动 QTE", 1)
        };

        /// <summary>打 BOSS 用的一组功能；再点一次会全部关掉（秒杀开着时生成的怪会一击即死）。</summary>
        /// <summary>还原本次会话的可逆修改：关掉开关但数值没回去时用它。</summary>
        private async Task RestoreAllAsync()
        {
            if (!_bridge.IsConnected) { Ui.Log(_log, "请先连接游戏"); return; }

            var owner = Window.GetWindow(this);
            var ask = owner != null
                ? MessageBox.Show(owner,
                    "这会还原本次连接期间做过的所有可逆修改（攻击系数、速度、外观等）。\n\n" +
                    "已开启的功能开关也会一并关闭，需要再打开。\n\n确定继续？",
                    "还原全部修改", MessageBoxButton.OKCancel, MessageBoxImage.Question)
                : MessageBoxResult.Cancel;
            if (ask != MessageBoxResult.OK) return;

            try
            {
                Ui.Log(_log, "正在还原本次会话的可逆修改…");
                var r = await _bridge.RestoreAsync();
                Ui.Log(_log, (r != null && r.Flag("ok") ? "✔ " : "✘ ") + (r?.Str("message") ?? "已提交"));
                _assistOn = false;
                _assist.Content = "开启助战预设";
                RefreshAssistHint();
                _ = LoadAsync();
            }
            catch (Exception ex)
            {
                Ui.Log(_log, "还原异常：" + ex.Message);
            }
        }

        private async Task AssistAsync()
        {
            if (!_bridge.IsConnected) { Ui.Log(_log, "请先连接游戏"); return; }
            bool enable = !_assistOn;

            _assist.IsEnabled = false;
            try
            {
                Ui.Log(_log, enable ? "开启助战预设…" : "关闭助战预设…");
                foreach (var (id, name, value) in AssistPreset)
                {
                    try
                    {
                        var r = await _bridge.FeatureAsync(id, enable, enable ? value : 0);
                        Ui.Log(_log, (r != null && r.Flag("ok") ? "✔ " : "✘ ") + name + (enable ? " 开" : " 关") +
                                      (string.IsNullOrEmpty(r?.Str("message")) ? "" : "　" + r.Str("message")));
                    }
                    catch (Exception ex)
                    {
                        Ui.Log(_log, "✘ " + name + "：" + ex.Message);
                    }
                }

                _assistOn = enable;
                _assist.Content = enable ? "关闭助战预设" : "开启助战预设";
                RefreshAssistHint();
                Ui.Log(_log, enable
                    ? "助战已开启（不含「秒杀」）：伤害倍率与破防已生效。若之后关掉但伤害仍异常，点旁边「还原全部修改」。"
                    : "助战已关闭：伤害与破防恢复原样。若伤害仍偏高，点「还原全部修改」。");
            }
            finally
            {
                _assist.IsEnabled = true;
            }
        }

        /// <summary>读一次能力列表，判断秒杀 / 伤害倍率是否开着，用来提示与按钮文案。</summary>
        private async Task SyncAssistStateAsync()
        {
            try
            {
                var caps = await _bridge.CapabilitiesAsync();
                var feats = caps?["features"] as JsonArray;
                if (feats == null) return;
                bool oneHit = false, dmg = false;
                foreach (var f in feats.OfType<JsonObject>())
                {
                    string id = f.Str("id") ?? "";
                    if (!f.Flag("enabled")) continue;
                    if (id == "one_hit") oneHit = true;
                    if (id == "damage") dmg = true;
                }
                _assistOn = oneHit || dmg;
                _assist.Content = _assistOn ? "关闭助战预设" : "开启助战预设";
                RefreshAssistHint();
            }
            catch { }
        }

        private void RefreshAssistHint()
        {
            if (_mode != CatalogMode.Spawn && _mode != CatalogMode.Revive) return;
            if (_assistOn)
            {
                _status2.Text = "⚠ 当前「秒杀 / 伤害倍率」是开着的，生成的敌人会一击即死；点「关闭助战预设」可还原。";
                _status2.Foreground = Ui.Brush("Warn");
            }
            else
            {
                _status2.Text = "";
            }
        }

        private async Task DeleteAsync()
        {
            if (!_delete.IsEnabled || _selected == null) return;
            var row = _selected;
            var owner = Window.GetWindow(this);
            string prompt = $"确认删除「{row.Name}」的整个持有记录？\n该操作不能通过关闭修改器撤销。";
            var answer = owner != null
                ? MessageBox.Show(owner, prompt, "删除物品", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
                : MessageBox.Show(prompt, "删除物品", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.OK || _selected != row) { Ui.Log(_log, "已取消删除"); return; }
            _running = true;
            UpdateRowActions();
            try
            {
                var r = await _bridge.InventoryChangeAsync(row.Id, row.Snapshot, true, 0);
                Ui.Log(_log, r.Flag("ok") ? "已删除" : ("删除失败：" + (r.Str("message") ?? "")));
            }
            catch (Exception ex) { Ui.Log(_log, "删除异常：" + ex.Message); }
            finally
            {
                await LoadAsync();
                _running = false;
                UpdateRowActions();
            }
        }

        private async Task RecordAsync()
        {
            try
            {
                var r = await _bridge.PositionAsync();
                if (!r.Flag("ok")) { Ui.Log(_log, "读取位置失败：" + (r.Str("message") ?? "")); return; }
                _savedWorld = r["world"].Str();
                if (r["position"] is JsonArray p && p.Count >= 3) _savedPosition = p.Select(x => x.Num()).ToArray();
                Ui.Log(_log, $"已记录位置 {string.Join(",", _savedPosition?.Select(v => v.ToString("0")) ?? Array.Empty<string>())}");
            }
            catch (Exception ex) { Ui.Log(_log, "记录失败：" + ex.Message); }
        }

        private async Task BackAsync()
        {
            if (_savedPosition == null || string.IsNullOrEmpty(_savedWorld)) { Ui.Log(_log, "请先记录当前位置"); return; }
            try
            {
                var r = await _bridge.TeleportAsync(_savedWorld, _savedPosition);
                Ui.Log(_log, r.Flag("ok") ? "已传回记录位置" : ("传送失败：" + (r.Str("message") ?? "")));
            }
            catch (Exception ex) { Ui.Log(_log, "传送异常：" + ex.Message); }
        }

        private void LogResults(JsonObject r, CatalogRow row)
        {
            if (r == null) { Ui.Log(_log, "未收到结果"); return; }
            if (!r.Flag("ok") && r["results"] == null)
            {
                Ui.Log(_log, "失败：" + (r.Str("message") ?? ""));
                return;
            }
            if (r["results"] is JsonArray arr && arr.Count > 0)
            {
                foreach (var item in arr.OfType<JsonObject>())
                {
                    bool ok = item.Flag("ok");
                    double after = item["after"].Num();
                    Ui.Log(_log, (ok ? "✔ " : "✘ ") + row.Name + " · " + (item.Str("message") ?? (ok ? "已添加" : "未完成")) +
                                  (after > 0 ? $"（现有 {after:0.##}）" : ""));
                }
            }
            else
            {
                Ui.Log(_log, r.Str("message") ?? "已提交");
            }
        }

        private static int ParseInt(string text, int min, int max, int fallback)
        {
            if (!int.TryParse((text ?? "").Trim(), out int v)) v = fallback;
            return Math.Min(max, Math.Max(min, v));
        }
    }
}
