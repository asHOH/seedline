# 不歪种神器 (Seedline)

[English](README.md)

《杀戮尖塔2》模组，让同一种子在不同路线和决策下仍有相近的奖励、选择与战斗挑战。和朋友分享爽种、复盘断连胜的那一局，或在同种竞技中公平地一较高下。

Seedline 将无关的随机效果分开。例如，一场战斗中多洗一次牌，不会改变下一场战斗的起手。

## 玩法变化

- **不读档（NoSL）** — 日常游玩和连胜时，基本察觉不到概率调整。
- **存读档（SL）** — 改打另一张完全相同的打击，不会改变未升级坚毅的消耗目标。读档后不打出发现，也不能把它的好选项留到后续战斗。

详见[玩法变化细则](design/DESIGN.zh-CN.md#共享原版偏差)。

## 支持环境

需要塔2 **v0.115.0+**。支持 Windows。macOS（Apple 芯片和 Intel 芯片）为实验性支持，尚未在 Mac 上实测。游玩前请查看[模组兼容性](docs/compatibility.md)。

**安卓为实验性支持。** 已在 MuMu 模拟器（Android 12）上使用 [Sts2MobileLauncher](https://github.com/ModinMobileSTS/Sts2MobileLauncher) v0.1.15、兼容包 0.8.1 和塔2 v0.115.0 测试，尚未在真机上测试。

- **单人模式** — 支持标准和恐惧模式。自定义对局可任意组合飞行、嗜杀成性、身患绝症、暗夜惊魂、点金手、精英猎手、各角色卡牌、囤积癖和选牌。
- **不生效的模式** — 多人、极速、每日挑战及含其他自定义调整项的对局。联机好友无需安装。

## 安装

电脑端推荐在 [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3843171761)订阅。手动安装时，关闭游戏，将[最新发布](https://github.com/asHOH/seedline/releases/latest)的 `Seedline-<version>.zip` 中的 `Seedline` 文件夹解压到 `mods`。

- **Windows** — `SlayTheSpire2.exe` 同级的 `mods` 文件夹。
- **macOS** — 在访达中右击 `SlayTheSpire2.app`，选择**显示包内容**，打开 `Contents/MacOS/mods`。

**安卓**端下载[最新版 ZIP](https://github.com/asHOH/seedline/releases/latest)，无需解压。在 Sts2MobileLauncher 中使用单独的配置，选择**模组 → 导入 MOD**，选中 ZIP，然后打开**允许加载 MOD** 和 Seedline 的开关。

## 开局

- **解锁** — 本局开放全部内容，不改变存档解锁进度或进阶上限。勾选**不再提示**，即可为当前存档关闭此提示。
- **指定种子** — 右击**开始**，可仅在本局停用 Seedline。如果曾在未启用 Seedline 时玩过这个种子，也可右击提示中的**启用不歪种神器**。

## 对局历史

- **[分享对局](docs/history-comparison.md#share-runs)** — 导出对局时会附带可用的存档点，也可导入好友的对局进行路线对比或复盘。导入的对局不计入个人历史和统计。
- **细看 / 对比** — 打开已结束且超过第一层的 Seedline 对局，可选择**单局查看**，或从各存档及导入的对局中选择[符合条件的同种对局](docs/history-comparison.md#partner-selection)进行对比。点击任一侧可更换对局。
- **路线** — 将鼠标悬停在爱心图标上可查看[生命走势](docs/history-comparison.md#hp-trends)，悬停在计时器图标上可查看[每层用时](docs/history-comparison.md#time-per-floor)。
- **[决策对比](docs/history-comparison.md#decisions-and-rewards)（实验性）** — 选中两局后，可切换**卡牌**、**药水**和**房间与奖励**，对比选项、选择和结果。这三页与[状态](docs/history-comparison.md#route-and-inventory)页（牌组和遗物）共用**只看差异**开关。
- **房间详情** — 左击房间查看进入时的牌组和遗物，双击固定详情。在此处或对局历史中右击房间，可从该房间的存档点开始复盘。
- **[复盘](docs/history-comparison.md#play-again)** — 从头复盘时，可选择**不保存**，也可指定一个存档保留复盘局。
- **局内地图** — 随机种子也能[从房间复盘…](docs/history-comparison.md#replay-from-a-floor)。可临时复盘而不保存，也可保存到其他存档。对照路线时，开启**显示完整路线**可查看本幕后续路线。

**设置 → 游戏设置 → 不歪种神器 → 恢复提示** 可重新显示当前存档的「本局开放全部内容」和原版种子提示，并清除默认复盘存档的选择。

原版对局可用[种子复盘（SeedReview）](https://github.com/938936/Sts2-SeedReview)等模组复盘。

## 存档与问题反馈

- 对局中途更改模组前，请先查看[存档兼容性](docs/compatibility.md#saves)。
- 请在 [Steam 创意工坊讨论区](https://steamcommunity.com/sharedfiles/filedetails/discussions/3843171761/)或 QQ 群 **609823795** 说明复现步骤。**请通过 QQ 将诊断报告 ZIP 私信给维护者。** 对比界面和对局中导出的报告包含截图。
  - **双局对比** — 选中楼层或固定房间，再点击右上角的**导出诊断报告**。
  - **其他问题** — 在**设置 → 游戏设置**中，点击**不歪种神器**旁的**导出诊断报告**。
  - **安卓** — 若文件管理器没有打开，在启动器中选择**游戏 → 浏览文件**，长按根目录下的 `BugReport-Seedline-…zip`，选择**导出**。

## 进一步了解

[玩法设计](design/DESIGN.zh-CN.md) · [开发](docs/development.md) · [研究](research/README.md) · [MIT 许可证](LICENSE)

猫粮杯是防歪种的先驱。Seedline 在此基础上扩大覆盖范围，注重保留原版概率。欢迎提出设计建议，每条被采纳的建议悬赏 100 元（[卡牌排序](design/CARD_ORDER.zh-CN.md)除外）。
