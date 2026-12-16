# v3.12.0 · 龙芯整帧摄像头图像处理

- Unity 发送无损 RGB 原图。龙芯 C++ 接管亮度检查、颜色分割、候选投影、采样和裁剪，衔接 OpenCV 识别、定位和自主建图。
- 双击 StartDualLoongCV.cmd，按 5 发车。新增 TestFullRGB.cmd，保留原始 RGB 和旧版切片模式。详见 ChuHeOpenCV/FullRGB.md。
- 20 场全部零罚时完赛，12 次恢复成功。19,903 帧、17,745 次视觉对照无差异。默认模式较原始 RGB 减少约 89% 像素传输量。另验收独立运行、回放和校验故障停车。仅限仿真测试。

首次使用请将 Source 和 Runtime 解压到同一目录。开发者可额外解压 Development。请使用 SHA256SUMS.txt 核对附件。具体要求见 INSTALL.md，操作说明见 USAGE.md。

本版基于 Windows、Unity 2022.3.62f3 和 QEMU LA464。第三方组件沿用原许可，仅用于本项目私有开发和测试。
