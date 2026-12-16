"""Reproducible paired map sweep. Run from Tests or the project root."""
import argparse,base64,csv,json,os,random,re,shutil,subprocess,sys,time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
ENV={k:v for k,v in os.environ.items() if not k.upper().startswith("CHUHE_")}

MONO=Path(os.environ.get("CHUHE_MONO","C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/MonoBleedingEdge"))

def sample(seed,n):
 rng=random.Random(seed)
 ids=[];seen=set()
 for i in range(n):
  while True:
   k=12*rng.randrange(1,80000000)+i%12
   if k not in seen:break
  ids.append(k);seen.add(k)
 return [prefix+str(k) for prefix in ('','A') for k in ids]

def read(path):
 with path.open(encoding="utf-8-sig",newline="") as f:return list(csv.DictReader(f))

def geometry(out,ids,jobs,control=None):
 mono=MONO
 exe=out/"StressGeometry.exe"
 run=[str(mono/"bin/mono.exe")]
 sources=[p for p in (ROOT/"Assets/Scripts").glob("*.cs") if p.name not in ("Lab.cs","LoongDrive.cs")]
 subprocess.run(run+[mono/"lib/mono/4.5/csc.exe","/nologo","/out:"+str(exe),*sources,ROOT/"Tests/StressGeometry.cs"],check=True,env=ENV)
 def part(i):
  folder=out/("part%02d"%i)
  folder.mkdir()
  sub=ids[i::jobs]
  (folder/"maps.txt").write_text("\n".join(sub),encoding="ascii")
  env=dict(ENV)
  if control:
   env["CHUHE_TEST_CONTROL"]=str(control)
   if i==0:env["CHUHE_TEST_PREVIEW"]=str(out/"live.txt")
  subprocess.run(run+[exe,folder],check=True,env=env)
  rows=read(folder/"geometry.csv")
  if control and Path(str(control)+".stop").exists():sub=sub[:len(rows)]
  if [r["map"] for r in rows]!=sub:raise RuntimeError("missing geometry results")
  for r in rows:r["folder"]=folder.name
  return rows
 with ThreadPoolExecutor(jobs) as pool:
  return [row for group in pool.map(part,range(min(len(ids),jobs))) for row in group]

def evaluate(row,pose,audit):
 reasons=[]
 if row["driver"]!="C++ OpenCV / LA464" or row["status"]!="done" or pose["status"]!="Done":reasons.append(row['phase'])
 if row["presses"]!=row["beacons"] or row["beacons"]!="6" or row["pieces"]!="18":reasons.append("layout/presses")
 for key in ("T2","T3","T4"):
  if int(row[key]):reasons.append(key)
 counts=[int(x) for x in row["dark_before"].split("|") if x]+[int(row["dark_pending"])]
 if (len(counts)!=int(row["presses"])+1 or min(counts)<0 or sum(counts)!=int(row["dark_total"])
     or sum(max(0,k-1)*30 for k in counts)!=int(row["T4"])):reasons.append("dark")
 if int(audit[1]) or not int(audit[0]):reasons.append("vision")
 if int(pose["samples"])<1:reasons.append("pose")
 return "+".join(reasons) or "done"

def launch(out,ids,inject=False,preview=False):
 special=ids[0].startswith("A")
 seeds=[x.lstrip("A") for x in ids]
 assert all(x.startswith("A")==special for x in ids)
 env=dict(ENV,CHUHE_STRESS_SEEDS=",".join(seeds),CHUHE_N=str(len(ids)),CHUHE_SEED=seeds[0],
          CHUHE_KING="cycle" if special else "",CHUHE_TRACE_SEED="all",CHUHE_NAV="v36")
 if preview:env["CHUHE_TEST_PREVIEW"]=str(out/"live.txt")
 if inject:env["CHUHE_STRESS_INJECT"]="timeout"
 log=out/(ids[0]+".log")
 print("START",*ids,flush=True)
 with log.open("xb") as f:
  ret=subprocess.run([sys.executable,"-B","-X","utf8","launch.py","loongcv","series"],cwd=ROOT,
                     stdout=f,stderr=subprocess.STDOUT,env=env)
 return collect(out,ids,ret.returncode,inject)

def collect(out,ids,code,inject=False):
 log=out/(ids[0]+".log")
 console=log.read_text(encoding="utf8",errors="replace")
 stamp=re.search(r"Unity-(\d+)\.txt",console)
 stamp=stamp[1] if stamp else ""
 ulog=ROOT/"Logs"/("Unity-"+stamp+".txt")
 u=ulog.read_text(encoding="utf8",errors="replace") if ulog.exists() else ""
 start=re.findall(r"^STRESS_START map=(\S+)",u,re.M)
 m=re.search(r"^STRESS_FOLDER (.+)$",u,re.M)
 batch=Path(m[1].strip()).name if m else ""
 folder=ROOT/"Build/Captures/Batch"/batch
 def data(name):
  p=folder/(name+".csv")
  return read(p) if batch and p.is_file() else []
 results,poses=data("results"),data("localization")
 audits=re.findall(r"^CV_AUDIT seed=(\d+) matched=(\d+) wrong=(\d+)",u,re.M)
 seeds=[x.lstrip("A") for x in ids]
 valid=(ids==start==[r["map"] for r in poses] and seeds==[r["seed"] for r in results]==[a[0] for a in audits]
        and "CV_STOP" not in u and "FUSION_STOP" not in u and (("STRESS_CUTOFF_100_TICKS" in console and not code)
             if inject else ("CV_STATS" in u and "MISSION_EXIT" in console))
        and (folder/"navigation.txt").read_text().strip()=="v36")
 records=[]
 for i,x in enumerate(ids):
  item=dict(map=x,status="interrupted",batch=batch,stamp=stamp,log=log.name)
  if valid:
   r,p,a=results[i],poses[i],audits[i][1:]
   reason=evaluate(r,p,a)
   item.update(status=reason,elapsed=r["elapsed_s"],score=r["score_s"],dark=r["dark_total"],phase=r["phase"],
               matched=a[0],wrong=a[1],max_mm=p["max_mm"],rmse=p["fused_rmse_mm"])
  records.append(item)
 if valid and (code or "BOARD_SERIES_PASS" not in console) and all(r["status"]=="done" for r in records):
  for item in records:item["status"]="batch_error"
 for i,row in enumerate(records):
  if row["status"]=="done":continue
  x=row["map"]
  dest=out/"failures"/"board"/x
  dest.mkdir(parents=True,exist_ok=True)
  (dest/"case.json").write_text(json.dumps(row,indent=2),encoding="utf8")
  for source in (log,ulog,ROOT/"Logs"/("Loong-"+stamp+".txt")):
   if source.is_file():shutil.copyfile(source,dest/source.name)
  for name in ("settings.json","decisions.csv","results.csv","localization.csv"):
   if batch and (folder/name).is_file():shutil.copyfile(folder/name,dest/name)
  if batch and (folder/"failures"/x).is_dir():shutil.copytree(folder/"failures"/x,dest,dirs_exist_ok=True)
  if inject and valid and row["elapsed"]=="1.00" and results[i]["status"]=="timeout" and row["phase"]=="Explore":
   if (all((dest/name).is_file() for name in ("layout.txt","end.txt","trace.csv","decisions.csv","settings.json","camera.ppm"))
       and (dest/"camera.ppm").stat().st_size>640*480*3 and len(read(dest/"trace.csv"))==25
       and "first=timeout" in (dest/"layout.txt").read_text()):row["status"]="captured"
 print("END",batch,[r["status"] for r in records],flush=True)
 return records

def case_view(out,r):
 folder=out/"failures"/"board"/r["map"] if r["layer"]=="board" else out/r["folder"]/"failures"/"geometry"/r["map"]
 trace=folder/"trace.csv"
 if not trace.exists() or not (folder/"layout.txt").is_file():return
 frames=[f for f in read(trace) if f.get("z")]
 if not frames:return
 layout=dict(s.split("=",1) for s in (folder/"layout.txt").read_text(encoding="utf-8-sig").splitlines() if "=" in s)
 if not (layout.get("stones") or layout.get("stones_king_first")) or not layout.get("beacons"):return
 camera=folder/"camera.ppm"
 image=""
 if camera.exists():
  header=b"P6\n640 480\n255\n"
  raw=camera.read_bytes()
  if raw.startswith(header) and len(raw)==len(header)+640*480*3:image=base64.b64encode(raw[len(header):]).decode("ascii")
 payload=json.dumps([r,layout,frames,image],separators=(",",":")).replace("<","\\u003c")
 template=(ROOT/"Tests/stress_case.html").read_text(encoding="utf8")
 (folder/"index.html").write_text(template.replace("/*CASE*/",payload),encoding="utf8")
 r["view"]=(folder/"index.html").relative_to(out).as_posix()

def report(out,plan,rows,inject=False):
 expected="captured" if inject else "done"
 for row in rows:
  if row["status"]!="done" and "view" not in row:case_view(out,row)
 groups={}
 for layer in ("geometry","board"):
  want=plan[layer]
  results=[r for r in rows if r["layer"]==layer]
  if len(set(r["map"] for r in results))!=len(results) or not set(r["map"] for r in results)<=set(want):
   raise ValueError("unexpected map or duplicate")
  for prefix in ("","A"):
   active=[r for r in results if r["map"].startswith("A")==bool(prefix)]
   n=sum(x.startswith("A")==bool(prefix) for x in want)
   if n:
    groups[layer+"-"+(prefix or "normal")]=dict(planned=n,finished=len(active),
       passed=sum(r["status"]==expected for r in active),matched=sum(int(r.get("matched",0)) for r in active),
       wrong=sum(int(r.get("wrong",0)) for r in active),dark=sum(int(r.get("dark",0) or 0) for r in active))
 summary=dict(seed=plan["seed"],inject=inject,groups=groups,
    complete=all(g["finished"]==g["planned"] for g in groups.values()),
    failures=[r for r in rows if r["status"]!=expected])
 (out/"summary.json").write_text(json.dumps(summary,indent=2),encoding="utf8")
 with (out/"results.csv").open("w",encoding="utf-8-sig",newline="") as f:
  writer=csv.DictWriter(f,fieldnames=list(dict.fromkeys(k for r in rows for k in r)))
  writer.writeheader()
  writer.writerows(rows)
 content=(ROOT/"Tests/stress.html").read_text(encoding="utf8")
 payload=json.dumps([summary,rows],separators=(",",":")).replace("<","\\u003c")
 (out/"index.html").write_text(content.replace("/*DATA*/",payload),encoding="utf8")
 return summary["complete"] and not summary["failures"]

def board_groups(ids):
 queues=[[x for x in ids if x.startswith("A")==a] for a in (False,True)]
 for i in range(0,max(map(len,queues)),6):
  for queue in queues:
   if queue[i:i+6]:yield queue[i:i+6]

def ids_checked(ids):
 if len(ids)!=len(set(ids)) or not all(re.fullmatch("A?[1-9][0-9]{0,8}",x) for x in ids):
  raise ValueError("Expected unique IDs 1..999999999 or A1..A999999999")
 return ids

def main():
 parser=argparse.ArgumentParser(description=__doc__)
 parser.add_argument("--seed",type=int,default=random.SystemRandom().randrange(2**32))
 parser.add_argument("--geometry",type=int,help="per series, defaults to 6000 with Mono, otherwise 0")
 parser.add_argument("--board",type=int,default=24,help="QEMU maps per series")
 parser.add_argument("--jobs",type=int,default=4)
 source=parser.add_mutually_exclusive_group()
 source.add_argument("--maps",nargs="+",help="run specific IDs in the guest")
 source.add_argument("--retry",type=Path,help="previous run directory, failed maps only")
 source.add_argument("--repeat",type=Path,help="previous run directory, complete plan")
 source.add_argument("--capture-test",action="store_true",help="induce two one-second timeouts")
 args=parser.parse_args()
 if args.geometry is None:
  args.geometry=6000 if (MONO/"bin/mono.exe").exists() else 0
 if not (1<=args.jobs<=16 and 0<=args.board<=10000 and 0<=args.geometry<=100000):parser.error("invalid count")
 plan=dict(seed=args.seed,geometry=[],board=[])
 if args.capture_test:plan["board"]=["42490416","A42490416"]
 elif args.maps:plan["board"]=args.maps
 elif args.repeat:plan=json.loads((args.repeat/"manifest.json").read_text(encoding="utf8"))
 elif args.retry:
  old=json.loads((args.retry/"summary.json").read_text(encoding="utf8"))
  if not old["complete"]:parser.error("use --repeat for incomplete runs")
  plan["seed"]=old["seed"]
  for r in old["failures"]:plan[r["layer"]].append(r["map"])
 else:
  plan.update(geometry=sample(args.seed,args.geometry),board=sample(args.seed,args.board))
 geo=ids_checked(plan["geometry"])
 board=ids_checked(plan["board"])
 if not geo and not board:parser.error("no maps selected")
 if geo and not (MONO/"bin/mono.exe").is_file():parser.error("set CHUHE_MONO or use --geometry 0")
 out=ROOT/"Logs"/"Stress316"/str(time.time_ns())
 out.mkdir(parents=True)
 print("REPORT",out,"GEOMETRY",len(geo),"QEMU",len(board),flush=True)
 (out/"manifest.json").write_text(json.dumps(plan),encoding="utf8")
 rows=[]
 if geo:
  rows.extend(dict(r,layer="geometry") for r in geometry(out,geo,args.jobs))
  report(out,plan,rows)
  print("GEOMETRY",len(rows),"failures",sum(r["status"]!="done" for r in rows),flush=True)
 for ids in board_groups(board):
  group=launch(out,ids,args.capture_test)
  rows.extend(dict(r,layer="board") for r in group)
  report(out,plan,rows,args.capture_test)
  if any(r["status"]=="interrupted" for r in group):break
 passed=report(out,plan,rows,args.capture_test)
 print("PASS" if passed else "REVIEW",out/"index.html")
 return int(not passed)

if __name__=="__main__":sys.exit(main())
