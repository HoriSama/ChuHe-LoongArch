"""Exercise the live C++ map service, verify the guest boards and build an offline viewer."""
import csv, json, os, re, subprocess, sys, time
from pathlib import Path

root=Path(__file__).resolve().parents[1]
os.chdir(root)
out=Path("Logs")/("MapReport-"+str(time.time_ns()))
out.mkdir()
def run(script):
    log=out/(script+".log")
    env=dict(os.environ,CHUHE_COMPARE_POSE="1",CHUHE_COMPARE_MAP="1",CHUHE_POSE_TEST="",CHUHE_RECOVERY_TEST="")
    print("Running",script,log,flush=True)
    with log.open("wb") as f:
        subprocess.run([sys.executable,"-B","-X","utf8","Tests/"+script+".py"],env=env,stdout=f,stderr=subprocess.STDOUT,check=True)
    return log

def rows(path):
    with path.open(encoding="utf-8-sig",newline="") as f:return list(csv.DictReader(f))
def fields(line):
    return dict(re.findall(r'(\w+)=([^\s]+)',line))
def record(tag,raw):
    lines=[line for line in raw.splitlines() if line.startswith(tag+" ")]
    if len(lines)!=1:raise ValueError((tag,lines))
    return fields(lines[0])
def verify(test,stamp,folder):
    host=Path(f"Logs/Unity-{stamp}.txt").read_text(encoding="utf8",errors="replace")
    guest=Path(f"Logs/Loong-{stamp}.txt").read_text(encoding="utf8",errors="replace")
    board=Path("Build/Captures/Batch")/folder
    races=rows(board/"results.csv")
    metrics=rows(board/"localization.csv")
    timeline=rows(board/"decisions.csv")
    maps=[fields(l) for l in guest.splitlines() if l.startswith("MAP_BOARD slot=1 ")]
    audit=[fields(l) for l in host.splitlines() if l.startswith("CV_AUDIT ")]
    stats=record("MAP_STATS",host)
    exit=record("MAP_EXIT",guest)
    pose=record("POSE_COMPARE",host)
    if not (len(races)==len(maps)==len(metrics)==len(audit)==int(stats["starts"])>0):
        raise ValueError(("missing board",stamp))
    if not (int(stats['snapshots'])>0 and stats["snapshots"]==stats["checks"] and int(stats["mismatches"])==0
            and stats["frames"]==exit["frames"] and int(pose["decisions"])==0
            and float(pose["max_mm"])<=.01 and float(pose["max_deg"])<=.001 and "CAR_EXIT=0" in guest):
        raise ValueError((stamp,stats))
    if test not in ("正常对照","打滑与噪声") and int(stats["frozen"])==0:
        raise ValueError(("no frozen snapshot",stamp))
    totals.append(dict(stamp=stamp,scenario=test,**stats,tiles=exit["tiles"]))
    for race,m,detail,a in zip(races,maps,metrics,audit):
        seed=race["seed"]
        grid=m["grid"];cross=m["crossed"]
        ids=[c for c in grid if c.isdigit()]
        if (len(grid)!=90 or len(cross)!=90 or set(grid)-set('?.WB*123456789')
            or set(cross)-set("01") or 90-grid.count('?')!=int(m["known"])
            or len(set(ids))!=len(ids) or len(ids)+grid.count("*")!=int(m["pads"])
            or grid.rfind('B')!=int(m["king"]) or cross.count('1')!=int(m["visited"])
            or any(v=='1' and not (k.isdigit() or k=='*') for v,k in zip(cross,grid))):
            raise ValueError(("inconsistent map",stamp,m))
        if not (a["seed"]==seed==detail["map"].lstrip("A") and a["wrong"]=="0" and race["status"]=="done"
                and race["presses"]==race["beacons"] and not any(int(race[k]) for k in ["T2","T3","T4"])):
            raise ValueError(("race failed",stamp,race,a))
        history=[]
        for t in timeline:
            if t["seed"]!=seed:continue
            g=list(t["grid"])
            for pair in t["ids"].split():
                j,d=pair.split('=')
                if d!="0":g[int(j)]=d
            if len(g)!=90 or 90-g.count('?')!=int(t['known']):raise ValueError(t)
            history.append([t['time'],t["action"],''.join(g),int(t["red"]),int(t["goal"])])
        if not history:raise ValueError(("timeline missing",seed))
        history.append([race["elapsed_s"],"龙芯终局地图",grid,-1,-1])
        boards.append(dict(map=detail['map'],scenario=test,stamp=stamp,batch=folder,ids=len(ids),
                           matched=a["matched"],dark=race["dark_total"],**m,history=history))

sources=sys.argv[1:] or [run("recovery"),run("localization_report")]
boards=[];totals=[]
for src,tests in zip(sources,[["位姿跳变","A 系列跳变","相机中断","黑屏搬车","持续画面搬车","后段跳变","正常对照"],["打滑与噪声"]*4]):
    runs=re.findall(r"^END Unity-(\d+)\.txt (\d+_\d+_\d+) launch 0 review \[\]",Path(src).read_text(encoding="utf-8-sig"),re.M)
    if len(runs)!=len(tests):raise ValueError(("incomplete",src,len(runs)))
    for test,(stamp,folder) in zip(tests,runs):verify(test,stamp,folder)
if len(boards)!=19:raise RuntimeError("missing tests")
def write_csv(name,data):
    with (out/name).open("w",encoding="utf-8-sig",newline="") as f:
        w=csv.DictWriter(f,[k for k in data[0] if k!="history"],extrasaction="ignore")
        w.writeheader();w.writerows(data)
write_csv("boards.csv",boards);write_csv("checks.csv",totals)
total={k:sum(int(row[k]) for row in totals) for k in ["checks","frames","tiles","frozen","mismatches"]}
total["matched"]=sum(int(r["matched"]) for r in boards)
src=Path("Tests/map_view.html").read_text(encoding='utf8')
data=json.dumps([boards,total],ensure_ascii=False,separators=(',',':')).replace("<",r"\u003c")
(out/"index.html").write_text(src.replace("/*DATA*/",data),encoding="utf8")
print("PASS",len(boards),total,out.resolve()/"index.html")

