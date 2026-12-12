using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PBZTrainer.Models;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public partial class MainWindow : Window
    {
        /// <summary>原版“基础功能”页的 16 项功能（按原版卡片顺序）。</summary>
        /// <summary>功能分类：导航直接用分类，不再保留「基础/高级」两个大栏目。</summary>
        private static readonly (string Name, string Hint)[] FeatureCategories =
        {
            ("战斗与生存", "生命、伤害、药品、记忆之花与坠落等生存相关能力"),
            ("杀气与绝技", "杀气循环、绝技与影之武装资源"),
            ("速度与冷却", "移动 / 攻击 / 游戏速度与技能冷却"),
            ("破防与处决", "破防效率、处决阈值与敌方杀气"),
            ("异常与持续伤害", "出血、灼烧、中毒、冰冻、感电、血爆"),
            ("格挡与鬼步", "格挡窗口、招架、闪避与自动 QTE"),
            ("资源与消耗", "药剂与消耗品、养成货币"),
            ("飞行与穿墙", "飞天、无碰撞移动与安全返回"),
            ("六十六天模式", "死亡次数、周目与难度"),
            ("地图与收集", "铃铛、地图解锁与记忆之花补齐")
        };

        private readonly List<FeatureVm> _all = new();
        private readonly ListCollectionView _visible;
        private readonly BridgeClient _bridge = new();
        private readonly OverlayService _overlay;
        private readonly HotkeyService _hotkeys = new();
        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
        private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
        private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };

        private StateStore _state;
        private string _tab = "basic";
        private bool _connecting;
        private bool _polling;
        private bool _restorePending;
        private bool _restoring;
        private int _connectionVersion;
        private bool _suppressSave;
        private FeatureVm _hotkeyTarget;
        private bool _capturingPanelKey;
        private DateTime _lastAutoConnect = DateTime.MinValue;
        private readonly Dictionary<string, FrameworkElement> _views = new();

        public MainWindow()
        {
            InitializeComponent();
            Ui.BindPlaceholder(SearchBox, SearchHint);
            FitToWorkArea();

            _visible = new ListCollectionView(_all);
            _visible.LiveFilteringProperties.Add(nameof(FeatureVm.IsEnabled));
            _visible.LiveFilteringProperties.Add(nameof(FeatureVm.IsFavorite));
            _visible.IsLiveFiltering = true;
            ((INotifyCollectionChanged)_visible).CollectionChanged += (_, __) => UpdateFeatureSummary();
            FeatureCards.ItemsSource = _visible;

            _overlay = new OverlayService(_bridge);

            _bridge.Changed += () => Dispatcher.BeginInvoke(new Action(RefreshStatus));
            _poll.Tick += async (_, __) => await PollAsync();
            _saveTimer.Tick += (_, __) => { _saveTimer.Stop(); SaveState(); };
            _toastTimer.Tick += (_, __) =>
            {
                _toastTimer.Stop();
                Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220)));
            };

            Loaded += OnLoaded;
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;
        }

        /// <summary>
        /// 启动尺寸收敛到工作区：WPF 的 CenterScreen 会先按请求尺寸算居中位置、再把尺寸钳到工作区，
        /// 请求尺寸比工作区大时窗口顶部（含唯一的拖动区）会跑到屏幕外。先在这里把尺寸和最小尺寸压进去。
        /// </summary>
        private void FitToWorkArea()
        {
            Rect wa = SystemParameters.WorkArea;
            MinWidth = Math.Min(MinWidth, Math.Max(480, wa.Width - 24));
            MinHeight = Math.Min(MinHeight, Math.Max(360, wa.Height - 24));
            Width = Math.Min(Width, Math.Max(MinWidth, wa.Width - 24));
            Height = Math.Min(Height, Math.Max(MinHeight, wa.Height - 24));
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            _state = new StateStore(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "影之刃零修改器"));

            var catalog = FeatureCatalog.Load();
            foreach (var info in catalog) _all.Add(new FeatureVm(info));
            _suppressSave = true;
            _state.Load(_all);
            _overlay.MapArtwork = _state.MapArtwork;
            _overlay.MapCollected = _state.MapCollected;
            _overlay.MapZoom = _state.MapZoom;
            _suppressSave = false;

            string startup = NormalizeStartup(App.StartupPage);
            bool validStartup = !string.IsNullOrEmpty(startup) &&
                                NavModel.SelectMany(g => g.Items).Any(i => i.Tag == startup);

            string saved = NormalizeStartup(_state.SelectedPage);
            bool validSaved = !string.IsNullOrEmpty(saved) &&
                              NavModel.SelectMany(g => g.Items).Any(i => i.Tag == saved);
            _tab = validStartup ? startup : (_state.RememberPage && validSaved ? saved : "home");
            InitializeAssistant();

            PanelKeyHint.Text = (string.IsNullOrEmpty(_state.PanelToggleHotkey) ? "未设置" : _state.PanelToggleHotkey) + " 显隐";
            CountBadge.Text = $"{_all.Count} 项";

            foreach (var vm in _all)
            {
                vm.ToggleRequested += target => _ = ApplyAsync(vm, target);
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName is nameof(FeatureVm.DesiredEnabled) or nameof(FeatureVm.ValueText)
                        or nameof(FeatureVm.Hotkey) or nameof(FeatureVm.IsFavorite))
                        ScheduleSave();
                };
            }

            BuildNav();
            SelectTab(_tab);
            RestoreToggle.IsChecked = _state.RestoreSettings;
            RestoreToggle.ToolTip = _state.RestoreSettings
                ? "已开启：下次打开会自动套用上次的开关与数值"
                : "已关闭：每次启动都是全部关闭的干净状态";
            RebuildHotkeys();

            _hotkeys.Filter = ShouldFire;
            _hotkeys.Start();

            _poll.Start();
            if (_state.RecoveryMessage.Length > 0)
            {
                SaveHint.ToolTip = _state.RecoveryMessage;
                ShowToast(_state.RecoveryMessage, 5);
            }
            _ = AutoConnectAsync();
        }

        // ---------- 连接 ----------

        private bool _runtimePrompted;
        private bool _runtimeMissing;

        private bool EnsureRuntimeReady()
        {
            _runtimeMissing = Injector.ResolveBridgePath() == null;
            if (!_runtimeMissing) return true;
            if (!Injector.HasEmbeddedBridge || _runtimePrompted) return false;
            _runtimePrompted = true;

            string detail = Injector.Sanitize(Injector.LastExtractError);
            string body = "内置运行模块加载失败。" + (string.IsNullOrWhiteSpace(detail) ? "" : "\n" + detail) +
                          "\n\n可在「连接诊断」中查看详情。";
            MessageBox.Show(this, body, "运行环境未就绪", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        private async Task AutoConnectAsync()
        {
            if (_connecting || _restoring || _switchingPreset) return;
            _connectionVersion++;
            _restorePending = false;
            _connecting = true;
            try
            {
                SetStatus("正在连接", "#D9A441", "◌");
                ConnectButton.Content = "连接中…";
                ConnectButton.IsEnabled = false;

                if (!EnsureRuntimeReady()) return;

                (_views.GetValueOrDefault("chain") as SkillChainView)?.ResetConnection();
                bool ok = await _bridge.ConnectAsync(true, m => Dispatcher.Invoke(() => SetStatus(m, "#8C8390", "◌")));
                _environment = GameEnvironment.Inspect();
                _undoPreset = null;
                if (ok)
                {
                    var runningCompletion = _views.GetValueOrDefault("completion") as CompletionView;
                    var chain = _views.GetValueOrDefault("chain") as SkillChainView;
                    // 助手页直接绑定当前客户端。保留已编辑的预设和正在计时的练习。
                    foreach (var tag in _views.Keys.Where(k => k is not ("home" or "backups" or "practice" or "updates")).ToArray())
                        _views.Remove(tag);
                    if (runningCompletion?.IsRunning == true) _views["completion"] = runningCompletion;
                    if (chain != null)
                    {
                        _views["chain"] = chain;
                        if (chain.IsLoaded) _ = chain.LoadAsync();
                    }
                    if (PageHost.Visibility == Visibility.Visible && !IsFeatureTab(_tab))
                        PageHost.Content = GetView(_tab);
                    SyncFeatureStates();
                    if (_tab == "home") RefreshFavorites();
                    if (_tab == "explore" && _exploration != null) _ = _exploration.RefreshConnectionAsync();
                    foreach (var vm in _all) vm.RestoreFailure = "";
                    RebuildHotkeys();
                    ShowToast(_bridge.GateOk
                        ? "已连接游戏 · " + (_bridge.Ready ? "角色状态就绪" : "请进入存档")
                        : "已连接，但功能校验未解除：部分功能可能提示需要解锁（可能与游戏版本不匹配）");
                    _restorePending = _state.RestoreSettings;
                    await RestoreWhenReadyAsync();
                }
                else if (_bridge.State == BridgeState.Error)
                {
                    // 连接失败时把原因和排查建议一起放到提示条：状态栏放不下长句
                    string reason = string.IsNullOrWhiteSpace(_bridge.LastMessage) ? "连接游戏失败" : _bridge.LastMessage.Trim();
                    string hint = _bridge.FailureHint;
                    if (!string.IsNullOrEmpty(hint))
                        reason = (reason.EndsWith("。") ? reason : reason + "。") + hint;
                    ShowToast(reason, 6);
                }
            }
            finally
            {
                _connecting = false;
                ConnectButton.IsEnabled = true;
                RefreshStatus();
            }
        }

        private void RefreshStatus()
        {
            ConnectButton.Content = _bridge.IsConnected ? "重新连接" : "连接游戏";

            if (_runtimeMissing && !_bridge.IsConnected)
            {
                bool preview = !Injector.HasEmbeddedBridge;
                SetStatus(preview ? "界面预览" : "运行模块未就绪", "#D9A441", "○");
                RefreshAssistant();
                FooterInfo.Text = "等待运行模块";
                return;
            }

            switch (_bridge.State)
            {
                case BridgeState.Connected:
                    if (_bridge.Ready)
                        SetStatus("游戏已就绪", "#57C7B4", "●");
                    else
                    {
                        string hint = _bridge.LastMessage;
                        if (string.IsNullOrWhiteSpace(hint) || hint == "游戏已就绪") hint = "等待进入可操作场景";
                        if (hint.Length > 26) hint = hint.Substring(0, 26) + "…";
                        SetStatus(hint, "#D9A441", "◌");
                    }
                    break;
                case BridgeState.Connecting:
                    SetStatus("正在连接", "#D9A441", "◌");
                    break;
                case BridgeState.GameMissing:
                    SetStatus("请先启动游戏", "#8C8390", "○");
                    break;
                case BridgeState.Error:
                    SetStatus(_bridge.LastMessage, "#C0392B", "○");
                    break;
                default:
                    SetStatus("未连接", "#6E6673", "○");
                    break;
            }

            string info = "等待游戏连接";
            if (_bridge.IsConnected)
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(_bridge.Player) && _bridge.Player.Any(char.IsLetter)) parts.Add("角色 " + _bridge.Player);
                if (!string.IsNullOrEmpty(_bridge.World))
                {
                    string w = _bridge.World;
                    int i = w.LastIndexOf('/');
                    if (i >= 0) w = w.Substring(i + 1);
                    int dot = w.IndexOf('.');
                    if (dot > 0) w = w.Substring(0, dot);
                    parts.Add("地图 " + w);
                }
                if (_bridge.Position.Length == 3)
                    parts.Add($"坐标 {_bridge.Position[0]:0},{_bridge.Position[1]:0}");
                info = parts.Count > 0 ? string.Join(" · ", parts) : "已连接游戏进程";
            }
            FooterInfo.Text = info;
            RefreshAssistant();

        }

        private void SetStatus(string text, string color, string glyph)
        {
            StatusText.Text = text;
            StatusText.ToolTip = text;
            StatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }

        private async Task PollAsync()
        {
            if (_polling || _connecting || _restoring || _switchingPreset) return;
            if (_bridge.IsConnected)
            {
                int version = _connectionVersion;
                _polling = true;
                try
                {
                    if (await _bridge.RefreshAsync() != null && version == _connectionVersion)
                    {
                        SyncFeatureStates();
                        await RestoreWhenReadyAsync();
                    }
                }
                catch
                {
                    if (version != _connectionVersion) return;
                    _bridge.Disconnect();
                    RefreshStatus();
                }
                finally { _polling = false; }
                return;
            }

            if (_connecting) return;
            if ((DateTime.UtcNow - _lastAutoConnect).TotalSeconds < 6) return;
            _lastAutoConnect = DateTime.UtcNow;

            if (Injector.FindGame() == null) return;
            await AutoConnectAsync();
        }

        // ---------- 过滤与渲染 ----------

        private string CurrentCategory => _tab.StartsWith("cat:") ? _tab.Substring(4) : "";

        private void ApplyFilter()
        {
            if (_visible == null || !IsFeatureTab(_tab)) return;
            string query = SearchBox.Text.Trim();
            bool enabledOnly = OnlyEnabledFilter.IsChecked == true;
            bool favorites = StarFilter.IsChecked == true;
            bool search = query.Length != 0;
            bool all = CurrentCategory == "全部" || search;
            _visible.Filter = item =>
            {
                var vm = (FeatureVm)item;
                if (!all && vm.Page != CurrentCategory) return false;
                if (enabledOnly && (!vm.HasToggle || !vm.IsEnabled)) return false;
                if (favorites && !vm.IsFavorite) return false;
                return !search || vm.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || vm.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || vm.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || vm.Page.Contains(query, StringComparison.OrdinalIgnoreCase);
            };
            Categories.Visibility = search ? Visibility.Collapsed : Visibility.Visible;
            UpdateFeatureSummary();
            CardScroll.ScrollToTop();
        }

        private void UpdateFeatureSummary()
        {
            if (!IsFeatureTab(_tab)) return;
            CountBadge.Text = $"{_visible.Count} / {_all.Count} 项";
            EmptyHint.Visibility = _visible.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Text = "没有符合条件的功能，可切到全部或清除筛选";
        }

        private void RestoreToggle_Click(object sender, RoutedEventArgs e)
        {
            _state.RestoreSettings = RestoreToggle.IsChecked == true;
            if (!_state.RestoreSettings) _restorePending = false;
            else if (_bridge.IsConnected && _bridge.Ready)
            {
                foreach (var vm in _all.Where(vm => vm.HasToggle && !vm.Info.IsCollection && !vm.IsBusy &&
                                                    _bridge.FeatureStates.ContainsKey(vm.Id)))
                    vm.DesiredEnabled = vm.IsEnabled;
            }
            SaveState();
            RestoreToggle.ToolTip = _state.RestoreSettings
                ? "已开启：下次打开会自动套用上次的开关与数值"
                : "已关闭：每次启动都是全部关闭的干净状态";
            ShowToast(_state.RestoreSettings
                ? "已记住上次设置：下次打开自动套用"
                : "已关闭：下次启动为全部关闭的干净状态");
        }

        private void ScheduleSave()
        {
            if (_suppressSave || _state == null) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void SaveState()
        {
            if (_state == null) return;
            _state.SelectedPage = IsFeatureTab(_tab) && CurrentCategory != "全部" ? CurrentCategory : _tab;
            _state.MapArtwork = _overlay.MapArtwork;
            _state.MapCollected = _overlay.MapCollected;
            _state.MapZoom = _overlay.MapZoom;
            _state.Save(_all);
            if (_tab == "home") UpdatePresetIndicators();
            SaveHint.Text = _state.WriteFailed ? "状态暂时无法写入" : "状态已自动保存";
        }

        // ---------- 交互 ----------

        private static bool IsFeatureTab(string tag) => tag != null && tag.StartsWith("cat:");

        private TextBox ActiveSearchBox => FeatureHost.Visibility == Visibility.Visible
            ? SearchBox : (PageHost.Content as ISearchablePage)?.SearchBox;

        private static (string Group, (string Tag, string Label, string Hint)[] Items)[] BuildNavModel()
        {
            var featureItems = FeatureCategories
                .Select(c => ("cat:" + c.Name, c.Name, c.Hint))
                .ToArray();

            return new[]
            {
                ("助手", new[]
                {
                    ("home", "常用面板", "当前状态、常用开关和玩法预设"),
                    ("backups", "存档管理", "自动快照、手动备份与恢复"),
                    ("explore", "探索助手", "地图、收集进度与自定义标记"),
                    ("practice", "首领练习", "练习计时、战报和装备搭配"),
                    ("photo", "摄影与快捷面板", "游戏截图、慢动作与快捷控制"),
                    ("updates", "版本与外观", "检查更新、兼容性、模组和主题")
                }),
                ("功能", featureItems.Prepend(("cat:全部", "全部功能", "浏览所有开关、数值和操作")).ToArray()),
                ("物品", new[]
                {
                    ("add", "添加物品", "从完整物品目录中选取并添加"),
                    ("inv", "背包管理", "改持有数量 / 删除记录")
                }),
                ("世界", new[]
                {
                    ("spawn", "生成怪物", "按原生流程生成敌人"),
                    ("map", "地点传送", "读取地点并传送"),
                    ("minimap", "小地图", "游戏画面上的实时小地图"),
                    ("esp", "透视", "目标方框与标签")
                }),
                ("更多", new[]
                {
                    ("quest", "自定义任务", "全部任务 · 标记完成 / 重置"),
                    ("achievement", "成就", "点亮 / 取消成就"),
                    ("appearance", "外观解锁", "解锁角色外观"),
                    ("model", "角色模型", "替换角色模型 / 还原"),
                    ("skill", "技能释放", "直接释放攻击技能"),
                    ("chain", "技能连段", "编排招式依次释放"),
                    ("bossmove", "BOSS 招式", "播放首领招式"),
                    ("resource", "资源设置", "直接设置资源数量"),
                    ("attribute", "角色属性", "直接改写角色属性数值"),
                    ("hotkeys", "快捷键", "唤出修改器 / 一键生成"),
                    ("diagnostics", "连接诊断", "异常时收集环境与目录信息")
                }),
                ("自动化", new[]
                {
                    ("completion", "一键全收集", "九类收集 / 任务 / 战绩 / 地图")
                })
            };
        }

        private static readonly (string Group, (string Tag, string Label, string Hint)[] Items)[] NavModel = BuildNavModel();

        /// <summary>兼容旧版「基础功能 / 高级功能 / basic / advanced」写法。</summary>
        private static string NormalizeStartup(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();
            if (raw == "基础功能" || raw == "basic" || raw == "高级功能" || raw == "advanced")
                return "cat:" + FeatureCategories[0].Name;
            if (FeatureCategories.Any(c => c.Name == raw)) return "cat:" + raw;
            return raw;
        }

        /// <summary>生成怪物页：注入状态存储，用于绑定「一键生成」热键。</summary>
        private HotkeyPickerView _hotkeyView;

        /// <summary>快捷键设置页：唤出/隐藏修改器 + 生成热键总览。</summary>
        private FrameworkElement MakeHotkeyView()
        {
            if (_hotkeyView == null)
            {
                _hotkeyView = new HotkeyPickerView(_state,
                    () =>
                    {
                        SaveState();
                        RebuildHotkeys();
                    },
                    paused => _hotkeys.Suspended = paused, _all)
                {
                    ChangeFeatureKey = vm => BeginHotkeyCapture(vm, null),
                    AssistantKeys = () => _keySummary
                };
            }
            _hotkeyView.Refresh();
            return _hotkeyView;
        }

        private CatalogView MakeSpawnView()
        {
            var v = new CatalogView(_bridge, CatalogMode.Spawn, "生成怪物",
                "按原生流程在角色附近生成；可设数量、距离、阵营，右侧可绑定一键生成热键（游戏内也生效）。", "enemies");
            v.State = _state;
            v.FeatureBindings = _all;
            v.OnSpawnHotkeyChanged = () =>
            {
                SaveState();
                RebuildHotkeys();
            };
            // 捕获自定义热键时暂停全局钩子，否则按键会被立刻当成「热键」触发
            v.OnHotkeyCapture = paused => _hotkeys.Suspended = paused;
            return v;
        }

        private FrameworkElement GetView(string tag)
        {
            if (_views.TryGetValue(tag, out var cached)) return cached;
            FrameworkElement view = tag switch
            {
                "home" => BuildDashboard(),
                "updates" => BuildUpdates(),
                "backups" => _backups,
                "practice" => Practice,
                "explore" => Exploration,
                "photo" => BuildPhotoPage(),
                "add" => new CatalogView(_bridge, CatalogMode.Grant, "添加物品",
                    "完整物品目录，选中后按数量添加；只补缺，不覆盖已有数量。", "items"),
                "inv" => new CatalogView(_bridge, CatalogMode.Inventory, "背包管理",
                    "修改持有数量或删除整条记录；删除会写入存档，不能撤销。", "inventory"),
                "spawn" => MakeSpawnView(),
                "map" => new CatalogView(_bridge, CatalogMode.Travel, "地点传送",
                    "读取全域地点并直接传送；也可记录当前位置随时返回。", "locations"),
                "quest" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "自定义任务",
                    Subtitle = "读取全部任务，可标记完成或重置；会改变任务与剧情进度。",
                    LoadType = "quests",
                    StateHeader = "任务状态",
                    PrimaryLabel = "标记完成",
                    Primary = (b, r, v) => b.QuestSetAsync(r.Id, true, false),
                    SecondaryLabel = "重置任务",
                    Secondary = (b, r, v) => b.QuestSetAsync(r.Id, false, true),
                    EmptyHint = "任务目录为空：请先进入存档再点刷新"
                }),
                "achievement" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "成就",
                    Subtitle = "点亮或取消成就；只影响成就列表，不改任务进度。",
                    LoadType = "achievements",
                    StateHeader = "成就状态",
                    PrimaryLabel = "点亮",
                    Primary = (b, r, v) => b.AchievementSetAsync(r.Id, true),
                    SecondaryLabel = "取消",
                    Secondary = (b, r, v) => b.AchievementSetAsync(r.Id, false),
                    StateReader = n => n["owned"].Num() > 0 ? "已点亮" : "未点亮"
                }),
                "appearance" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "外观解锁",
                    Subtitle = "解锁角色外观（换装 / 配色等），解锁后到游戏内外观界面切换。",
                    LoadType = "appearances",
                    StateHeader = "状态",
                    PrimaryLabel = "解锁外观",
                    Primary = (b, r, v) => b.AppearanceUnlockAsync(r.Id),
                    StateReader = n => n["owned"].Num() > 0 ? "已解锁" : "未解锁"
                }),
                "model" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "角色模型",
                    Subtitle = "把角色替换成其他模型（首领 / NPC）；用完记得点「还原默认」。",
                    LoadType = "character_models",
                    StateHeader = "类别",
                    PrimaryLabel = "应用模型",
                    Primary = (b, r, v) => b.CharacterModelApplyAsync(r.Id),
                    SecondaryLabel = "还原默认",
                    Secondary = (b, r, v) => b.CharacterModelRestoreAsync(),
                    SecondaryWithoutSelection = true,
                    StateReader = n => ""
                }),
                "skill" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "技能释放",
                    Subtitle = "直接释放一次攻击技能；部分技能依赖装备或架势，可能提示不可用。",
                    LoadType = "player_skills",
                    StateHeader = "可释放",
                    PrimaryLabel = "释放",
                    StateReader = n => n["available"].Flag(true) ? "可释放" : "不可用",
                    Primary = (b, r, v) => b.PlayerSkillCastAsync(r.Id)
                }),
                "bossmove" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "BOSS 招式",
                    Subtitle = "让角色播放首领招式（观赏 / 截图用），会覆盖当前动作。",
                    LoadType = "boss_moves",
                    StateHeader = "类型",
                    RetryWhenEmpty = 3,
                    EmptyHint = "招式目录为空：需要在首领战中锁定首领才会出现，进入战斗后会自动重试",
                    PrimaryLabel = "播放招式",
                    Primary = (b, r, v) => b.BossMoveAsync(r.Id)
                }),
                "resource" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "资源设置",
                    Subtitle = "直接设置养成资源的数量（铸造金属、琥珀、货币等）。",
                    LoadType = "resources",
                    StateHeader = "当前持有",
                    StateReader = n => n["owned"].Num().ToString("0.##"),
                    ShowValue = true,
                    ValueLabel = "数量",
                    ValueDefault = "999",
                    PrimaryLabel = "设置数量",
                    Primary = (b, r, v) => b.ResourceSetAsync(r.Id, v)
                }),
                "attribute" => new ActionListView(_bridge, new ActionSpec
                {
                    Title = "角色属性",
                    Subtitle = "直接改写角色属性数值（223 项）。填的是绝对值，不确定就先记下原值，改错可用存档回滚。",
                    LoadType = "attributes",
                    ShowStateColumn = false,
                    ShowValue = true,
                    ValueLabel = "设为",
                    ValueDefault = "100",
                    PrimaryLabel = "写入数值",
                    Primary = (b, r, v) => b.AttributeSetAsync(r.Id, v),
                    LocalRows = PBZTrainer.Models.AttributeCatalog.Rows
                }),
                "chain" => new SkillChainView(_bridge),
                "hotkeys" => MakeHotkeyView(),
                "diagnostics" => new DiagnosticsView(_bridge),
                "completion" => new CompletionView(_bridge),
                "minimap" => new MinimapView(_overlay),
                "esp" => new EspView(_bridge, _overlay),
                _ => null
            };
            if (view != null) _views[tag] = view;
            return view;
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void OnlyEnabledFilter_Click(object sender, RoutedEventArgs e) => ApplyFilter();

        // 轮询只回填空闲卡片。本次操作自己的回读可以确认正在等待的卡片。
        private void SyncFeatureStates(FeatureVm completed = null)
            => _bridge.ApplyStates(_all.Where(vm => !vm.IsBusy || vm == completed));

        private async Task RestoreWhenReadyAsync()
        {
            if (!_restorePending || !_state.RestoreSettings || !_bridge.IsConnected || !_bridge.Ready) return;
            _restorePending = false;
            _restoring = true;
            int version = _connectionVersion;
            var attempted = new List<FeatureVm>();
            int failures = 0;
            try
            {
                foreach (var vm in _all)
                {
                    if (!_state.RestoreSettings || version != _connectionVersion) break;
                    if (!vm.HasToggle || vm.Info.IsCollection || vm.DesiredEnabled is not bool target || vm.IsBusy) continue;
                    if (!target && !vm.IsEnabled) continue;
                    if (!_bridge.IsConnected)
                    {
                        vm.RestoreFailure = "上次设置未恢复：连接已断开。";
                        failures++;
                        continue;
                    }
                    if (!vm.IsSupported || !_bridge.FeatureStates.ContainsKey(vm.Id) || vm.HasValueError)
                    {
                        vm.RestoreFailure = "上次设置未恢复：当前功能不可用或保存的数值无效。";
                        failures++;
                        continue;
                    }
                    if (target && vm.IsEnabled && vm.IsApplied && !vm.HasValue) continue;

                    attempted.Add(vm);
                    vm.SetApplyState(true, target);
                    try
                    {
                        var reply = await _bridge.ApplyFeatureAsync(vm, target, restoring: true);
                        if (reply == null || !BridgeClient.IsTrue(reply["ok"]))
                            vm.RestoreFailure = "上次设置未恢复：" + (Str(reply?["message"]) ?? "未收到确认");
                    }
                    catch (Exception ex) { vm.RestoreFailure = "上次设置未恢复：" + ex.Message; }
                }

                if (attempted.Count != 0 && version == _connectionVersion)
                {
                    JsonObject snapshot = null;
                    try { if (_bridge.IsConnected) snapshot = await _bridge.RefreshAsync(); }
                    catch (Exception) { /* 下面将没有回读的卡片标为未确认。 */ }
                    if (version != _connectionVersion) return;
                    if (snapshot != null) _bridge.ApplyStates(attempted);
                    foreach (var vm in attempted)
                    {
                        if (vm.RestoreFailure.Length == 0 && !RestoreConfirmed(vm, snapshot))
                            vm.RestoreFailure = "上次设置未恢复：当前会话未确认已生效。";
                        if (vm.RestoreFailure.Length > 0) failures++;
                    }
                }
                if (version == _connectionVersion && (attempted.Count > 0 || failures > 0))
                    ShowToast(failures == 0 ? $"已恢复 {attempted.Count} 项设置" : $"有 {failures} 项设置未恢复，可在功能卡查看原因。", 4);
            }
            finally
            {
                foreach (var vm in attempted) vm.SetApplyState(false);
                _restoring = false;
            }
        }

        private bool RestoreConfirmed(FeatureVm vm, JsonObject snapshot)
        {
            if (snapshot?["features"] is not JsonArray || !_bridge.FeatureStates.TryGetValue(vm.Id, out var state) ||
                vm.IsEnabled != vm.DesiredEnabled) return false;
            if (!vm.IsEnabled) return true;
            if (!vm.IsApplied) return false;
            if (!vm.HasValue || state["value"] == null) return true;
            // 旧版回读可能不含数值。提供数值时允许单精度往返产生的误差。
            double desired = vm.NumericValue;
            return NumericInput.TryParse(state["value"].ToString(), out var actual) &&
                   Math.Abs(actual - desired) <= Math.Abs(desired) * 1.2e-7;
        }

        private async void Action_Click(object sender, RoutedEventArgs e)
        {
            if (((FrameworkElement)sender).DataContext is not FeatureVm vm) return;

            if (vm.IsAction)
            {
                await ApplyAsync(vm);
                return;
            }

            BeginHotkeyCapture(vm, null);
        }

        private void StepUp_Click(object sender, RoutedEventArgs e) => Step(sender, true);
        private void StepDown_Click(object sender, RoutedEventArgs e) => Step(sender, false);

        private void Step(object sender, bool up)
        {
            if (_switchingPreset || _restoring || ((FrameworkElement)sender).DataContext is not FeatureVm vm || !vm.CanApply) return;
            double v = vm.NumericValue;
            double step = vm.Id is "game_speed" or "move_speed" or "attack_speed" or "enemy_speed" ? 0.1 : v < 1 ? 0.1 : v < 10 ? 1 : v < 100 ? 5 : 100;
            v = Math.Max(0, up ? v + step : v - step);
            vm.ValueText = v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            if (vm.IsEnabled && !vm.IsAction) _ = ApplyAsync(vm);
        }

        private void ValueBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var input = (TextBox)sender;
            input.Tag = input.Text;
        }

        private void ValueBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && sender is TextBox box && box.Tag is string old)
            { box.SetCurrentValue(TextBox.TextProperty, old); box.SelectAll(); e.Handled = true; return; }
            if (e.Key != Key.Enter) return;
            CommitValue((TextBox)sender);
            Keyboard.ClearFocus();
            e.Handled = true;
        }

        private void ValueBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var input = (TextBox)sender;
            // 点击同一卡片的开关或微调按钮时，接下来的请求会一并提交输入值。
            if (e.NewFocus is FrameworkElement control && control.DataContext == input.DataContext &&
                control.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed &&
                control.Name is "FeatureSwitch" or "StepDown" or "StepUp")
                return;
            CommitValue(input);
        }

        private void CommitValue(TextBox input)
        {
            if (input.DataContext is not FeatureVm vm || !vm.CanApply || Equals(input.Tag, vm.ValueText)) return;
            input.Tag = vm.ValueText;
            if (vm.IsEnabled && !vm.IsAction) _ = ApplyAsync(vm);
        }

        private async Task ApplyAsync(FeatureVm vm, bool? toggleTarget = null)
        {
            if (!vm.CanApply || _switchingPreset || _restoring)
            {
                if (!vm.IsBusy) vm.SetApplyState(false);
                return;
            }
            vm.RestoreFailure = "";
            vm.SetApplyState(true, toggleTarget);

            try
            {
                if (!_bridge.IsConnected)
                {
                    ShowToast("请先连接游戏");
                    await AutoConnectAsync();
                    if (_bridge.IsConnected) SyncFeatureStates(vm);
                    return;
                }

                bool target = toggleTarget ?? vm.IsEnabled;
                if (_bridge.Ready && (!vm.IsSupported || !_bridge.FeatureStates.ContainsKey(vm.Id)))
                {
                    ShowToast(vm.Title + " · 当前游戏未提供此功能");
                    return;
                }
                if (vm.HasToggle) vm.DesiredEnabled = target;
                var result = await _bridge.ApplyFeatureAsync(vm, target);

                if (result == null || !BridgeClient.IsTrue(result["ok"]))
                {
                    ShowToast(vm.Title + " · " + (Str(result?["message"]) ?? "未能应用"));
                    return;
                }

                string message;
                if (vm.Info.IsCollection)
                {
                    int steps = 0;
                    var last = await _bridge.RunCollectionAsync(result, n =>
                    {
                        steps = n;
                        Dispatcher.Invoke(() => ShowToast($"{vm.Title} · 处理中 {n} 步", 1.2));
                    }, CancellationToken.None);
                    bool ok = last != null && BridgeClient.IsTrue(last["ok"]);
                    message = ok ? $"已完成 {steps} 步" : "收集操作已中止，已完成的部分请在游戏中核对";
                }
                else
                {
                    message = Str(result["message"]) ?? "已应用";
                }

                if (result["enabled"] != null) vm.IsEnabled = BridgeClient.IsTrue(result["enabled"]);
                else if (toggleTarget.HasValue) vm.IsEnabled = target;

                if (await _bridge.RefreshAsync() != null)
                    SyncFeatureStates(vm);

                ShowToast(vm.Title + " · " + message);
            }
            catch (Exception ex)
            {
                ShowToast(vm.Title + " · " + ex.Message);
            }
            finally
            {
                vm.SetApplyState(false);
                RefreshAssistant();
            }
        }

        private static string Str(JsonNode n)
        {
            if (n == null) return null;
            try { return n.GetValue<string>(); } catch { return null; }
        }

        // ---------- 快捷键 ----------

        private void RebuildHotkeys()
        {
            _hotkeys.Clear();
            if (!string.IsNullOrEmpty(_state?.PanelToggleHotkey))
            {
                // 唤出热键不受「仅在游戏/本窗口前台」限制：否则隐藏后按热键唤不出来
                _hotkeys.Register(_state.PanelToggleHotkey,
                    () => Dispatcher.BeginInvoke(new Action(TogglePanelVisibility)), always: true);
                PanelKeyHint.Text = _state.PanelToggleHotkey + " 显隐";
            }
            else
            {
                PanelKeyHint.Text = "未设置显隐热键";
            }

            // 每个怪物各自的热键，可同时注册多条
            if (_state != null)
            {
                foreach (var kv in _state.SpawnBindings)
                {
                    if (string.IsNullOrEmpty(kv.Value?.Hotkey)) continue;
                    string targetId = kv.Key;
                    _hotkeys.Register(kv.Value.Hotkey,
                        () => Dispatcher.BeginInvoke(new Action(() => _ = SpawnByHotkeyAsync(targetId))));
                }
            }

            foreach (var vm in _all)
            {
                if (string.IsNullOrEmpty(vm.Hotkey)) continue;
                var captured = vm;
                _hotkeys.Register(vm.Hotkey, () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (captured.IsBusy) return;
                    if (!_bridge.IsConnected) { ShowToast("请先连接游戏"); return; }
                    captured.ToggleChecked = !captured.IsEnabled;
                })));
            }
            RegisterAssistantKeys();
            _hotkeyView?.Refresh();
            _quick?.SetItems(QuickItems());
        }

        /// <summary>按热键生成指定的怪物（每个怪物用自己的数量 / 距离 / 阵营）。</summary>
        private async Task SpawnByHotkeyAsync(string id)
        {
            if (!_bridge.IsConnected) { ShowToast("请先连接游戏"); return; }
            if (_state == null || string.IsNullOrEmpty(id)) return;

            if (!_state.SpawnBindings.TryGetValue(id, out var b) || string.IsNullOrEmpty(b.Hotkey))
            {
                ShowToast("这个怪物还没绑定热键");
                return;
            }

            try
            {
                int count = Math.Clamp(b.Count <= 0 ? 1 : b.Count, 1, 10);
                int distance = b.Distance <= 0 ? 800 : b.Distance;
                var r = await _bridge.SpawnAsync(id, count, distance, b.Friendly);
                bool ok = r != null && r.Flag("ok");
                string name = string.IsNullOrEmpty(b.Name) ? id : b.Name;
                ShowToast(ok
                    ? $"已生成 {name} ×{count}"
                    : "生成失败：" + (r?.Str("message") ?? "游戏未响应"));
            }
            catch (Exception ex)
            {
                ShowToast("生成异常：" + ex.Message);
            }
        }

        private bool ShouldFire(string combo)
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return !_state.OnlyWhenTargetOrPanelForeground;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == (uint)Environment.ProcessId)
                return combo is not ("Ctrl+K" or "Ctrl+F" or "Alt+Left") && Keyboard.FocusedElement is not (TextBoxBase { IsReadOnly: false } or PasswordBox);
            return !_state.OnlyWhenTargetOrPanelForeground || (uint)_bridge.TargetPid == pid;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        private void BeginHotkeyCapture(FeatureVm vm, Action<string> commit)
        {
            _hotkeyTarget = vm;
            _capturingPanelKey = commit != null;
            HotkeyTitle.Text = vm == null ? "设置面板显隐热键" : "为「" + vm.Title + "」设置快捷键";
            HotkeyPreview.Text = "等待按键…";
            HotkeyLayer.Visibility = Visibility.Visible;
            _hotkeys.Suspended = true;
            Activate();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (HotkeyLayer.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                if (e.Key == Key.Escape)
                {
                    CloseHotkeyLayer();
                    return;
                }
                if (e.Key == Key.Back || e.Key == Key.Delete)
                {
                    CommitHotkey("");
                    return;
                }
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                    or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;

                var combo = BuildCombo(Keyboard.Modifiers, key);
                HotkeyPreview.Text = combo;
                CommitHotkey(combo);
                return;
            }

            var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = FinderKey(pressed, Keyboard.Modifiers) || HandleSearchShortcut(pressed, Keyboard.Modifiers);
        }

        private bool HandleSearchShortcut(Key key, ModifierKeys modifiers)
        {
            if (_hotkeys.Suspended) return false;
            var search = ActiveSearchBox;
            if (search == null) return false;
            if (key == Key.F && modifiers == ModifierKeys.Control)
            {
                search.Focus();
                search.SelectAll();
                return true;
            }
            if (key == Key.Escape && modifiers == ModifierKeys.None && search.IsKeyboardFocusWithin && search.Text.Length != 0)
            {
                search.Clear();
                return true;
            }
            return false;
        }

        private static string BuildCombo(ModifierKeys mods, Key key)
        {
            var parts = new List<string>();
            if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(HotkeyService.KeyName(KeyInterop.VirtualKeyFromKey(key)));
            return string.Join("+", parts);
        }

        private void CommitHotkey(string combo)
        {
            string normalized = string.IsNullOrEmpty(combo) ? "" : HotkeyService.Normalize(combo);
            string owner = _state.FindHotkeyOwner(normalized, _all, exceptPanel: _hotkeyTarget == null,
                exceptFeature: _hotkeyTarget);
            if (owner != null)
            {
                CloseHotkeyLayer();
                ShowToast($"「{normalized}」已被「{owner}」占用，请换一个组合键。", 4);
                return;
            }

            if (_hotkeyTarget == null)
            {
                _state.PanelToggleHotkey = normalized;
                _hotkeyTarget = null;
                CloseHotkeyLayer();
                RebuildHotkeys();
                ScheduleSave();
                ShowToast(string.IsNullOrEmpty(normalized) ? "显隐热键已清除" : "显隐热键已保存：" + normalized);
                return;
            }

            _hotkeyTarget.Hotkey = normalized;
            string title = _hotkeyTarget.Title;
            _hotkeyTarget = null;
            CloseHotkeyLayer();
            RebuildHotkeys();
            ScheduleSave();
            ShowToast(string.IsNullOrEmpty(normalized) ? title + " · 快捷键已清除" : title + " · 快捷键已保存：" + normalized);
        }

        private void CloseHotkeyLayer()
        {
            HotkeyLayer.Visibility = Visibility.Collapsed;
            _hotkeys.Suspended = false;
            _hotkeyTarget = null;
            _capturingPanelKey = false;
        }

        private void TogglePanelVisibility()
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                Hide();
            }
            else
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
                // 从游戏里唤出时 Windows 会限制前台切换，用 Topmost 抖动强制提到最前
                bool wasTop = Topmost;
                Topmost = true;
                Topmost = wasTop;
            }
        }

        // ---------- 窗口 ----------

        private void Header_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.Source is Button) return;
            if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed) return;
            if (e.ClickCount == 2) { ToggleMaximize(); return; }
            try { DragMove(); } catch { }
        }

        private void Connect_Click(object sender, RoutedEventArgs e) => _ = AutoConnectAsync();

        private void Pin_Click(object sender, RoutedEventArgs e)
        {
            Topmost = !Topmost;
            PinButton.Foreground = Topmost ? Ui.Brush("AccentText") : Ui.Brush("SubText");
            PinButton.Background = Topmost ? Ui.Brush("Accent") : Brushes.Transparent;
            ShowToast(Topmost ? "窗口已置顶" : "已取消窗口置顶");
        }

        private void Max_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

        private bool _maximized;
        private Rect _restore = Rect.Empty;

        /// <summary>铺满工作区 / 还原。自绘窗口没有系统最大化（会盖住任务栏），这里手动做。</summary>
        private void ToggleMaximize()
        {
            Rect wa = SystemParameters.WorkArea;
            if (!_maximized)
            {
                _restore = double.IsNaN(Left) || double.IsNaN(Top) || Width <= 0 || Height <= 0
                    ? new Rect(wa.Left + Math.Max(0, (wa.Width - 1200) / 2), wa.Top + Math.Max(0, (wa.Height - 900) / 2), 1200, 900)
                    : new Rect(Left, Top, Width, Height);
                _maximized = true;
                ResizeMode = ResizeMode.NoResize;
                Left = wa.Left; Top = wa.Top; Width = wa.Width; Height = wa.Height;
            }
            else
            {
                _maximized = false;
                ResizeMode = ResizeMode.CanResizeWithGrip;
                Left = _restore.Left; Top = _restore.Top; Width = _restore.Width; Height = _restore.Height;
            }
            ApplyChrome();
            MaxButton.Content = _maximized ? "\uE923" : "\uE922";
            MaxButton.Foreground = _maximized ? Ui.Brush("Accent") : Ui.Brush("SubText");
        }

        private void ApplyChrome()
        {
            Thickness margin = _maximized ? new Thickness(0) : new Thickness(12);
            CornerRadius radius = _maximized ? new CornerRadius(0) : new CornerRadius(12);
            Shell.Margin = margin; Shell.CornerRadius = radius;
            Shadow.Margin = margin; Shadow.CornerRadius = radius;
            TitleBar.CornerRadius = _maximized ? new CornerRadius(0) : new CornerRadius(12, 12, 0, 0);
        }

        private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                _connectionVersion++;
                _restorePending = false;
                _poll.Stop();
                CloseAssistant();
                _overlay.StopAll();
                SaveState();
                _hotkeys.Dispose();
                _bridge.Dispose();
            }
            catch { }
        }

        private void ShowToast(string text, double seconds = 2.4)
        {
            ToastText.Text = text;
            _quick?.Notify(text);
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
            _toastTimer.Stop();
            _toastTimer.Start();
        }
    }
}
