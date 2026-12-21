# 实物摄像头与虚拟比赛

两种模式分开运行。摄像头预览和 UDP 采集测试会使用同一设备，先关掉其中一个。使用前按[换板指南](../Board/Porting.md)配置串口、IP 和视频节点。

## 高帧率预览

v4.9.2 默认先试采 3 帧 640×480、30 FPS 的 MJPEG，再直接传输相机编码的 JPEG。探测失败时改用原始视频和板端 JPEG 编码。旧配置无需修改。启动后终端的 CAMERA_MODE 显示实际选用的管线，Unity 每 60 帧刷新从第一帧开始计算的平均解码帧率。协商 30 FPS 不保证显示 30 FPS。

如需手动指定，在 Fusion/Board/board.local.json 中设置 "preview_mode": "auto"、"mjpeg" 或 "raw"。后两项跳过探测，分别强制高帧率和原兼容模式。一次只能使用一个相机程序。若设备只支持其他分辨率或帧率，需另行调整管线。本次仅优化真实预览，独立 C++ 采集测试和虚拟比赛不变。

## 看到真实画面

双击 [StartRealCamera.cmd](../../StartRealCamera.cmd)。板上需要 Python 3、GStreamer 及 v4l2src、jpegenc、fdsink，电脑需要 Python 3.10 或以上、numpy、opencv-python 和支持 -dv20 的 Unity 播放器。板端通过 TCP 18628 输出 JPEG，电脑 preview.py 用 Clients/vision.py 计算红色掩膜，将左右拼接的 1280×480 图通过回环 18629 交给 Unity。F5 显隐、F6 调整大小、F7 切换原图和检测图。关掉窗口结束。没有自动保存图像。

出现等待提示时检查 Logs/camera-*.log 的 DV20_LIVE 和 DV20_DECODED，板端查看 /tmp/chuhe/preview-*.log。若 NV12、YUYV 等输入不被编码器接受，可按本机管线增加 videoconvert。自动探测需要板端 timeout 和 fakesink。

## 验证龙芯 C++ 采集和结果传输

在 ChuHeOpenCV 目录运行以下命令。

~~~powershell
python -B Fusion/RealCamera/test_udp.py
~~~

脚本在板上编译 camera_cv.cpp，使用 V4L2 和 OpenCV 采集 30 帧。每帧用 BGR 阈值统计红色像素和质心，经 UDP 18630 发往电脑。输出 CAMERA_OK 和 UDP_CAMERA_PASS 30/30 才算通过。UDP 测试不需要 Windows Python OpenCV。板端程序也可在编译目录独立执行 ./camera_cv /dev/video0 192.168.2.10，按配置替换两个参数。

示例报文为 {"frame":1,"red":469,"cx":320,"cy":240}。坐标从图像左上角计，未检测到红色时 cx 和 cy 均为 -1。此通道只传统计量。预览的掩膜由电脑计算，两套阈值不同。上述两项均未把真实画面接入比赛导航，也不会驱动实体电机。
