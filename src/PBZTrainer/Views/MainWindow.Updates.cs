using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PBZTrainer.Services;

namespace PBZTrainer.Views;

public partial class MainWindow
{
    private FrameworkElement BuildUpdates()
    {
        _environment = GameEnvironment.Inspect();
        _compat = Ui.Text("", 15, "Jade", true, true);
        _detail = Ui.Sub("", wrap:true);
        _history = Ui.Sub("", wrap:true);
        _versionStatus = Ui.Text(_releaseMessage, 13, "Text", true, true);
        _modStatus = Ui.Sub("", wrap:true);
        _releaseRow = new WrapPanel();
        RenderReleases();
        var automatic = Ui.Switch(_state.CheckUpdates, on => { _state.CheckUpdates = on; ScheduleSave(); });
        var download = Ui.Switch(_state.DownloadUpdates, on => { _state.DownloadUpdates = on; ScheduleSave(); });
        return AssistantPage(
            Ui.Panel(Ui.Col(8, Heading("外观与启动"),
                Flow(ThemeButton("墨色朱砂"), ThemeButton("青竹夜雨"), ThemeButton("雾紫晴岚")),
                Ui.Row(10, Ui.Switch(_state.RememberPage, on => { _state.RememberPage = on; ScheduleSave(); }),
                    Ui.Text("启动时打开上次页面"), Ui.Sub("关闭时默认打开常用面板")))),
            Ui.Panel(Ui.Col(7, Heading("版本与兼容性"), _compat, _detail,
                Flow(Ui.Button("重新检测", () => { _environment = GameEnvironment.Inspect(); RefreshAssistant(); }),
                     Ui.Button("查看诊断", () => SelectTab("diagnostics"))), _history)),
            Ui.Panel(Ui.Col(8, Heading("更新与历史版本"), _versionStatus,
                Flow(Ui.Button("检查更新", () => _ = CheckUpdatesAsync(), "AccentBtn"),
                    Ui.Row(7, automatic, Ui.Text("启动时检查")), Ui.Row(7, download, Ui.Text("有新版时自动下载"))),
                _releaseRow, Ui.Sub("来自本项目的 GitHub 正式版。下载完成后校验 SHA-256。解压到独立目录，退出旧版后打开所选版本即可切换。旧程序和存档会保留。", wrap:true))),
            Ui.Panel(Ui.Col(8, Heading("模组检查"), _modStatus)),
            Ui.Sub("原作者 · B 站 KuugaOOO    /    二次开发 · ayuana6691", wrap:true));
    }

    private Button ThemeButton(string name) => Ui.Button(name, () =>
    {
        SwitchTheme(name);
        ScheduleSave();
        BuildNav();
        ApplyNavHighlight();
        ShowToast("已切换为" + name);
    });

    private void SwitchTheme(string name)
    {
        var colors = name switch
        {
            "青竹夜雨" => new[] { "#166B60", "#70E1BD", "#182627", "#263E3B", "#142021", "#A3BAB8", "#AAEAD4" },
            "雾紫晴岚" => new[] { "#78519B", "#D3BCFF", "#231F30", "#40364D", "#1D1929", "#BBB1CC", "#DAC4F3" },
            _ => new[] { "#C64B3C", "#6FD3BC", "#1B1E24", "#30343C", "#252932", "#A6AEBC", "#FF917F" }
        };
        string[] keys = { "Accent", "Jade", "Card", "Border", "Chip", "SubText", "ControlFocus" };
        for (int i = 0; i < keys.Length; i++)
        {
            var color = (Color)ColorConverter.ConvertFromString(colors[i]);
            if (Ui.Brush(keys[i]) is SolidColorBrush brush && !brush.IsFrozen) brush.Color = color;
            else Application.Current.Resources[keys[i]] = new SolidColorBrush(color);
        }
        _state.Theme = name;
    }

    private async Task CheckUpdatesAsync()
    {
        if (_checking || _downloading) return;
        _checking = true;
        UpdateMessage("正在检查正式版…");
        try
        {
            _releases = await ReleaseService.CheckAsync();
            RenderReleases();
            var latest = _releases[0];
            if (latest.Version > ReleaseService.Current)
            {
                UpdateMessage($"有新版本 v{latest.Version}");
                ShowToast(_releaseMessage + " · 可在「版本与外观」中查看", 5);
                if (_state.DownloadUpdates) await DownloadAsync(latest, false);
            }
            else UpdateMessage($"无需更新 · 最新正式版 v{latest.Version}");
        }
        catch (Exception ex) { UpdateMessage("更新检查失败，稍后可重试 · " + ex.Message); }
        finally { _checking = false; }
    }

    private void UpdateMessage(string message)
    {
        _releaseMessage = message;
        if (_versionStatus != null) _versionStatus.Text = message;
    }

    private void RenderReleases()
    {
        if (_releaseRow == null) return;
        _releaseRow.Children.Clear();
        foreach (var release in _releases.Where(x => x.Version != ReleaseService.Current))
        {
            string label = release.Version > ReleaseService.Current ? "下载新版" : "下载历史版";
            var b = Ui.Button($"{label} v{release.Version}", () => _ = DownloadAsync(release, true));
            b.Margin = new Thickness(0, 0, 8, 6);
            _releaseRow.Children.Add(b);
        }
    }

    private async Task DownloadAsync(TrainerRelease item, bool showFolder)
    {
        if (_downloading || (_checking && showFolder)) return;
        _downloading = true;
        UpdateMessage($"正在下载并校验 v{item.Version}…");
        try
        {
            string folder = await Task.Run(() => ReleaseService.StageAsync(item, _state.Directory));
            UpdateMessage($"v{item.Version} 已校验 · 点击对应版本可打开下载目录");
            if (showFolder) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) { UpdateMessage("下载未完成 · " + ex.Message); }
        finally { _downloading = false; }
    }
}
