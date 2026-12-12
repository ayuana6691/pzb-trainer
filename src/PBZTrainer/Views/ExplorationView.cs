using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public sealed partial class ExplorationView : Grid, ISearchablePage
    {
        private enum Mode { Marks, Places, Saved }
        private sealed record Marker(string Id, string Name, string Category, string Area, string World,
            Point? Point, bool? Collected, string Blocked, ExplorationBookmark Bookmark = null)
        {
            public string State => Bookmark != null ? Bookmark.Favorite ? "★" : "◇"
                : Category == "地点" ? Collected == true ? "已解锁" : Collected == false ? "未解锁" : "·"
                : Collected == true ? "已完成" : Collected == false ? "待收集" : "·";
            public string Label => $"{State}   {Name}    ·    {Category}";
        }

        private readonly BridgeClient _bridge;
        private readonly ExplorationBookmarks _store;
        private readonly Action<string> _toast;
        private readonly List<Marker> _rows = new();
        private readonly ListBox _list = new()
        {
            Background = Ui.Brush("Card"), Foreground = Ui.Brush("Text"), BorderThickness = new Thickness(0),
            FontSize = 12.5, DisplayMemberPath = nameof(Marker.Label)
        };
        private readonly TextBox _search = Ui.Input("", 142);
        private readonly TextBlock _info = Ui.Sub("", wrap: true);
        private readonly TextBlock _progress = Ui.Text("", 12, "Jade", true, true);
        private readonly TextBlock _selection = Ui.Text("", 12, "Text", false, true);
        private readonly TextBlock _empty = Ui.EmptyHint("暂无匹配的标记");
        private readonly TextBox _name = Ui.Input("", 136), _group = Ui.Input("", 90);
        private readonly ToggleButton _hide = Ui.Chip("隐藏已完成", false), _favorites = Ui.Chip("只看收藏", false);
        private readonly Button _areaButton, _categoryButton, _travel, _favorite, _delete, _edit;
        private readonly Button _remaining, _minimap, _nearest;
        private readonly ToggleButton[] _tabs;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };
        private readonly MapSurface _map = new();
        private string _area, _category, _mapName, _world;
        private Point? _player;
        private Mode _mode = Mode.Places;
        private int _revision;
        private bool _busy, _loading;
        private Marker Selected => _list.SelectedItem as Marker;
        TextBox ISearchablePage.SearchBox => _search;

        public ExplorationView(BridgeClient bridge, string stateDir, Action<string> toast, OverlayService overlay)
        {
            _bridge = bridge;
            _store = new ExplorationBookmarks(stateDir);
            _toast = toast;
            Margin = new Thickness(22, 4, 22, 6);
            _name.MaxLength = 48;
            _group.MaxLength = 24;
            _tabs = new[] { Ui.Chip("本区收集", false), Ui.Chip("全域地点", true), Ui.Chip("我的传送点", false) };
            foreach (var tab in _tabs) tab.Click += (_, _) => Switch((Mode)Array.IndexOf(_tabs, tab));
            _areaButton = Ui.Button("全部区域", () => FilterMenu(true));
            _categoryButton = Ui.Button("全部类别", () => FilterMenu(false));
            _areaButton.MaxWidth = _categoryButton.MaxWidth = 145;
            _hide.Click += (_, _) => Filter();
            _favorites.Click += (_, _) => Filter();
            _search.TextChanged += (_, _) => Filter();

            _travel = Ui.Button("前往所选", async () => await TravelAsync(), "AccentBtn");
            _favorite = Ui.Button("收藏", () => Edit(addStar: true));
            _edit = Ui.Button("更新名称 / 分类", () => Edit());
            _delete = Ui.Button("删除", () => Edit(delete: true));

            var head = Flow(Ui.Text("探索助手", 17, "Text", true), _tabs[0], _tabs[1], _tabs[2],
                Ui.SearchHost(_search, "名称 / 分类 / 代号"), Ui.Button("刷新", async () => await RefreshAsync()));
            _remaining = Ui.Button("区域进度", async () => await ReadRemainingAsync());
            _nearest = Ui.Button("选中最近", FindNearest);
            _minimap = Ui.Button("开启小地图", async () =>
            {
                if (!_bridge.IsConnected || !_bridge.Ready) { _toast("请先进入存档"); return; }
                _minimap.IsEnabled = false;
                try
                {
                    if (!overlay.MinimapEnabled && !await overlay.SetMinimapAsync(true, false))
                        _toast(overlay.MinimapStatus);
                    if (IsLoaded && _mode == Mode.Marks) await RefreshAsync();
                }
                catch (Exception ex) { _toast(Injector.Sanitize(ex.Message)); }
                finally { _minimap.IsEnabled = true; }
            });
            var filters = Flow(_areaButton, _categoryButton, _hide, _favorites,
                _nearest, Ui.Button("重置视野", _map.Reset), _remaining, _minimap);
            var header = Ui.Col(3, head, filters, _progress, _info);

            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            _list.Resources[SystemColors.HighlightBrushKey] = Ui.Brush("Accent");
            _list.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = Ui.Brush("Accent");
            _list.SelectionChanged += (_, _) => UpdateSelection();
            _map.Select = Select;
            var body = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.45, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            var legend = Flow(Ui.Text("◆ 角色", 11, "ControlFocus"), Ui.Text("● 待收集", 11, "Warn"),
                Ui.Text("● 已完成", 11, "SubText"), Ui.Text("● 地点 / 未知", 11, "Jade"));
            var chart = new DockPanel();
            DockPanel.SetDock(legend, Dock.Top);
            chart.Children.Add(legend);
            var hint = Ui.Sub("滚轮缩放 · 拖动平移 · 点击选点", 11);
            DockPanel.SetDock(hint, Dock.Bottom);
            chart.Children.Add(hint);
            chart.Children.Add(_map);
            var left = Ui.Panel(chart, new Thickness(10, 8, 10, 8));
            left.Margin = new Thickness(0, 0, 8, 0);
            body.Children.Add(left);
            var list = new Grid();
            list.Children.Add(_list);
            list.Children.Add(_empty);
            var right = Ui.Panel(list, new Thickness(5));
            SetColumn(right, 1);
            body.Children.Add(right);

            var actions = Flow(_travel, _favorite, _edit, _delete);
            var create = Flow(Ui.Sub("名称"), _name, Ui.Sub("分类"), _group,
                Ui.Button("保存当前位置", async () => await SaveCurrentAsync(_name.Text), "AccentBtn"));
            var footer = Ui.Col(3, _selection, actions, create);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SetRow(body, 1);
            SetRow(footer, 2);
            Children.Add(header);
            Children.Add(body);
            Children.Add(footer);

            _timer.Tick += async (_, _) =>
            {
                if (IsVisible && _mode == Mode.Marks && !_loading && !_busy && _bridge.Ready)
                    await RefreshAsync(true);
            };
            Loaded += (_, _) => { _timer.Start(); _ = RefreshAsync(); };
            Unloaded += (_, _) => { _timer.Stop(); ++_revision; _loading = false; };
            Filter();
        }

        private static WrapPanel Flow(params FrameworkElement[] children)
        {
            var row = new WrapPanel();
            foreach (var child in children)
            {
                child.Margin = new Thickness(0, 0, 7, 4);
                row.Children.Add(child);
            }
            return row;
        }

        private void Switch(Mode mode)
        {
            _rows.Clear();
            _mode = mode;
            for (int i = 0; i < _tabs.Length; i++) _tabs[i].IsChecked = (int)mode == i;
            _area = _category = null;
            _search.Clear();
            _map.Reset();
            _ = RefreshAsync();
        }

        private static Point? XY(JsonNode node)
        {
            if (node is not JsonArray p || p.Count < 2) return null;
            double x = p[0].Num(double.NaN), y = p[1].Num(double.NaN);
            return double.IsFinite(x) && double.IsFinite(y) ? new Point(x, y) : null;
        }

        private static string First(params string[] fields) => fields.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";

        private static Marker Parse(JsonObject item, string area, bool local)
        {
            string id = item.Str("id") ?? "";
            string name = First(item.Str("title"), item.Str("name"), id, "未命名");
            string world = item.Str("world") ?? "";
            string type = First(item.Str("category"), "其他") switch
            {
                "bells" => "铃铛", "flowers" => "记忆之花", "challenges" => "挑战", "stone" => "黑石",
                "amber" => "琥珀", "weapons" => "武器", "accessories" => "饰品", "resources" => "资源", "books" => "书籍", var c => c
            };
            var state = item["collected"] ?? item["completed"] ?? (local ? null : item["owned"]);
            bool? collected = state?.Str() switch { "true" or "1" => true, "false" or "0" => false, _ => null };
            string region = First(item.Str("region"), item.Str("area"), area, local ? null : item.Str("category"), world, "区域未知");
            if (!local && type == region) type = "地点";
            string blocked = !item.Flag("available", true) ? First(item.Str("reason"), "该地点不可用")
                : string.IsNullOrWhiteSpace(id) ? "没有可用的地点标识" : "";
            return new(id, name, type, region, world, XY(item[local ? "uv" : "position"]), collected, blocked);
        }

        public Task RefreshConnectionAsync() => IsLoaded && !_busy ? RefreshAsync() : Task.CompletedTask;

        private async Task RefreshAsync(bool automatic = false)
        {
            int revision = ++_revision;
            _loading = true;
            if (!automatic)
            {
                _info.Text = "正在读取…";
                _rows.Clear();
                _player = null;
                Filter();
            }
            try
            {
                var rows = new List<Marker>();
                string world = _bridge.World, title = "", note = "";
                var player = _bridge.Ready && _bridge.Position.Length >= 2
                    ? new Point(_bridge.Position[0], _bridge.Position[1]) : (Point?)null;
                if (_mode == Mode.Saved)
                {
                    foreach (var b in _store.Read())
                        rows.Add(new(b.Id, b.Name, b.Category, b.World, b.World, new Point(b.Position[0], b.Position[1]), null, "", b));
                    note = "选择传送点后，可在下方修改名称和分类。";
                }
                else
                {
                    if (!_bridge.IsConnected || !_bridge.Ready) throw new InvalidOperationException("请先连接游戏并进入存档，再点「刷新」。");
                    bool local = _mode == Mode.Marks;
                    var reply = local ? await _bridge.MinimapFrameAsync() : await _bridge.CatalogAsync("locations");
                    if (revision != _revision) return;
                    if (!reply.Flag("ok") || reply[local ? "marks" : "items"] is not JsonArray items)
                    {
                        string reason = First(reply.Str("message"), "当前没有可用的地图数据。");
                        throw new InvalidOperationException(reason + (local ? " 请在「小地图」开启后刷新，或切换到「全域地点」。" : ""));
                    }
                    if (local)
                    {
                        _minimap.Visibility = Visibility.Collapsed;
                        player = XY(reply["player"]);
                        title = First(reply.Str("title"), _bridge.Scene, world, "当前区域");
                        if (reply["layer"] != null) title += $" · 第 {reply["layer"].Str()} 层";
                        note = title + "  ·  仅统计小地图返回的标记，每 4 秒刷新。";
                    }
                    else note = "按区域筛选可查看各地坐标，缺少坐标的地点仅列在右侧。";
                    foreach (var item in items.OfType<JsonObject>()) rows.Add(Parse(item, title, local));
                }
                bool changedArea = title != _mapName || _world != world;
                _mapName = title;
                _world = world;
                _player = player;
                _rows.Clear();
                _rows.AddRange(rows);
                if (changedArea) _map.Reset();
                if (!_rows.Any(p => p.Area == _area)) _area = null;
                if (!_rows.Any(p => p.Category == _category)) _category = null;
                _info.Text = note;
                Filter();
            }
            catch (Exception ex)
            {
                if (revision != _revision) return;
                _rows.Clear();
                _player = null;
                _info.Text = _mode == Mode.Saved ? "传送点读取失败，原记录已保留。" : ex.Message;
                if (_mode == Mode.Marks) _minimap.Visibility = Visibility.Visible;
                Filter();
            }
            finally { if (revision == _revision) _loading = false; }
        }

        private static string Counts(List<Marker> rows)
        {
            int done = rows.Count(m => m.Collected == true), pending = rows.Count(m => m.Collected == false);
            int unknown = rows.Count - done - pending;
            if (done + pending > 0 && rows.All(m => m.Category == "地点"))
                return $"已解锁 {done} / {done + pending}（{(double)done / (done + pending):P0}）  ·  未解锁 {pending}" + (unknown > 0 ? $"  ·  未知 {unknown}" : "");
            if (done + pending == 0) return $"共 {rows.Count} 项，暂无完成状态";
            return $"已完成 {done} / {done + pending}（{(double)done / (done + pending):P0}）  ·  待收集 {pending}"
                + (unknown > 0 ? $"  ·  未知 {unknown}" : "");
        }

        // completion.plan 返回目录规模，地点是否已解锁以 locations 的 owned 为准。
        private async Task ReadRemainingAsync()
        {
            if (!_bridge.IsConnected || !_bridge.Ready) { _toast("请先进入存档"); return; }
            _remaining.IsEnabled = false;
            _remaining.Content = "读取中…";
            try
            {
                var reply = await _bridge.CatalogAsync("locations");
                if (!IsLoaded) return;
                if (!reply.Flag("ok") || reply["items"] is not JsonArray items)
                    throw new InvalidOperationException(First(reply.Str("message"), "未返回地点状态"));
                var rows = items.OfType<JsonObject>().Select(o => Parse(o, "", false)).ToList();
                var sections = rows.GroupBy(m => m.Area).Select(g => g.Key + "    " + Counts(g.ToList()));
                MessageBox.Show(Window.GetWindow(this), string.Join("\n", sections) +
                    "\n\n筛选区域并隐藏已完成项，可查看尚未解锁的地点。", "地点解锁进度", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { _toast("读取进度失败 · " + ex.Message); }
            finally { _remaining.Content = "区域进度"; _remaining.IsEnabled = true; }
        }

        private void FilterMenu(bool area)
        {
            var trigger = area ? _areaButton : _categoryButton;
            var menu = Ui.DropMenu();
            menu.PlacementTarget = trigger;
            menu.Placement = PlacementMode.Bottom;
            void Add(string value)
            {
                var option = new MenuItem
                {
                    Header = value ?? (area ? "全部区域" : "全部类别"),
                    IsChecked = value == (area ? _area : _category)
                };
                option.Click += (_, _) =>
                {
                    if (area) _area = value; else _category = value;
                    _map.Reset();
                    Filter();
                };
                menu.Items.Add(option);
            }
            Add(null);
            foreach (var value in _rows.Select(m => area ? m.Area : m.Category).Distinct().OrderBy(x => x)) Add(value);
            menu.IsOpen = true;
        }

        private void Filter()
        {
            bool saved = _mode == Mode.Saved;
            if (_mode != Mode.Marks) _minimap.Visibility = Visibility.Collapsed;
            _remaining.Visibility = _mode == Mode.Places ? Visibility.Visible : Visibility.Collapsed;
            _nearest.Visibility = _mode == Mode.Places ? Visibility.Collapsed : Visibility.Visible;
            _areaButton.Content = (_area ?? "全部区域") + "  ▾";
            _categoryButton.Visibility = _mode == Mode.Places ? Visibility.Collapsed : Visibility.Visible;
            _categoryButton.Content = (_category ?? "全部类别") + "  ▾";
            _favorites.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
            _hide.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
            foreach (var btn in new[] { _favorite, _edit, _delete }) btn.Visibility = _favorites.Visibility;

            string term = _search.Text.Trim();
            var scoped = _rows.Where(m => (_area == null || m.Area == _area)
                && (_category == null || m.Category == _category)
                && $"{m.Name} {m.Category} {m.Id} {m.Area}".Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            var visible = scoped.Where(m => saved ? _favorites.IsChecked != true || m.Bookmark.Favorite
                : _hide.IsChecked != true || m.Collected != true).OrderByDescending(m => m.Bookmark?.Favorite == true).ToList();
            _progress.Text = $"显示 {visible.Count} 项  ·  " + (saved ? $"收藏 {scoped.Count(m => m.Bookmark.Favorite)} 项" : Counts(scoped));
            _empty.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var old = Selected;
            if (_list.ItemsSource is List<Marker> previous && previous.SequenceEqual(visible))
            {
                UpdateSelection();
                return;
            }
            _list.ItemsSource = visible;
            if (old != null) _list.SelectedItem = visible.FirstOrDefault(m => m.Id == old.Id && m.Area == old.Area && m.Name == old.Name);
            UpdateSelection();
        }

        private void Select(Marker marker)
        {
            _list.SelectedItem = marker;
            _list.ScrollIntoView(marker);
        }

        private void UpdateSelection()
        {
            var m = Selected;
            _travel.IsEnabled = !_busy && m != null && m.Blocked.Length == 0;
            _edit.IsEnabled = _delete.IsEnabled = _favorite.IsEnabled = m?.Bookmark != null;
            _favorite.Content = m?.Bookmark?.Favorite == true ? "取消收藏" : "收藏";
            if (m?.Bookmark != null)
            {
                _name.Text = m.Name;
                _group.Text = m.Category;
            }
            _selection.Text = m == null ? "从地图或列表选择目标" : $"{m.Name}  ·  {m.Area}  ·  {m.Category}"
                + (m.Point == null ? "  ·  暂无坐标" : "") + (m.Blocked.Length == 0 ? "" : "  ·  " + m.Blocked);
            var rows = _list.Items.Cast<Marker>();
            // 不将不同世界的坐标投影到同一张图。未知世界的目录按区域单独查看。
            string world = m?.World ?? (_area != null ? rows.FirstOrDefault()?.World : null)
                ?? (rows.Any(r => r.World == _world) ? _world : rows.FirstOrDefault()?.World);
            string area = m?.Area ?? _area ?? rows.FirstOrDefault()?.Area;
            bool local = _mode == Mode.Marks;
            var dots = rows.Where(r => r.Point != null && (local ||
                r.World == world && (world?.Length > 0 || r.Area == area))).ToList();
            bool showPlayer = local || !string.IsNullOrEmpty(_world) && world == _world;
            _map.Update(dots, showPlayer ? _player : null, m);
        }

        private void FindNearest()
        {
            if (_player == null) { _toast("暂无角色坐标，请进入存档后刷新"); return; }
            var nearest = _list.Items.Cast<Marker>().Where(m => m.Point != null &&
                    (_mode == Mode.Marks ? m.Collected == false : m.World.Length > 0 && m.World == _world && m.Collected != true))
                .OrderBy(m => (m.Point.Value - _player.Value).LengthSquared).FirstOrDefault();
            if (nearest == null) { _toast("当前筛选下没有可比较的同区域目标"); return; }
            _map.Reset();
            Select(nearest);
        }

        public async Task SaveCurrentAsync(string name)
        {
            if (_busy) return;
            if (!_bridge.IsConnected || !_bridge.Ready) { _toast("请先连接游戏并进入存档"); return; }
            _busy = true;
            string group = First(_group.Text.Trim(), "常用");
            try
            {
                var r = await _bridge.PositionAsync();
                string world = r.Str("world");
                if (!r.Flag("ok") || string.IsNullOrWhiteSpace(world) || r["position"] is not JsonArray pos || pos.Count < 3)
                {
                    _toast(First(r.Str("message"), "未读取到完整位置，未保存"));
                    return;
                }
                var xyz = pos.Take(3).Select(n => n.Num(double.NaN)).ToArray();
                if (!xyz.All(double.IsFinite)) { _toast("位置无效，未保存"); return; }
                string title = First(name?.Trim(), $"{First(_bridge.Scene, world)} {DateTime.Now:MM-dd HH:mm:ss}");
                var bookmark = new ExplorationBookmark(Guid.NewGuid().ToString("N"), title, group, world, xyz, false);
                _store.Update(bookmark);
                _toast("已保存传送点 · " + title);
                _name.Clear();
                _favorites.IsChecked = false;
                Switch(Mode.Saved);
            }
            catch (Exception) { _toast("保存失败，请确认已进入存档且本地数据可读写"); }
            finally { _busy = false; UpdateSelection(); }
        }

        private void Edit(bool addStar = false, bool delete = false)
        {
            if (_busy || Selected?.Bookmark is not ExplorationBookmark p) return;
            if (delete && !Confirm($"删除自定义传送点「{p.Name}」？")) return;
            try
            {
                if (addStar) p = p with { Favorite = !p.Favorite };
                else if (!delete) p = p with { Name = First(_name.Text.Trim(), p.Name), Category = First(_group.Text.Trim(), p.Category) };
                _store.Update(p, delete);
                _ = RefreshAsync();
                if (!delete && _list.Items.Cast<Marker>().FirstOrDefault(m => m.Id == p.Id) is Marker marker) Select(marker);
                _toast(delete ? "传送点已删除" : "传送点已更新");
            }
            catch (Exception) { _toast("未能更新传送点，请检查本地数据"); }
        }

        private bool Confirm(string prompt) => MessageBox.Show(Window.GetWindow(this), prompt, "探索助手",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

        private async Task TravelAsync()
        {
            var m = Selected;
            if (_busy || m == null || m.Blocked.Length > 0) return;
            if (!_bridge.IsConnected || !_bridge.Ready) { _toast("请先进入存档"); return; }
            _busy = true;
            try
            {
                int pid = _bridge.TargetPid;
                if (!Confirm($"确认前往「{m.Name}」？\n区域：{m.Area}\n请避开战斗和过场动画。")) return;
                if (!_bridge.Ready || pid != _bridge.TargetPid || !IsLoaded) { _toast("游戏状态已改变，请重新选择目标"); return; }
                var result = m.Bookmark is ExplorationBookmark p
                    ? await _bridge.TeleportAsync(p.World, p.Position) : await _bridge.TravelAsync(m.Id);
                _toast(First(result.Str("message"), result.Flag("ok") ? "已传送" : "传送失败"));
                if (result.Flag("ok") && IsLoaded) await RefreshAsync();
            }
            catch (Exception ex) { _toast("传送失败 · " + ex.Message); }
            finally { _busy = false; UpdateSelection(); }
        }
    }
}
