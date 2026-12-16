# 接入视觉与红外控制

启动 Unity Play 或 Windows 预览，默认监听本机 `127.0.0.1:9321`，一次接受一个 TCP 客户端。手动、演示、迷雾和外部模式均能读取车载观测。按 **3** 后才接受运动控制。**空格** 立即停止并结束外部接管。如果显示 PORT BUSY，可关闭另一个仿真程序，或修改 Setup 的 port 后重新连接。

## Python 全流程和独立转动镜头

按 **6** 或使用 Unity 参数 -opencvPilot 启动集成竞赛。每局建立独立的本地临时端口，启动 Clients/autopilot.py 的 --integrated 模式。控制器只接收下述传感器帧。Python 用每行一个 JSON 同时返回帧号、速度指令、估计位置、90 个交叉点的观测、信标读数与规划路径。详见 [integrated_packet](Clients/autopilot.py) 和 [OpenCvDriver.Reply](Assets/Scripts/OpenCvDriver.cs)。公共端口仍可旁观，竞赛时公共端口的控制指令无效。

[独立 OpenCV 客户端](Clients/OPENCV.md) 使用 3 号模式。Unity 参数 `-externalPilot` 在启动后自动切换外部控制，`-pilotPort 端口号` 指定本机端口。默认值为 9321。

传感器 JSON 另提供 remote_active（允许外部接管）、pan_control（支持独立转动镜头）、cell_m、disc_m、exposure、flash_hz、show_next。这些为接口状态和标定信息。兼容旧版 drive、wheel、stop。新增 `drivepan right forward yaw panRate`，最后一项是相对车身的相机支架角速度，顺时针为正，限速 220 度每秒。旧指令和制动会清除支架角速度。Python 调用 `car.drive_pan(right, forward, pan_rate, yaw=0)` 时底盘转速默认 0。

## 最小 Python 例子

在 `Clients` 文件夹内运行。传输层 `chuhe.py` 只用 Python 标准库。以下示例用 NumPy 整理像素，速度保持为零，便于先检查输入。将 drive 的三个参数换成算法的输出即可。

```python
import numpy as np
from chuhe import Car

with Car() as car:
    while True:
        m, raw = car.recv()
        rgb = np.frombuffer(raw, np.uint8).reshape(m["height"], m["width"], 3)
        front_ir = m["ir"][0]
        front_m = m["tof_m"][0]
        print(m["frame"], m["time_s"], front_ir, front_m, m["enc"])
        car.drive(right=0.0, forward=0.0, yaw=0.0)
```

- `python Clients/chuhe.py` 接收 10 帧，在当前目录保存最后一帧及对应的 JSON。
- `python Clients/vision.py` 显示 RGB 和红色掩膜。选单灯标定后再按 3，加 `--drive` 自动接近。可加 `--port 9321 --frames 100 --save MyRun`。退出前发送 stop。
- `python Clients/replay.py` 离线回放示例，也接受单个录制目录。加 `--check` 检查图像尺寸、传感器范围与数据配对。
- C++ 在 Windows 上运行 `Clients/build_cpp.cmd`。它优先使用本机 Webots 的 MinGW，也支持带 Windows SDK 的 Visual Studio x64 原生工具环境。运行 `Clients/receiver.exe` 读 10 帧。与 Python 一样，只有加 `--drive` 才会发运动指令，最多运行 175 帧。默认端口在 receiver.cpp 中设置。原项目的 `CD.dll` 函数签名与这里的三自由度速度接口不同。

## 一帧数据

服务端按下表依次发送三个区段，连续帧之间没有额外换行。TCP 可能拆包或合包，每个区段都要读足指定字节数。客户端长时间不读取会断线。请持续收帧，耗时推理时可独立开接收线程，只保留最新帧。

| 顺序 | 长度 | 内容 |
| --- | --- | --- |
| 1 | 4 字节 | 无符号小端整数，后续 JSON 的字节数 N |
| 2 | N 字节 | UTF-8 JSON，字段见下表 |
| 3 | width × height × 3 字节 | RGB8，无行填充。首像素是左上角，行向下、列向右。OpenCV 的显示接口需要转为 BGR。 |

| 字段 | 含义 |
| --- | --- |
| frame、time_s | 本进程采集序号、仿真秒。暂停通常停止推帧，回退或重置会让 time_s 减小。帧率受主机影响，用时间戳算采样间隔。 |
| width、height、format | 图像宽、高、RGB8。宽度可设为 160 到 1280 的 8 倍数，画幅 4:3。 |
| camera_m | 镜头相对车心的 [右，上，前] 位置，米。默认 [0, 0.14, 0.073]。 |
| camera_pan_deg | 相机支架相对车身向右的角度。默认 0。三种自动驾驶模式均允许支架转动，camera_m 随之更新。世界镜头航向为 yaw_deg 加 camera_pan_deg。旧数据缺少该字段时按 0 处理。 |
| vfov_deg、pitch_deg | 垂直视场角、下俯角，单位度。默认 62 和 22。 |
| ir | 8 个 0 到 1 的解调强度。顺序为前、右前、右、右后、后、左后、左、左前。红外只来自当前亮盘，圆柱棋子遮挡传播路径，信号不随可见红光的暗相位关闭。选用噪声后零信号可能有底噪。 |
| tof_m | 与 ir 顺序相同。从各方向车体附近发出水平射线到最近圆柱表面，米。最大 1.5，达到上限表示无更近有效目标。棋盘白线、边缘和灯罩不作为测距障碍。 |
| yaw_deg、gyro_dps | 相对初始前方的累计角度、角速度，俯视顺时针为正。 |
| enc | 左前、右前、左后、右后四轮的累计有符号脉冲。每圈 1024，半径 0.030 m。正方向使车向前。 |
| optics、inverse_k1、vignette、grain | 是否启用镜头模型、逆向径向采样系数、暗角系数、亮度扰动幅度。 |

不提供地图、车身绝对坐标、灯号、阶段、灯位、亮灯状态或演示路径。要复盘可同时对照右侧操作台。控制程序可通过轮速积分和航向估计相对位姿。

## 回传控制

一条指令是一行 ASCII，以换行符 LF 结束。小数点用英文点。建议每收到一帧回传一次，只使用最近一条有效指令。断开或超过 0.35 秒实际时间无有效命令，外部模式会制动。

| 指令 | 参数及示例 |
| --- | --- |
| `drive right forward yaw` | 车体坐标的右移 m/s、前进 m/s、顺时针 °/s。例如 `drive 0.05 0.20 -20`。合速度限 1 m/s，转速限 ±250 °/s。 |
| `wheel fl fr rl rr` | 四个轮缘线速度 m/s，轮序同 enc。例如 `wheel -0.1 0.1 0.1 -0.1` 向右横移。 |
| `stop` | 立即停止。再次发送速度可继续。 |

无独立确认包，下一帧读取 enc、yaw_deg、gyro_dps 可检查执行结果。微调、录像或断点调试后，必要时先按空格切回手动，再按 3 重新接管。

## 标定与坐标

设机体系速度为右移 x、前进 z、顺时针角速度 ω（弧度每秒），半轮距加半轴距 L = 0.143 m。理想轮缘速度为

```text
FL = z − x + Lω       FR = z + x − Lω
RL = z + x + Lω       RR = z − x − Lω
```

理想相机无畸变时，像素焦距 fx = fy = height / (2 tan(vfov_deg × π / 360))，主点为 ((width−1)/2, (height−1)/2)。世界坐标 X 向右、Y 向上、Z 向棋盘上方。F2 启用后，以归一化像平面坐标 (u,v) 为输出像素，r² = u² + v²，在原图的 (u,v) × (1 + inverse_k1 × r²) 位置取样，超界填黑，再施加暗角和亮度噪声。该系数用于逆向采样，不能直接当成 OpenCV 的正向 k1。

红外以罩下 12 个采样点近似宽角发射。各点经过向上发光权重、接收朝向、距离衰减和遮挡计算后的平均值乘以 irGain，再限幅为 0 到 1。该值无光功率单位，不应直接当作距离。红光由乳白罩上的四个扩散亮区合成。数码管固定显示的红色笔画不能单独作为亮灯判据。

## 第五节信标标定

灯板和灯罩采用 [v1.1 仿真尺寸](README.md)。图像坐标采样参考 [perception.py](Clients/perception.py)。模型为 13 mm 宽、20 mm 长的数字窗口，四个约 17.3 mm 半径处的内圈亮区经过乳白罩扩散。红光与红外的具体颗位未在照片上标注，当前位置为仿真估计。压灯检测点为另外的四个圆孔。F1 的全盘当前编号与各盘自身编号两种模式均令 `show_next` 为 false，外部程序不能据此获取当前编号。

## 纯视觉控制器

5 键模式的视觉输入为发送到 TCP 的同一份 RGB8 缓冲区，采样顺序为渲染、镜头模拟、读取传感器、识别、发送。切换 V 显示通道不影响它。运动更新每 10 ms 读取量化的四轮编码器，角速度使用最近一次采样的 gyro_dps。旋转镜头使用 camera_pan_deg。控制器不接收 yaw_deg 或 tof_m。

复用控制器时可查看 `Assets/Scripts/VisionPilot.cs`。Frame 接收图像、镜头标定、灯盘参数、相对转角和红外值，Motion 做里程积分，Drive 产生平移和镜头转速。信标判定来自多个灯罩采样点和数码窗发光笔画，数字通过七段编码和多帧确认。模拟器单独计算裁判得分。参见 [纯视觉轨迹](Samples/VisionNavigation.csv) 和 [可拖动时间轴的回放](Samples/VisionReplay.html)。

## 本地寻路 CSV

CSV 只供操作台回看，不参与 TCP 控制。日志保存在 `Captures/Navigation`。示例与回放见 [Unity 日志](Samples/Navigation.csv) 和 [离线回放](Samples/RouteReplay.html)。

| 字段 | 含义 |
| --- | --- |
| time_s、mode、stage、action | 仿真时刻、控制方式、任务阶段与动作。Vision 行的阶段由控制器推断，Done 表示仿真判定完成。 |
| x_m、z_m、yaw_deg、camera_yaw_deg | 棋盘中心为原点。Vision 行使用传感器估计的车心坐标、车体和镜头累计航向，其他模式使用理想值。顺时针为正。 |
| speed_mps、distance_m | 合速度和本次建图起累计行程。 |
| known_nodes、known_beacons | 已观察的交叉点和信标数量。 |
| red_memory、goal_node | 已从画面确认的当前亮盘记忆及行动目标。-1 表示暂无。转向观察时目标可以指向相邻的待观察点。 |
| path_xz_m | 余下计划路径，按行驶顺序排列的 x/z 米坐标对，空格分隔。 |
| observations | 新观测，以空格分隔。0=Empty 表示左下点空闲，White、Black、Beacon 分别表示白棋、黑棋和信标。id5 代表读出自身编号 5，next6 代表读出下一灯 6，next0 表示末灯，red 表示可见亮区，crossed 表示车心接近已知盘心。Vision 使用估计距离 5.2 cm，其他模式为 6 cm。Vision 中的 end 表示复查归零读数。 |
| last_ir_age_s、ir_f 至 ir_fl | 距上一帧采样的秒数和八向红外。与 TCP 同序。首帧到来前留空。 |

交叉点从左下角 0 开始，向右加 1，向上加 9，右上角 89。坐标为 `((编号 % 9 - 4) × cell, (编号整除 9 - 4.5) × cell)`。应用内置回放按时间逐行累积观测，不能用最后一行的状态解释较早的行。

## 修改代码的位置

| 文件 | 内容 |
| --- | --- |
| Assets/Scripts/Trial.cs | 参数、点位、底盘、碰撞、任务阶段与计分 |
| Assets/Scripts/FieldDraw.cs | M 模式下的数量抽取、随机摆放与连通检查 |
| Assets/Scripts/Guide.cs | 建图、传感器与驾驶接口，生成场地时单独检查连通性 |
| Assets/Scripts/Survey.cs、FogSurface.cs | 可见性、RGB 采样和迷雾地图 |
| Assets/Scripts/VisionPilot.cs | 5 键模式的传感器输入、位置估计、像素识别和阶段判断 |
| Assets/Scripts/Navigator.cs | 探索、红外引导复查、路径、曲线和避碰 |
| Assets/Scripts/NavigationLog.cs | 寻路 CSV 记录 |
| Assets/Scripts/Model.cs | 棋盘印刷、圆柱、灯盘、车模的三维网格 |
| Assets/Scripts/Lab.cs、Assets/Editor/LabBuild.cs | Unity 采集、模型生成和构建入口 |
| Assets/Scripts/Optics.cs、Panel.cs | 镜头模型、调试界面与图像处理 |
| Assets/Scripts/Telemetry.cs | 红外、测距、编码器、帧配对、TCP 与录制 |
| PreviewSource | Windows 独立预览的光栅化器和窗口 |
| Tests/Checks.cs | 离线自动回归检查 |

