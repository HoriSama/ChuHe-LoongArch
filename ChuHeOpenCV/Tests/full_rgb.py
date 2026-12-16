"""Verify full RGB runs, check guest counters and compare 20 races against v3.11."""
import csv, os, re, sys, subprocess, time
from pathlib import Path
os.chdir(Path(__file__).resolve().parents[1])
def run():
    env=dict(os.environ,CHUHE_COMPARE_RGB="1",CHUHE_CAMERA="")
    log=Path("Logs")/f"RGB-suite-{time.time_ns()}.log"
    print("Running full suite",log,flush=True)
    with log.open('wb') as stream:
        subprocess.run([sys.executable,"-B","-X","utf8","Tests/loong_mission.py"],
            env=env,stdout=stream,stderr=subprocess.STDOUT,check=True)
    return Path("Logs")/re.search(r"(MissionReport-\d+)[\\/]index.html",log.read_text(encoding="utf8"))[1]
def read(path):
    with path.open(encoding="utf-8-sig",newline="") as f:return list(csv.DictReader(f))
def require(ok,*detail):
    if not ok:raise ValueError(detail)
def record(log,tag):
    lines=[s for s in log.splitlines() if s.startswith(tag+" ")]
    require(len(lines)==1,tag,lines)
    return dict(re.findall(r"(\w+)=([\d.]+)",lines[0]))
dest=Path(sys.argv[1]) if len(sys.argv)>1 else run()
rows=read(dest/"missions.csv")
baseline=read(Path("Logs/MissionReport-1797397182415096100/missions.csv"))
require(len(rows)==len(baseline)==20,"coverage")
data={}
for r,old in zip(rows,baseline):
    for k in ["scenario","map","dark","score","finish","collect","push","exit","stop","fix","done"]:
        require(r[k]==old[k],r["map"],k,r[k],old[k])
    stamp=r["stamp"]
    if stamp in data:continue
    u=Path("Logs/Unity-"+stamp+".txt").read_text(encoding="utf8",errors="replace")
    g=Path("Logs/Loong-"+stamp+".txt").read_text(encoding="utf8",errors="replace")
    a=record(u,"RGB_STATS");b=record(g,"RGB_EXIT")
    require("RGB_LINK LA464 RGB24" in u and all(a[k]==v for k,v in b.items()),a,b)
    require(a["frames"]==record(g,"MISSION_EXIT")["images"] and a["candidates"]==record(g,"MAP_EXIT")["tiles"],stamp)
    require(int(a["checks"])==int(a["views"])+int(a["observations"])>0 and int(a["mismatches"])==0,stamp)
    require(sum(int(a.get(k,0)) for k in ("raw","rle","indexed","missing"))==int(a["frames"]),stamp)
    require(0<int(a["bytes"])<=int(a["original"]) and "RGB_DIFF" not in u and "CAR_EXIT=0" in g,stamp)
    data[stamp]=dict(stamp=stamp,scenario=r["scenario"],**a)
def total(k):return sum(int(row.get(k,0)) for row in data.values())
require(len(data)==12 and total("views") and total("rle"),"missing comparisons")
with (dest/"rgb.csv").open("w",encoding="utf-8-sig",newline="") as f:
    writer=csv.DictWriter(f,fieldnames=next(iter(data.values())).keys())
    writer.writeheader();writer.writerows(data.values())
print("RGB_SUITE_PASS",len(rows),{k:total(k) for k in ("frames","raw","rle","indexed","views","candidates","checks","mismatches","bytes","original")},dest)
