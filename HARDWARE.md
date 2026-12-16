# 从虚拟龙芯到实车

适用代码基线为 v3.16.1，v3.16.2 更新交接文档。**目前已验证的是 Windows + Unity + QEMU。尚无经过实板验证的相机驱动、底盘驱动、实体板启动器或独立车载调度程序。** 下文中板端编译、联网改造及实车验收是实施方案。板卡型号未知，不预设引脚、电压、PWM 频率或总线。

## 先弄清控制链路

```text
当前
Unity 虚拟场地、传感器、时钟、C# 调度与裁判
  ├── TCP 18625 ⇄ QEMU 中的 vision（图像、定位、地图、任务、规划）
  └── UDP 18623 ⇄ QEMU 中的 servo（轮速 PID → PWM → Unity 虚拟电机）

第一步目标
Unity 保留全部虚拟传感器与动力学 ⇄ 可信隔离网络 ⇄ 实体板上的 vision 与 servo
                                                      电机保持断开

第二步目标
真实传感器 → 板端硬件接口 → 时间同步与任务调度 → 视觉、定位、建图和规划
                                                         ↓
编码器反馈 ← 真实底盘 ← 电机驱动与独立停机机制 ← 轮速闭环与限幅
```

LA464 是本项目选择的 QEMU CPU 模型，virt 是虚拟机器平台。实体板要用厂商支持的系统、启动链和设备驱动。不要把 vm/vision.qcow2、vm/linux 或 QEMU 的 UEFI 直接刷入实板。若拿到的是裸机 MCU 或没有 Linux 用户态的控制器，只能先移植适合它的实时控制部分，视觉部分另行确认算力和竞赛允许的硬件。

## 到货登记

给每台车建立单独的标定记录。至少保留板卡型号和修订号、SoC、CPU 架构与 ABI、内存、板载系统版本、内核、编译器、C 库、OpenCV 版本、相机接口与像素格式、云台结构、编码器计数方式、驱动器型号、IMU 与测距/红外安装方向。附实物接线表、厂商手册版本、测试日期、代码提交和标定文件版本。

在已经能正常进入 Linux 的板上进行只读检查。按实际系统可用命令记录输出。缺包时先向板卡维护者确认 SDK 和软件源。

```sh
uname -m
uname -r
cat /etc/os-release
getconf LONG_BIT
g++ --version
g++ -dumpmachine
pkg-config --modversion opencv4
```

若架构、动态加载器或 C 库与虚拟机不同，先选厂商匹配的交叉工具链和 sysroot，或在板上原生编译。Windows 的 BuildServo.cmd 输出 loongarch64-linux-musl 静态程序，BuildLoongCV.cmd 更新的是虚拟盘。两者都没有向实体板部署文件。

## 阶段一　只验证实体板计算能力

将检出的源码按原相对目录复制到板上，保留仓库根 src/control.hpp。在板端已有 C++17、POSIX 接口、pkg-config 和 OpenCV 4 开发包时，可在仓库根尝试以下命令。每次选择新的输出目录，编译失败就先处理错误。以下命令未在真实板卡执行。

```sh
set -eu
out="build/board-$(date +%Y%m%d-%H%M%S)"
mkdir -p "$out"
pkg-config --exists opencv4
g++ -O2 -std=c++17 -ffp-contract=off -Wall -Wextra \
    ChuHeOpenCV/Fusion/Vision/vision.cpp -o "$out/vision" \
    $(pkg-config --cflags --libs opencv4)
g++ -O2 -std=c++17 ChuHeOpenCV/Fusion/servo.cpp -o "$out/servo"
OPENBLAS_NUM_THREADS=1 "$out/vision" --test
```

核对退出码及 CV_UNIT_PASS、POSE_UNIT_PASS、MAP_UNIT_PASS、PLAN_UNIT_PASS、MISSION_UNIT_PASS 等标志。构建参数参见 [vision.sh](ChuHeOpenCV/Fusion/Vision/vision.sh)。servo 没有对应的 --test 入口，默认会尝试联网。完成自测后再进入网络联调。此时没有任何程序能直接驱动实车。

## 阶段二　实体板控制 Unity 虚拟车

以下改造建议放到独立分支。先保留原版 QEMU 作对照。当前的 StartDualLoongCV.cmd 会自动启动 QEMU，不能用它直接连板。

| 位置 | 当前行为 | 联调分支需要实现的改动 |
| --- | --- | --- |
| [launch.py](ChuHeOpenCV/launch.py) | 启动播放器、等待 FUSION_READY、启动 Fusion/linux.py，并收集虚拟机日志 | 单独增加实体板入口。只启动播放器，用现有 -loong、-loongCV、-boardBatch 参数与独立日志路径。跳过 QEMU 启动、等待和客机退出码检查，改收板端日志 |
| [LoongCamera.cs](ChuHeOpenCV/Assets/Scripts/LoongCamera.cs) | TCP 监听 IPAddress.Loopback 的 18625 | 仅在联调模式绑定指定的电脑有线网卡地址，验证来源是预期板卡 |
| [LoongDrive.cs](ChuHeOpenCV/Assets/Scripts/LoongDrive.cs) | UDP 绑定回环 18623，独立台架用 18624，握手后记录对端 | 改用相同网卡，握手前核对板端地址。单独台架和比赛不要混用 |
| [vision.cpp](ChuHeOpenCV/Fusion/Vision/vision.cpp)、[servo.cpp](ChuHeOpenCV/Fusion/servo.cpp) | 两者都主动访问 10.0.2.2，这是 QEMU 用户网络里的宿主地址 | 增加可配置的电脑 IPv4 地址，保留默认 QEMU 模式。保留原参数的 panel、故障测试语义，避免占用同一参数位置 |

例如电脑网卡为 192.168.50.10、板为 192.168.50.20 时，Unity 绑定 .10，板上两个程序都指向 .10。这里只是示例。使用已有可信隔离链路，保持本机默认回环模式。现有 CRC 用于传输校验，没有身份认证。切勿直接对公网开放。遇到网络策略限制请联系设备管理员，避免自行关闭防护。

联调顺序如下。

1. 原版先跑同一编号的普通图和 A 图，保留 Unity 与 Loong 配对日志、地图参数和成绩。两种模式不要同时占用端口。
2. 重建修改后的 Unity 和板端程序。确保没有实车动力输出。先启动电脑端，等 FUSION_READY，再启动实体板上的 vision 和 servo 两个进程。先连视觉再尽快启动底盘，避免一侧长时间空等。
3. 确认 QEMU_LINKED、CV_LINK LA464 等现有握手日志。这些名字是旧代码写死的，不能证明连接的是哪台板。另记录板端 uname、进程日志、对端 IP、构建号，并确认未运行 QEMU。
4. 按 5 跑一局。按消息序号对齐板端与 Unity 日志，核对 RGB、定位、地图、规划和任务计数。观察 T2/T3/T4、暗灯记录、视觉确认数和最大延迟。不同帧率下允许路径有差异。
5. 在虚拟动力学下分别中断视觉和底盘连接，检查故障记录、四路 PWM 归零及重新启动行为。网络异常和未授权板卡均不能继续控制。验收后才进入真实传感器阶段。

### 协议速查

多字节字段按当前小端布局。请求与应答都按对应源文件的长度、序号、CRC32 检查。不要把 [Python 客户端协议](ChuHeOpenCV/PROTOCOL.md) 当成龙芯控制协议。

| 链路 | 现有约定 |
| --- | --- |
| UDP 18623 | servo 先发送序号 0 的 36 字节 Command 握手。Unity 每个仿真步发送 56 字节 Request。顺序为魔数 0x32464843、序号、毫秒、标志、前进、右移、转速、四轮累计计数、陀螺仪、前向测距、CRC。线速度 mm/s，转速和陀螺仪 mrad/s，距离 mm |
| UDP 回包 | Command 魔数 0x31444d43、序号、四路有符号 PWM、状态、故障、CRC。范围 −1000 到 1000。正常状态 1，结束 2。标志 1 重置，2 结束，3 为保活。88 字节 BenchRequest 仅用于台架扩展 |
| TCP 18625 | 板端连接后发送 0x3156434c。请求头四个 uint32 为魔数、序号、载荷长度、类型，尾部 CRC32。92 定位、93 地图、94 规划、95 任务、96 整帧、97 提取观测。每种响应按各自协议解析 |
| 仿真时钟 | 100 Hz 底盘，默认 25 Hz 图像。当前 servo 强制 ms 等于 seq × 10。LoongDrive 等待回包约 250 ms，servo 接收等待 1,500 ms，视觉 TCP 读写超时 450 ms。这些值用于联仿，实车需重新设计期限和独立停机策略 |

细节见 [控制包结构](src/control.hpp)、[定位](ChuHeOpenCV/LoongPose.md)、[建图](ChuHeOpenCV/LoongMap.md)、[规划](ChuHeOpenCV/LoongPlanner.md)、[任务](ChuHeOpenCV/LoongMission.md)、[整帧视觉](ChuHeOpenCV/FullRGB.md)。

## 阶段三　先用实测数据验证算法

准备两条可以切换的输入路径。一路读同一份带时间戳的实测文件，一路读板上驱动。两者调用同一套算法。输出先接记录器，保留原始图像、传感器值和拟输出命令，暂不连接电机。现有 HTML 回放用于查问题，缺少完整原始数据时不能代替传感器录制。

| 数据 | 模拟基线 | 实物要做的检查 |
| --- | --- | --- |
| 编码器 | 左前、右前、左后、右后。轮半径 0.030 m，每轮一圈 1,024 计数 | 分别手转轮子，核对顺序和正负号。计数需包含减速比、解码倍频。以轮端多圈实测校准，记录回绕和断线 |
| 车体 | 车体 x 向右、z 向前，零航向朝场地 +Z，正角从 +Z 转向 +X。麦轮旋转力臂参数 0.143 m | 确认轮子排列和车体坐标。servo.cpp 对横向取负并换算旋转尺度，避免重复翻转。分别验证前进、横移和正转 |
| IMU | 定位 Motion 接口为 °/s，UDP 底盘包为 mrad/s | 静止估计零偏，再转已知角度查比例与方向。传入底盘前将 °/s 乘 π/180 再乘 1000。两条路径不能共用未标单位的整数 |
| TOF 与红外 | 8 个方位，0 号朝前，向右每 45° 一路。定位距离单位 m，底盘仅取前向距离转成 mm。虚拟 TOF 上限 1.5 m，红外为 0–1 归一化强度 | 逐路遮挡或给定已知距离校对索引。记录外参、盲区、环境光和有效性。缺少一路时明确禁用或降级，不能凭空补出有效测量 |
| 摄像头 | 默认 RGB24、640×480、25 Hz，安装高度 0.14 m、俯角 22°、垂直视场 62°。投影还含 0.073 m 前偏 | 用地面已知格点验证投影、图像上下方向、颜色顺序和畸变。OpenCV 常见 BGR 输入需要核对并转换。更换分辨率或裁切后重算内参 |
| 云台 | 观察方向随 pan 转动。发车时多方向扫描 | 测量零位、正方向、行程、转动速度、到位时间和图像采集时刻的角度。固定相机需重做观察与定位扫描，不能仅把 pan 设为零 |
| 驱动 | 四路 PWM 为归一化有符号控制量 | 依据实际驱动器定义映射方向、占空比、制动和使能。仿真增益只作参考，不能直接套用到实车 |

建议先记录一段静止、直行、横移、转弯和推子数据。每条记录保存单调时钟采样时间、序号、单位、有效位、来源和标定版本。可从下表头扩展，原始帧另存，按 frame_id 对齐。

```text
t_ns,seq,fl,fr,rl,rr,gyro_dps,pan_deg,frame_id,tof_valid,ir_valid,mode,fault
```

对缺帧、过期、乱序、计数跳变和设备断开分别回放。记录定位误差、误读、漏检、帧龄、控制周期和停止原因。真实坐标或人工真值只在离线评分时使用。再将测得的轮径误差、打滑和相机参数回填 Unity，重跑相同路线，比较误差是否落在相近范围。

## 阶段四　让板卡脱离 Unity 独立工作

**目前 vision 和 servo 是两个等待上位机请求的服务。** 规划速度由 C# 接收后再发往底盘。直接启动两个可执行文件无法替代这段调度。建议按以下顺序抽取代码，每次替换一个接口。

1. 将 [servo.cpp](ChuHeOpenCV/Fusion/servo.cpp) 的 Servo::step 与 UDP 收发分离，形成可独立测试的四轮控制器。保留模拟协议适配器。实车改为单调时钟与实测 dt，复核测速、积分、微分、斜坡和跳变阈值。原代码中 ×100、0.01、每步 0.052 与每步 0.020 m 都依赖 10 ms 步长。
2. 从 [vision.cpp](ChuHeOpenCV/Fusion/Vision/vision.cpp) 的消息分派中提取本地算法调用。保留 camera::Service、localization::Service、mission::Service、navigation::Service 的状态寿命。对照 [VisionPilot.cs](ChuHeOpenCV/Assets/Scripts/VisionPilot.cs)、[LoongMission.cs](ChuHeOpenCV/Assets/Scripts/LoongMission.cs)、[LoongPlanner.cs](ChuHeOpenCV/Assets/Scripts/LoongPlanner.cs) 还原启动扫描、运动更新、图像事件、观测更新和允许规划的时序。避免在停车或恢复期间重复请求规划。
3. 新增板端入口，建议分为传感器采集、视觉与任务、周期轮控三个部分。采集使用同一时基。视觉积压时优先处理最新有效帧。控制线程只读取完整且未过期的目标，绝不等待下一帧。检查返回的是车体系速度还是地图系速度。现有 PublishPlan 返回车体系速度和云台转速，云台转速与车身角速度分开处理。
4. 推荐以相同接口接入三种后端，分别为文件回放、Unity 仿真、板端硬件。示例接口名为 readSensors、readCamera、setPan、writeMotors 和 stop。初始输出禁用，先用记录器替代 writeMotors。实板如由独立 MCU 执行轮速闭环，上位机只发送带序号与有效期的速度目标，禁止两套速度 PID 同时作用。
5. 所有几何量、传感器外参和电机参数按车号配置。同步核查 [Trial.cs](ChuHeOpenCV/Assets/Scripts/Trial.cs)、[Telemetry.cs](ChuHeOpenCV/Assets/Scripts/Telemetry.cs)、[frame.hpp](ChuHeOpenCV/Fusion/Vision/frame.hpp)、[localization.hpp](ChuHeOpenCV/Fusion/Vision/localization.hpp)、[planner.hpp](ChuHeOpenCV/Fusion/Vision/planner.hpp)、[mission.hpp](ChuHeOpenCV/Fusion/Vision/mission.hpp) 中的常量。尺寸变化也会影响避障、将位接触和车尾离场判断。

## 阶段五　实车验收与回退

| 关卡 | 通过条件 |
| --- | --- |
| 无动力验证 | 上电不自启，指令过期、设备离线、进程退出均进入已定义的停机状态。独立急停可用，恢复连接后需要主动重新使能 |
| 台架单轮 | 按学校实验室规范固定车架，车轮离地，按驱动器手册核对供电和限流。在低输出下逐个验证方向及编码器符号，出现反向反馈立即停机 |
| 四轮联动 | 四轮目标与反馈通道一一对应，低速前后、横移、旋转无异常。记录死区、饱和与各轮响应，重新整定 PID |
| 受控低速场地 | 清空路线并安排能立即停机的观察员。先验证制动、失联、直行与侧滑，再进入单个信标、探索、夺宝和擒将 |
| 整局复测 | 分别验证普通图、复杂将位、连续暗灯、定位丢失和横推离场。按车身实际越线判定，统计最差延迟、停止距离和定位偏差 |

具体电气接线、允许电流、转速与停机期限需要依据实物手册、场地和实测制动距离确定。任一关失败，停止使能，保存日志并退回上一关。保留上一版可用的程序、标定和配置，回退时按同一组恢复。禁止使用 Unity 的裁判真值驱动实车。
