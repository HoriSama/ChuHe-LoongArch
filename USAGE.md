# 操作与开发

在 ChuHeOpenCV 目录中双击 StartDualLoongCV.cmd。默认启用[龙芯整帧图像处理](ChuHeOpenCV/FullRGB.md)。主窗查看比赛，副窗监测底盘。等待 Linux 和视觉链路就绪再发车。同一时刻只运行一个联仿实例。

运行 TestFullRGB.cmd 会依次执行单测和 20 场联仿对照，请先退出主程序。结果位于 ChuHeOpenCV/Logs/MissionReport-*/rgb.csv。

| 操作 | 作用 |
| --- | --- |
| 5 | 龙芯自主比赛 |
| F1 → 成像 | 循环切换标准、弱光噪声、过曝眩光、运动模糊、局部遮挡和综合干扰 |
| F3 | 设置地图，支持普通图和 A 系列将位 |
| F4 | 进入批测，选择龙芯闭环和 5 |
| F5 / F7 | 切换副窗 / 调试底盘 |
| F8 / F9 | 打开回放 / 切换录制 |
| F10 | 请求停车重定位，持续推将和驶离期间禁用 |
| P / 空格 | 暂停 / 制动 |
| M / R | 随机地图 / 本图重试 |

## 联仿性能测量

v3.15 默认自动选择无损图像编码。日常使用仍然双击 StartDualLoongCV.cmd 或 StartMixedCamera.cmd。退出仿真后运行 TestPerformance.cmd，程序依次跑六种 317 号场景，与 Runtime 内保存的旧版基线比较。打开 Logs/Performance-*/index.html 切换图像载荷、客机处理、图像往返与实际用时。跨电脑和跨时段对比会受机器负载影响，严格对照请用[同机交替测试](ChuHeOpenCV/Performance.md)。

## 摄像头压力测试

双击 StartMixedCamera.cmd 可直接以综合干扰模式启动双窗口。F2 单独开关镜头畸变、暗角及颗粒，能和成像场景叠加。请在发车前选好场景，F4 批测在启动时复制当前设置。运行中换场景会保留已经建立的地图，完整对照请重新发车。

退出仿真后双击 TestImaging.cmd，按场景自动启动六场 317 号比赛。打开 Logs/Imaging-*/index.html 核对完赛、补偿和确认读数。详见[相机测试说明](ChuHeOpenCV/Imaging.md)。

## 随机地图压力测试

退出比赛后双击 TestStress.cmd，进入控制中心。混合模式的场数按每个系列分别计算，填 100 即普通图和 A 系列各 100 张。点“开始测试”才会运行。暂停、停止会等待当前图结束。可在“历史与复测”中选择记录重跑，也可按 Ctrl 选两条记录比较通过率。在 Logs/Stress316 新生成的目录打开 index.html，可筛选“仅失败”并点击“现场”。复测指定地图可用 `TestStress.cmd --maps 361767927 A363320080`。用 `TestStress.cmd --retry Logs/Stress316/suite` 按原测试层复测本版发现的六张图。旧记录会保留，详见[压力测试说明](ChuHeOpenCV/Stress.md)。

## 推荐实验

使用 StartDarkTransit.cmd 打开 317 号地图。寻宝与擒将可以连续经过暗灯。夺宝期间每次灭灯后只允许经过一盏暗灯，直到下次灭灯。重定位时保留已用额度。DemoRecovery.cmd 是人为注入故障的演示。

整帧验收使用 TestFullRGB.cmd，任务专项使用 TestLoongMission.cmd。单独测试可使用 TestLoongPose.cmd、TestLoongMap.cmd、TestLoongPlanner.cmd。报告生成在 Logs 下，录像在 Build/Captures/Replays，批测在 Build/Captures/Batch。

## 发布更新

在 Git 仓库修改版本文件 VERSION 和 RELEASE.md，更新文档，完成相应构建和测试。审查 git status 后提交所需文件并创建对应的带注释标签。在仓库根执行 `python -B -X utf8 ReleaseTools/pack.py` 生成新版本的附件和校验清单，随后运行 PublishPrivate.cmd。源码包本身不包含 Git 历史。

发布程序只接受预设账号及私库，检查标签和工作区，原子推送 main 和标签。附件经过 SHA-256 校验后才发布草稿。中断后可重试相同版本，不会强制推送或替换已发布的文件。更新版本时不要复用已发布的标签。
