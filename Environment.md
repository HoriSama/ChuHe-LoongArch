# 环境检查 2026-12-15
Windows 11 家庭版 10.0.26300，Intel Core Ultra 9 285H，16 逻辑线程，内存可见 31.44 GiB，初检可用 7.41 GiB。C/D/E/F 可用 29.25/255.84/163.49/228.78 GiB。
C:\Program Files\qemu 下直接调用 qemu-system-loongarch64.exe 11.1.94 v11.2.0-rc4-12141-g2c859dc401，qemu-img 和 share 下 EDK2 code/vars 各 16 MiB。-M help 实测 virt、virt-11.1、virt-11.2，-cpu help 实测 la132/la464/la664/max。
Git 2.56.0.windows.4，Python 3.14.8，cv2 5.1.0，.NET SDK 11.0.101，VS 2022 / 18 Community 均有 MSVC，Unity 2022.3.62f3 和 6000.7.0f1。C:\OpenCV 为课程资料。当前 PATH 未找到 QEMU、CMake、GCC/G++、GDB、LoongArch GCC。wsl.exe 存在，列出发行版时提示未安装 WSL，未启用或安装 WSL2。
