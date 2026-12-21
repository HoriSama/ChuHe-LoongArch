# 楚河寻宝 · 龙芯智能车联合仿真

**v4.9.3 · 实板双击启动修复与 MJPEG 高帧率预览**　从[v4.9.3 发布页](https://github.com/HoriSama/ChuHe-LoongArch/releases/tag/v4.9.3)下载 ChuHe-v4.9.3-Board.zip。先看[2K0300、2K0301 与其他板卡接入指南](ChuHeOpenCV/Fusion/Board/Porting.md)，再选择 [完整比赛](ChuHeOpenCV/Fusion/Board/README.md) 或 [真实相机预览与 UDP 测试](ChuHeOpenCV/Fusion/RealCamera/README.md)。实测为 2K1000 系列板，其他型号待验证。见[测试结果](ChuHeOpenCV/Fusion/Board/Results.md)。

**v3.16.2 · 交接文档版**　第二十二届全国大学生智能汽车竞赛项目　|　Windows · Unity · QEMU LoongArch Linux · C++17

在没有实体车和龙芯开发板的情况下，使用车载相机、四轮编码器、IMU、红外和测距观测进行完整比赛。Unity 模拟赛场和麦克纳姆轮小车，QEMU 中的 LA464 执行整帧图像处理、视觉识别、定位、建图、寻路、任务调度和四轮控制。Unity 负责相机渲染、无损传输、物理仿真、独立评分与通信故障保护。定位和规划接口不读取裁判的真实坐标。

[安装与运行](INSTALL.md) · [使用手册](USAGE.md) · [发布说明](RELEASE.md) · [地图压力测试](ChuHeOpenCV/Stress.md) · [联仿性能](ChuHeOpenCV/Performance.md) · [成像压力测试](ChuHeOpenCV/Imaging.md) · [整帧视觉](ChuHeOpenCV/FullRGB.md) · [任务状态机](ChuHeOpenCV/LoongMission.md) · [测试与开发路线](ChuHeOpenCV/Roadmap.md)

## 新组员从这里开始

有开发板的组员请先按上面的换板指南操作。没有开发板时，可用下面的 v3.16.2 QEMU 环境。实车布线和驱动另见[实物接入指南](HARDWARE.md)。

| 想完成的任务 | 第一站 |
| --- | --- |
| 第一次运行 | [下载发布附件](https://github.com/HoriSama/ChuHe-LoongArch/releases/tag/v3.16.2) → [校验与解压](INSTALL.md) → [跑通第一局](USAGE.md) |
| 排查比赛失败 | [压力测试与失败回看](ChuHeOpenCV/Stress.md) · [比赛回放](ChuHeOpenCV/Replay.md) |
| 修改算法 | [模块对应表](HANDOVER.md#从任务找到代码) · [开发版重建](INSTALL.md#开发版) |
| 硬件到货 | [到货登记](HARDWARE.md#到货登记) → 板端自测 → 板控虚拟车 → 实测数据回放 → 低速实车 |
| 维护仓库 | [权限、资料与发布责任](HANDOVER.md#仓库与发布责任) |

GitHub 网页内以 Logs、Build/Captures 为目标的报告链接需要先解压 Runtime，再在本地打开。旧版专题文档中有些历史路径仅保留作记录。

## QEMU 快速使用（v3.16.2）

1. 从v3.16.2 Release 获取 Source 和 Runtime 两个压缩包，解压到同一目录。开发工具和基础虚拟机另见 Development 包。
2. 按安装说明准备 Windows 上的 Python 和 QEMU，运行 Verify.cmd。
3. 双击 [StartDualLoongCV.cmd](ChuHeOpenCV/StartDualLoongCV.cmd)，等待连接后按 **5**。按 **F4** 批测，**F8** 看回放，**F10** 请求重定位。
4. 按 **F1** 点击成像按钮切换干扰。也可直接使用 [StartMixedCamera.cmd](ChuHeOpenCV/StartMixedCamera.cmd)。
5. 退出主程序后双击 [TestStress.cmd](ChuHeOpenCV/TestStress.cmd) 打开控制中心。选择系列、模式和数量，点击“开始测试”。在“历史与复测”查看失败现场和对比记录。

## 目录

| 位置 | 内容 |
| --- | --- |
| [ChuHeOpenCV](ChuHeOpenCV/) | 主 Unity 工程、客户端、控制程序、监测和回放 |
| [Fusion/Vision](ChuHeOpenCV/Fusion/Vision/) | C++ OpenCV、定位、建图、规划与任务状态机 |
| [servo.cpp](ChuHeOpenCV/Fusion/servo.cpp) | 车端底盘控制与通信 |
| [Tests](ChuHeOpenCV/Tests/) | 单测、故障注入、批测和验收报告生成 |
| [src](src/) · [UnityCar](UnityCar/) · [ChuHeVision](ChuHeVision/) | 基础控制器及早期联仿工程，见[原始指南](Guide.md) |
| [ReleaseTools](ReleaseTools/) | 分包、文件检查、私库发布与完整性验证 |

## 验证范围

v3.16.0 [随机地图回归](ChuHeOpenCV/Logs/Stress316/final/index.html)使用固定种子 316。普通图和 A 系列各 6,000 张通过几何快测，另在同一批编号中每类抽取 24 张进行 Unity + QEMU 龙芯闭环，48 场全部零罚时，4,736 次确认读数均正确。几何快测不含整帧视觉与龙芯定位。[首轮 6 个失败现场](ChuHeOpenCV/Logs/Stress316/suite/index.html)与[修复后的专项复测](ChuHeOpenCV/Logs/Stress316/targeted/index.html)随 Runtime 提供。

v3.15.0 的[性能报告](ChuHeOpenCV/Logs/Performance-1797424449402560100/index.html)对比 v3.14 与 v3.15 在 317 号图的 6 种成像环境，各运行 3 次。36 场全部零罚时。综合干扰的图像载荷中位数减少 61.5%，消息 96 往返由 70.42 降至 16.09 ms，整场实际用时从 64.58 降至 36.87 秒。标准场景整场中位数增加 2.73 秒，详见[测量范围和限制](ChuHeOpenCV/Performance.md)。另附 [42 号综合干扰实录](ChuHeOpenCV/Build/Captures/Replays/20261216-203318-8240494-42/index.html)。

v3.15 [20 场回归](ChuHeOpenCV/Logs/MissionReport-1797424449657547200/index.html)覆盖失位、相机中断、打滑和恢复。17,745 次视觉对照无差异。

v3.14.0 的[成像压力测试](ChuHeOpenCV/Logs/Imaging-1797418346945793500/index.html)在 317 号图运行 6 场，共 3,644 帧，全部零罚时完赛。裁判核对了 510 次已确认的数字，未发现误读。标准场景另测 42 和 43 号图，1,823 次新旧视觉对照无差异。报告随 Runtime 分发。

v3.12.0 历史基线在 QEMU LA464 下，整帧模式完成 19,903 帧处理，17,745 次视觉对照无差异。7 张固定地图共 20 场，包含重复地图与不同异常条件。全部零罚时完赛，12 次恢复成功，99,483 次调度核对未发现差异。测试结果不能推算所有随机地图的成功率。仿真步长 10 ms，实车实时性和真实传感器尚待验证。

Git 保存代码和文档。运行程序、虚拟硬盘、工具链与配套验收数据存放在版本附件中。解压 Runtime 后可本地打开 [20 场报告](ChuHeOpenCV/Logs/MissionReport-1797415181334607200/index.html) 和 [317 号回放](ChuHeOpenCV/Build/Captures/Replays/20261216-180819-6066484-317/index.html)。早期文档引用的本机临时日志、旧录像和备份不随版本分发。
