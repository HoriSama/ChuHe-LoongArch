# 楚河寻宝 · Python 视觉与寻路

## 先跑一局

在 Unity 编辑器点击 Play，或运行工程中的 Build/ChuHe.exe。按 **6** 即可进入 OpenCV 竞赛视觉。也可双击 [StartOpenCV.cmd](../StartOpenCV.cmd) 直接启动此模式。Unity 在后台运行同一目录树中的 Python 文件，图像、估计地图、场地俯视和读数都在 Unity 内显示。

- **F3** 设置数量和亮灯规则，**M** 应用随机场地，**N** 保留灯位，**R** 同图重跑。**5** 在相同布局上测试 C#，**6** 重新载入 Python，空格制动。
- 集成模式先使用环境变量 CHUHE_PYTHON 指向的解释器绝对路径，其次使用工程根目录的 .venv/Scripts/python.exe，最后在 PATH 查找 python.exe。启动失败可查看 Clients/Runs 下的 Python 错误日志。
- 仍可单独调试原来的 Python 窗口。手动模式按 R 再按 3，然后双击 ConnectOpenCV.cmd。也可以执行 python -B Clients/autopilot.py --launch --snapshots。独立窗口按 Esc 或 Q 退出。
- 若缺少依赖，在工程根目录运行 `python -m pip install -r Clients/requirements.txt`。开发环境是 Windows，Python 3.14、OpenCV 5.1、NumPy 2.5 和 Pillow 12.3。可视化使用系统自带微软雅黑。无图形界面可在启动 Unity 并按 3 后执行 `python Clients/autopilot.py --headless`。

[启动脚本](../StartOpenCV.cmd) · [连接脚本](../ConnectOpenCV.cmd) · [早亮 12 次的实际回放](../Samples/OpenCVReplay.html)

![实测相机和已知地图](../Samples/OpenCV/red.png)

## 怎样读画面

集成界面见[工程说明](../README.md)。上图为独立调试窗口，左侧是车载 RGB 图像加识别标记，右侧是 Python 从当前及历史观测建立的地图。灰色为未观察，白圆为普通棋子，黑圆为将，绿色环为信标，问号表示编号还不确定。红色标记保留最近确认的亮灯目标，灯灭半周期内仍保留。青色线是估计行驶轨迹，橙色线是规划路线。下方八根条对应车身方向的红外强度。

新版信标使用 0.56 英寸数码管和 20 × 13 mm 开窗。请配套使用同一版本的 Unity 和 Python，以免视觉采样区域错位。信标点亮时数码管默认显示下一灯编号，因此地图上的本灯编号和数码管数字可能不同。数码管读 0 表示末灯。相机候选读数需多帧确认，底部显示稳定后的下一灯。早亮模式有些灯从未在暗态被看到，系统也会用前一盏宣布的编号推断刚刚目视确认的目标，在日志中记为 inferred。

## 修改算法

| 模块 | 入口 | 内容 |
| --- | --- | --- |
| [autopilot.py](autopilot.py) | run | 收包、发车、停车、窗口、CSV 和截图 |
| [perception.py](perception.py) | Camera.begin、localize、observe、digit | 镜头投影、颜色采样、发车位、棋子和信标识别、七段管读数 |
| [pilot.py](pilot.py) | Pilot.step、motion、recognize | 里程积分、红外方向、建图、灯号投票、阶段估计 |
| [planner.py](planner.py) | Planner.plan、search、route、move | 选择视点、八邻域最短路、对角捷径、曲线和底盘控制 |
| [dashboard.py](dashboard.py) | Dashboard.draw | 实时叠加层和地图 |
| [chuhe.py](chuhe.py) | Car.recv、drive_pan | 3 号模式 TCP 客户端 |
| [vision.py](vision.py) | 原单灯示例 | 仅供单灯场景校准，完整控制从 autopilot.py 启动 |

坐标用复数保存，实部是棋盘向右的米数，虚部是向前的米数。方向从正前方顺时针为正。程序依据棋盘尺寸与镜头标定，把附近交叉点及不同高度的采样区域投影到原始 RGB 帧，使用 OpenCV 重采样和颜色差分。只在近处且可读时更新结果。检测红光时排除数码窗，检查外围红色区域。小车先靠边界和九宫斜线匹配发车位，再根据四轮编码器积分。规划器只在已确认可通行的节点上寻路，向未知区域换视角观察。红外方向改变复查顺序，视觉确认后才把目标加入压灯计划。

新版独立转动镜头，车身保持初始朝向。主算法使用 RGB、八向红外、四轮编码器、相机相对角及公开标定参数。不使用 ToF、全局坐标、布局种子、亮灯序列、裁判阶段或真实压灯结果。TCP 的 remote_active 只用于确认是否允许控制。旧版接口没有独立云台指令，会转动车身并使用相对 yaw_deg，建议优先用配套新版。

## 记录与离线验证

每次运行的 `Clients/Runs/日期时间/navigation.csv` 记录估计位置、当前动作、观测变化、压灯估计、下一灯、规划路径和速度指令。在 [回放页面](../Samples/OpenCVReplay.html) 点击“打开 CSV”可查看自测数据，非默认棋盘请修改界面中的格距。独立调试脚本 ConnectOpenCV.cmd 还会保存部分关键帧的原图、对应传感器 JSON 和带标记的窗口截图。使用 Unity 的 K 键可以额外录制连续传感器数据。

在工程根目录执行 `python -B Tests/test_opencv.py`。离线检查覆盖 Unity 实拍仿真帧中的红光、数字 6、末灯 0、黑屏停车、禁用额外航向及测距信息、未知区域避让和单灯重入。用于离线复现的 estimate 记录的是当时 Python 估计的相机基准位置，在线控制不会读取样本文件。

## 速度及路线

默认镜头模式的直道指令上限为 0.69 m/s。短弯、接近终点、尚未读清数字和图像间隔变长时，控制器会主动减速。两颗棋子之间的可通行宽度还取决于车身投影。可看 [通行规则及速度对照](../README.md) 和 [逐场数据](../Samples/RouteBench.csv)。如修改底盘，需要同步校准 Trial.cs、planner.py 和建模尺寸。

## 测试和局限

- Unity 实机程序经 TCP 测试，默认 6 灯局及开局亮 12 次均完成擒将、驶离，T3、T4 为 0。实测记录见 [默认局](../Samples/OpenCV/navigation.csv) 和 [早亮 12 次局](../Samples/OpenCVEarly.csv)。回放中的阶段是传感器推断的任务，早亮时 Python 会把识别到信号后的行动称为夺宝，Unity 此时仍按寻宝计分。
- 软件渲染测试覆盖三个标准发车位、20 和 25 厘米格距、畸变、单灯重复、随机地图及 32 颗棋子和 9 个信标。测试覆盖有限，无法保证任意地图或噪声下都能完成。
- 推荐使用默认相机参数、640 × 480、25 帧、1 倍速，从三个标准发车点静止启动。算法依赖已知棋盘几何与相机标定，未实现任意起点重定位或长期漂移校正。实车需要重新标定颜色、轮径、相机和底盘。低分辨率、剧烈畸变、遮挡、丢帧可能导致误判或漏压。
- 若停止在扫描或复查，先查看相机图像、红外条和日志中是否有 no_image、unresolved 或 lost，复位 F1 相机参数、关闭 F2 镜头扰动后按 6 重试。网络断开或约 0.35 秒没有有效指令时仿真器制动。集成模式可长时间暂停。独立客户端暂停超过收包超时时间需要重新接入。
