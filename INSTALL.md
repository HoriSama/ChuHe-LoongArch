# 安装与重建

## v4.9.2 实板联仿

在[v4.9.2 发布页](https://github.com/HoriSama/ChuHe-LoongArch/releases/tag/v4.9.2)下载 Board 压缩包并解压到新目录。按[2K0300、2K0301 与其他板卡接入指南](ChuHeOpenCV/Fusion/Board/Porting.md)准备 Windows、板端和本地配置。实板入口不需要旧版虚拟硬盘或 Verify.cmd。只下载 GitHub 源代码时需另行构建播放器，并为原板兼容模式准备头文件包。

## v3.16.2 QEMU 安装步骤

在 [v3.16.2 发布页](https://github.com/HoriSama/ChuHe-LoongArch/releases/tag/v3.16.2) 下载。解压到新目录，保留下载原件。

| 用途 | 需要的文件 |
| --- | --- |
| 只运行联仿 | ChuHe-v3.16.2-Source.zip（约 11 MB）、Runtime.zip（约 511 MB，同一前缀）和 SHA256SUMS.txt |
| 用 Git 协作 | 检出对应标签的代码，另取同版 Runtime 和校验清单。无需把 Source 叠加到 Git 工作区 |
| 完整开发环境 | 以上任选其一，再取 Development.zip（约 619 MB，同一前缀）。Unity 编辑器和 QEMU 仍需单独准备 |

GitHub 自动生成的源代码归档没有虚拟盘。以下示例按下载的命名附件校验，放在只有本版附件的目录，进入该目录再运行。希望同时解压开发包时，将 Development 加入数组。请提前按实际下载检查磁盘空间。

```powershell
$target = 'D:\ChuHe3162'
$parts = @('Source','Runtime')
if (Test-Path -LiteralPath $target) { throw '请选择尚不存在的目标目录' }
$lines = Get-Content -LiteralPath .\SHA256SUMS.txt
foreach ($part in $parts) {
    $file = "ChuHe-v3.16.2-$part.zip"
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256 -ErrorAction Stop).Hash
    if ($lines -notcontains "$hash  $file") { throw "校验失败 $file" }
}
foreach ($part in $parts) {
    Expand-Archive -LiteralPath "ChuHe-v3.16.2-$part.zip" -DestinationPath $target -ErrorAction Stop
}
Set-Location -LiteralPath $target
.\Verify.cmd
```

若通过 Git 接手，在另一个空位置执行以下命令。下载 Runtime 后按上面的方法校验，单独解压至检出目录。不要用 Source 覆盖工作区。

```powershell
git clone --branch v3.16.2 https://github.com/HoriSama/ChuHe-LoongArch.git ChuHeTeam
Set-Location ChuHeTeam
git switch -c team/first-run
```

解压正确时，仓库根有 Verify.cmd、VERSION、src、ChuHeOpenCV 和 vm，能找到 ChuHeOpenCV/Build/ChuHe.exe、ChuHeOpenCV/Fusion/servo、vm/vision.qcow2、vm/base 和 vm/linux。Verify.cmd 只检查基本依赖与路径。看到 VERIFY_OK 后还要按[第一局与自动验收](USAGE.md)测试实际连接。

## 运行版

使用同一版本的 Source 和 Runtime。v3.16.1 图形入口需要 Python 自带的 Tkinter 与 pythonw.exe，在终端用 python -m tkinter 可检查是否安装。地图压力测试的龙芯层只需要原有运行环境。几何快测另需 Unity 2022.3.62f3 自带的编译器。默认查找 `C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\MonoBleedingEdge`，可在当前终端用 CHUHE_MONO 指向其他安装位置的 MonoBleedingEdge。脚本不会安装依赖。未检测到编译器时双击 TestStress.cmd 会默认选择龙芯层。显式指定 --geometry 0 也可单独运行这一层。

v3.16.2 的 Unity 播放器和视觉虚拟盘需要成套使用。新编码复用消息 96，旧版接收器无法解析索引帧。无需更新 QEMU 或安装图像压缩库。整帧模式复用原有通信端口，OpenCV 已包含在客机中。成像模拟不需要额外插件或模型。首次运行请核对日志中的 RGB_LINK LA464 RGB24 和 RGB_STATS。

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

### 改什么就重建什么

从仓库根进入 ChuHeOpenCV，在 PowerShell 中使用下表。先退出 Unity 编辑器、播放器与 QEMU，关机后备份 vm/vision.qcow2、vm/data.qcow2 和已验证的发布包。新生成的可执行文件会替换开发目录中的构建产物。若需恢复，用上一版配套包解压到新目录先复测。

| 变更 | 命令 | 检查 |
| --- | --- | --- |
| 只改 Unity C# 或监测器 | `.\BuildUnity.cmd` | 查看 Logs/fusion-build.txt，确认 Build/ChuHe.exe 时间更新 |
| 只改底盘 C++ 或 src/control.hpp | `.\BuildServo.cmd` | 从仓库根的 tools 调 Zig，输出到 ChuHeOpenCV/Fusion/servo，重新启动 QEMU 后生效 |
| 只改 Fusion/Vision 的 C++ 和头文件 | `python -B -X utf8 Fusion/Vision/check.py build` | 在客机编译并自测，检查 CV_BUILD_OK、CAR_EXIT=0 |
| 两侧协议发生变化 | `.\BuildLoongCV.cmd` | 同时重建视觉与 Unity。若涉及底盘包，另跑 BuildServo.cmd |
| 只改 Python 或测试界面 | `python -B -X utf8 Tests/check_desktop.py` | 需 Tkinter 和 Mono。检查启动、暂停、停止和重测 |

### 常见现象

| 现象 | 处理顺序 |
| --- | --- |
| 双击窗口一闪而过 | 从 PowerShell 运行对应入口读完整错误。检查 python --version、python -m tkinter 与 Get-Command pythonw。面板也可用 python -B -X utf8 Tests/stress_ui.py 启动 |
| VERIFY_OK 但无法发车 | Verify.cmd 不会运行比赛。核对 QEMU_LINKED、CV_LINK、RGB_LINK 和 FUSION_STOP 日志，检查是否混用了不同版本镜像 |
| 只拿到一份源码 | 回发布页下载命名的 Runtime 压缩包，确保 vm 目录在仓库根 |
| 几何快测不可用 | 检查 MonoBleedingEdge 下 bin/mono.exe 与 lib/mono/4.5/csc.exe。CHUHE_MONO 只控制压力测试入口，其他脚本可能使用固定路径 |
| 历史图表在 GitHub 上打不开 | 下载 Runtime 后在本地浏览器打开对应 index.html。根目录文档中的历史报告路径按安装后的目录组织 |
| 附件校验不一致 | 停止解压，核对版本及下载是否完整。保留已通过校验的副本，重新下载失败文件 |

实体板使用另一套编译与部署流程，见[实物接入指南](HARDWARE.md)。
