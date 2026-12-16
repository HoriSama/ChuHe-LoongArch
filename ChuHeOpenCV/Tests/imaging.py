"""Run the Unity camera profiles against the LA464 full-frame receiver."""
import csv, os, re, subprocess, sys, time
from pathlib import Path
os.chdir(Path(__file__).resolve().parents[1])
profiles=("clean","dim","glare","motion","cover","mixed")
def require(ok,*details):
    if not ok:raise RuntimeError(details)
def read(p):
    return p.read_text(encoding="utf-8-sig",errors="replace")
def check(folder,mode):
    log=read(folder/(mode+".log"))
    match=re.search(r"END Unity-(\d+).txt (\d+_\d+_\d+) launch 0 review \[\]",log)
    require(match,mode,log[-400:])
    stamp,batch=match.groups()
    u=read(Path("Logs/Unity-"+stamp+".txt"))
    g=read(Path("Logs/Loong-"+stamp+".txt"))
    require("IMAGING "+mode in u and "RGB_LINK LA464 RGB24" in u and "CAR_EXIT=0" in g,mode)
    confirmed=re.search(r"CV_AUDIT seed=317 matched=(\d+) wrong=0\b",u)
    adjusted=re.search(r"OPTICS_EXIT adjusted=(\d+) frames=(\d+)",g)
    require(confirmed and int(confirmed[1]) and adjusted,mode,stamp)
    count,frames=map(int,adjusted.groups())
    require(0<=count<=frames and frames>0 and (count>0)==(mode in ("dim","glare","mixed")),mode,count,frames)
    path=Path("Build/Captures/Batch")/batch/"results.csv"
    row,=csv.DictReader(read(path).splitlines())
    require(row["status"]=="done" and row["presses"]==row["beacons"] and row["seed"]=="317"
        and all(float(row[k])==0 for k in ("T2","T3","T4")),row)
    return dict(profile=mode,frames=frames,adjusted=count,matched=int(confirmed[1]),wrong=0,
                time_s=row["elapsed_s"],score_s=row["score_s"],stamp=stamp,batch=batch)
def report(folder,rows):
    names=dict(zip(profiles,("标准","弱光噪声","过曝眩光","运动模糊","局部遮挡","综合干扰")))
    total=sum(r["matched"] for r in rows)
    page=f"""<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>成像压力测试 · 楚河寻宝</title>
<style>
body{{margin:6vw auto;padding:0 4%;max-width:1024px;background:#101d2a;color:#eaf1f6;font:16px/1.6 "Microsoft YaHei",sans-serif}}
h1{{margin:0;font-size:32px}}small,p{{color:#b1c7da}}a,b{{color:#66e2cf}}a{{text-underline-offset:4px}}
table{{width:100%;white-space:nowrap;border-collapse:collapse;text-align:right}}td,th{{padding:13px 10px;border-bottom:1px solid #344555}}td:first-child,th:first-child{{text-align:left}}
meter{{width:90px;vertical-align:middle}}div{{overflow:auto}}header{{padding:20px 0;font-size:20px}}
</style><small>楚河寻宝　/　QEMU LA464　/　317 号地图</small>
<h1>成像压力测试</h1><header>零罚时完赛 <b>6 / 6</b>　　 已确认读数 <b>{total}</b>　　 误读 <b>0</b></header>
<div><table><tr><th>场景与回放数据</th><th>图像帧数</th><th>补偿帧数</th><th>确认读数</th><th>完赛秒数</th><th>计分秒数</th></tr>"""
    for r in rows:
        page+=f"""<tr><td><a href="../../Build/Captures/Batch/{r['batch']}/report.html">{names[r['profile']]}</a></td>
<td>{r['frames']}</td><td><meter min="0" max="{r['frames']}" value="{r['adjusted']}"></meter> {r['adjusted']}</td>
<td>{r['matched']}</td><td>{r['time_s']}</td><td>{r['score_s']}</td></tr>"""
    page+="""</table></div><p>同一地图分别运行六次。点击场景查看逐场记录。确认读数可能包含对同一信标的重复观测，未读出数字的帧不计入。完赛时间采用仿真时钟。</p>
<a href="summary.csv">下载明细 CSV</a></html>"""
    (folder/"index.html").write_text(page,encoding="utf8")
def main():
    replay=len(sys.argv)>1
    folder=Path(sys.argv[1]) if replay else Path("Logs")/("Imaging-"+str(time.time_ns()))
    if not replay:folder.mkdir()
    print(folder,flush=True)
    errors=[]
    rows=[]
    for mode in profiles:
        if not replay:
            env={k:v for k,v in os.environ.items() if not k.startswith("CHUHE_")}
            env["CHUHE_IMAGING"]=mode
            with (folder/(mode+".log")).open("xb") as f:
                result=subprocess.run([sys.executable,"-B","-X","utf8","Tests/nav_series.py","manual","v36","317+1"],
                                      stdout=f,stderr=subprocess.STDOUT,env=env)
            if result.returncode:
                errors.append(mode)
                print("FAILED",mode,flush=True)
                continue
        try:
            row=check(folder,mode)
        except RuntimeError as exc:
            print("FAILED",exc,flush=True)
            errors.append(mode)
            continue
        rows.append(row)
        print(row,flush=True)
    require(not errors,errors)
    with (folder/"summary.csv").open("w",encoding="utf-8-sig",newline="") as f:
        w=csv.DictWriter(f,fieldnames=rows[0].keys())
        w.writeheader()
        w.writerows(rows)
    report(folder,rows)
    print("IMAGING_SUITE_PASS",len(rows),sum(r["matched"] for r in rows))
if __name__=="__main__":main()
