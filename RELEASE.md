# v4.9.3 · Windows 桌面启动修复

修复双击启动器时因找不到 pwsh.exe 报 WinError 2 的问题。实板比赛、相机预览、采集测试和环境检查共用 Windows 原生串口接口，无需安装 PowerShell 7 或 pyserial。下载新版 Board 压缩包后解压到新目录，保留自己的 board.local.json，旧快捷方式请指向新目录。

# v4.9.2 · 高帧率摄像头预览

StartRealCamera.cmd 自动尝试 640×480 MJPEG 30 FPS，试采失败时回退原模式。DV20 实测 Unity 解码约 24.8 FPS。保留旧配置和 F5、F6、F7。见[相机说明](ChuHeOpenCV/Fusion/RealCamera/README.md)。

# v4.9.1 · 实体龙芯联仿与摄像头

补齐外部底盘握手、真实摄像头预览、板端 C++ 采集和 UDP 结果通道。新增跨板配置、丢包重传和环境检查。详见[2K0300、2K0301 与其他板卡接入指南](ChuHeOpenCV/Fusion/Board/Porting.md)。附件 Board.zip 面向实板，完整 Unity 工程在该标签源码中。v4.9.0 已发布并保留。

# v3.16.2 · 新组员交接文档版

本版沿用 v3.16.1 仿真与控制逻辑，补齐从空目录到第一场比赛、从 QEMU 到实物的交接说明。

- 先读根目录 HANDOVER.md，确认仓库权限、分工、代码位置与验收记录。
- 根据 INSTALL.md 选择运行、协作或开发安装方式。首次使用下载同一版本的 Source、Runtime 和 SHA256SUMS.txt，完整开发环境另取 Development。
- 根据 USAGE.md 跑通普通图 361767927 和 A363320080，保存配对日志和报告。
- 实物到货后阅读 HARDWARE.md。涵盖板端自测、网络角色、传感器标定、接口单位、车载调度、台架验证与回退。实体板接入仍需开发和现场验证。

发布程序仍绑定原维护人和私有仓库。未变更仓库归属、协作者或访问权限。
