# DefectLax

《空洞骑士：丝之歌》的生质拉克斯外观模组。开战时，标题变成「故障机器人」，黄铜机壳下的镜片随原版动作亮起。五种充能球分别对应五类招式，保留原来的预警、弹道、碰撞和伤害。

[下载 v0.3.2 安装包](https://github.com/Constellllation/DefectLax/releases/download/v0.3.2/DefectLax-v0.3.2.zip) · [版本说明](https://github.com/Constellllation/DefectLax/releases/tag/v0.3.2)

![故障机器人开场画面预演](docs/opening.png)

*上图是按动作图层制作的开场预演。游戏内使用原版标题字体、位置和淡入淡出。*

## 安装与卸载

适用于 Windows Steam 版《空洞骑士：丝之歌》。开发和测试使用游戏 build 27278562 与 BepInEx 5.4.23.3。请先在游戏目录安装 BepInEx 5。安装包不含加载器、游戏文件或存档。

1. 退出游戏。如已装旧版，先用旧安装包中的 `Uninstall.cmd` 卸载。
2. 从 [Releases](https://github.com/Constellllation/DefectLax/releases/latest) 下载 `DefectLax-v0.3.2.zip`，完整解压到游戏目录以外的位置。
3. 双击 `Install.cmd`，核对游戏目录。选择 **1** 只安装文件，选择 **2** 同时启用 BepInEx。启用加载器会加载目录中其他可用的插件。
4. 正常启动游戏，进入生质拉克斯战。模组只在该战斗房间生效。要卸载，退出游戏后双击同一安装包中的 `Uninstall.cmd`。

也可以将解压后的 `BepInEx/plugins/DefectLax` 复制到游戏的同名位置。手动安装需要自行启用 BepInEx，卸载时移走该插件目录。

## 招式与外观

| 原招式 | 对应的充能球 |
| --- | --- |
| 范围放电、冲刺拖尾 | 闪电 |
| 长条形追踪弹及白色变体 | 玻璃 |
| 场地中的生命果实 | 冰霜 |
| 生命果实爆炸时的射弹 | 等离子 |
| 大小两种伤害落石 | 黑暗 |

二阶段另有两组散射默认使用闪电球。可在首次运行并退出游戏后，编辑 `BepInEx/config/local.defect.plasmalax.cfg` 中的 `[Skin]` 设置。以下开关默认都为 `true`，改为 `false` 后重启生效。

| 开关 | 控制内容 |
| --- | --- |
| `Enabled` | 整个模组 |
| `Body` | 本体外观和开场主标题 |
| `Orbs` | 招式贴图与落石 |
| `SpurtAsLightning` | 二阶段两组散射的闪电外观 |

## v0.3.2 的变化

开场标题兼容普通模式和显示支持者名单的模式。头部下沉时由领口挡住面甲下缘。冰霜球改为各帧独立绘制，避免原果实的图集参数导致花屏。两种落石现在显示黑暗球，保留落点预警和破碎效果。

![冰霜球修复与两种落石的 Unity 隔离渲染对照](docs/orbs.png)

![下潜动作最后三帧的图层遮挡对照](docs/collar.png)

在独立 Unity 环境中验证了贴图加载、标题查表、落石复用与离场还原。冰霜球在同一组 76 次渲染取样中，旧版有 22 次异常，新版全部正常。测试没有覆盖完整存档中的 Boss 战。

## 从源码编译

需要 Windows、PowerShell、.NET Framework 4.x 编译器、本地游戏和 BepInEx 5。将下方路径改为包含 `Hollow Knight Silksong.exe` 的目录，在仓库根目录执行。

```powershell
.\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\Hollow Knight Silksong'
```

构建结果位于 `dist`。运行时逻辑见 [Plugin.cs](src/Plugin.cs)，场景和对象匹配规则见 [Targets.cs](src/Targets.cs)。`Art` 已包含编译和运行所需的九张成品贴图，无需重新生成美术。

## 素材说明

这是非官方玩家模组。故障机器人和充能球的造型参考《杀戮尖塔 2》，本体使用经过调整的生成美术，充能球由动画采样制作。仓库仅保留模组使用的成品图和预览，不包含原始游戏素材包、游戏程序集或音乐。
