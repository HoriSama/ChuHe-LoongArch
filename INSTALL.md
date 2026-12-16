# 安装与重建

## 运行版

使用同一版本的 Source 和 Runtime。v3.16.1 图形入口需要 Python 自带的 Tkinter 与 pythonw.exe，在终端用 python -m tkinter 可检查是否安装。地图压力测试的龙芯层只需要原有运行环境。几何快测另需 Unity 2022.3.62f3 自带的编译器。默认查找 `C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\MonoBleedingEdge`，可在当前终端用 CHUHE_MONO 指向其他安装位置的 MonoBleedingEdge。脚本不会安装依赖。未检测到编译器时双击 TestStress.cmd 会默认选择龙芯层。显式指定 --geometry 0 也可单独运行这一层。

v3.16.0 的 Unity 播放器和视觉虚拟盘需要成套使用。新编码复用消息 96，旧版接收器无法解析索引帧。无需更新 QEMU 或安装图像压缩库。整帧模式复用原有通信端口，OpenCV 已包含在客机中。成像模拟不需要额外插件或模型。首次运行请核对日志中的 RGB_LINK LA464 RGB24 和 RGB_STATS。

在 Windows x64 使用短路径，例如 D:\ChuHe。建议预留 5 GB 以上磁盘空间，另为历史回放预留空间。当前脚本按以下环境配置。

| 依赖 | 已验证配置 |
| --- | --- |
| [QEMU](https://www.qemu.org/download/) | 保留原有 11.1.94 开发构建。要求能运行 qemu-system-loongarch64.exe，支持 virt-11.2 和 la464，并带 share/edk2-loongarch64-code.fd。默认安装在 C:\Program Files\qemu |
| [Python](https://www.python.org/downloads/windows/) | 64 位 3.14.8，使用 python 命令，打包程序至少要求 Python 3.11 |
| [Git for Windows](https://gitforwindows.org/) | 拉取源码和发布时使用，重建基础镜像时需其 OpenSSL |

1. 取得同一版本的 Source、Runtime 与 SHA256SUMS.txt。用 PowerShell 的 `Get-FileHash *.zip -Algorithm SHA256` 与清单逐一核对。已检出对应标签的 Git 工作目录可直接解压 Runtime。
2. 两个包在同一层解压，确保 README.md、Verify.cmd、ChuHeOpenCV 和 vm 同级。使用空目录，避免覆盖已有视觉盘。
3. 双击 Verify.cmd，检查依赖和文件，随后用 ChuHeOpenCV 下的 StartDualLoongCV.cmd 启动。运行已编译的龙芯模式无需安装 Unity 编辑器。
4. Python 视觉模式和完整回归另需 NumPy、OpenCV、Pillow。检查已安装的模块后按需执行 `python -m pip install -r ChuHeOpenCV/Clients/requirements.txt`。首次安装可能从 PyPI 下载依赖。

## 开发版

在运行版目录额外解压 Development，包含基础开发盘、Alpine 软件包、Zig 0.15.2 和本地构建工具。将 tools/zig.zip 解压到 tools 下，使 tools/zig-x86_64-windows-0.15.2/zig.exe 存在。开发包不含 CMake 的 Windows 示例签名证书。安装 Unity 2022.3.62f3 与 Windows 构建支持，默认路径为 C:\Program Files\Unity\Hub\Editor\2022.3.62f3。若工具安装位置不同，检查 Verify.cmd、Fusion/linux.py、BuildUnity.cmd 和 Tests/nav_unit.py 中对应路径。

在 ChuHeOpenCV 中运行 BuildServo.cmd 编译底盘，BuildLoongCV.cmd 在客机编译视觉、任务与规划并自测，BuildUnity.cmd 重建播放器和底盘监视器。重建前关闭运行实例并备份 vm 下的虚拟盘。日常启动使用 QEMU 临时快照，编译操作会更新视觉盘。

## 排查

- 找不到 vision.qcow2 时检查 Runtime 的解压层级。不要用 data.qcow2 直接替代视觉盘。
- 端口占用时退出上次播放器，等待 QEMU 关闭。检查 ChuHeOpenCV/Logs 中同一时间编号的 Unity 和 Loong 日志。
- 提示不支持 virt-11.2 时先核对本机 QEMU 版本和机型列表。不要直接覆盖已有安装。
- 版本不匹配时先核对源代码、播放器和镜像的版本。不要混用旧的任务协议和新的客机。
