using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public sealed partial class PracticeView : Grid
    {
        private readonly BridgeClient _bridge;
        private readonly Action<string> _toast;
        private readonly string _path;
        private readonly bool _readOnly;
        private PracticeJournal _book;
        private readonly Stopwatch _watch = new();
        private readonly TextBox _boss = Input(172, 48);
        private readonly WrapPanel _recent = new();
        private readonly TextBlock _summary = Ui.Text("", 13, "Jade", true, true);
        private readonly TextBlock _goal = Ui.Text("", 12, "Jade", wrap: true);
        private readonly TextBlock _clock = Ui.Text("00:00.0", 28, "Text", true);
        private readonly TextBlock _spot = Ui.Sub("", wrap: true);
        private readonly TextBlock _loadout = Ui.Sub("", wrap: true);
        private readonly TextBox _notes = Input(288, 140);
        private readonly TextBox[] _stats = Enumerable.Range(0, 6).Select(_ => Input(78, 10)).ToArray();
        private readonly Button _timer, _win, _loss, _reset;
        private readonly StackPanel _history = new();
        private readonly ScrollViewer _body = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly Button[] _tabs;
        private readonly FrameworkElement[] _pages;
        private string Boss => string.IsNullOrWhiteSpace(_boss.Text) ? "自由练习" : _boss.Text.Trim();
        private bool HasRun => _watch.IsRunning || _watch.ElapsedTicks > 0;
        public bool IsTiming => _watch.IsRunning;
        public string TimerText => PracticeRun.Duration(_watch.ElapsedMilliseconds);

        public PracticeView(BridgeClient bridge, string stateDir, Action<string> toast, Func<Task> applyPracticePreset)
        {
            _bridge = bridge;
            _toast = toast;
            _path = System.IO.Path.Combine(stateDir, "practice.json");
            try { _book = PracticeJournal.Load(_path); }
            catch { _readOnly = true; _book = new PracticeJournal(); }
            Margin = new Thickness(22, 4, 22, 0);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            _timer = Ui.Button("开始计时", ToggleTimer, "AccentBtn", 32);
            _win = Ui.Button("记为胜利", () => Finish(true));
            _loss = Ui.Button("记为未胜", () => Finish(false));
            _reset = Ui.Button("放弃本场", () => { if (Confirm("放弃本场计时和未保存的数据？")) Reset(); });
            _boss.Text = _book.LastBoss;
            _boss.GotKeyboardFocus += (_, _) => _boss.SelectAll();
            _boss.TextChanged += (_, _) => RefreshBoss();
            _tabs = new[] { "本场练习", "战报", "装备方案" }
                .Select((title, i) => Ui.Button(title, () => Open(i))).ToArray();
            var head = Ui.Col(2, Flow(Ui.Text("首领练习", 17, "Text", true), Flow(_tabs)),
                Flow(Ui.Sub("练习对象"), _boss, _summary));
            if (_readOnly) head.Children.Add(Ui.Text("练习记录读取失败，原数据已保留。本次无法保存。", 12, "Warn", wrap: true));
            Children.Add(head);
            SetRow(_body, 1);
            Children.Add(_body);

            var metrics = new[] { "总伤害", "最高单击", "受击次数", "完美格挡", "格挡尝试", "成功闪避" };
            var practice = Ui.Col(10,
                Ui.Panel(Ui.Col(4, _recent, Flow(_clock, _timer, _win, _loss, _reset), _goal, _loadout,
                    Flow(RunButton("套用练习预设", applyPracticePreset), RunButton("记录练习点", RecordSpotAsync),
                        RunButton("传回练习点", ReturnAsync)), _spot)),
                Ui.Panel(Ui.Col(6, Ui.Text("本场数据", 14, "Text", true),
                    Ui.Sub("手动选填，留空表示未知。按实际计时计算 DPS，完美格挡率按完美格挡次数除以尝试次数计算。", wrap: true),
                    Flow(metrics.Select((name, i) => Ui.Col(4, Ui.Sub(name), _stats[i])).ToArray()),
                    Flow(Ui.Sub("复盘备注"), _notes),
                    Ui.Sub("请在战斗结束时暂停，再填写数据并记录胜负。切换页面或游戏暂停不会停止计时。", wrap: true))));
            _pages = new FrameworkElement[] { practice, _history, GearPage() };
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            tick.Tick += (_, _) => _clock.Text = TimerText;
            IsVisibleChanged += (_, _) => { tick.IsEnabled = IsVisible && IsTiming; _clock.Text = TimerText; };
            _ticker = tick;
            RefreshRecent();
            RefreshGear();
            UpdateTimer();
            Open(0);
        }

        private readonly DispatcherTimer _ticker;

        private void Open(int index)
        {
            for (int i = 0; i < _tabs.Length; i++)
                _tabs[i].Style = Ui.Style(i == index ? "AccentBtn" : "Ghost");
            _body.Content = _pages[index];
            if (index == 1) RefreshHistory();
            _body.ScrollToTop();
        }

        private static TextBox Input(double width, int max)
        {
            var box = Ui.Input("", width);
            box.MaxLength = max;
            return box;
        }

        private static WrapPanel Flow(params FrameworkElement[] items)
        {
            var row = new WrapPanel();
            foreach (var item in items)
            {
                item.Margin = new Thickness(0, 0, 8, 6);
                row.Children.Add(item);
            }
            return row;
        }

        private Button RunButton(string title, Func<Task> action)
        {
            var button = Ui.Button(title, null);
            button.Click += async (_, _) =>
            {
                if (!_bridge.IsConnected || !_bridge.Ready) { _toast("请先连接游戏并进入存档"); return; }
                button.IsEnabled = false;
                try { await action(); }
                catch (Exception ex) { _toast("操作失败，" + Injector.Sanitize(ex.Message)); }
                finally { button.IsEnabled = true; }
            };
            return button;
        }

        private bool Confirm(string text) => MessageBox.Show(Window.GetWindow(this), text, "首领练习",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

        private bool Commit(PracticeJournal next)
        {
            if (_readOnly) { _toast("无法读取练习记录，本次未覆盖原数据"); return false; }
            try { next.Save(_path); }
            catch { _toast("保存失败，请检查磁盘空间和写入权限"); return false; }
            _book = next;
            return true;
        }

        private void RefreshRecent()
        {
            _recent.Children.Clear();
            foreach (var name in _book.Runs.Select(r => r.Boss).Concat(_book.Spots.Select(s => s.Boss)).Distinct())
            {
                var select = Ui.Button(name, () => _boss.Text = name);
                select.Margin = new Thickness(0, 0, 6, 5);
                select.MaxWidth = 210;
                select.ToolTip = name;
                _recent.Children.Add(select);
            }
            RefreshBoss();
        }

        private PracticeRun[] Runs => _book.Runs.Where(r => r.Boss == Boss).ToArray();

        private void RefreshBoss()
        {
            var runs = Runs;
            _summary.Text = PracticeJournal.Summary(runs);
            _goal.Text = "练习目标　" + PracticeJournal.Goal(runs);
            var saved = _book.Spots.FirstOrDefault(s => s.Boss == Boss);
            _spot.Text = saved == null ? "尚无练习点，建议记录首领战前的安全位置。"
                : $"练习点　{saved.World}　{string.Join(", ", saved.Position.Select(v => v.ToString("0.##")))}";
            if (_body.Content == _history) RefreshHistory();
            RefreshComparison();
        }

        private async Task RecordSpotAsync()
        {
            string boss = Boss;
            if (_book.Spots.Any(s => s.Boss == boss) && !Confirm($"覆盖「{boss}」的练习点？")) return;
            var response = await _bridge.PositionAsync();
            if (!response.Flag("ok") || response["position"] is not JsonArray pos)
            { _toast("读取位置失败"); return; }
            var spot = new PracticeSpot(boss, response.Str("world"), pos.Take(3).Select(v => v.Num(double.NaN)).ToArray());
            if (!spot.Valid) { _toast("当前场景没有有效坐标"); return; }
            if (!Commit(_book with { LastBoss = boss, Spots = _book.Spots.Where(s => s.Boss != boss).Prepend(spot).ToArray() })) return;
            RefreshRecent();
            _toast($"已记录「{boss}」练习点");
        }

        private async Task ReturnAsync()
        {
            var spot = _book.Spots.FirstOrDefault(s => s.Boss == Boss);
            if (spot == null) { _toast("请先记录练习点"); return; }
            if (!Confirm($"传回「{spot.Boss}」的练习点？请确认角色当前可以自由行动。")) return;
            if (!_bridge.Ready || _bridge.World != spot.World) { _toast("请先回到记录练习点的地图"); return; }
            var result = await _bridge.TeleportAsync(spot.World, spot.Position);
            _toast(result.Flag("ok") ? "已传回练习点" : result.Str("message") ?? "传送失败");
        }

        public void ToggleTimer()
        {
            if (IsTiming) _watch.Stop();
            else
            {
                if (!HasRun) _boss.Text = Boss;
                _watch.Start();
            }
            UpdateTimer();
            _toast($"{Boss} · {(IsTiming ? "计时中" : "已暂停")} {TimerText}");
        }

        private void UpdateTimer()
        {
            _clock.Text = TimerText;
            _ticker.IsEnabled = IsTiming && IsVisible;
            _timer.Content = IsTiming ? "暂停计时" : HasRun ? "继续计时" : "开始计时";
            _win.IsEnabled = _loss.IsEnabled = _reset.IsEnabled = HasRun;
            _recent.IsEnabled = _boss.IsEnabled = !HasRun;
        }

        private void Reset()
        {
            _watch.Reset();
            _notes.Clear();
            foreach (var stat in _stats) stat.Clear();
            UpdateTimer();
        }

        private void Finish(bool won)
        {
            if (!HasRun) return;
            _watch.Stop();
            UpdateTimer();
            var values = new int?[_stats.Length];
            for (int i = 0; i < _stats.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(_stats[i].Text)) continue;
                if (!int.TryParse(_stats[i].Text, out int n) || n < 0)
                { _stats[i].Focus(); _toast("请填写非负整数或留空"); return; }
                values[i] = n;
            }
            if (values[1] > values[0]) { _toast("最高单击不能超过总伤害"); return; }
            if (values[3] > values[4]) { _toast("完美格挡次数不能超过格挡尝试次数"); return; }
            var run = new PracticeRun(Boss, DateTimeOffset.Now, Math.Max(1, _watch.ElapsedMilliseconds), won,
                _book.LastGear, _notes.Text.Trim(), values[0], values[1], values[2], values[3], values[4], values[5]);
            if (!Commit(_book with { LastBoss = Boss, Runs = _book.Runs.Prepend(run).ToArray() })) return;
            Reset();
            RefreshRecent();
            Open(1);
            _toast("已保存本场战报");
        }

        private void RefreshHistory()
        {
            _history.Children.Clear();
            PracticeRun[] runs = Runs;
            if (runs.Length == 0)
            {
                _history.Children.Add(Ui.Sub("记录一次胜负后即可查看战报。可在本场练习中选择其他首领。", wrap: true));
                return;
            }
            var analysis = PracticeJournal.Analysis(runs);
            if (analysis.Length > 0)
                _history.Children.Add(Ui.Panel(Ui.Text(analysis, 12, "Text", true, true)));
            _history.Children.Add(Flow(Ui.Button("复制全部战报", () =>
            {
                try
                {
                    var lines = runs.Select(r => r.Report());
                    if (analysis.Length > 0) lines = lines.Prepend(analysis);
                    Clipboard.SetText(string.Join(Environment.NewLine, lines.Prepend(Boss + "　" + PracticeJournal.Summary(runs))));
                    _toast("已复制战报");
                }
                catch { _toast("剪贴板正被占用，请稍后重试"); }
            }), Ui.Button("撤销最近一场", () =>
            {
                if (!Confirm($"删除「{Boss}」最近一场战报？\n\n{runs[0].Report()}")) return;
                if (Commit(_book with { Runs = _book.Runs.Where(r => !ReferenceEquals(r, runs[0])).ToArray() }))
                    RefreshRecent();
            }), Ui.Button("返回练习", () => Open(0))));
            foreach (var run in runs.Take(30))
            {
                var entry = Ui.Panel(Ui.Text(run.Report(), 12, run.Won ? "Jade" : "Text", wrap: true));
                entry.Margin = new Thickness(0, 0, 0, 6);
                _history.Children.Add(entry);
            }
            if (runs.Length > 30) _history.Children.Add(Ui.Sub("显示最近 30 场，复制战报可查看全部历史。"));
        }
    }
}
