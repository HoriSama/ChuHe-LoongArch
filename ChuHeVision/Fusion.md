# 楚河寻宝 · 视觉与龙芯联合仿真

本目录为 ChuHeVision.zip 的独立工程副本，Unity 2022.3.62f3。保留它在 outputs 下的相对位置，依赖上一级的 src/control.hpp、Zig、Alpine 底盘和 QEMU。无需再次安装。原来的 outputs/Start.cmd 仍启动旧练习场。

## 使用

双击 StartFusion.cmd。先关闭占用本机 TCP 9321、UDP 18623 的仿真程序。Unity 等待 LA464 握手后自动进入 5 纯视觉，右下角显示四轮 PWM。起步先扫描，静止几秒正常。若显示 FAULT，请关闭本局，查看 Logs 中同编号 Unity 和 Loong 日志，重新启动。退出先关播放器，让客机接收停止包并自动关机。QEMU 使用临时写层，客机修改关机后丢弃。

- 空格停车并转手动。WASD 平移，Q/E 转向。P 暂停或继续，B 回退并暂停。回退重置 PID 和速度，不回放电机内部状态。
- 5 重新开始纯视觉。2 演示和 4 迷雾是原项目的辅助模式，可能用到场地真值，不用于验证传感器自主定位。3 允许外部 TCP 控制。N 随机、R 重置、K 录制、J 快照。详见原 README.md、PROTOCOL.md。
- 单独运行 Build/ChuHe.exe 或在 Unity 编辑器打开 Assets/Scenes/ChuHe.unity 时默认保留原动力学。启动脚本添加 -loong 才启用真实 QEMU 闭环。不要同时开两个播放器。
- 改 Fusion/servo.cpp 后运行 BuildServo.cmd。改 Unity 源码后关闭编辑器，运行 BuildUnity.cmd，检查 Logs/fusion-build.txt。测试用 TestFusion.cmd，依次运行图形联调、异常测试和原逻辑回归。仅测试联调用 python launch.py test。原项目逻辑回归用 pwsh -File OriginalTests.ps1，测试临时目录在 Logs 下。

## 数据边界

车载 RGB → 原 VisionPilot / Navigator → 车体目标前进、向右、顺时针角速度 → QEMU 内 Fusion/servo.cpp → 带方向的 PWM → LoongDrive 四轮电机 → Trial 碰撞、灯盘和计分 → 编码器、陀螺仪和下一帧图像。Unity 保留全部视觉和高级规划，C++ 复用原工程的麦轮运动学、PID、CRC 和定位类。视觉定位使用原算法，C++ 同时独立积分局部里程计用于日志，未用它替代视觉地图。客机不接收世界坐标、地图、真值朝向、目标编号或图像。前向 TOF 用于范围检查。电机时间常数 48 ms、每轮负载 6% 至 7.5%、滑移 0.3% 为模拟参数，尚未实车标定。

- 原 TCP 127.0.0.1:9321 继续传送 JSON 和 RGB8 图像、8 路 IR、8 路 TOF 等。Clients/chuhe.py 为原始客户端。
- 新增 UDP 127.0.0.1:18623，虚拟机用 10.0.2.2 访问。步长 10 ms，逐步请求应答，100 Hz 表示仿真时间频率。Unity 等待 250 ms 超时即锁停，主控 1.5 s 等不到帧则发零并退出。暂停心跳不推进仿真。
- 全部字为小端 int32，末字为 uint32 CRC32。Unity 56 字节依次为 0x32464843、序号、步进时钟 ms、标志（0 常规、1 重置、2 退出、3 心跳）、前进/向右 mm/s、顺时针 mrad/s、四路累计脉冲、陀螺仪 mrad/s、前向 TOF mm、CRC。主控 36 字节依次为 0x31444d43、序号、四路有符号 PWM 千分值、状态、故障、CRC。轮序左前右前左后右后，轮半径 30 mm，1024 脉冲/圈，转动臂 143 mm，向右轮速符号为负正正负。

## 验收范围

- Logs/check.txt 和同编号双端日志记录纯视觉联调，1201 步、302 帧、40 已知格、2 已访问点，暂停 2 秒后恢复。原 TCP 同时读取 10 帧 640×480 RGB、编码器、红外和 TOF。测试主动结束时收到四轮零输出，状态 2 代表关闭会话，不代表完成比赛。
- Logs/safety.txt 记录真实 QEMU 前进、右移、旋转符号及损坏 CRC 停车，Unity 实测断联清零。
- Logs/regression.txt 为原 C# 逻辑测试，1782 种组合、100/100 零罚演示、936 个随机布局和 120 次随机演示等。未开启 QEMU 电机。融合模式尚未验证完整赛程、全部随机布局、长期定位漂移及实时性。
