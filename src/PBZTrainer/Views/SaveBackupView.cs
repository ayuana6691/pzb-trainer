using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PBZTrainer.Services;

namespace PBZTrainer.Views
{
    public sealed class SaveBackupView : Grid
    {
        private readonly SaveBackupService _service;
        private readonly Action<string> _toast;
        private readonly TextBox _note = Ui.Input("", 206, 30);
        private readonly TextBlock _source = Ui.Sub("正在查找主存档…", wrap: true);
        private readonly TextBlock _status = Ui.Sub("", wrap: true);
        private readonly TextBlock _empty = Ui.EmptyHint("还没有快照。确认游戏完成保存后，点「立即备份」。");
        private readonly ListView _list = new();
        private readonly Button _verify;
        private readonly Button _restore;
        private bool _busy;

        public SaveBackupView(string stateDir, Action<string> toast)
        {
            _service = new SaveBackupService(stateDir);
            _toast = toast;
            Margin = new Thickness(22, 4, 22, 0);
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var automatic = Ui.Switch(_service.Automatic);
            automatic.Click += (_, _) =>
            {
                try
                {
                    _service.SetAutomatic(automatic.IsChecked == true);
                    if (_service.Automatic) _ = AutoBackupAsync();
                    else Ui.SetCount(_status, "自动备份已关闭，现有快照会保留。");
                }
                catch (Exception ex) { automatic.IsChecked = _service.Automatic; ShowError(ex); }
            };
            _note.MaxLength = 48;
            var actions = new WrapPanel();
            actions.Children.Add(Ui.Row(8, Ui.SearchHost(_note, "快照备注（可选）"),
                Ui.Button("立即备份", () => _ = BackupNowAsync(), "AccentBtn", 30)));
            actions.Children.Add(Ui.Row(8, Ui.Button("刷新", () => _ = RunAsync(Operation.Refresh), height: 30),
                Ui.Button("打开备份目录", OpenFolder, height: 30)));
            var header = Ui.Panel(Ui.Col(7,
                Ui.Row(12, Ui.Text("存档快照", 17, bold: true), automatic, Ui.Text("自动备份")), _source,
                Ui.Sub("只保存已经写入磁盘的主存档。自动快照按内容去重，保留最近 12 份。手动和恢复前的快照长期保留。", wrap: true), actions));
            header.Margin = new Thickness(0, 0, 0, 10);
            Children.Add(header);

            var view = new GridView { AllowsColumnReorder = false };
            GridViewColumn Column(string title, string key, double width)
            {
                var col = new GridViewColumn { Header = title, Width = width, DisplayMemberBinding = new Binding(key) };
                view.Columns.Add(col);
                return col;
            }
            Column("备份时间", nameof(SaveSnapshot.Stamp), 162);
            Column("类型", nameof(SaveSnapshot.Category), 78);
            Column("大小", nameof(SaveSnapshot.Size), 83);
            var note = Column("备注", nameof(SaveSnapshot.Note), 160);
            _list.View = view;
            _list.SelectionMode = SelectionMode.Single;
            Ui.StyleTable(_list, nameof(SaveSnapshot.Note));
            Ui.FitNameColumn(_list, note, 323);
            var body = Ui.Panel(new Grid { Children = { _list, _empty } }, new Thickness(0));
            SetRow(body, 1);
            Children.Add(body);

            _verify = Ui.Button("校验快照", () => _ = RunAsync(Operation.Verify));
            _restore = Ui.Button("恢复所选快照…", ConfirmRestore);
            _list.SelectionChanged += (_, _) => _restore.IsEnabled = _verify.IsEnabled = _list.SelectedItem != null;
            _restore.IsEnabled = _verify.IsEnabled = false;
            var footer = Ui.Col(7, Ui.Row(8, _verify, _restore),
                Ui.Sub("恢复前请退出游戏并等待 Steam 云同步完成。恢复不会覆盖游戏自带的历史存档。", wrap: true), _status);
            footer.Margin = new Thickness(0, 10, 0, 0);
            SetRow(footer, 2);
            Children.Add(footer);
            Loaded += (_, _) => _ = RunAsync(Operation.Refresh);
        }

        private enum Operation { Refresh, Auto, Backup, Verify, Restore }

        public Task AutoBackupAsync() => _service.Automatic ? RunAsync(Operation.Auto) : Task.CompletedTask;
        public Task BackupNowAsync() => RunAsync(Operation.Backup);

        private void OpenFolder()
        {
            try { Process.Start(new ProcessStartInfo(_service.Folder(_service.Detect())) { UseShellExecute = true }); }
            catch (Exception ex) { ShowError(ex); }
        }

        private void ConfirmRestore()
        {
            if (_list.SelectedItem is not SaveSnapshot item) return;
            if (SaveBackupService.GameRunning()) { _toast("请完全退出游戏后再恢复。"); return; }
            string prompt = $"将覆盖 Steam 尾号 {item.Account[^4..]} 的主存档，恢复到 {item.Stamp} 的{item.Category}快照。"
                + "\n\n恢复前会另存当前主存档。请确认已完成云同步，恢复期间不要启动游戏。\n\n确定恢复吗？";
            _busy = true; // 模态确认期间不允许定时备份更改选中的快照。
            MessageBoxResult decision;
            try
            {
                decision = MessageBox.Show(Window.GetWindow(this), prompt, "恢复存档", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No);
            }
            finally { _busy = false; }
            if (decision == MessageBoxResult.Yes && ReferenceEquals(_list.SelectedItem, item))
                _ = RunAsync(Operation.Restore);
        }

        private async Task RunAsync(Operation op)
        {
            bool notify = op != Operation.Refresh && op != Operation.Auto;
            if (_busy) { if (notify) _toast("正在处理存档，请稍后再试。"); return; }
            _busy = true;
            IsEnabled = false;
            var selected = _list.SelectedItem as SaveSnapshot;
            string note = op == Operation.Backup ? _note.Text : "";
            try
            {
                var result = await Task.Run(() =>
                {
                    var account = _service.Detect();
                    string text = "";
                    switch (op)
                    {
                        case Operation.Auto:
                            text = _service.Backup(account, "", true) ? "自动备份完成" : "存档没有变化，已跳过重复备份";
                            break;
                        case Operation.Backup:
                            _service.Backup(account, note, false);
                            text = "主存档已备份";
                            break;
                        case Operation.Verify:
                            _service.Verify(account, selected);
                            text = "快照的 SHA-256 校验通过";
                            break;
                        case Operation.Restore:
                            _service.Restore(account, selected);
                            text = "恢复完成，已保留恢复前的主存档";
                            break;
                    }
                    var rows = _service.List(account);
                    string source = $"{account.Label}    ·    游戏上次保存 {File.GetLastWriteTime(account.Primary):yyyy-MM-dd HH:mm:ss}    ·    {rows.Count} 份快照";
                    return (text, rows, source);
                });
                _source.Text = result.source;
                _list.ItemsSource = result.rows;
                _empty.Visibility = result.rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                _list.SelectedItem = op == Operation.Backup ? result.rows.FirstOrDefault() : result.rows.FirstOrDefault(x => x == selected);
                if (op == Operation.Backup) { _note.Clear(); _list.ScrollIntoView(_list.SelectedItem); }
                Ui.SetCount(_status, result.text);
                if (notify) _toast(result.text);
            }
            catch (Exception ex)
            {
                if (op is Operation.Refresh or Operation.Auto)
                {
                    _source.Text = "主存档暂时不可用";
                    _list.ItemsSource = null;
                    _empty.Visibility = Visibility.Collapsed;
                }
                ShowError(ex, notify);
            }
            finally { IsEnabled = true; _busy = false; }
        }

        private void ShowError(Exception error, bool notify = true)
        {
            string text = error switch
            {
                InvalidOperationException => error.Message,
                UnauthorizedAccessException => "没有读写存档或备份目录的权限。",
                IOException => "文件被占用或读写失败，请检查磁盘空间并等待游戏保存完成后重试。",
                _ => "存档操作未完成，请检查 Steam 账号和存档位置。"
            };
            Ui.SetCount(_status, text, true);
            if (notify) _toast(text);
        }
    }
}
