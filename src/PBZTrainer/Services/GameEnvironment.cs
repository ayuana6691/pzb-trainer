using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PBZTrainer.Models;

namespace PBZTrainer.Services;

internal sealed record GameEnvironment(int Pid, string Version, bool Ue4ss, string[] Mods, string MenuKey, bool PhotoMode)
{
    public static GameEnvironment Inspect()
    {
        var game = Injector.FindGame();
        if (game == null) return new(0, "游戏未运行", false, Array.Empty<string>(), "", false);
        string version = "未知", key = "";
        var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool ue = false;
        try
        {
            version = FileVersionInfo.GetVersionInfo(game.ExePath).FileVersion ?? version;
            string modRoot = Path.Combine(Path.GetDirectoryName(game.ExePath), "ue4ss", "Mods");
            ue = Directory.Exists(modRoot);
            if (ue)
            {
                foreach (var dir in Directory.EnumerateDirectories(modRoot))
                    if (File.Exists(Path.Combine(dir,"enabled.txt"))) mods.Add(Path.GetFileName(dir));
                string list = Path.Combine(modRoot, "mods.txt");
                if (File.Exists(list))
                    foreach (var line in File.ReadLines(list))
                    {
                        var pair = line.Split(';')[0].Split(':', StringSplitOptions.TrimEntries);
                        if (pair.Length == 2 && pair[1] == "1" && pair[0].Length > 0) mods.Add(pair[0]);
                    }
                var settings = Path.Combine(modRoot, "PBZTrainer", "settings.txt");
                if (mods.Contains("PBZTrainer") && File.Exists(settings))
                    key = File.ReadLines(settings).FirstOrDefault(x => x.StartsWith("openKey="))?[8..].Trim() ?? "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new(game.Pid, version, ue, mods.OrderBy(x => x).ToArray(), key,
            mods.Any(x => x.Contains("PhotoMode", StringComparison.OrdinalIgnoreCase)));
    }

    public string ModReport => !Ue4ss ? "未检测到 UE4SS 模组目录" :
        $"UE4SS · 配置启用 {Mods.Length} 项" + (Mods.Length == 0 ? "" : "\n" + string.Join("、", Mods)) +
        (MenuKey.Length == 0 ? "" : $"\n同时启用了游戏内修改菜单（{MenuKey}），请避免两边同时修改同一项。");

    public static string Compatibility(BridgeClient bridge, IEnumerable<FeatureVm> features)
    {
        if (!bridge.IsConnected) return bridge.State == BridgeState.Error ? "连接失败 · " + bridge.LastMessage : "待验证 · 尚未连接";
        if (!bridge.Ready) return "已连接 · " + bridge.LastMessage;
        if (bridge.FeatureStates.Count == 0) return "未返回功能清单";
        int unavailable = features.Count(f => !bridge.FeatureStates.ContainsKey(f.Id) || !f.IsSupported || f.ShowNotApplied);
        return unavailable == 0 ? "握手和功能清单已验证" : $"部分兼容 · {unavailable} 项缺失、不支持或未生效";
    }
}
