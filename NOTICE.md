# 第三方内容说明

本仓库包含本项目自己编写的代码（修改器界面、协议客户端、进程交互与悬浮层实现），以及一个打包用的运行时二进制（见下）。

## 不在授权范围内的内容

1. **游戏相关名称与文本**
   `src/PBZTrainer/Data/PBZFeatures.json` 是功能对照表（功能 id、显示名、所属分类、类型、默认值），
   `src/PBZTrainer/Data/PBZAttributes.json` 是属性对照表（属性 id、中文名、分类），
   都用于与本程序交互；其中的游戏内名词与文本权利归游戏开发商 / 发行商所有。

2. **可选的目录数据**
   用于把物品 / 怪物 / 地点的 id 映射成显示名，属于游戏内文本数据，**不包含在本仓库中**。
   如需启用，请自行放入 `src/PBZTrainer/Data/` 后重新编译。

3. **运行模块二进制**
   `src/PBZTrainer/Data/PBZBridge.dll` 不是本项目源码，是打包时要内嵌进 exe 的运行时模块。
   纳入版本库只是为了让本地 `build.cmd` 与 CI 用同一份文件产出同一个包，打包时会校验它的 SHA-256。

   本版采用 [Kuuga-913/pzb-trainer v1.12.09](https://github.com/Kuuga-913/pzb-trainer/releases/tag/v1.12.09) 发布包内的运行模块。
   原始发布包 SHA-256 为 `b0edd578dce071d4be18925e166f51f1790bfcd897a574e14990ccbf282dabaa`，
   内嵌模块 SHA-256 为 `aa2dda7bf33ccde4665ca150a04493b0fa4e27b3bc984f44d0b8db3e71dde765`。

   其中的 [UE4SS 兼容补丁](https://github.com/gmozhigao-boop/pbztrainer-ue4ss-compat)
   由墨汁提供，Copyright (c) 2026 墨汁。该补丁采用 MIT 许可，完整许可条款见随包的 `LICENSE`。

## 与官方的关系

本项目为个人学习性质的互操作性实现，与游戏开发商、发行商均无关联，
未获得其背书或授权。若相关权利人认为有不妥，请通过 Issue 联系，我会及时处理。
