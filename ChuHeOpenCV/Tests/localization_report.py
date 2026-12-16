"""Run the simulated guest or summarize existing batch directories."""
import csv, html, json, math, os, re, subprocess, sys, time
from pathlib import Path

root=Path(__file__).resolve().parents[1]
os.chdir(root)
batches=Path("Build/Captures/Batch")
paths=[batches/x for x in sys.argv[1:]]
if not paths:
    for a,spec in [(False,["42+3","317+1"]),(True,["45+2","125+1"])]:
        env=dict(os.environ,CHUHE_POSE_TEST="slip",CHUHE_KING="cycle" if a else "")
        p=subprocess.Popen([sys.executable,"-B","-X","utf8","Tests/nav_series.py","manual","v36",*spec],
                           stdout=subprocess.PIPE,encoding="utf8",env=env)
        for line in p.stdout:
            print(line,end="",flush=True)
            m=re.search(r"^END Unity-\d+.txt (\d+_\d+_\d+) ",line)
            if m:paths.append(batches/m[1])
        if p.wait():raise SystemExit("Batch failed, see Logs/V36.")
    if len(paths)!=4:raise SystemExit("Incomplete set")
def read(file):
    with file.open(encoding="utf-8-sig") as f:return list(csv.DictReader(f))
records=[]
for folder in paths:
    cfg=json.loads((folder/"settings.json").read_text(encoding="utf-8-sig"))
    metrics=read(folder/"localization.csv")
    runs=read(folder/"results.csv")
    if not runs or len(metrics)!=len(runs):raise ValueError(folder)
    for row,r in zip(metrics,runs):
        if row["map"].lstrip("A")!=r["seed"] or row["status"]!="Done" or r["presses"]!=r["beacons"] or any(int(r[k]) for k in ("T2","T3","T4")):
            raise ValueError((folder,r))
        if any(int(row[k])<1 for k in ("race_samples","tof_updates","grid_updates")):raise ValueError(row)
        if not all(math.isfinite(float(v)) for k,v in row.items() if k not in ("map","status")):raise ValueError(row)
        row.update(driver="LA464" if "LA464" in r["driver"] else r["driver"],folder=folder.name,
                   slip=cfg["slip"],bias=cfg["gyroDrift"],noise=cfg["noise"])
        records.append(row)
def rms(rows,key,n):
    return math.sqrt(sum(float(x[key])**2*int(x[n]) for x in rows)/sum(int(x[n]) for x in rows))
out=Path("Logs")/("Pose-"+str(time.time_ns()))
out.mkdir(parents=True)
with (out/"summary.csv").open("w",encoding="utf-8-sig",newline="") as f:
    writer=csv.DictWriter(f,fieldnames=records[0])
    writer.writeheader()
    writer.writerows(records)
page="""<!doctype html><html lang="zh"><meta charset="utf-8"><title>楚河寻宝 · 定位对照</title>
<style>body{font:16px/1.65 'Microsoft YaHei',sans-serif;background:#0e1b29;color:#e4f1f8;max-width:1140px;margin:40px auto;padding:0 24px}
h1{margin:4px 0}h2{font-size:19px;color:#63e1c2;margin-top:36px}a{color:#85cffd}p{color:#b1c4d5}
table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums;text-align:right}td,th{padding:9px;border-bottom:1px solid #334557}
th{font-size:14px;color:#b6cadb}td:first-child,th:first-child{text-align:left}tr:hover{background:#1c3144}
b{color:#64e6c7}small{color:#aec7dd}details{margin:22px 0}summary{cursor:pointer}</style>
<small>楚河寻宝　/　传感器定位</small><h1>定位误差对照</h1>
<p>表内位置误差单位为毫米。轮速与融合两列为位置均方根误差，峰值为融合最大误差。点击地图编号查看原始测量。<a href="summary.csv">导出汇总 CSV</a></p>"""
groups={}
for r in records:groups.setdefault((r["driver"],r["slip"],r["bias"],r["noise"]),[]).append(r)
for (driver,slip,bias,noise),rows in groups.items():
    title=f"{driver}　打滑 {slip:.0%}　陀螺偏置 {bias:g}°/s　噪声 {noise:g}"
    page+=f"<h2>{html.escape(title)}</h2>"
    page+='<table><tr><th>地图</th><th>计时段轮速</th><th>计时段融合</th><th>计时段峰值</th><th>全程轮速</th><th>全程融合</th><th>全程峰值</th><th>航向 RMS °</th><th>测距 / 白线</th></tr>'
    for r in rows:
        page+=f"""<tr><td><a href="../../Build/Captures/Batch/{r['folder']}/localization.csv">{r['map']}</a></td>"""
        for k in ("race_wheel_rmse_mm","race_fused_rmse_mm","race_max_mm","wheel_rmse_mm","fused_rmse_mm","max_mm","yaw_rmse_deg"):
            val=r[k]
            if "fused" in k:val=f"<b>{val}</b>"
            page+=f"<td>{val}</td>"
        page+=f"<td>{r['tof_updates']} / {r['grid_updates']}</td></tr>"
    page+="</table>"
    print(title,len(rows))
    for label,prefix in [("寻宝与夺宝","race_"),("全程","")]:
        x,y=[rms(rows,prefix+k+"_rmse_mm",prefix+"samples") for k in ("wheel","fused")]
        peak=max(float(r[prefix+"max_mm"]) for r in rows)
        desc=f"{label}　{x:.2f} → {y:.2f} mm　峰值 {peak:.2f} mm"
        print(desc)
        page+=f"<p>{desc}</p>"
page+="""
<details open><summary>如何读这份报告</summary>
<p>完成发车定位后按 100 Hz 采样。计时段截至进入擒将，全程含推将和驶离。汇总按有效样本数加权。两种估计使用相同的起始位置和编码器记录，纯轮速估计不参与驾驶。仿真真值只在评分端计算误差。测距与白线为通过筛选的观测次数，可在同一帧内多次更新。</p>
<p>这些数值来自模拟环境。推将时车轮持续转动，车身受接触阻力影响，出界后可见地标减少，峰值可能上升。实车需要重新标定相机、测距安装位和车轮参数。</p></details></html>"""
(out/"index.html").write_text(page,encoding="utf8")
print(out.resolve()/"index.html")
