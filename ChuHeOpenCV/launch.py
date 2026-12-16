import os,sys,time,subprocess as sp
sys.stdout.reconfigure(encoding="utf-8")
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
series='series' in sys.argv
check='test' in sys.argv
loongcv='loongcv' in sys.argv
fault=next((s for s in ('delay','crc','pose','plan','mission') if 'cv-fault-'+s in sys.argv),None)
if fault:
 if not loongcv or 'audit' not in sys.argv:sys.exit("Fault tests require loongcv audit")
if loongcv:
 if not Path("../vm/vision.qcow2").is_file():sys.exit("Missing vision.qcow2. See LoongCV.md for setup.")
 if any(m in sys.argv for m in ("chassis","chassis-test","cv")):sys.exit("Use separate launches for these modes.")
Path("Logs").mkdir(exist_ok=True)
os.environ['CHUHE_PYTHON']=sys.executable
os.environ['CHUHE_WHEEL_SCALE']='0.997'
stamp=str(time.time_ns())
dual_test='dual-test' in sys.argv
dual=dual_test or 'dual' in sys.argv
prefix=str(Path('Logs/Dual-'+stamp).resolve())
if dual_test:os.environ['CHUHE_DUAL_TEST']=prefix
else:os.environ.pop('CHUHE_DUAL_TEST',None)
panel_test="chassis-test" in sys.argv
if panel_test:
 os.environ["CHUHE_CAPTURE"]=str(Path("Logs/Chassis-"+stamp+".png").resolve())
panel_args=(['-chassisTest','-screen-width','1440','-screen-height','900'] if panel_test
            else ['-chassis'] if 'chassis' in sys.argv else [])
replay_args=["-liveReplay"] if "live" in sys.argv else []
if "seed" in sys.argv:
 seed=int(sys.argv[sys.argv.index("seed")+1])
 if not 0<=seed<=999999999:raise ValueError(seed)
 replay_args+=["-raceSeed",str(seed)]
if "no-replay" in sys.argv:replay_args+=["-noReplay"]
log=Path('Logs/Unity-'+stamp+'.txt').resolve()
guest=Path('Logs/Loong-'+stamp+'.txt')
print('Unity',log,'Linux',guest,flush=True)
p=sp.Popen(['Build/ChuHe.exe','-loong','-logFile',str(log)]+replay_args+panel_args+(['-loongCV'] if loongcv else [])+(['-dualMonitor'] if dual else [])+(['-benchVision','-batchmode'] if series else [])+(['-boardBatch'] if loongcv or series or 'board' in sys.argv else [])+(['-raceAudit'] if 'audit' in sys.argv else [])+(['-opencvPilot'] if 'cv' in sys.argv else [])+(['-verify','-batchmode'] if check else []))
for i in range(300):
 if p.poll()!=None:
  if log.exists() and "CV_PORT_BUSY" in log.read_text(errors="replace"):
   sys.exit("Vision port 18625 in use. Close the previous instance.")
  if log.exists() and "FUSION_PORT_BUSY" in log.read_text(errors="replace"):
   sys.exit("UDP port in use. Close the previous instance of this mode.")
  raise RuntimeError(log)
 if log.exists() and 'FUSION_READY' in log.read_text(errors='replace'):break
 time.sleep(.1)
else:
 p.terminate()
 p.wait(8)
 raise TimeoutError(log)
with guest.open('wb') as f:
 q=sp.Popen([sys.executable,'Fusion/linux.py','drivecar-cv-'+fault if fault else 'drivecar-cv' if loongcv else 'drivecar-panel' if panel_args else 'drivecar'],stdout=f,stderr=sp.STDOUT)
 print('Booting LoongArch Linux...',flush=True)
 if check:
  from Clients.chuhe import Car
  with Car(timeout=30) as cam:
   frames=[]
   for i in range(10):
    meta,rgb=cam.recv()
    assert len(meta['ir'])==len(meta['tof_m'])==8 and len(meta['enc'])==4
    assert len(rgb)==meta['width']*meta['height']*3 and max(rgb)>min(rgb)
    frames.append(meta['frame'])
   assert frames==sorted(set(frames))
   print('TCP_RGB_PASS',meta['width'],meta['height'],frames,flush=True)
 while q.poll()==None and p.poll()==None:time.sleep(.3)
 q.wait(15)
txt=guest.read_text(errors='replace')
print(*txt.splitlines()[-5:],sep='\n')
if fault:
 p.wait(12)
 u=log.read_text(errors="replace")
 import re
 steps=[int(n) for n in re.findall(r"LA464 step=(\d+).*?state=1 fault=0",txt)]
 if (not steps or max(steps)<100 or "CV_STOP" not in u or "FUSION_STOP vision link PWM=0,0,0,0" not in u
     or "CV_LINK LA464" not in u or "AUDIT_END Done" in u or p.returncode!=9
     or "FUSION_TIMEOUT PWM=0" not in txt or "CAR_EXIT=4" not in txt
     or (fault=="mission" and "mission sequence or CRC" not in u)
     or (fault=="plan" and "planner CRC" not in u)
     or (fault=="pose" and "localization sequence or CRC" not in u)
     or (fault=="crc" and "vision sequence or CRC" not in u)):raise RuntimeError(log)
 print("VISION_STOP_PASS",fault, "last active step",max(steps))
 sys.exit(0)
if loongcv:
 p.wait(12)
 stats=[r for r in log.read_text(errors="replace").splitlines() if r.startswith("CV_STATS ")]
 print(*stats)
 if p.returncode or 'CV_EXIT' not in txt or 'CV_STOP' in log.read_text(errors="replace"):raise RuntimeError(log)
 if series and os.environ.get("CHUHE_STRESS_INJECT")=="timeout" and os.environ.get("CHUHE_STRESS_SEEDS"):
  # Deliberate stop at 1 s, before the launch scan commits any recognized landmarks.
  u=log.read_text(errors="replace")
  if (q.returncode or "CAR_EXIT=0" not in txt or "FUSION_STOP" in u or
      "MISSION_EXIT events=125 ticks=100 images=25 " not in txt or
      "RGB_EXIT frames=25 " not in txt or "RGB_STATS frames=25 " not in u):
   raise RuntimeError("Unexpected capture-test termination")
  print("STRESS_CUTOFF_100_TICKS")
  sys.exit(0)
 if ('audit' in sys.argv or series or check) and not stats:raise RuntimeError("Missing guest recognition")
 if 'audit' in sys.argv or series or check:
  import re
  u=log.read_text(errors="replace")
  pose=re.search(r"POSE_EXIT ticks=(\d+) images=(\d+) starts=(\d+) fixes=(\d+)",txt)
  if not pose or min(map(int,pose.groups()[:3]))<1 or "POSE_LINK LA464 POS2" not in u:
   raise RuntimeError("Missing LoongArch localization")
  print(pose[0])
  mapped=re.search(r"MAP_EXIT frames=(\d+) tiles=(\d+) live_known=(\d+) batch_known=(\d+)",txt)
  mirror=re.search(r"MAP_STATS snapshots=(\d+) frames=(\d+) starts=(\d+) entries=(\d+) checks=(\d+) mismatches=(\d+)",u)
  if not mapped or not mirror or int(mapped[1])==0 or mapped[1]!=mirror[2] or pose[3]!=mirror[3]:
   raise RuntimeError("Missing guest map or incomplete mirror")
  if os.environ.get("CHUHE_COMPARE_MAP")=="1" and (mirror[1]!=mirror[5] or int(mirror[6])):
   raise RuntimeError("Map mismatch "+mirror[0])
  print(mapped[0],mirror[0])
  plan=re.search(r"PLAN_EXIT steps=(\d+) decisions=(\d+) transits=(\d+) departures=(\d+) pushes=(\d+) side=(\d+) resets=(\d+) cancels=(\d+)",txt)
  client=re.search(r"PLAN_STATS steps=(\d+) checks=(\d+) mismatches=(\d+)",u)
  if not plan or not client or plan[1]!=client[1] or int(plan[2])<1 or 'PLAN_LINK LA464 PLN1' not in u:
   raise RuntimeError('Missing guest planner')
  if os.environ.get('CHUHE_COMPARE_PLAN')=='1' and (client[1]!=client[2] or int(client[3])):
   raise RuntimeError('Planner mismatch '+client[0])
  print(plan[0],client[0])
  mission=re.search(r"MISSION_EXIT events=(\d+) ticks=(\d+) images=(\d+) manual=(\d+) plans=(\d+)",txt)
  control=re.search(r"MISSION_STATS events=(\d+) ticks=(\d+) plans=(\d+) checks=(\d+) mismatches=(\d+)",u)
  if (not mission or not control or 'MISSION_LINK LA464 MIS1' not in u or mission[1]!=control[1]
      or mission[2]!=control[2] or mission[5]!=control[3] or mission[5]!=plan[1]):
   raise RuntimeError('Missing mission decisions or unauthorized planner requests')
  if os.environ.get('CHUHE_COMPARE_MISSION')=='1' and (control[4]!=control[1] or int(control[5])):
   raise RuntimeError('Mission mismatch '+control[0])
  print(mission[0],control[0])
  if os.environ.get("CHUHE_CAMERA")!="tiles":
   def rgb(tag,raw):
    lines=[x for x in raw.splitlines() if x.startswith(tag+" ")]
    if len(lines)!=1:raise RuntimeError("Missing "+tag)
    return dict(re.findall(r"(\w+)=([\d.]+)",lines[0]))
   camera=rgb("RGB_EXIT",txt)
   client=rgb("RGB_STATS",u)
   if (not all(client[k]==v for k,v in camera.items()) or "RGB_LINK LA464 RGB24" not in u
       or camera["frames"]!=mission[3] or camera["candidates"]!=mapped[2]
       or int(camera["frames"])!=sum(int(camera[k]) for k in ("raw","rle","indexed","missing"))
       or int(camera["bytes"])>int(camera["original"]) or not int(camera["bytes"])
       or int(client["mismatches"]) or "RGB_DIFF" in u):
    raise RuntimeError(("Full frame mismatch",camera,client))
   if os.environ.get("CHUHE_COMPARE_RGB")=="1" and int(client["checks"])!=int(camera["views"])+int(camera["observations"]):
    raise RuntimeError("Incomplete RGB comparison")
   if os.environ.get("CHUHE_CAMERA")=="raw" and int(camera["raw"])+int(camera["missing"])!=int(camera["frames"]):raise RuntimeError("Unexpected compression")
   if os.environ.get("CHUHE_CAMERA")=="legacy" and int(camera["indexed"]):
    raise RuntimeError("Unexpected indexed frame")
   print("RGB_PASS",client)
  if os.environ.get("CHUHE_COMPARE_POSE")=="1":
   diff=re.search(r"POSE_COMPARE samples=(\d+) decisions=(\d+) max_mm=([\d.]+) max_deg=([\d.]+)",u)
   if not diff or int(diff[1])<int(pose[1]) or int(diff[2]) or float(diff[3])>.01 or float(diff[4])>.001:
    raise RuntimeError("Localization mismatch: "+(diff[0] if diff else "no samples"))
   print(diff[0])
if check:
 try:p.wait(12)
 except sp.TimeoutExpired:
  p.terminate();p.wait(5);raise
 u=log.read_text(errors='replace')
 if p.returncode!=0 or not ('F4_OK' in u and ('mode=OpenCvDriver' if 'cv' in sys.argv else 'mode=VisionPilot') in u and 'RESUME_OK' in u and 'FUSION_PASS' in u and 'CAR_EXIT=0' in txt and 'state=2 fault=0' in txt):raise RuntimeError(log)
 print(next(i for i in u.splitlines() if 'F4_OK' in i))
 print(next(i for i in u.splitlines() if 'FUSION_PASS' in i))
elif 'CAR_EXIT=0' not in txt:sys.exit(1)
elif dual_test:
 import csv
 p.wait(12)
 if p.returncode or "DUAL_PASS" not in log.read_text(errors="replace"):raise RuntimeError(log)
 side,*info=Path(prefix+'.side').read_text(encoding='utf-8-sig').splitlines()
 main=Path(prefix+'.main').read_text(encoding='utf-8-sig')
 def frames(name):
  with open(name,encoding='utf-8-sig',newline='') as f:return list(csv.DictReader(f))
 a,b=frames(side),frames(main)
 if len(a)<1600 or a!=b[:len(a)] or len(b)<len(a)+400:raise ValueError("Telemetry mismatch")
 if not info[-1].startswith("Paused "):raise ValueError(info)
 import re
 def rect(line):return tuple(map(int,re.findall(r"-?\d+",line)))
 x,y,w,h=rect(info[0])
 x2,y2,w2,h2=rect(info[1])
 if not (x+w<=x2 or x2+w2<=x or y+h<=y2 or y2+h2<=y):
  raise ValueError("Monitor overlaps race window")
 before,after,moved=Path(prefix+".closed").read_text().splitlines()
 if moved=="True" and sum(abs(x-y) for x,y in zip(rect(before),rect(after)))>24:
  raise ValueError(("Window did not restore",before,after))
 print("WINDOW_PASS",before,after)
 for window in ['monitor','race']:
  if Path(prefix+'.'+window+'.png').stat().st_size<10000:raise ValueError(window)
 print("DUAL_PASS",len(a),"matching wheel rows",len(b),"main rows",prefix,*info,sep=" | ")
elif panel_test:
 import csv
 p.wait(12)
 u=log.read_text(errors="replace")
 if p.returncode or 'CHASSIS_PASS' not in u or 'BENCH_PID 1.200' not in txt:
  raise RuntimeError(log)
 path=Path(next(r[12:] for r in u.splitlines() if r.startswith("CHASSIS_CSV ")))
 with path.open() as f:rows=list(csv.DictReader(f))
 assert len(rows)==1600 and len({r["seq"] for r in rows})==400
 assert {r["wheel"] for r in rows}=={"FL","FR","RL","RR"}
 assert {float(r["ki"]) for r in rows}=={3,4}
 assert {float(r["extra_load_pct"]) for r in rows}=={0,20}
 shot=Path(os.environ["CHUHE_CAPTURE"])
 for tag in ("","-monitor","-active"):
  assert shot.with_name(shot.stem+tag+".png").stat().st_size>10000
 print("CHASSIS_PASS",path,os.environ["CHUHE_CAPTURE"])
elif series:
 import csv
 p.wait(12)
 seen=set()
 for line in log.read_text(errors='replace').splitlines():
  if not line.startswith('BENCH '):continue
  mode,folder=line[6:].strip().split(" / LA464 ",1)
  result=Path(folder)/"results.csv"
  with result.open(encoding='utf-8-sig') as f:rows=list(csv.DictReader(f))
  print(mode,len(rows),result)
  seeds=sorted(int(r["seed"]) for r in rows)
  first=int(os.environ.get("CHUHE_SEED",43))
  custom=os.environ.get("CHUHE_STRESS_SEEDS")
  count=int(os.environ.get("CHUHE_N",6))
  expected=sorted(map(int,custom.split(","))) if custom else list(range(first,first+count))
  if len(seeds)!=count or seeds!=expected:raise RuntimeError("Missing seeds")
  for r in rows:
   print(r['seed'],r['status'],r['elapsed_s'],r['score_s'],flush=True)
   if r['status']!='done' or r['presses']!=r['beacons'] or any(float(r[k]) for k in ('T2','T3','T4')):raise RuntimeError(result)
  if loongcv:
   checks=[dict(pair.split("=") for pair in s.split()[1:]) for s in log.read_text(errors="replace").splitlines() if s.startswith("CV_AUDIT ")]
   if sorted(int(s["seed"]) for s in checks)!=seeds or any(int(s["wrong"]) or not int(s["matched"]) for s in checks):raise RuntimeError("Recognition audit failed: "+str(log))
   print("AUDIT_PASS",sum(int(s["matched"]) for s in checks),"confirmed readings")
  seen.add(mode)
 if p.returncode or seen!=({'C++ OpenCV'} if loongcv else {'C#','OpenCV'}):raise RuntimeError(log)
 print("BOARD_SERIES_PASS")
elif 'audit' in sys.argv:
 p.wait(12)
 ref={};ok=bad=0
 lines=log.read_text(errors='replace').splitlines()
 for row in lines:
  if row.startswith('REF '):ref=dict(t.split('=') for t in row.split()[2:])
  if row.startswith('READ '):
   key,val=row.split()[2].split('=')
   if ref.get(key)==val:ok+=1
   else:bad+=1;print('CHECK_TRANSITION',row)
 result=next((r for r in lines if r.startswith('AUDIT_END ')),'missing audit')
 print(result,'matched',ok,'review',bad)
 if p.returncode or 'AUDIT_END Done' not in result:sys.exit(1)
 if loongcv:
  fields=dict(kv.split("=") for kv in result.split()[2:])
  if bad or not ok or int(fields["collisions"]) or int(fields["violations"]) or int(fields["pressed"])!=len(ref):raise RuntimeError("Default race audit failed")

