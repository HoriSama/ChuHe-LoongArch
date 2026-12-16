# 新组员交接清单

主工程在 [ChuHeOpenCV](ChuHeOpenCV/)，当前能在 Windows 完成闭环比赛。电脑上的 Unity 负责虚拟赛场，QEMU 里的龙芯 Linux 运行 C++ 控制程序。实体板型号、摄像头和底盘接口尚未确定。接手后先复现一次虚拟比赛，再按[实物接入指南](HARDWARE.md)逐步替换。

## 第一周建议交付

| 顺序 | 谁来做 | 能交给下一位的结果 |
| --- | --- | --- |
| 1 | 仓库负责人 | 成员用自己的 GitHub 账号能打开私库、下载版本附件、拉取代码。保留原版标签和校验清单 |
| 2 | 每位开发者 | 按[安装](INSTALL.md)在新目录启动成功，提交本机的 VERIFY_OK 和一对 Unity、Loong 日志到组内记录 |
| 3 | 算法同学 | 按[操作](USAGE.md)复现 361767927 与 A363320080，能说明一次转向碰将和一次横推提前停车的原因 |
| 4 | 嵌入式同学 | 按[硬件登记表](HARDWARE.md#到货登记)确认板卡、系统和设备接口，列出能编译的模块与缺少的驱动 |
| 5 | 联调负责人 | 固定地图清单与版本，建立仿真、板端回放、板控虚拟车、台架、低速实车五列验收表。未跑项目标为待测 |

交接验收建议让新成员离开原作者的电脑，独立从下载、校验做到复测并找到失败记录。旧电脑上的绝对路径和登录信息无需复制。

## 仓库与发布责任

- 给组员授予私库访问权限与转移仓库所有权是两件事。负责人先核对成员账号、各自权限和后续发布人。接收人独立验证能看到代码和 Releases，再决定是否变更所有者。不要交接个人密码、访问令牌或本机凭证目录。
- [发布脚本](ReleaseTools/publish.py)固定检查 HoriSama 的账号、仓库全名、私有状态和推送地址。普通协作者用自己的分支提交改动，由当前维护人发布。如果以后仓库改名或转移，请同步审查脚本中的 owner、repo、登录身份、地址及文档链接，保留私库、目标仓库和附件校验。新成员无需运行发布脚本即可使用项目。
- Git 管理源码。QEMU 镜像、播放器、工具包和历史报告保存在 Releases。先在组内受控存储备份同一版的三个 ZIP 与 SHA256SUMS.txt。源码检出或只复制 Build 都不足以完整恢复。安装包不能代替 Git 提交历史。
- 发布工具按 [pack.py](ReleaseTools/pack.py) 中的明确路径收集历史证据。重建时先恢复前一版 Runtime 和 Development 并核对证据目录。新增报告要更新证据清单，排除历史虚拟盘、个人日志与无关文件。放入新版本前检查资料授权与隐私。

## 从任务找到代码

以下路径除特别标注外均相对 ChuHeOpenCV。先确认修改的是 C# 参考算法还是龙芯比赛流程。

| 任务 | 主要位置 | 最小验证 |
| --- | --- | --- |
| 地图、计分、接触物理 | Assets/Scripts/FieldDraw.cs、Trial.cs、Panel.cs | F3 固定编号，校对起点、将位、灯序和 T2/T3/T4 |
| 虚拟传感器、相机与底盘 | Assets/Scripts/Telemetry.cs、LoongRGB.cs、LoongDrive.cs | 双窗查看反馈，检查轮序和图像 |
| 轮速 PID、运动学 | Fusion/servo.cpp、仓库根 src/control.hpp | BuildServo.cmd 后跑 TestChassis.cmd |
| 视觉识别与投影 | Fusion/Vision/vision.cpp、frame.hpp | 客机编译自测、固定图、TestImaging.cmd |
| 定位、建图、规划、任务 | Fusion/Vision/localization.hpp、mapping.hpp、planner.hpp、mission.hpp | 逐项运行 TestLoongPose、TestLoongMap、TestLoongPlanner、TestLoongMission 对应的 .cmd |
| C# 参考与接口 | Assets/Scripts/VisionPilot.cs、Navigator.cs、Loong*.cs | Tests/nav_unit.py 和龙芯闭环双重回归 |
| 自动化 | launch.py、Tests/stress.py、stress_ui.py、stress_worker.py | TestStress.cmd 与 Tests/check_desktop.py |

## 日常改动流程

在仓库根目录先检查 `git status -sb`，保留他人未提交的改动。用独立分支完成单一任务。例子适用于已有 Git 检出的目录。

```powershell
git switch -c team/camera-calibration
git rev-parse HEAD
git diff --stat
```

提交前按[重建表](INSTALL.md#开发版)重编改过的部分。先跑原问题图，再用相同清单比较普通图和 A 图。记录版本、参数、场次数、失败编号、复现命令及报告相对路径。检查变更后只暂存本次文件，推送个人分支并请组员复核。运行数据走组内受控存储，避免直接提交整个运行目录。

## 已知风险与下一步

1. 横推时曾出现约 74–75 mm 的位置超前。仿真横向离场余量已加到 130 mm，漂移成因仍需实测。先保留 A363320080 的原始轨迹作为对照。
2. 几何快测使用理想位姿。12,000 张几何图的通过率不代表摄像头闭环成绩。已确认数字的误读数也不能代替漏检率。
3. 建议先用同一清单叠加弱光、运动模糊、打滑和掉帧，记录尾部延迟、恢复次数和漏检。随后再改速度与探索策略。
4. 规则为当前工程实现，交赛前请按当届正式规程核对场地尺寸、器件限制、亮灯和罚时条件。
