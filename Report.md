# 阶段验收和接口说明

2026-12-15。本机一轮完整回归见 logs/summary.txt。已交付一个可运行的单目标闭环开发基线。

|阶段|实际验证|记录|
|---|---|---|
|环境|QEMU 版本、机型、CPU、已有 IDE、主机工具和存储检查|Environment.md|
|系统|EDK2 启动 Linux 7.3.9-0-lts loongarch64，ext4 挂载，重启持久化，签名包安装|logs/boot.txt、setup.txt、guest.txt|
|存储|qemu-img check、内部快照、独立副本 compare 相同，副本引导编译通过|logs/backup.txt、restore.txt|
|构建|本机 Zig、CMake/CTest，客机 GCC/G++ 15.2、CMake 4.3.4、GDB 16.3、Git 2.56.1、Python 3.14.11。龙芯交叉产物在客机运行，18 个检查均通过|logs/native.txt、cmake.txt、guest.txt|
|运动|Unity 40 步，前进 0.355 m、后退 0.355 m、右移 0.355 m、斜移右 0.359 m 前 0.351 m、旋转 1.314 rad|logs/motion.txt|
|异常|Unity 主控超时、坏包，QEMU 传感器超时、TOF 无效，均验证四路零输出。单测另含 CRC、重放、航向、编码器突跳、视觉量程|logs/faults.txt、watch*.txt、rx*.txt|
|闭环|无窗口与图形两种真实播放器，主控从目标相距约 3.64 m 开始，356 帧到达停车阈值，仿真时间 7.12 s，状态 2、故障 0|logs/loop.txt、graphics.txt、drive.txt、player-*.txt|

## 模块与约定

- src/control.hpp 的 HAL、BoardHAL、Motor、PID、Mecanum、Encoder、IMU、TOF、Vision、Localization、Mapping、Planning、Mission 和 Communication 按类或命名空间分隔。src/main.cpp 提供 Linux SimHAL 和控制循环，src/tests.hpp 提供单元测试。实车接入点是 BoardHAL 的采样和输出回调，尚无实板驱动。
- 车体 x 向前、y 向右、顺时针角速度为正。轮序左前、右前、左后、右后。轮缘线速度依次为 x+y+kw、x-y-kw、x-y+kw、x+y-kw，k 暂定 0.27 m。每轮每米 4000 计数。UnityCar/Assets/River.cs 实现四轮一阶响应，时间常数 0.14 s，空载速度 1.5 m/s，分轮负载 8% 到 11%，滑移 2.5%。车体位移扣除滑移，编码器保留轮转。速度给定每步最多变动 0.03 m/s，PID 含前馈和积分限幅。故障及终点直接停车。
- 定位从局部原点起算，只用轮增量正运动学和 IMU 航向。TOF 端点写入 80×80、每格 0.2 m 的障碍图。规划为搜索、相对视觉趋近和近障反应，未使用全局寻路。地图无闭环校正，打滑会造成里程漂移。Unity 世界坐标仅用于模拟传感器、碰撞和独立验收。

## UDP v1

Unity 仅在宿主 127.0.0.1:18622 监听。QEMU 客机主动向 10.0.2.2:18622 发送序号 0 命令握手。每包小端，末字为无符号 CRC-32/IEEE，覆盖此前全部字节，其余为有符号 32 位整数。帧序从 1 开始。没有绝对位置字段。

|方向|依次排列的字段|
|---|---|
|Unity 到主控，48 字节|0x31534e53、序号、时间 ms、累计编码器×4、连续航向 mrad、前方 TOF mm、目标相对偏角 mrad、目标距离 mm（-1 表示不可见）、CRC|
|主控到 Unity，36 字节|0x31444d43、对应序号、带方向 PWM×4（-1000 至 1000，符号为方向）、状态、故障、CRC|

每往返推进 20 ms 仿真时间，实际墙钟速度受机器负载影响。状态 0 握手或故障停车、1 运行、2 完成。故障 0 正常、1 格式或序号异常、2 传感器或输出异常、4 超时。Unity 等待约 60 ms 会重发，250 ms 无有效控制则清零。主控建立会话后等待 200 ms，失败则发零输出并退出。严格连续序号策略下丢包或重复帧可能导致保护停车，需重启本局。仅实现本机 UDP，未实现 TCP 或远端通信。

## 未完成及实车前置条件

练习场为 8×6 m，棋盘格距 0.56 m，单障碍和单目标。未核实正式赛规、主控型号、尺寸、信标任务和评分，未实现全赛程。当前视觉为视场和遮挡计算出的相对观测，未传输相机像素，未测实际识别率。车体使用平面运动学与简化碰撞，未标定滚子接触、传感器噪声、轮径或驱动死区。未验证实际板卡 ABI、GPIO、PWM、电机驱动和硬件看门狗。客机 OpenCV C++ 库及实车部署仍待完成。QEMU virt 只验证指令集、Linux 与控制逻辑，不复现专用 SoC 外设或实时性能。
