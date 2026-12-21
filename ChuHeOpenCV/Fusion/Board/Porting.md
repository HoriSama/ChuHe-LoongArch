# 2K0300、2K0301 和其他板卡接入指南

先看板上运行的系统，再选入口。本文将队内简称“300、301”按 2K0300、2K0301 理解。如果板卡丝印、系统或型号不同，请按手中开发板的资料核对。不要照搬另一块板的引脚、供电或固件。

| 手中设备 | 先走哪条路线 | 当前验证程度 |
|---|---|---|
| 本项目的 2K1000 系列开发板，LoongOS，CPU 信息显示 Loongson-2K1001 | 默认配置，使用 loongos452 兼容模式 | 已实测完整比赛、搬车恢复、真实摄像头预览和 UDP 结果 |
| 2K0300、2K0301 或其他能运行 Linux 的板 | 用下面的检查表确认环境，优先选 system，板上重新编译 | 提供适配入口，未在这些型号实测 |
| 有 Linux，但只有串口、没有网口或缺编译环境 | 先解决双向 IP 通信及开发环境。也可用与固件 ABI 匹配的厂商 SDK 另行交叉编译 | 一键部署需要串口和可达的 IPv4 网络，不能直接跳过 |
| 裸机、RTOS、没有 Linux 用户空间的控制器 | 先抽出 src/control.hpp 和底盘算法，自行适配定时器、传感器和传输层 | Linux 启动器、OpenCV 和串口部署不能直接使用 |

## 第一次上手

1. 在 [v4.9.3 发布页](https://github.com/HoriSama/ChuHe-LoongArch/releases/tag/v4.9.3) 下载 ChuHe-v4.9.3-Board.zip，解压到新的可写目录。保留 src 和 ChuHeOpenCV 的相对位置。此包带 Windows 播放器，实板联仿不需要 QEMU。要修改 Unity，请另取同一标签的完整源码。旧版播放器可能缺少预览组件。
2. Windows 需 Python 3.10 或以上。用 python --version 确认。v4.9.3 起通过 Python 标准库直接调用 Windows 串口，无需安装 PowerShell 7。预览还需 Python 的 numpy 与 cv2，可执行 python -c "import numpy,cv2" 检查。脚本不会安装软件、改网络或改防火墙。
3. 先用自己的串口工具登录 Linux。记录设备管理器里的 COM 号、实际串口波特率、提示符中的主机名。串口用 8N1，提示符应形如 user@myboard:~$ 或 root@myboard:~#，无颜色控制符。登录后关闭占用端口的串口工具，保持已登录的 shell。只有登录界面、Bootloader 或特殊提示符时不要启动部署。
4. 在板端运行下面的只读检查。检查输出仅供自己核对，无需上传设备信息。

~~~sh
uname -m
hostname
cat /etc/os-release
ip -4 addr
df -h /tmp
free -m
command -v python3 g++ timeout
g++ --version
python3 -c "import socket, zipfile, hashlib, zlib"
pkg-config --modversion opencv4
pkg-config --libs opencv4
ls /dev/video*
command -v gst-launch-1.0
~~~

板端需可执行 C++17、支持 POSIX 网络、可在 /tmp/chuhe 写入和执行程序。system 模式需要 pkg-config 和同一套 OpenCV 4 开发头文件、库。比赛用 core、imgproc，真实采集另用 videoio。若缺包，按本板 Linux 发行版和厂商 SDK 配套解决。不要复制另一系统的动态库或直接搬用 QEMU 二进制。没有摄像头也能跑虚拟比赛。

## 换板先改本地配置

在解压后的 ChuHeOpenCV 目录打开 PowerShell。首次复制模板，已有配置时直接编辑。

~~~powershell
if (!(Test-Path Fusion/Board/board.local.json)) {
    Copy-Item Fusion/Board/board.example.json Fusion/Board/board.local.json
}
notepad Fusion/Board/board.local.json
~~~

下面是假设的另一台 Linux 板示例，数值请换成自己的。JSON 不支持注释。文件已被 Git 忽略，无需提交。

~~~json
{
  "port": "COM5",
  "baud": 115200,
  "hostname": "myboard",
  "pc": "192.168.10.10",
  "board": "192.168.10.20",
  "camera": "/dev/video2",
  "opencv": "system"
}
~~~

- port、baud 和 hostname 用于串口识别。hostname 填提示符中 @ 后的名字，不填芯片型号或用户名。
- pc 填 Windows 连接开发板的网卡 IPv4，board 填板端 IPv4。两者必须不同且可互通。配置文件只选择已有地址，不能给网卡分配地址。主机用 ipconfig 和 ping 板端地址核对。仅在可信局域网使用，协议没有身份认证。
- camera 是 Linux 视频采集节点。多个 video 节点时按板上工具列出的采集格式选择，预览优先使用 640×480 MJPEG 30 FPS，探测失败后使用原始视频和 jpegenc。可选的 preview_mode 详见[相机说明](../RealCamera/README.md)。
- opencv 选 system 时通过 pkg-config 使用本板开发库。loongos452 仅为原测试板保留，用随包的头文件副本适配旧 ABI。不要把它当作通用选项。配置变更后启动器会按构建内容重新选择缓存。若升级板端库或工具链，先在新构建目录重新编译验证，可通过修改 deploy.py 中的缓存目录前缀隔离旧构建。

## 按顺序验收

在 ChuHeOpenCV 下逐项执行，退出上一个程序再开下一个。首次部署可能需要数分钟。

~~~powershell
python -B Fusion/Board/check_board.py
.\StartBoardRace.cmd 317
.\StartBoardRace.cmd --drop 317
.\StartBoardRace.cmd --crc 317
.\StartBoardRace.cmd --recover 42
.\StartRealCamera.cmd
python -B Fusion/RealCamera/test_udp.py
~~~

| 检查 | 通过依据 |
|---|---|
| 环境 | 检查脚本能读到板端平台，Windows 能绑定所选 PC 地址。仍需实际编译验证 ABI |
| 全流程 | 终端 PASS，runs 下有 result.json。317 基线为 24.25 仿真秒、2425 步、608 帧。实际等待受板卡性能影响 |
| 单次丢包 | 第 350 步主动忽略第一条回包，重传后仍完赛，retries 至少为 1。板端仅对相同请求重发缓存结果 |
| 校验错误 | CRC_STOP_PASS，提前停车属于预期行为 |
| 搬车恢复 | 第 10 秒移动虚拟小车，出现 MISSION_LOST、MISSION_FIXED，重新完赛 |
| 摄像头 | Windows 预览能刷新。关闭窗口后再测试板端 C++，看到 UDP_CAMERA_PASS 30/30 |

## 常见问题

- 串口失败先看 COM 号是否变化、是否被占用、是否已登录，检查提示符。配置按 UTF-8 保存。
- 端口冲突先退出旧实例。比赛由 Windows 主动连接板端 TCP 18627，部署用 TCP 18631。底盘为电脑 UDP 18623 与板端 UDP 18624。预览用板端 TCP 18628 和电脑回环 TCP 18629。结果用电脑 UDP 18630。无需将端口暴露到互联网。
- 找不到 opencv4.pc 或出现 undefined reference 时先核对开发库版本和编译器 ABI。构建日志在板端 /tmp/chuhe/full-摘要.log。内存紧张时可将 deploy.py 中的优化等级调低，重新测速度。切勿通过放宽故障保护来掩盖处理超时。
- Unity 的 QEMU_LINKED、LA464 是兼容旧界面的标记。判断实际执行端请查看 Fusion/Board/runs 下同一场次的 guest.log，核对 BOARD、各模块 EXIT 和正常停车行。
- 此包只回传虚拟 PWM，不会操作功率输出。实车还需电机驱动、编码器、IMU 和测距等硬件适配与标定。先完成台架急停验收，再考虑接入实际执行器。
