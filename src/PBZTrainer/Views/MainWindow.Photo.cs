using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PBZTrainer.Services;

namespace PBZTrainer.Views;

public partial class MainWindow
{
    private readonly DispatcherTimer _photoClock = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private QuickPanel _quick;
    private CompositionGuide _guide;
    private bool _quickOn, _gridOn, _takingPhoto, _closed;
    private TextBlock _photoStatus;
    private string _keySummary = "";

    private void RegisterAssistantKeys()
    {
        var keys = new List<string>();
        void Bind(string key, string label, Action action)
        {
            bool occupied = _hotkeys.IsTaken(key) || string.Equals(key, _environment?.MenuKey, StringComparison.OrdinalIgnoreCase);
            keys.Add($"{key}  {label}" + (occupied ? "（已有绑定，本项停用）" : ""));
            if (!occupied) _hotkeys.Register(key, () => Dispatcher.BeginInvoke(action));
        }
        Bind("Ctrl+F9", "快捷面板", ToggleQuick);
        Bind("Ctrl+F7", "记录传送点", () => _ = Exploration.SaveCurrentAsync(""));
        Bind("Ctrl+F8", "练习计时 / 暂停", () => { Practice.ToggleTimer(); UpdatePanels(); });
        Bind("Ctrl+F11", "游戏截图", () => _ = TakePhotoAsync());
        _keySummary = string.Join("\n", keys);
        if (_bindingInfo != null) _bindingInfo.Text = _keySummary;
    }

    private void ToggleQuick()
    {
        if (_quick == null)
        {
            _quick = new QuickPanel(() =>
                (_bridge.Ready ? "已就绪" : "等待读档") + (_practice == null ? "" : "   ·   练习 " + Practice.TimerText),
                ToggleQuick, preset => _ = ApplyPresetAsync(preset, BuiltIn(preset)),
                () => _ = _backups.BackupNowAsync(), () => _ = Exploration.SaveCurrentAsync(""),
                () => { Practice.ToggleTimer(); _quick.Refresh(); }, () => _ = TakePhotoAsync(),
                () => { Show(); WindowState = WindowState.Normal; SelectTab("home"); Activate(); }, QuickRow);
            _quick.Closed += (_, _) => { _quickOn = false; _quick = null; };
        }
        _quickOn = !_quickOn;
        if (_quickOn) _quick.SetItems(QuickItems());
        UpdatePanels();
    }

    private bool GameIsFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint id);
        return id > 0 && id == _environment.Pid;
    }

    private void UpdatePanels()
    {
        if (_closed) return;
        _photoClock.IsEnabled = _quickOn || _gridOn;
        bool inGame = GameIsFront();
        if (_quick != null)
        {
            bool visible = _quickOn && (inGame || IsActive || _quick.IsActive);
            if (visible && !_quick.IsVisible) _quick.Show();
            if (!visible && _quick.IsVisible) _quick.Hide();
            if (visible) _quick.Refresh();
        }
        if (_gridOn && inGame)
        {
            _guide ??= new CompositionGuide();
            if (!_guide.IsVisible) _guide.Show();
            _guide.Update(_environment.Pid);
        }
        else _guide?.Hide();
    }

    private FrameworkElement BuildPhotoPage()
    {
        _bindingInfo = Ui.Text(_keySummary, 13, "Jade", true, true);
        _photoStatus = Ui.Sub("照片保存在「图片」下的「影之刃零」目录。", wrap:true);
        var grid = Ui.Switch(_gridOn, on => { _gridOn = on; UpdatePanels(); });
        var speed = _all.Single(vm => vm.Id == "game_speed");
        Button Rate(string label, string rate) => Ui.Button(label, async () =>
        {
            if (!_bridge.IsConnected || !_bridge.Ready) { ShowToast("请先进入存档"); return; }
            if (_switchingPreset || _restoring || speed.IsBusy) return;
            if (rate != null) speed.ValueText = rate;
            await ApplyAsync(speed, rate != null);
        });
        return AssistantPage(
            Ui.Panel(Ui.Col(9, Heading("游戏内快捷面板"), _bindingInfo,
                Flow(Ui.Button("显示 / 隐藏面板", ToggleQuick, "AccentBtn"), Ui.Button("管理快捷键", () => SelectTab("hotkeys"))),
                Ui.Sub("拖动面板标题可移动，底部可调透明度与缩放。切换到其他应用会自动隐藏。面板开关与首页星标同步。", wrap:true))),
            Ui.Panel(Ui.Col(9, Heading("摄影"), Ui.Row(10, grid, Ui.Text("三分构图线")),
                Flow(Ui.Button("拍照 · 等待切回游戏", () => _ = TakePhotoAsync(), "AccentBtn"),
                     Ui.Button("打开照片目录", OpenPhotos)),
                Ui.Sub("只在游戏前台截取客户区，按原分辨率保存 PNG。拍摄时临时隐藏本修改器的悬浮层。", wrap:true), _photoStatus,
                Flow(Rate("0.1×", "0.1"), Rate("0.25×", "0.25"), Rate("0.5×", "0.5"), Rate("恢复速度", null)),
                Ui.Sub("慢动作与「游戏速度」共用开关。拍完请恢复速度，避免下次启动时沿用慢动作。", wrap:true))),
            Ui.Panel(Ui.Col(8, Heading("自由相机与景深"),
                Ui.Sub((_environment.PhotoMode ? "检测到摄影模组配置。" : "未检测到摄影模组配置。") +
                    "当前游戏接口没有独立镜头、隐藏游戏界面或定格命令。可选的 PBZ-PhotoMode 支持这些功能及视场角、景深调节，默认 F2 进入摄影模式。", wrap:true),
                Flow(Ui.Button("查看摄影模组说明 ↗", OpenPhotoHelp)))));
    }

    private void OpenPhotos()
    {
        try
        {
            Directory.CreateDirectory(GamePhoto.Folder);
            Process.Start(new ProcessStartInfo(GamePhoto.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    private void OpenPhotoHelp()
    {
        try { Process.Start(new ProcessStartInfo("https://www.nexusmods.com/phantombladezero/mods/131") { UseShellExecute = true }); }
        catch (Exception ex) { ShowToast(ex.Message); }
    }

    private async Task TakePhotoAsync()
    {
        if (_takingPhoto) return;
        _takingPhoto = true;
        void Status(string message)
        {
            if (_photoStatus != null) _photoStatus.Text = message;
            ShowToast(message, 4);
        }
        try
        {
            _environment = GameEnvironment.Inspect();
            if (_environment.Pid == 0) { Status("请先打开游戏"); return; }
            if (!GameIsFront()) Status("请在 8 秒内切回游戏，画面就绪后自动拍摄");
            for (int i = 0; !_closed && !GameIsFront() && i < 80; i++) await Task.Delay(100);
            if (_closed) return;
            if (!GameIsFront()) { Status("未切回游戏，已取消拍摄"); return; }
            _overlay.SetPhotoHidden(true);
            if (_guide != null) _guide.Opacity = 0;
            double opacity = _quick?.Opacity ?? 1;
            if (_quick != null) _quick.Opacity = 0;
            string file;
            try
            {
                await Task.Delay(240);
                if (_closed) return;
                file = await GamePhoto.SaveAsync(_environment.Pid);
            }
            finally
            {
                _overlay.SetPhotoHidden(false);
                if (_guide != null) _guide.Opacity = 1;
                if (_quick != null) _quick.Opacity = opacity;
            }
            Status("照片已保存 · " + Path.GetFileName(file));
        }
        catch (Exception ex) { Status("未完成拍摄 · " + ex.Message); }
        finally { _takingPhoto = false; }
    }
}
