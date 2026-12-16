from pathlib import Path
import subprocess as sp,sys,os,time
os.chdir(Path(__file__).resolve().parent)
test='test' in sys.argv or 'graphics' in sys.argv
log=Path('logs/player-'+str(time.time_ns())+'.txt').resolve()
sim=sp.Popen(['build/Sim/River.exe','-logFile',str(log),'-screen-fullscreen','0','-screen-width','1024','-screen-height','720']+(['-check'] if 'graphics' in sys.argv else ['-batchmode','-nographics','-check'] if test else []))
for i in range(200):
 if log.exists() and 'RIVER_READY' in log.read_text(errors='replace'):break
 if sim.poll()!=None:raise RuntimeError(log)
 time.sleep(.1)
else:raise TimeoutError(log)
print('Unity ready',log,flush=True)
with open('logs/drive.txt','wb') as out:sp.run([sys.executable,'vm.py','drivecar'],stdout=out,stderr=sp.STDOUT,check=True)
lines=Path('logs/drive.txt').read_text(errors='replace').splitlines()
print(*lines[-8:],sep='\n')
if test and sim.poll()==None:
 try:sim.wait(3)
 except sp.TimeoutExpired:sim.terminate()
if 'CAR_EXIT=0' not in lines or 'RESULT state=2 fault=0' not in log.read_text(errors='replace'):sys.exit(1)
print('CLOSED LOOP PASS')

