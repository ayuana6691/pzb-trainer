using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public sealed partial class PracticeView
    {
        private readonly TextBox _gearName = Input(156, 32);
        private readonly TextBox _items = Input(double.NaN, 4096);
        private readonly StackPanel _sets = new();
        private readonly TextBlock _comparison = Ui.Text("", 12, "Jade", wrap: true);
        private string _compare;

        private FrameworkElement GearPage()
        {
            _items.Height = 98;
            _items.AcceptsReturn = true;
            _items.VerticalContentAlignment = VerticalAlignment.Top;
            _items.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _items.TextWrapping = TextWrapping.Wrap;
            return Ui.Col(8,
                Ui.Panel(Ui.Col(4,
                    Ui.Sub("每行一件装备，可手填或读取背包中标记为已装备的物品。选择方案只给战报加标签，游戏内请自行换装。", wrap: true),
                    Flow(Ui.Sub("新方案"), _gearName, RunButton("读取已装备", LoadGearAsync),
                        Ui.Button("保存方案", SaveGear, "AccentBtn")),
                    _items)),
                Ui.Panel(Ui.Col(6,
                    Flow(Ui.Text("本场方案与对照", 14, "Text", true), Ui.Button("取消本场方案", () => SelectGear("")),
                        Ui.Button("清除对照", () => { _compare = null; RefreshComparison(); })),
                    _comparison)), _sets);
        }

        private async Task LoadGearAsync()
        {
            string draft = _items.Text;
            if (!string.IsNullOrWhiteSpace(draft) && !Confirm("用当前装备替换未保存的草稿？")) return;
            var response = await _bridge.InventoryAsync();
            if (!response.Flag("ok") || response["items"] is not JsonArray rows)
            { _toast(response.Str("message") ?? "未能读取背包"); return; }
            string[] names = rows.OfType<JsonObject>().Where(row => row.Flag("equipped"))
                .Select(row => row.Str("name")?.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToArray();
            if (names.Length == 0) { _toast("背包未返回带装备标记的物品，可手动填写"); return; }
            if (_items.Text != draft) { _toast("草稿已修改，未覆盖当前输入"); return; }
            _items.Text = string.Join(Environment.NewLine, names);
            _toast($"已读取 {names.Length} 件，请核对后保存");
        }

        private void SaveGear()
        {
            string name = _gearName.Text.Trim();
            var entries = _items.Text.Split(new[] { '\n', '\r' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (name.Length == 0 || entries.Length == 0) { _toast("请输入方案名和至少一件装备"); return; }
            if (_book.Gear.Any(g => g.Name == name) || _book.Runs.Any(r => r.Gear == name))
            { _toast("该名称已有方案或历史战绩，请使用新名称"); return; }
            var gear = new PracticeGear(name, entries);
            if (!Commit(_book with { Gear = _book.Gear.Prepend(gear).ToArray() })) return;
            _items.Clear();
            _gearName.Clear();
            RefreshGear();
            _toast("已保存，可点「用于练习」关联本场战报");
        }

        private void SelectGear(string name)
        {
            if (HasRun) { _toast("请先结束本场练习再切换方案"); return; }
            if (!Commit(_book with { LastGear = name })) return;
            if (_compare == name) _compare = null;
            RefreshGear();
        }

        private void DeleteGear(PracticeGear gear)
        {
            if (HasRun && _book.LastGear == gear.Name) { _toast("请先结束本场练习"); return; }
            if (!Confirm($"删除「{gear.Name}」？历史战报会保留原方案名。")) return;
            if (!Commit(_book with
            {
                Gear = _book.Gear.Where(g => g != gear).ToArray(),
                LastGear = _book.LastGear == gear.Name ? "" : _book.LastGear
            })) return;
            if (_compare == gear.Name) _compare = null;
            RefreshGear();
        }

        private void RefreshGear()
        {
            _loadout.Text = string.IsNullOrWhiteSpace(_book.LastGear) ? "本场未关联装备方案" : $"本场方案　{_book.LastGear}";
            _sets.Children.Clear();
            foreach (var gear in _book.Gear)
            {
                bool active = _book.LastGear == gear.Name;
                var select = Ui.Button(active ? "本场方案" : "用于练习", () => SelectGear(gear.Name));
                select.IsEnabled = !active;
                var compare = Ui.Button("设为对照", () => { _compare = gear.Name; RefreshComparison(); });
                compare.IsEnabled = !active;
                var card = Ui.Panel(Ui.Col(3,
                    Flow(Ui.Text(gear.Name, 13, active ? "Jade" : "Text", true), select, compare,
                        Ui.Button("复制到草稿", () =>
                        {
                            if (_items.Text != "" && !Confirm("替换未保存的草稿？")) return;
                            _items.Text = string.Join(Environment.NewLine, gear.Items);
                            _gearName.Clear();
                            _body.ScrollToTop();
                            _gearName.Focus();
                        }), Ui.Button("删除", () => DeleteGear(gear))),
                    Ui.Sub(string.Join("　·　", gear.Items), wrap: true)));
                card.Margin = new Thickness(0, 0, 0, 6);
                _sets.Children.Add(card);
            }
            RefreshComparison();
        }

        private void RefreshComparison()
        {
            var current = _book.Gear.FirstOrDefault(g => g.Name == _book.LastGear);
            var other = _book.Gear.FirstOrDefault(g => g.Name == _compare);
            string Record(PracticeGear set) =>
                $"{set.Name}　{PracticeJournal.Summary(Runs.Where(r => r.Gear == set.Name).ToArray())}";
            _comparison.Text = current == null ? "在下方选择本场方案，可比较当前首领的练习成绩和装备差异。"
                : "本场　" + Record(current);
            if (other == null) return;
            _comparison.Text += "\n对照　" + Record(other);
            if (current == null) return;
            var missing = other.Items.ToList();
            var extra = current.Items.Where(item => !missing.Remove(item)).ToList();
            if (extra.Count == 0 && missing.Count == 0) _comparison.Text += "\n两套装备相同";
            if (extra.Count > 0) _comparison.Text += "\n本场多出　" + string.Join("、", extra);
            if (missing.Count > 0) _comparison.Text += "\n对照多出　" + string.Join("、", missing);
        }
    }
}
