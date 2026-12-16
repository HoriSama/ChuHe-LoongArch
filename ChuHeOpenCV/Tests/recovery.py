"""Launch sensor-loss regressions or verify archived Unity logs (case:filename)."""
import csv,html,json,os,re,subprocess,sys,time
from pathlib import Path

root=Path(__file__).resolve().parents[1]
os.chdir(root)
out=Path("Logs")/("Recovery-"+str(time.time_ns()))
out.mkdir(parents=True)
cases={"jump":"位置与航向跳变","late":"第 22 秒跳变","blind":"相机中断","silent":"画面连续时搬车","carry":"黑屏期间搬车","clean":"正常对照"}
def run():
    for case,spec,a in [("jump","42+3",False),("jump","45+2",True),("blind","42+1",False),
                        ("carry","42+1",False),("silent","42+3",False),("late","42+1",False),("clean","317+1",False)]:
        env=dict(os.environ,CHUHE_KING="cycle" if a else "",CHUHE_RECOVERY_TEST="" if case=="clean" else case,CHUHE_POSE_TEST="")
        p=subprocess.run([sys.executable,"-B","-X","utf8","Tests/nav_series.py","manual","v36",spec],
                         env=env,stdout=subprocess.PIPE,encoding="utf8")
        print(p.stdout,flush=True)
        match=re.search(r"^END (Unity-\d+\.txt)",p.stdout,re.M)
        if not match or p.returncode:raise RuntimeError(case+" "+spec)
        yield case,match[1]

def check(case,name):
    data=(Path("Logs")/name).read_text(encoding="utf-8",errors="replace")
    folders=re.findall(r"^BENCH .*?(\d{8}_\d{6}_\d{7})\s*$",data,re.M)
    if len(folders)!=1:raise ValueError(name)
    batch=Path("Build/Captures/Batch")/folders[0]
    cfg=json.loads((batch/"settings.json").read_text(encoding="utf-8-sig"))
    with (batch/"results.csv").open(encoding="utf-8-sig") as f:
        races=list(csv.DictReader(f))
    events=[dict(re.findall(r"(\w+)=([^ ]+)",x)) for x in data.splitlines() if x.startswith("FIX ")]
    stats=[dict(re.findall(r"(\w+)=([^ ]+)",x)) for x in data.splitlines() if x.startswith("RECOVERY ")]
    moves=dict(re.findall(r"^DISPLACED map=(\S+) mm=([\d.]+)",data,re.M))
    held=set(re.findall(r"^SILENT map=(\S+) time=[\d.]+ held=True stable=True",data,re.M))
    expected=int(case!="clean")
    if not races or len(stats)!=len(races) or len(events)!=len(races)*expected:raise ValueError(name)
    for race in races:
        stat=next(x for x in stats if x["seed"]==race["seed"])
        if int(stat["fixes"])!=expected or race["status"]!="done" or race["presses"]!=race["beacons"] or any(int(race[k]) for k in ["T2","T3","T4"]):
            raise ValueError((name,stat,race))
        e=next((v for v in events if v["map"].lstrip("A")==race["seed"]),{})
        if expected and not (e and int(e["moving"])==0 and 2<=int(stat["scans"])<=4 and
                             0<=float(e["mm"])<12 and 0<=float(e["deg"])<1.5):
            raise ValueError((name,e))
        number=e.get("map",race["seed"])
        if case in ("carry","silent") and float(moves.get(number,0))<500:raise ValueError("Displacement not exercised")
        if case=="silent" and number not in held:raise ValueError("Unprotected first frame "+number)
        yield dict(first_hold="PASS" if case=="silent" else "",driver=race["driver"],case=case,map=number,slip=cfg["slip"],drift=cfg["gyroDrift"],noise=cfg["noise"],scans=stat["scans"],wait=e.get("wait",""),
                   error_mm=e.get("mm",""),angle_deg=e.get("deg",""),displaced_mm=moves.get(number,""),
                   commands=e.get("moving",""),log=name,batch=batch.name)

inputs=[a.split(":",1) for a in sys.argv[1:]] or run()
rows=[r for case,name in inputs for r in check(case,name)]
with (out/"summary.csv").open("w",encoding="utf-8-sig",newline="") as f:
    writer=csv.DictWriter(f,fieldnames=rows[0])
    writer.writeheader()
    writer.writerows(rows)
page="""<!doctype html><html lang="zh"><meta charset="utf-8"><title>楚河寻宝 · 全局重定位</title>
<style>body{font:16px/1.7 'Microsoft YaHei',sans-serif;max-width:1180px;margin:40px auto;padding:0 22px;background:#101d29;color:#d5e7f3}
h1{margin:8px 0}small,a,b{color:#60e6c2}p{color:#a8c1d6}table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}
td,th{padding:10px 6px;text-align:right;border-bottom:1px solid #294154}td:first-child,th:first-child{text-align:left}
th{position:sticky;top:0;background:#243c54}tr:hover{background:#203949}</style>
<small>楚河寻宝　/　定位专项</small><h1>全场搜索与失位恢复</h1>"""
fault=[r for r in rows if r["case"]!="clean"]
page+=f"<b>{len(fault)} 场恢复　·　{len(rows)-len(fault)} 场正常对照　·　全部完赛，零罚时</b>　<a href='summary.csv'>汇总 CSV</a>"
page+="""<p>恢复用时从进入重定位状态起算，不含等待画面返回的时间。误差为确认位置的瞬间与模拟真值的差值。搬车列为搬移后定位偏差。画面连续搬车场景另检查首帧停车，以及恢复前格子类别、信标编号、探访记录是否保持不变。扫描期间平移指令均为零，车辆制动有惯性。点击地图查看比赛报告，点击场景查看原始日志。</p>
<table><tr><th>视觉模式</th><th>地图</th><th>场景</th><th>搬车 mm</th><th>扫描次数</th><th>恢复 s</th><th>位置误差 mm</th><th>航向误差 °</th></tr>"""
for r in rows:
    stress=f" · 打滑 {r['slip']:.0%}，偏置 {r['drift']}°/s，噪声 {r['noise']}" if r['slip'] or r['drift'] or r['noise'] else ""
    page+=f"""<tr><td>{html.escape(r['driver'])}</td><td><a href="../../Build/Captures/Batch/{r['batch']}/report.html">{r['map']}</a></td><td><a href="../{r['log']}">{cases[r['case']]}{stress}</a></td>"""
    for k in ("displaced_mm","scans","wait","error_mm","angle_deg"):page+=f"<td>{r[k] or '—'}</td>"
    page+="</tr>"
(out/"index.html").write_text(page+"</table></html>",encoding="utf8")
for k in ("wait","error_mm","angle_deg"):
    a=[float(r[k]) for r in fault]
    if a:print(k,min(a),max(a))
print("PASS",len(rows),out.resolve()/"index.html")

