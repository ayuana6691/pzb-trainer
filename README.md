# 影之刃零 修改器（Phantom Blade Zero Trainer）

《影之刃零 / Phantom Blade Zero》单人模式的外部修改器，C# / WPF 实现，水墨暗色 + 朱砂红界面。

原作者：[Kuuga-913](https://github.com/Kuuga-913)（B 站账号 **KuugaOOO**）。本仓库是 [Kuuga-913/pzb-trainer](https://github.com/Kuuga-913/pzb-trainer)的二次开发，从v1.11.16版本开始，感谢[Kuuga-913](https://github.com/Kuuga-913)。

**76 项功能，10 个功能分类。** 在常用面板直接调节数值、切换开关、绑定热键和套用玩法预设。按 `Ctrl+K` 可从任何页面搜索功能和工具。
**默认以管理员权限启动**，游戏无论用普通权限还是管理员权限打开都能连上；启动时系统会弹一次 UAC，点「是」即可。

![截图](assets/screenshot.png)

## 下载

**[⬇ 最新版 Release](https://github.com/ayuana6691/pzb-trainer/releases/latest)**

> **近期更新**（本仓库二次开发）：
> - **打包流程重做**：产物默认自带 .NET 8 运行时并内嵌运行模块，修掉「点击 exe 提示缺少运行依赖」；
> - **发版流程**：推 `v*` tag 触发 Actions，产物直接上传 Release，不再保留 workflow artifact，只保留最新 3 个版本；
> - **版本号**：直接取自 git tag，不再依赖工程里写死的版本字段。
>
> **上游 v1.11.16 的内容**（本版本同样包含）：
> - **每个怪物可单独设热键**（之前第二个会把第一个顶掉），各自记住数量/距离/阵营；
> - **生成怪物页布局重排**：参数换行、生成按钮独占一行、辅助按钮自动换行，
>   「清除」「传回记录点」不再被挤出面板；
> - **启动稳定性**：运行模块写入被杀软拦截时自动换到程序目录或 %TEMP%，并显示真实原因；
>   所有提示不再出现内部文件名，也不会再要求你去找文件。

## 功能总览

### 游戏助手

| 页面 | 用途 |
|---|---|
| 常用面板 | 休闲剧情、首领练习、自由探索，保存自定义配置，撤销上次预设 |
| 存档管理 | 识别 Steam 主存档。启动及每 5 分钟按内容去重，保留 12 个自动快照。可手动备注、校验、退出游戏后恢复 |
| 探索助手 | 查看各区域地点解锁进度，筛选本区收集标记，缩放、拖动、查找最近目标和保存传送点 |
| 首领练习 | 练习点、计时、战报、装备读取与方案对比。伤害、格挡和闪避需手填，换装在游戏内进行 |
| 摄影与快捷面板 | 常用开关、预设、三分构图线、慢动作和 PNG 截图。自由相机、定格、隐藏游戏 HUD、视场角和景深依赖另装的摄影模组 |
| 版本与外观 | 本机兼容记录、UE4SS 配置检测、三种配色和 GitHub 正式版检查。自动下载默认关闭，校验后由玩家解压运行 |

自定义预设只保存可用的开关和数值。建议先在游戏内保存，再用「存档管理」做带备注的手动备份。还原存档前请退出游戏并等待 Steam 云同步完成。

### 一、76 项功能开关（按分类浏览）

| 分类 | 项数 | 内容 |
|---|---:|---|
| 战斗与生存 | 16 | 无敌、无限生命、满血、低血量自动回满、受伤 / 伤害倍率、秒杀、抗硬直、清除负面积累、异常免疫、药品、记忆之花、意识尘埃、坠落免疫 |
| 异常与持续伤害 | 16 | 出血 / 灼烧 / 中毒 / 冰冻 / 感电 / 血爆的积累倍率、增幅、持续时长、触发概率 |
| 杀气与绝技 | 9 | 无限杀气、杀气回复、消耗减免、精纯杀气、影之武装资源 |
| 破防与处决 | 7 | 快速破防、敌方杀气、破防持续、处决阈值、玩家不被破防 |
| 速度与冷却 | 6 | 移动 / 攻击 / 游戏 / 敌人速度、技能冷却、武装切换冷却 |
| 格挡与鬼步 | 6 | 完美格挡窗口、招架判定、自动格挡、自动闪避、闪避无敌窗口、自动 QTE |
| 飞行与穿墙 | 5 | 飞天、飞行速度、穿墙移动、安全返回、高度调整 |
| 资源与消耗 | 4 | 药剂不减、补满药剂、消耗品不减、养成货币倍率 |
| 六十六天模式 | 4 | 死亡不扣次数、周目、难度、剩余次数 |
| 地图与收集 | 3 | 区域铃铛、全域地图解锁、记忆之花补齐 |

按交互类型分：开关型 19 项、数值型 48 项（可输入或 ± 微调）、执行型 9 项。

### 二、目录类工具（2400 余条目）

| 工具 | 规模 | 能做什么 |
|---|---|---|
| 添加物品 | 880+ 项 | 按名称 / 分类 / 代号搜索，指定数量添加（1~9999），显示已持有数 |
| 背包管理 | 550+ 项 | 改持有数量、删除整条记录（带确认，不可撤销） |
| 生成怪物 | 177 种 | 数量 1~10、距离、敌 / 友军；「助战预设」开关 + 「还原全部修改」（关掉仍虚高时点它） |
| 探索与地图 | 179 处 | 一键前往；也可记录当前位置随时传回 |
| 一键全收集 | 687 项 | 九类收集 538、所有任务 74、BOSS 战绩 75，外加地图探索；只补缺失项、逐项回读、结束给结果弹窗 |

### 三、任务 / 成就 / 外观 / 招式

| 工具 | 规模 | 能做什么 |
|---|---|---|
| 自定义任务 | 80 项 | 读取全部任务并显示状态（未接取 / 进行中 / 已完成），可标记完成或重置 |
| 成就 | 66 项 | 点亮或取消成就，显示「已点亮 / 未点亮」 |
| 外观解锁 | 9 套 | 解锁服装外观，解锁后到游戏内外观界面切换 |
| 角色模型 | 429 个 | 把角色替换成首领 / NPC 模型，随时「还原默认」 |
| 技能释放 | 1500+ 条 | 直接释放一次攻击技能（被动与配对处决不可单独释放） |
| 技能连段 | 队列 30 步 | 把招式排成队列依次释放，可设步骤间隔、随时停止 |
| BOSS 招式 | 首领战内 | 播放首领招式（需锁定首领时才有目录） |
| 快捷键 | — | 唤出/隐藏修改器、一键生成怪物；预选 + 自定义组合键 |
| 资源设置 | 107 项 | 直接设置铸造金属、琥珀、货币等养成资源数量 |
| 角色属性 | 223 项 | 直接改写等级 / 生命 / 伤害与抗性等属性数值（绝对值） |
| 连接诊断 | — | 一键收集环境、就绪状态与 12 个目录的读取结果，可复制 / 保存发给作者 |

### 四、游戏内悬浮层

- **小地图**支持导入游戏内手绘地图截图，自动匹配当前区域和楼层的铃铛，随角色移动显示底图和实时标记。截图需包含至少三个分散的铃铛，未覆盖时回退到雷达。截图与校准信息仅保存到本机，发行包不包含游戏地图素材。
- **透视**：按类型勾选敌人 / 首领 / NPC / 宝箱 / 可拾取 / 可交互，画方框与「名称 + 距离」标签，左上角常驻目标计数；150ms 拉帧 + 逐帧插值，移动时不抖。

两个悬浮层都是点击穿透、不抢焦点，切页签不会关闭；修改器窗口在前台时自动隐藏。

## 快速开始

1. 先启动游戏，进入存档、能自由行动。
2. 双击 `PBZTrainer.exe`（会弹一次 UAC，点「是」），等右上角变成「● 游戏已就绪」。
3. 打开「常用面板」，在「功能库」点亮星标可定制首页和快捷面板。左侧选分组，顶部切换工具页。

`Ctrl+F9` 唤出快捷面板，`Ctrl+F7` 记录位置，`Ctrl+F8` 开始或暂停练习计时，`Ctrl+F11` 截图。已有快捷键绑定优先。

快捷键：`F1` 显示隐藏窗口、`Ctrl+F` 页内搜索、`Alt+←` 返回上一页。点开关旁的键盘图标可绑定全局热键。
窗口可拖动标题栏移动，右上角「置顶 / 最小化 / 关闭」。

## 构建

需要 .NET 8 SDK（Windows）。运行模块 `src\PBZTrainer\Data\PBZBridge.dll` 已在版本库里，检出即可打包。

双击 `build.cmd`，或：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File pack.ps1
```

`pack.ps1` 走六步：环境 → 运行模块 → `dotnet publish`（`--self-contained true` + 单文件）→ 产物自检 → 组装发布目录 → 打 zip。第 4 步的自检覆盖四项：发布目录里只有 `PBZTrainer.exe` 一个文件（多出 dll / json 就是漏了自带运行时的包）、单文件 bundle 头可解析、包里带 .NET 运行时与 WPF 原生库（`System.Private.CoreLib.dll` / `PresentationFramework.dll` / `wpfgfx_cor3.dll` / `vcruntime140_cor3.dll`）、内嵌模块的 SHA-256 与 `Data\PBZBridge.dll` 一致。任一项不过就以退出码 1 结束，不产出半成品包。

产物：

| 路径 | 说明 |
|---|---|
| `out\release\PBZTrainer.exe` | 主程序，单文件、约 70 MB，双击即用 |
| `out\release\` | 发布目录：exe + 使用说明.txt + 首次使用.txt + LICENSE + NOTICE.md + SHA256SUMS.txt |
| `out\PBZTrainer-v<版本>-win-x64.zip` | 打好的压缩包，文件名带版本号（同目录另有 `SHA256SUMS.txt`） |

只出界面预览包（不含运行模块）：`pack.ps1 -NoBridge`，产物名为 `PBZTrainer-UI-preview-win-x64.zip`。带版本号出包用 `-Version 1.2.3`（tag 触发时 CI 就这么调，版本会写进 exe 的 FileVersion）。

不要绕过脚本手写 `dotnet publish`：漏 `--self-contained true`，对方机器会提示缺少 .NET 运行时；漏 `-p:EmbedBridge=true`（工程默认已开），程序会弹「这个程序里没有内置运行模块」。

### 发版流程（tag → Actions → Release）

版本号唯一来源是 git tag：`src\PBZTrainer\PBZTrainer.csproj` 里的 `<Version>` 只决定本地打包的默认值，`AssemblyVersion` / `FileVersion` 由 SDK 从 `-p:Version=<tag>` 派生。

```bat
git tag v1.2.3
git push origin v1.2.3
```

推 `v*` tag 后 [windows.yml](.github/workflows/windows.yml) 会：解析 tag 里的版本号 → `pack.ps1 -OutRoot out/ci -Version <版本>`（内嵌运行模块，跑完 6 步流程，其中第 4 步是四项产物自检）→ `gh release create` 把 `PBZTrainer-v<版本>-win-x64.zip` 和 `SHA256SUMS.txt` 挂到同名 Release → 删掉第 4 个及更早的 Release（保留最新 3 个，tag 本身保留）。

发一版要动三处：`src\PBZTrainer\PBZTrainer.csproj` 的 `<Version>`、`docs\USAGE.txt` 与 `docs\FIRST-RUN.txt` 首行的版本号，然后打 tag。README 不用改：下载入口指向 `/releases/latest` 页面，永远落在最新一版上。

`docs\*.txt` 会原样打进 zip，版本号是写死在首行的，CI 只按 tag 覆盖 exe 的版本——忘了改就会出现「exe 是 1.11.18、包内说明写着 1.11.16」，v1.11.17 和 v1.11.18 就是这样发出去的。

几个刻意的选择：

- **不上传 workflow artifact**：artifact 会占用账号存储额度，Release 资产不占，所以构建结果只进 Release。
- **只保留最新 3 个 Release**：`KEEP_RELEASES` 在工作流顶部，改数字即可。
- **zip 文件名带版本号**：`PBZTrainer-v<版本>-win-x64.zip`，存到本地一眼能看出是哪版；README 的下载入口指向 `/releases/latest` 页面，所以发版同样不用改文档。
- 同一 tag 重跑会先删同名 Release 再重建（tag 不动），避免资产叠加；手动重跑用 `workflow_dispatch` 并填已存在的 tag。
- 运行模块 `PBZBridge.dll` 已纳入版本库，CI 和本地走同一条打包路径，Release 里的包和 `build.cmd` 出的包内容一致（都是内嵌模块的单文件 exe）。自检不通过时构建直接失败，不会挂半成品 Release。

## 目录结构

```
src/PBZTrainer/
  App.xaml / App.xaml.cs  应用入口：主题与全部控件样式、未处理异常日志、--page 启动参数
  Services/
    Injector.cs        定位游戏进程、释放内嵌运行模块、解析运行路径
    BridgeClient.cs    命名管道客户端：帧收发、握手、能力轮询
    BridgeCommands.cs  完整指令集（目录 / 物品 / 生成 / 传送 / 全收集 / 小地图 / 透视）
    BridgeGate.cs      解除功能限制（仅改游戏进程内存）
    HotkeyService.cs   全局热键（低级键盘钩子）
    StateStore.cs      状态持久化（trainer_state.json / preferences.json）
  Views/
    MainWindow.xaml    主界面布局、功能列表与全局搜索
    MainWindow.Navigation.cs    侧栏、分组标签、键盘导航与搜索
    MainWindow.Assistant.cs     常用面板、预设、状态回读与撤销
    MainWindow.xaml.cs 页面注册、导航、连接轮询、启动时恢复设置
    CatalogView.cs     通用目录浏览器（物品 / 背包 / 怪物 / 地点）
    ActionListView.cs  通用动作页（任务 / 成就 / 外观 / 模型 / 技能 / 招式 / 资源 / 属性）
    SkillChainView.cs  技能连段编排（队列 + 依次释放）
    CompletionView.cs  一键全收集（进度 + 结果弹窗）
    HotkeyPickerView.cs 快捷键中心（唤出 / 隐藏、一键生成怪物）
    DiagnosticsView.cs 连接诊断（环境 / 能力 / 12 个目录的读取结果）
    OverlayService.cs  小地图 / 透视的驱动与轮询
    OverlayWindows.cs  贴在游戏画面上的透明悬浮层
    EspView.cs / MinimapView.cs / UiKit.cs / ListDetailGrid.cs / SwitchFeedback.cs / ISearchablePage.cs
  Models/              功能清单解析、状态模型、id→中文名映射（FeatureVm / AttributeCatalog / CatalogNames / NumericInput）
  Data/PBZFeatures.json   功能表（76 项：id / 标题 / 分类 / 类型 / 默认值）
  Data/PBZAttributes.json 属性表（223 项：id / 中文名 / 分类）
  Data/PBZBridge.dll      运行模块二进制，打包时内嵌进 exe（已入库）
```

## 技术说明

### 通信协议

命名管道 `\\.\pipe\ChuwuPBZ_v1_<游戏PID>`，每帧 = 4 字节小端长度 + UTF-8 JSON；每个请求自动附加 `requestId` / `session` / `clientPid`，响应带回同一个 `session`。

常用指令：

| 指令 | 说明 |
|---|---|
| `hello` / `capabilities` | 握手与能力（76 项状态、角色、地图、坐标） |
| `feature{id,enabled,value}` | 开关某一项功能，`value` 为数值型功能的参数 |
| `collection_step{job}` | 收集类功能的分步执行 |
| `catalog{type}` | 目录：`items` / `inventory` / `enemies` / `locations` / `bells` / `markers` / `dead_enemies` |
| `grant_items{ids,count}` / `inventory_change{id,snapshot,delete,value}` | 添加物品 / 改数量或删除 |
| `spawn{id,count,distance,friendly}` + `spawn_status{batch}` | 生成怪物 |
| `position` / `teleport{world,position}` / `collection_locate{id,travel}` | 位置读取与传送 |
| `completion.plan/begin/step/cancel` | 一键全收集（`job` 是数字，必须原样回传） |
| `minimap.configure/frame/travel_target` | 小地图（帧里含玩家 uv、标记 uv、朝向、层数） |
| `esp.configure/frame/status` | 透视（帧里含 `left/top/right/bottom/label` 屏幕坐标） |

### 进程交互

与游戏的交互走标准远程线程方式：`OpenProcess` + `VirtualAllocEx` + `WriteProcessMemory` + `CreateRemoteThread`。

「添加物品 / 生成怪物 / 一键全收集」这几项在游戏侧带功能校验，程序在连接时会把该判定入口在游戏进程内存里改成恒真——只改内存、不动磁盘文件，游戏重启后重新生效一次即可；若运行环境不匹配，会先校验字节特征再决定是否修改，不匹配就跳过并在日志里说明。

### 界面实现要点

- 无边框窗口用 `WindowStyle=None` + `AllowsTransparency`；拖动区域必须是 `Background="Transparent"` 的容器（`null` 背景不参与命中测试）。
- 卡片开关用 `IsChecked` 双向绑定 + `PropertyChanged`，而不是 `Click`（`Click` 不会被键盘 / UIA 触发）。
- 悬浮层是 `Topmost` + `WS_EX_TRANSPARENT` 的透明窗，按游戏客户区物理像素定位、内容做 `1/dpi` 缩放，使 1 个布局单位等于 1 物理像素；修改器窗口在前台时自动隐藏。
- 透视用「150ms 拉帧 + 每帧向目标位置插值 + 元素按 id 复用」，避免位置跳变。

## 来源与致谢

本仓库 fork 自 **[Kuuga-913/pzb-trainer](https://github.com/Kuuga-913/pzb-trainer)**（作者 [Kuuga-913](https://github.com/Kuuga-913)，B 站账号 **KuugaOOO**），MIT 协议。

上游提供了这个修改器的全部基础：WPF 界面与交互框架、命名管道协议与指令集、进程交互与注入、76 项功能开关与 14 个目录工具页、游戏内小地图与透视、使用说明与首次使用文档，以及针对游戏各版本的持续适配。**没有这些工作，本仓库无从谈起，感谢原作者的开源。**

本仓库在上游基础上的二次开发：

- **打包流程**：新增 [pack.ps1](pack.ps1)，把「自带 .NET 运行时 + 内嵌运行模块」固化成默认，并加四项产物自检（只允许单个 exe、单文件 bundle、运行时与 WPF 原生库、内嵌模块 SHA-256），修掉点击 exe 提示缺少运行依赖的问题；
- **发布流程**：改为推 `v*` tag 触发 Actions、产物直接上传 Release，不再保留 workflow artifact，只保留最新 3 个版本；
- **版本管理**：版本号唯一来源改为 git tag，去掉写死的 `AssemblyVersion` / `FileVersion`；
- **交互修复**：设置恢复、连段取消、快捷键误触、开关加载反馈、窄窗列表与跨分类搜索。

上游的 MIT 授权与版权声明原样保留：[LICENSE](LICENSE) 里的 `Copyright (c) 2026 Kuuga-913`、[NOTICE.md](NOTICE.md) 里的第三方内容说明。本仓库的改动同样以 MIT 协议发布。

## 免责声明

- 仅用于**单人离线**模式，请勿用于联机、排行榜或任何涉及其他玩家的场景。
- 会写存档的功能（添加物品 / 改数量 / 删除 / 一键全收集）关闭程序后不会撤销，**使用前请自行备份存档**。
- 本项目与游戏开发商、发行商无任何关联，未获其背书或授权；游戏名称与游戏内文本的权利归其各自权利人所有。
- 使用本工具产生的一切后果由使用者自行承担。

## License

代码以 MIT 协议开源，详见 [LICENSE](LICENSE)。第三方内容不在授权范围内，见 [NOTICE.md](NOTICE.md)。
