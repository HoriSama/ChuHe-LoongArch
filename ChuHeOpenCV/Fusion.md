# 楚河寻宝 · OpenCV 龙芯融合版

**V3.5 监测与比赛回放**　[实时监测](StartLiveReplay.cmd) · [打开录像库](OpenReplays.cmd) · [直接查看 155 号实录](Build/Captures/Replays/20261216-013006-8348401-155/index.html) · [使用说明](Replay.md)。联合仿真单局自动录制，F8 查看，F9 停录或重启录制。

**V3.4 龙芯 C++ OpenCV**　[双窗口启动](StartDualLoongCV.cmd) · [单窗口启动](StartLoongCV.cmd) · [识别与开发路线](LoongCV.md) · [24 局对照](Logs/LoongCV.html)。用这两个新入口时，按 5 使用客机视觉，F4 默认龙芯闭环。下文原有 C# 和 Python 入口保持原行为。

[C# 双窗](StartDualCSharp.cmd) 和 [OpenCV 双窗](StartDualFusion.cmd) 同时打开比赛与[底盘监测](Chassis.md)。[查看两种模式的同步截图](DualPreview.html)。也可用 [StartChassis.cmd](StartChassis.cmd) 独立测试四轮、调整 PID 和导出 CSV。

在本目录双击 StartFusion.cmd 启动 Python OpenCV 和 QEMU。双击 StartCSharpFusion.cmd 从 C# 视觉模式开始。两者可在单局按 5、6 切换，切换后回到本局发车位。首次启动等待固件和 Python 就绪。关闭播放器后等命令行退出再开下一局。不要同时运行旧版。若右下角显示 FAULT，关闭本局，检查 Logs 内同编号 Unity 和 Loong 日志。单独打开 Build/ChuHe.exe、StartOpenCV.cmd 或编辑器 Play 会采用原版动力学。

- 5 为 C# 视觉，6 为 Python OpenCV。F3 配置棋子和信标范围。F4 打开算法批测，按 5 或 6 选算法，设置局数和时限，点击开始。按 Esc 返回。Build/Captures/Batch 下每组输出 report.html、results.csv 和 settings.json。
- M 随机场地，N 重排，R 同图重试，P 暂停，空格退出自动控制并制动。其余操作见 README.md。原项目 Windows 预览程序未打包进此副本，使用重新构建的 Unity 播放器。
- 单局用原工程的相机、地图、计分与算法，QEMU 通过 UDP 18623 执行 10 ms 仿真步长的轮速 PID。原 TCP 9321 保留。OpenCV 运行在 Windows Python，C# 在 Unity，客机仅接收速度目标、轮脉冲、陀螺仪和前向 TOF 等，不接收真实场地坐标。F4 默认使用本机动力学，点“快速仿真  本机”切换到“龙芯闭环  单路”即可用同一个 QEMU 实例逐局运行。启动每局重置轮速、积分和里程计基准。返回单局后从暂停处继续，轮速从零重新建立。
- 保持项目在上一级 outputs 内的相对位置。Fusion/servo.cpp 引用上级 src/control.hpp，BuildServo.cmd 交叉编译。BuildUnity.cmd 重新构建播放器。虚拟机沿用上级 Alpine，使用临时写层。未覆盖旧融合版。
- TestFusion.cmd 运行 Python 单测、两种视觉联调、故障检查、原 C# 回归。联调自动暂停恢复，并各以种子 43 做一局 4 秒批测验证报表。短局按预设时限结束，CSV 的 timeout 是预期结果。单局闭环测试在退出 F4 后额外推进至少 500 步，确认定位和运动后主动退出，不代表全程完赛。
- Logs/sources.txt 对照压缩包源码；Logs/cv-unit.txt、regression.txt、final-cv.txt、repeat-cv.txt、final-csharp.txt、safety.txt 分别记录各项实测。新版保留自带的六个新增 C# 模块及全部 Python 算法，OpenCvDriver.cs 增加退出时的 Python 清理。单局桥接在 Lab.cs、Trial.cs 与新增 LoongDrive.cs 中。


## V3.0 与 V3.1 第二轮更新

[交互式同图报告](Logs/final12-comparison.html) 可切换全程、探索、夺宝、裁判成绩和里程。[验收记录与分阶段计时](Validation.md) 包括本机同图对比、QEMU 批测、默认单局与复测方法。

- 单局按 F5 开关单独的随车监测窗，F7 进入完整调试页。在副窗或调试页按 F6 导出采样。FL、FR、RL、RR 依次是左前、右前、左后、右后。目标是加减速限幅前的轮缘线速度，模型是模拟电机轮缘线速度，单位 m/s。PWM 正负表示方向，范围为 ±1000。Encoder 是采样时累计脉冲。RTT 和 Peak RTT 以毫秒计，表示主机等待一次 UDP 往返的耗时和本次连接峰值。
- 100 Hz 指仿真步频，每步 10 ms。板端用编码器增量反馈，速度给定每步最多变化 0.052 m/s。模拟电机时间常数 48 ms，四轮采用不同负载，默认轮程系数 0.997。轮速与轮程参数需要在真实车上重新标定。
- F4 的本机模式适合比较路线，OpenCV 最多并发四路。龙芯模式复用一台虚拟机，一次只跑一局。结果中的驾驶算法带有 / LA464 才表示这一局接入了虚拟机。建议选择 640 px 原图。结果页的 CSV 和 HTML 分别列出探索和夺宝阶段时间。出现通信故障后制动并暂停，查 Logs 下同号的 Unity 和 Loong 日志后关闭再打开。
- 在本目录运行 TestBoardBatch.cmd 会顺序跑 C#、OpenCV，各 6 局，起始种子 43，每局上限 90 仿真秒。可用环境变量 CHUHE_N 和 CHUHE_SEED 调整。验收按默认规则检查完赛、压灯数、罚时及种子完整性。TestBoardSafety.cmd 单独测试客机异常停车。TestFullRace.cmd 复测 OpenCV 默认场，另可执行 `python launch.py audit` 复测 C#。
- 旧版源码备份见 V31-before.zip。不要将单独的播放器复制出去运行联合仿真。应保留 Clients、Fusion 和上级 vm、src 及启动脚本。原有 Unity 工程与 QEMU 安装未改动。

## 早期 OpenCV 修复记录

StartFusion.cmd 默认进入 6 OpenCV。使用编码器差分估计云台下方的车身航向，单局启动时按 LoongDrive 的 0.997 系数标定轮程。未读清时对准观察 0.24 秒，含旋转最多等待 1.45 秒，暂避该视角 4 秒并重规划。保留未知格的避障约束。数码管按投影位置附近的黑窗与七段联合匹配，低置信度拒读，界面显示要求相同灯盘在 180 ms 内至少两帧一致。

TestFullRace.cmd 运行默认场地的 OpenCV + QEMU 完整单局，完成后自动关机。仅测试模式记录 REF（灯盘显示变化）、READ（视觉确认结果）、AUDIT_END（裁判结果），日志不回传给算法。因图像与裁判切换存在时差，review 需要结合帧号复核。结果见 Logs/nav-results.txt。两次默认场地均访问并压完 6 灯，34.66 和 34.77 仿真秒，碰撞和违规均为 0。匹配次数包含重复帧，未涵盖所有随机场地。Logs/nav-offsets.txt 每行数据依次为正确、拒读、误读；只用两张实拍仿真帧，对估计位置施加 ±2.5 mm 网格偏移。TestFusion.cmd 包含 15 项 Python 回归检查。这些数字为首轮历史记录。第二轮也更新了 C# 视觉与控制，当前结果见上方验收记录。
