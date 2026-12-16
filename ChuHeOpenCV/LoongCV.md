# 楚河寻宝 V3.4 · 龙芯 C++ OpenCV

**V3.6 探索与夺宝**　[龙芯双窗](StartDualLoongCV.cmd) · [借道演示](StartDarkTransit.cmd) · [124 图对照](Logs/V36/index.html) · [317 号回放](Build/Captures/Replays/20261216-024225-8282803-317/index.html#t=20.92) · [规则、指标与复测](Navigation.md)。比赛页可查看本次、上次及累计暗灯次数，F8 可查每次灭灯前的经过次数。

**V3.5 监测与比赛回放**　[实时监测](StartLiveReplay.cmd) · [打开录像库](OpenReplays.cmd) · [直接查看 155 号实录](Build/Captures/Replays/20261216-013006-8348401-155/index.html) · [使用说明](Replay.md)。联合仿真单局自动录制，F8 查看，F9 停录或重启录制。

[双窗口启动](StartDualLoongCV.cmd)　[单窗口启动](StartLoongCV.cmd)　[24 局分段对照](Logs/LoongCV.html)　[实测与开发顺序](Roadmap.md)

## 运行

在当前目录双击 **StartDualLoongCV.cmd**。等待 Linux 启动并显示“龙芯 CV”。主窗口看比赛，副窗口看四轮。F5 开关副窗，F7 调试底盘，P 暂停，R 同图重试，M 随机，空格制动。退出播放器后等待命令窗口自行关闭再启动下一局。各模式共用端口，请勿同时运行。

|入口|5 键|6 键|F4 初始设置|
|---|---|---|---|
|StartLoongCV.cmd / StartDualLoongCV.cmd|客机 C++ OpenCV|Windows Python OpenCV|龙芯闭环|
|StartCSharpFusion.cmd / StartDualCSharp.cmd|Unity C#|Windows Python OpenCV|本机快速|
|StartFusion.cmd / StartDualFusion.cmd|Unity C#|Windows Python OpenCV，启动时选中|本机快速|

新入口中，F4 选择“龙芯闭环”并按 5 才会以 C++ 视觉跑批测，结果应标注 **C++ OpenCV / LA464**。切换到本机快速时，5 使用 C#。Esc 返回单局。单独打开 Build/ChuHe.exe 不会引导客机。独立台架沿用 [StartChassis.cmd](StartChassis.cmd)。[底盘说明](Chassis.md)

## 控制链路与边界

- **Windows / Unity** 生成相机、轮脉冲、陀螺仪、红外与 TOF 等数据，模拟电机和规则。Unity 将车载图像的颜色分类和测量数据送到龙芯，根据返回的位姿和网格几何选出视野内的候选位置，由相机原图采样、裁剪。传出的是相机相对几何、像素和曝光等参数。裁判真值只用于仿真与赛后核对。
- **QEMU / Alpine loongarch64** 运行两个独立 C++ 进程。/cv/vision 执行[发车定位、融合和重定位](LoongPose.md)，并通过 OpenCV 做通道分离、颜色分割、棋子与信标判别、亮灯判定、七段数字识别。/car drive 执行四轮运动控制、轮速反馈、PWM 和保护。型号为 virt-11.2 + LA464 CPU 模型，2 核、1536 MiB。QEMU 延迟不能换算成某款实体板的算力。
- **龙芯建图** 直接使用分类和信标读数，在 180 ms 的窗口内做一致性确认，更新地图、灯序与探访记录。[龙芯规划](LoongPlanner.md)直接读取客机的定位与[地图](LoongMap.md)，生成路线、车体速度与云台转速。[任务阶段和恢复调度](LoongMission.md)由龙芯管理。Windows 负责候选裁剪、显示和评分。车载 C++ 尚不能独自从整帧相机图像完成比赛。
- **识别算法** 在预计窗口中心两轴各 ±3 mm、步距 0.6 mm 的 121 个位置匹配黑边及七段笔画，同时检查窗外的黑色溢出。最优代价不超过 0.82 且与次优差至少 0.19 才输出。首次拒读后对 5×5 以上且不超过 65536 像素的小图尝试一次局部锐化，沿用相同判据。仍不确定时返回 -1，避免把拒读当成末灯数字 0。

[Unity 相机桥](Assets/Scripts/LoongCamera.cs) · [客机识别](Fusion/Vision/vision.cpp) · [视觉投票](Assets/Scripts/VisionPilot.cs) · [定位](Fusion/Vision/localization.hpp) · [车轮控制](Fusion/servo.cpp) · [批测审计](Assets/Scripts/BatchTest.cs)

## 通信与排查

视觉 TCP 仅监听 127.0.0.1 的 18625 端口。QEMU 用户网络由客机连接 10.0.2.2。底盘继续使用 UDP 18623，原相机接口 TCP 9321 保留。所有视觉整数按小端序传输，双方检查顺序号、长度与 CRC32。视觉链路是同步请求，应答超时配置 450 ms，握手等待上限 30 秒。先检查同编号的 Logs/Unity-*.txt 与 Logs/Loong-*.txt。

|消息|内容|
|---|---|
|连接|客机发送 4 字节 LCV1|
|请求|16 字节头含标识、递增序号、负载字节数、候选数。最多 90 个、4 MiB。零候选空包表示正常结束。包末 CRC32 覆盖头和负载|
|定位|候选数字段为 92 时使用 [POS2](LoongPose.md)，与 OpenCV 共用序号和 CRC，另有 POSE_STATS 计时|
|建图|候选数字段为 93 时发送帧信息和候选，客机完成识别与建图并在应答 CRC 前附加 196 字节快照|
|单个候选|112 字节元数据含 8 个 int32 和 10 个 double。随后为 276 个 RGB 加有效性字节的采样点，最后为窗口的连续 RGB 数据。远处可无窗口|
|应答|标识、序号、候选数、处理微秒数各 4 字节。每个结果包含类别、亮灯、数字和分差量化值各 1 字节。255 代表无读数。最后附 CRC32|

正常运行可看到 CV_LINK、CV_FRAME，退出后有 CV_STATS、CV_EXIT、CAR_EXIT=0。CV_STATS 仅统计有候选的请求。mean_guest_ms 对应客机处理，p95_rtt_ms 对应 Unity 发出请求至收到并校验结果的往返时间，不含定位、裁剪和整帧渲染。若出现 CV_STOP 或 FUSION_STOP，停止运行、检查对应日志和端口，再重新启动。故障时不会静默切换成本机识别。

## 环境与重建

沿用已安装的 QEMU、Unity 2022.3.62f3、Python 和原项目工具。已建好独立磁盘 **../vm/vision.qcow2**，从已有开发盘 data.qcow2 复制，未升级 QEMU。使用 Alpine 官方 v3.25 [community](https://dl-cdn.alpinelinux.org/alpine/v3.25/community/loongarch64/) 与 [main](https://dl-cdn.alpinelinux.org/alpine/v3.25/main/loongarch64/) 的 loongarch64 包。25 个包约 96 MB，含 OpenCV 4.13.0-r1 core、imgproc、头文件和依赖，详见 [清单](Fusion/Vision/packages.json) 与 [签名验证记录](Logs/cvsetup.txt)。客机用 apk verify 逐包检查后解到独立 /cv 目录。已有编译器直接使用。

普通跑车、测试与回放采用临时写层。setup、build 写入视觉盘。勿在运行时重建。保留整个 outputs 的相对目录与脚本，单拷贝 Unity 播放器无法独立工作。关机后可复制视觉盘做备份，保留 data.qcow2 与 vm 下启动文件。当前安装无需再次下载。

|操作|项目内入口|
|---|---|
|修改 C++ 后只编译客机|python Fusion/Vision/check.py build|
|同时重建视觉和播放器|[BuildLoongCV.cmd](BuildLoongCV.cmd)|
|数字、偏移、曝光、模糊及默认比赛|[TestLoongCV.cmd](TestLoongCV.cmd)|
|43–54 号地图|[BatchLoongCV.cmd](BatchLoongCV.cmd)|
|单测故障停车|python Fusion/Vision/check.py faults|
|双窗口同步|python launch.py loongcv dual-test|
|批测后返回单局|python launch.py loongcv test board|

如需从现有开发盘重建缺失的视觉盘，先在本目录执行 `python Fusion/Vision/check.py setup`，再执行 `BuildLoongCV.cmd`。setup 会先用包缓存，缺包时会从上述官方站点获取清单内的包，需预先确认下载预算。若已有视觉盘，该命令会更新其中 /cv 的依赖。编译使用 g++ -O2 -std=c++17 并运行自测，成功后才替换 /cv/vision。校验脚本还检查客机退出标志，避免把 QEMU 进程正常关闭误判为编译通过。

另选地图时在 PowerShell 设置环境变量，即可复测另一批地图。

```powershell
$env:CHUHE_SEED = "155"
$env:CHUHE_N = "12"
python launch.py loongcv series
```

原始报表位于 Build/Captures/Batch 下各时间目录。用 `python Fusion/Vision/report.py Logs/Unity-第一组编号.txt Logs/Unity-第二组编号.txt` 生成 Logs/LoongCV.html 和 Logs/LoongCV.csv，需传入实际日志文件名、种子不重复，重跑会更新这两个汇总文件。对照基准固定为 Logs/final12-paired.csv，须保持同规则、同相机设置。
