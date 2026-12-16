# 操作与开发

在 ChuHeOpenCV 目录中双击 StartDualLoongCV.cmd。主窗查看比赛，副窗监测底盘。等待 Linux 和视觉链路就绪再发车。同一时刻只运行一个联仿实例。

| 操作 | 作用 |
| --- | --- |
| 5 | 龙芯自主比赛 |
| F3 | 设置地图，支持普通图和 A 系列将位 |
| F4 | 进入批测，选择龙芯闭环和 5 |
| F5 / F7 | 切换副窗 / 调试底盘 |
| F8 / F9 | 打开回放 / 切换录制 |
| F10 | 请求停车重定位，持续推将和驶离期间禁用 |
| P / 空格 | 暂停 / 制动 |
| M / R | 随机地图 / 本图重试 |

## 推荐实验

使用 StartDarkTransit.cmd 打开 317 号地图。寻宝与擒将可以连续经过暗灯。夺宝期间每次灭灯后只允许经过一盏暗灯，直到下次灭灯。重定位时保留已用额度。DemoRecovery.cmd 是人为注入故障的演示。

完整验收运行 TestLoongMission.cmd。单独测试可使用 TestLoongPose.cmd、TestLoongMap.cmd、TestLoongPlanner.cmd。报告生成在 Logs 下，录像在 Build/Captures/Replays，批测在 Build/Captures/Batch。

## 发布更新

在 Git 仓库修改版本文件 VERSION 和 RELEASE.md，更新文档，完成相应构建和测试。审查 git status 后提交所需文件并创建对应的带注释标签。在仓库根执行 `python -B -X utf8 ReleaseTools/pack.py` 生成新版本的附件和校验清单，随后运行 PublishPrivate.cmd。源码包本身不包含 Git 历史。

发布程序只接受预设账号及私库，检查标签和工作区，原子推送 main 和标签。附件经过 SHA-256 校验后才发布草稿。中断后可重试相同版本，不会强制推送或替换已发布的文件。更新版本时不要复用已发布的标签。
