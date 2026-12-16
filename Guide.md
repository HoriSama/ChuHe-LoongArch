# 楚河寻宝联合仿真开发环境

**V3.6 探索与夺宝**　[龙芯双窗](ChuHeOpenCV/StartDualLoongCV.cmd) · [借道演示](ChuHeOpenCV/StartDarkTransit.cmd) · [124 图对照](ChuHeOpenCV/Logs/V36/index.html) · [317 号回放](ChuHeOpenCV/Build/Captures/Replays/20261216-024225-8282803-317/index.html#t=20.92) · [规则、指标与复测](ChuHeOpenCV/Navigation.md)。比赛页可查看本次、上次及累计暗灯次数，F8 可查每次灭灯前的经过次数。

**V3.5 监测与比赛回放**　[实时监测](ChuHeOpenCV/StartLiveReplay.cmd) · [打开录像库](ChuHeOpenCV/OpenReplays.cmd) · [直接查看 155 号实录](ChuHeOpenCV/Build/Captures/Replays/20261216-013006-8348401-155/index.html) · [使用说明](ChuHeOpenCV/Replay.md)。联合仿真单局自动录制，F8 查看，F9 停录或重启录制。

**V3.4 龙芯 C++ OpenCV**　[双窗口启动](ChuHeOpenCV/StartDualLoongCV.cmd) · [单窗口启动](ChuHeOpenCV/StartLoongCV.cmd) · [识别与开发路线](ChuHeOpenCV/LoongCV.md) · [24 局对照](ChuHeOpenCV/Logs/LoongCV.html)。用这两个新入口时，按 5 使用客机视觉，F4 默认龙芯闭环。下文原有 C# 和 Python 入口保持原行为。

## 楚河寻宝完整赛场

使用 [C# 视觉与 QEMU](ChuHeOpenCV/StartCSharpFusion.cmd) 或 [OpenCV 与 QEMU](ChuHeOpenCV/StartFusion.cmd)。详情见 [融合版说明](ChuHeOpenCV/Fusion.md) 和 [验证报告](ChuHeOpenCV/Validation.md)。下面的 Start.cmd 用于基础单目标演示。

## 日常使用

在本目录操作。通常只需要双击 Start.cmd。等待 Unity 窗口和虚拟机就绪，黄色目标在棋盘上半区，车头为红色。HUD 显示仿真秒数、四轮 PWM、状态和故障。state 2 且 fault 0 表示停车成功。QEMU 自动关机，Unity 留在终点供观察。关闭窗口再开始下一轮。一次只运行一个入口，避免占用相同的盘和 UDP 端口。

|入口|用途|
|---|---|
|Start.cmd|使用已编译的播放器和 build/car 运行一局|
|Linux.cmd|进入虚拟机本地 root 控制台，输入 exit 同步卸载并关机。固件调试信息较多，等待 PERSIST_OK 和 shell 提示符|
|native.cmd|用项目 Zig 编译 Windows 和静态 loongarch64-linux-musl 两个 C++17 程序，并运行 Windows 单测|
|cmake-host.cmd|使用项目内 CMake、Ninja 和 Zig 编译 Windows 版并运行 CTest|
|unity.cmd|用已有 Unity 2022.3.62f3 重建 build/Sim。此命令会重新生成专用工程的 Assets/River.unity，自己的场景请另存并修改 Make.cs|
|Test.cmd|重新编译主控、运行两端测试和故障注入，最后还会打开一次图形播放器并自动退出。Unity 源码变更需先执行 unity.cmd|
|python vm.py builddev|虚拟机内 G++ 编译、CTest、GDB 识别和交叉编译产物自测|
|python run.py test|无窗口运行真实 Unity 播放器与 QEMU 闭环|
|python backup.py|关机后检查磁盘、创建有时间戳的内部快照和独立副本，比对内容，再通过临时写层启动副本验证|

Windows 端使用现有 Python 3.14、Git、QEMU 和 Unity。无需 WSL 或管理员权限。项目未修改 PATH。VS 的 cl.exe 探测失败，默认 SDK 路径缺少 stdio.h，改用本地 Zig 0.15.2。Zig 使用 cc 驱动按 .cpp 识别 C++，禁用异常和 RTTI，当前源码不依赖 C++ 标准库运行时。Windows 构建只跑单测。Linux 版包含 UDP 驱动。OpenCV 使用已有 Windows Python cv2 5.1.0，verify.py 验证合成黄目标的分割和质心，联调采用相对视觉结果。尚未配置客机 C++ OpenCV SDK。

## 虚拟机与恢复

保留整个 outputs 文件夹。vm.py 直接调用 C:/Program Files/qemu 下的 QEMU 和自带 EDK2。virt-11.2、la464、双核、1536 MiB、用户态网络，10.0.2.15/24、网关 10.0.2.2、DNS 10.0.2.3。无需入站端口转发。固件通过 fw_cfg 加载 vm/linux 和动态生成的 vm/ram.gz。vm/base 是预构建的 Alpine 初始文件系统及驱动，init.sh 挂载 /dev/vda 到 /data 后 chroot 进入持久化 Alpine。vm/data.qcow2 是 4 GiB 稀疏 ext4 系统盘，单独这块盘无法引导。没有使用持久化 UEFI 变量。若固件有 x64 网络 ROM 提示，以后续 Linux 架构、PERSIST_OK 和程序结果判断实际启动。

在 Windows 的 src 修改代码，然后运行 native.cmd 和 Test.cmd。每次启动把源码和交叉编译程序挂到客机 /opt/chuhe 和 /car，这两处改动会随关机消失。客机开发请另存到 /root，例如 cp -a /opt/chuhe /root/mycar，再在副本中新建构建目录。/root/build 为自动测试保留。不要强制结束正在写盘的虚拟机。

初始快照和独立备份均为 dev-20261215-190349。备份位于 vm 子目录，同盘备份不防宿主磁盘损坏。用 PowerShell 在项目下无损试启动备份，退出后临时写入丢弃。

~~~powershell
$env:CHUHE_COPY='vm/dev-20261215-190349.qcow2'
try { python vm.py consoledev } finally { Remove-Item Env:CHUHE_COPY }
~~~

如需长期恢复，在关机后先将原 data.qcow2 完整另存，确认原路径空出后再复制备份为 data.qcow2。不要覆盖唯一副本。快照仅包含盘内内容，归档时同步保存 src、UnityCar 的 Assets/Packages/ProjectSettings、脚本、固件版本、vm/base、vm/linux、build/car 和 build/Sim。

## 来源和复现

- https://dl-cdn.alpinelinux.org/alpine/v3.25/releases/loongarch64/ 的 alpine-minirootfs-3.25.0-loongarch64.tar.gz 和同源 SHA-256。
- https://dl-cdn.alpinelinux.org/alpine/v3.25/main/loongarch64/ 的 linux-lts-7.3.9-r0.apk，vm.py 用根文件系统的 Alpine 公钥、Git 附带的 OpenSSL 校验包签名和数据哈希。保留原包以免滚动更新后旧版本下架。
- https://ziglang.org/download/index.json 提供 Zig Windows 0.15.2 和散列。tools/py 由 PyPI 安装 cmake 4.5.1、ninja 1.13.2、zstandard 0.26.0。logs/download.txt 和 logs/pip.txt 记录下载。日常启动不需要重新下载。download.py 仅供追溯和重建工具，解压会重新写入工具目录。
- 初始化时用 qemu-img create 创建新盘，在首次引导中用 e2fsprogs 创建 ext4，见 logs/boot.txt。交付脚本在缺盘时中止，避免误格式化。python provision.py setupdev 只用于在已有系统盘上补装开发包，临时监听 127.0.0.1:18621，缓存于 vm/repo，APK 保留签名验证。现已安装，无需再运行。
- 具体路径与资源见 Environment.md。播放器和编辑器版本匹配，未修改既有 Unity 工程。若迁移机器，检查 vm.py、unity.cmd、native.cmd、cmake-host.cmd 中的路径。项目路径变动后用新的 CMake 构建目录，避免复用旧绝对路径缓存。
