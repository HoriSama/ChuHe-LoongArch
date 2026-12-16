import os,sys,time,subprocess as sp
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
check='test' in sys.argv
stamp=str(time.time_ns())
log=Path('Logs/Unity-'+stamp+'.txt').resolve()
guest=Path('Logs/Loong-'+stamp+'.txt')
print('Unity',log,'Linux',guest,flush=True)
p=sp.Popen(['Build/ChuHe.exe','-loong','-logFile',str(log)]+(['-verify'] if check else []))
for i in range(300):
 if p.poll()!=None:raise RuntimeError(log)
 if log.exists() and 'FUSION_READY' in log.read_text(errors='replace'):break
 time.sleep(.1)
else:raise TimeoutError(log)
with guest.open('wb') as f:
 q=sp.Popen([sys.executable,'Fusion/linux.py','drivecar'],stdout=f,stderr=sp.STDOUT)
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
if check:
 p.wait(65)
 u=log.read_text(errors='replace')
 if not ('RESUME_OK' in u and 'FUSION_PASS' in u and 'CAR_EXIT=0' in txt and 'state=2 fault=0' in txt):raise RuntimeError(log)
 print(next(i for i in u.splitlines() if 'FUSION_PASS' in i))
elif 'CAR_EXIT=0' not in txt:sys.exit(1)
