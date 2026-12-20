# 实体龙芯全流程联仿

在 Windows 双击 [StartBoardRace.cmd](../../StartBoardRace.cmd)。默认跑 317 号图一局，完成后自动关闭 Unity。运行期间保持串口和网线连接。退出前以终端的 PASS 和 runs 下对应场次的 result.json 为准。首次需要在板上编译，之后按源码包摘要复用通过自测的程序。

换板先读 [2K0300、2K0301 和其他板卡接入](Porting.md)。拍摄真实画面见[摄像头说明](../RealCamera/README.md)。

## 原测试板的默认配置

- 当前板卡系统为 LoongOS，CPU 信息为 Loongson-2K1001，双核 900 MHz。串口 COM8，115200，已登录板端 root shell。脚本不会尝试口令或修改网络配置。关闭占用 COM8 的串口终端，确保没有另一场联仿占用端口。
- 有线主机 192.168.2.10，板端 192.168.2.20，同一 /24 网段。仅在可信直连网络使用。协议校验传输错误，不提供身份认证或加密。
- Windows 使用 Python 3、PowerShell 7、现成 Build/ChuHe.exe 和 Fusion/Vision/packages/opencv-dev-4.13.0-r1.apk。板端需要 Python 3、G++、timeout、OpenCV 4.5.2 的 core 和 imgproc。无需安装 Python OpenCV 或 pyserial。脚本不下载依赖。
- deploy.py 将本地头文件包按 SHA-256 校验，仅对构建副本调整 Size、Point 传参方式。vision.cpp 在 CHUHE_LOONGOS452 下使用板上六参数 GaussianBlur。此兼容处理仅在本板验证，更换系统后优先使用与运行库完全匹配的 SDK，重新跑单测和联仿。
- 代码传到板端 /tmp/chuhe/full-摘要，重启可能丢失。串口登录、网络恢复后重跑即可重建。不会写系统启动项、替换 OpenCV 或修改 Unity 工程。

## 常用命令

在 ChuHeOpenCV 目录执行。每次只运行一组，等待前一组完全退出。

~~~bat
StartBoardRace.cmd 317 42 43
StartBoardRace.cmd --recover 42
StartBoardRace.cmd --crc 317
StartBoardRace.cmd --qemu 317 42 43
~~~

第二条专门在约 10 秒时搬车，正常比赛关闭此功能。第三条故意破坏第 70 个有候选目标的建图帧的校验码，预期提前停车并打印 CRC_STOP_PASS。第四条使用已构建的 QEMU 快照作对照，不需要串口。当前启动器针对单局自动验收，禁用回放录制。原有自由操作与实拍预览入口保持独立。

## 模块和数据流

|位置|职责|
|---|---|
|Fusion/Board/deploy.py、console.ps1|串口发启动命令，TCP 18631 单次传输源包并核验 SHA-256，板上编译和执行 vision --test|
|Fusion/Board/race.py、socket.hpp|主机主动连接板端 TCP 18627，透明转发到 Unity 回环 18625。UDP 主机 18623 与板端 18624 交换传感器和 PWM，检查序号、CRC、故障和停车|
|Fusion/Vision/vision.cpp、frame.hpp|板端解码整帧 RGB、图像补偿、颜色分类和信标数字识别|
|Fusion/Vision/localization.hpp、mapping.hpp|板端传感器融合、丢失检测、重定位、地图更新|
|Fusion/Vision/planner.hpp、mission.hpp|板端路径、速度与相机转向决策，寻宝、夺宝、推将和恢复调度|
|Fusion/Board/servo.cpp、项目根目录 src/control.hpp|板端麦轮逆解、编码器反馈、加减速和四路 PID，输出虚拟 PWM|
|Assets/Scripts/Loong*.cs、Lab.cs|Unity 渲染与传感器生成、压缩和封包、观测与指令衔接、物理、裁判和故障保护|
|Fusion/Board/validate.py、runs/场次目录|交叉核对 unity.log 和 guest.log。正常完赛生成 result.json，失败保留现场|

Unity 沿用 QEMU_LINKED、LA464 等历史界面文字。请用 guest.log 中的 OpenCV 版本、BOARD 停车行（旧版为 LS2K1000）和各模块 EXIT 计数确认本次执行端。REF 是裁判离线记录，控制程序不读取其坐标或答案。本模式只使用 Unity 虚拟相机，没有驱动实体 GPIO、PWM、电机或实物摄像头导航。

## 时间口径

sim 为含推将的仿真完赛秒数，wall 为 Unity 记录联机至裁判结束的实际等待秒数，total 从启动 Unity 计算，均不含部署编译。日志每约 10 ms 轮询，毫秒级差值不用于排名。100 Hz 指虚拟时间每 10 ms 一步，不能证明实体电机控制的硬实时性。udp_p95_ms 只计主机到板端底盘往返，不含 Unity 渲染及视觉处理。
