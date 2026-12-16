"""Check the MIS1 scheduler, navigation, map and localization. Optional saved logs."""
import csv, os, re, subprocess, sys, time
from pathlib import Path

os.chdir(Path(__file__).resolve().parents[1])
out=Path("Logs")/("MissionReport-"+str(time.time_ns()))
out.mkdir()
env=dict(os.environ,CHUHE_COMPARE_MISSION="1",CHUHE_COMPARE_PLAN="1",
         CHUHE_COMPARE_MAP="1",CHUHE_COMPARE_POSE="1",CHUHE_RECOVERY_TEST="",
         CHUHE_POSE_TEST="",CHUHE_DISPLACEMENT_DEMO="",CHUHE_KING="",CHUHE_NAV="v36")
def run(name,*args,manual=False):
    log=out/(name+".log")
    print("Running",name,log,flush=True)
    with log.open("wb") as f:
        subprocess.run([sys.executable,"-B","-X","utf8",*args],check=True,stdout=f,stderr=subprocess.STDOUT,
                       env=dict(env,CHUHE_RECOVERY_TEST="mission" if manual else ""))
    return log

def text(path):
    return Path(path).read_text(encoding="utf-8-sig",errors="replace")
def read(path):
    with path.open(encoding="utf-8-sig",newline="") as f:return list(csv.DictReader(f))
def records(raw,tag):
    return [dict(re.findall(r"(\w+)=([^\s]+)",line)) for line in raw.splitlines() if line.startswith(tag+" ")]
def only(raw,tag):
    r=records(raw,tag)
    if len(r)!=1:raise ValueError((tag,r))
    return r[0]
def verify(ok,*facts):
    if not ok:raise ValueError(facts)
def extract(path):
    matches=re.findall(r"^END Unity-(\d+).txt (\d+_\d+_\d+) launch 0 review \[\]",text(path),re.M)
    verify(len(matches)==1,path)
    return matches[0]

logs=sys.argv[1:]
if not logs:
    logs=[run("recovery","Tests/recovery.py"),run("slip","Tests/localization_report.py"),
          run("manual","Tests/nav_series.py","manual","v36","317+1",manual=True),
          run("fault","launch.py","loongcv","audit","cv-fault-mission")]
verify(len(logs)==4,"Expected recovery, slip, manual and mission CRC logs")
verify("VISION_STOP_PASS mission" in text(logs[3]),"No mission CRC stop evidence")
p=run("planning","Tests/loong_planner.py",*logs[:2])
plan=Path("Logs")/re.search(r"Logs[\\/](PlanReport-\d+)[\\/]index.html",text(p))[1]
races=read(plan/"races.csv")
checks=read(plan/"checks.csv")
stamp,batch=extract(logs[2])
checks.append(dict(stamp=stamp,scenario="手动恢复与停车",maps="317"))
extra=read(Path("Build/Captures/Batch")/batch/"results.csv")[0]
verify(extra["status"]=="done" and extra["presses"]==extra["beacons"] and
       all(int(extra[k])==0 for k in ("T2","T3","T4")),extra)
races.append(dict(stamp=stamp,batch=batch,scenario=checks[-1]["scenario"],map="317",
                  elapsed=extra["elapsed_s"],score=extra["score_s"],dark=extra["dark_before"]))
rows=[];events=plans=waits=0;peak=cost=0.
for test in checks:
    key=test["stamp"]
    src=text("Logs/Loong-"+key+".txt")
    unity=text("Logs/Unity-"+key+".txt")
    g=only(src,"MISSION_EXIT");h=only(unity,"MISSION_STATS")
    verify("MISSION_LINK LA464 MIS1" in unity and not any(x in unity for x in ("MISSION_DIFF","PLAN_DIFF","MAP_DIFF","POSE_DIFF")),
           key,"unmatched state")
    verify(h["checks"]==g["events"]==h["events"] and h["mismatches"]=="0" and
           g["ticks"]==h["ticks"] and g["plans"]==h["plans"]==only(src,"PLAN_EXIT")["steps"] and
           int(g["events"])==int(g["images"])+int(g["ticks"])+int(g["manual"]),key,g,h)
    for tag in ("PLAN_STATS","MAP_STATS"):
        stat=only(unity,tag)
        verify(stat["mismatches"]=="0" and int(stat["checks"])>0,key,stat)
    verify(only(unity,"POSE_COMPARE")["decisions"]=="0",key)
    manual=key==stamp
    if manual:
        terminal=only(unity,"MISSION_TERMINAL")
        verify(terminal["phase"]=="Done" and terminal["stopped"]=="True" and terminal["recoveries"]=="1",terminal)
    verify(int(g["manual"])==int(manual),key)
    events+=int(h["checks"]);plans+=int(g["plans"])
    cost+=float(h["mean_ms"])*int(h["checks"]);peak=max(peak,float(h["max_ms"]))
    group=[r for r in races if r["stamp"]==key]
    lost=records(src,"MISSION_LOST");fixed=records(src,"MISSION_FIXED")
    fixes=records(unity,"FIX")
    fault=test["scenario"] not in ("打滑与噪声","正常对照")
    verify(len(lost)==len(fixed)==len(fixes)==(len(group) if fault else 0),key,lost,fixed,fixes)
    phases=records(src,"MISSION_PHASE")
    for i,r in enumerate(group):
        seq=[]
        while phases and (not seq or phases[0]["phase"]!="1"):seq.append(phases.pop(0))
        verify([x["phase"] for x in seq] in (["1","2","3"],["1","2","3","4"]),key,seq)
        verify(all(x["slot"]=="1" for x in seq) and int(seq[1]["accepted"])==len(r["dark"].split("|")),key,seq)
        times=[float(x["t"]) for x in seq]
        verify(0<times[0]<times[1]<times[2]<=float(r["elapsed"]),key,times)
        start=end=reason=""
        if fault:
            a,b,c=lost[i],fixed[i],fixes[i]
            verify(all(a[k]==b[k] for k in ("phase","dark","epoch","slot")) and c["moving"]=="0"
                   and c["map"]==r["map"],key,a,b,c)
            start=float(a["t"]);end=float(b["t"])
            verify(start<end<=start+14 and abs(end-float(c["time"]))<.02,key,a,b,c)
            if manual:
                verify(len(seq)==4 and a["cause"]=="1" and a["phase"]=="1" and a["dark"]=="1",key,a,seq)
            reason=["","手动请求","位姿跳变","相机中断","编码器跳变","边界冲突","测距冲突","观测丢失"][int(a["cause"])]
            waits+=1
        rows.append(dict(scenario=r["scenario"],map=r["map"],collect=times[0],push=times[1],exit=times[2],
                         done=times[3] if len(times)>3 else "",finish=r["elapsed"],score=r["score"],
                         reason=reason,stop=start,fix=end,dark=r["dark"],stamp=key,batch=r["batch"]))
    verify(not phases,key,phases)
verify(len(rows)==20 and waits==12 and events>plans>0,"suite coverage")
with (out/"missions.csv").open("w",encoding="utf-8-sig",newline="") as f:
    writer=csv.DictWriter(f,fieldnames=rows[0]);writer.writeheader();writer.writerows(rows)

page=f"""<!DOCTYPE html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>楚河寻宝 · 龙芯任务状态机</title><style>
body{{background:#0b1722;color:#ecf5ff;max-width:1200px;margin:35px auto;padding:0 22px;font:15px/1.75 "Microsoft YaHei",sans-serif}}
h1{{margin:4px 0}}p,small{{color:#afc6d7}}a,b{{color:#56e1ce;text-decoration:none}}a:hover{{text-decoration:underline}}
main{{display:flex;flex-wrap:wrap;gap:32px;padding:13px 0;border-block:1px solid #283e50}}b{{display:block;font-size:24px}}
table{{width:100%;white-space:nowrap;border-collapse:collapse;font-variant-numeric:tabular-nums}}
td,th{{padding:8px 10px;text-align:right;border-bottom:1px solid #294153}}th{{background:#1b3245}}tr:hover{{background:#172b3e}}
div{{overflow:auto}}.track{{height:15px;position:relative;min-width:240px;border-radius:4px;overflow:hidden}}
i{{height:5px;position:absolute;top:5px;background:white}}
</style>
<small>楚河寻宝　/　QEMU LA464　/　MIS1</small><h1>龙芯任务状态机</h1>
<p>19 场回归及 1 场手动恢复专项，覆盖 7 张图，含重复场次。各局由龙芯决策，Unity 独立评分。</p>
<main><span><b>20 / 20</b>零罚时完赛</span><span><b>{events:,}</b>调度事件核对</span>
<span><b>0</b>调度差异</span><span><b>{waits} / 12</b>失位恢复</span><span><b>通过</b>CRC 故障停车</span></main>
<p>在同一时间轴上查看 <span style="color:#50b6f4">寻宝</span>、<span style="color:#46cbb2">夺宝</span>、<span style="color:#ecb25f">推将</span> 和 <span style="color:#bb9bf6">驶离</span>。白线为停车重定位区间。时间单位为仿真秒，表内阶段时间来自龙芯，完赛时间来自裁判。点击场景打开客机日志，点击地图打开逐局报告。</p>
<div><table><tr><th>地图</th><th>场景</th><th>阶段时间轴</th><th>进入夺宝</th><th>推将</th><th>驶离</th><th>完赛</th><th>故障或请求</th><th>恢复耗时</th><th>成绩</th></tr>"""
scale=100/max(float(r["finish"]) for r in rows)
for r in rows:
    a,b,c,d=[round(float(r[k])*scale,4) for k in ("collect","push","exit","finish")]
    bar=f"linear-gradient(90deg,#50b6f4 0 {a}%,#46cbb2 {a}% {b}%,#ecb25f {b}% {c}%,#bb9bf6 {c}% {d}%,#233444 {d}%)"
    mark=elapsed=""
    if r["reason"]:
        elapsed=f'{r["fix"]-r["stop"]:.2f}'
        mark=f'<i title="{r["stop"]:.2f} – {r["fix"]:.2f}" style="left:{r["stop"]*scale}%;width:{float(elapsed)*scale}%"></i>'
    page+=f"""<tr><td><a href="../../Build/Captures/Batch/{r['batch']}/report.html">{r['map']}</a></td>
    <td><a href="../Loong-{r['stamp']}.txt">{r['scenario']}</a></td><td><div class="track" style="background:{bar}">{mark}</div></td>
    <td>{r['collect']:.2f}</td><td>{r['push']:.2f}</td><td>{r['exit']:.2f}</td><td>{r['finish']}</td><td>{r['reason'] or '—'}</td><td>{elapsed or '—'}</td><td>{r['score']}</td></tr>"""
page+=f"""</table></div><p>最后一场在借道后模拟 F10，请求前后均处于夺宝阶段，暗灯额度保持已用。专项测试持续采集出界后的传感器读数，直到龙芯于 {rows[-1]['done']:.2f} 秒自主判定车体越界并输出停车。常规场次在裁判判定完赛时结束。</p>
<p>调度消息平均往返 {cost/events:.3f} ms，最大 {peak:.3f} ms。仅统计 MIS1 请求，不能据此推断整车实时性。</p>
<p><a href="../{plan.name}/index.html">19 场规划、建图和定位核对</a>　<a href="missions.csv">逐场数据 CSV</a>　<a href="../Unity-{stamp}.txt">手动恢复日志</a></p></html>"""
(out/"index.html").write_text(page,encoding="utf-8")
print("MISSION_PASS",len(rows),events,plans,waits,cost/events,peak,out.resolve()/"index.html")

