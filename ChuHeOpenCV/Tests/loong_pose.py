"""Run the guest and C# against the same inputs, or combine two saved suite logs."""
from pathlib import Path
import csv, html, os, re, subprocess, sys, time

root = Path(__file__).resolve().parents[1]
os.chdir(root)
out = Path("Logs") / ("LoongPoseReport-" + str(time.time_ns()))
out.mkdir(parents=True)

def run(name):
    log = out/(name+".log")
    env = dict(os.environ, CHUHE_COMPARE_POSE="1", CHUHE_RECOVERY_TEST="", CHUHE_POSE_TEST="")
    with log.open("wb") as f:
        print(name, log, flush=True)
        subprocess.run([sys.executable, "-B", "-X", "utf8", "Tests/"+name+".py"], env=env,
                       stdout=f, stderr=subprocess.STDOUT, check=True)
    return log

def one(pattern, data):
    m = re.search(pattern, data)
    if not m:
        raise RuntimeError("Missing evidence "+pattern)
    return m

def fields(tag, text):
    return dict(re.findall(r"(\w+)=([\d.]+)", one(r"(?m)^"+tag+r" [^\n]+", text)[0]))

def parse(source, labels):
    data = Path(source).read_text(encoding="utf-8-sig")
    pairs = re.findall(r"^END Unity-(\d+).txt (\d+_\d+_\d+) launch 0 review \[\]", data, re.M)
    if len(pairs)!=len(labels):
        raise ValueError("Incomplete suite "+str(source))
    for (id, batch), label in zip(pairs,labels):
        host = Path(f"Logs/Unity-{id}.txt").read_text(encoding="utf8",errors="replace")
        guest = Path(f"Logs/Loong-{id}.txt").read_text(encoding="utf8",errors="replace")
        a = fields("POSE_COMPARE",host)
        b = fields("POSE_EXIT",guest)
        c = fields("POSE_STATS",host)
        if not re.search(r"POSE_LINK LA464 POS[12]",host) or "CAR_EXIT=0" not in guest:
            raise ValueError(id)
        with (root/"Build/Captures/Batch"/batch/"localization.csv").open(encoding="utf-8-sig") as f:
            races=list(csv.DictReader(f))
        count=len(races)
        if not count or int(b["starts"])!=count or int(b["fixes"])!=(0 if label in ("正常对照","打滑与噪声") else count):
            raise ValueError((id,b))
        # MIS1 opens one POS2 Init per lane reset before sampling. This packet
        # contains only the grid spacing and no measurement to compare.
        initializations=count if "MISSION_LINK LA464 MIS1" in host else 0
        if (int(a["decisions"]) or float(a["max_mm"])>.01 or float(a["max_deg"])>.001
                or int(a["samples"])+initializations!=int(c["requests"])):
            raise ValueError((id,a))
        if not all(r["status"]=="Done" and int(r["tof_updates"]) and int(r["grid_updates"]) for r in races):
            raise ValueError(id)
        yield dict(id=id, batch=batch, scenario=label, maps=" / ".join(r["map"] for r in races), **a, **b, **c)

sources=sys.argv[1:] or [run("recovery"),run("localization_report")]
rows=list(parse(sources[0],["估计跳变","A 系列跳变","相机中断","中断时搬车","画面连续时搬车","后段跳变","正常对照"]))
rows+=list(parse(sources[1],["打滑与噪声"]*4))
with (out/"summary.csv").open("w",newline="",encoding="utf-8-sig") as f:
    writer=csv.DictWriter(f,fieldnames=rows[0]);writer.writeheader();writer.writerows(rows)
def total(k):return sum(int(r[k]) for r in rows)
if total("starts")!=19 or total("fixes")!=11:raise ValueError("coverage")
reports=[]
for source in sources:
    path=one(r"Logs[\\/]((?:Recovery|Pose)-\d+)[\\/]index.html",Path(source).read_text(encoding="utf-8-sig"))[1]
    reports.append("../"+path+"/index.html")
page=f"""<!doctype html><html lang="zh"><meta charset="utf-8"><title>龙芯定位 · 两端对照</title>
<style>body{{max-width:1180px;margin:38px auto;padding:0 20px;font:16px/1.75 'Microsoft YaHei',sans-serif;background:#101e29;color:#dceafa}}
h1{{margin:8px 0}}b,a{{color:#7fe4c9}}p{{color:#aac1d4}}table{{width:100%;font-size:15px;border-collapse:collapse;font-variant-numeric:tabular-nums}}
td,th{{padding:10px 6px;border-bottom:1px solid #294254;text-align:right}}td:first-child,th:first-child{{text-align:left}}
th{{background:#1a3346;position:sticky;top:0}}tr:hover{{background:#21354a}}</style>
<b>楚河寻宝　/　LA464 · C++17</b><h1>龙芯定位与 C# 逐步对照</h1>
<b>{total('starts')} 场完赛　·　{total('fixes')} 次恢复　·　{total('samples'):,} 次核对　·　{total('decisions')} 次状态或计数差异</b>
<p>控制器使用客机计算结果。C# 依据相同传感器输入独立复算，表中差值为两种实现之间的最大偏差。实际仿真定位误差见下方独立报告。点击场景查看龙芯日志，点击地图查看比赛报告，点击核对次数查看 Unity 日志。</p>
<a href="{reports[0]}">失位恢复</a>　<a href="{reports[1]}">仿真误差对照</a>　<a href="summary.csv">原始汇总</a>
<table><tr><th>场景</th><th>地图</th><th>轮速采样</th><th>图像</th><th>核对次数</th><th>位置差 mm</th><th>航向差 °</th><th>平均往返 ms</th></tr>"""
for r in rows:
    page+=f"""<tr><td><a href="../Loong-{r['id']}.txt">{r['scenario']}</a></td>
<td><a href="../../Build/Captures/Batch/{r['batch']}/report.html">{html.escape(r['maps'])}</a></td>
<td>{r['ticks']}</td><td>{r['images']}</td><td><a href="../Unity-{r['id']}.txt">{r['samples']}</a></td>
<td>{r['max_mm']}</td><td>{r['max_deg']}</td><td>{r['mean_rtt_ms']}</td></tr>"""
(out/"index.html").write_text(page+"</table></html>",encoding="utf8")
print("PASS", total("samples"), out.resolve()/"index.html")
