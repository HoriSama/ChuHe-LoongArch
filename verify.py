from pathlib import Path
import subprocess as sp, os, sys
os.chdir(Path(__file__).resolve().parent)
def check(name,cmd,*tokens):
 log=Path('logs/'+name+'.txt')
 with log.open('wb') as out:
  sp.run(cmd,stdout=out,stderr=sp.STDOUT,check=True)
 txt=log.read_text(errors='replace')
 for token in tokens:
  if token not in txt:raise RuntimeError((log,token))
 print('PASS',name,flush=True)
def py(script,*args):return [sys.executable,script+'.py',*args]
check('native',['cmd.exe','/c','native.cmd'],'FAILURES=0')
check('cmake',['cmd.exe','/c','cmake-host.cmd'],'100% tests passed')
check('guest',py('vm','builddev'),'PERSIST_OK','100% tests passed','FAILURES=0','CAR_EXIT=0')
motion=Path('logs/motion.txt').resolve()
sp.run(['build/Sim/River.exe','-batchmode','-nographics','-motion','-logFile',str(motion)],check=True,timeout=40)
if motion.read_text(errors='replace').count('pass=True')!=5:raise RuntimeError(motion)
print('PASS Unity motion',flush=True)
check('faults',py('faults'),'PASS Unity zero PWM fault 4','PASS QEMU zero PWM fault 4')
check('loop',py('run','test'),'CLOSED LOOP PASS')
check('graphics',py('run','graphics'),'CLOSED LOOP PASS')
import cv2,numpy as np
img=np.zeros((100,160,3),np.uint8)
cv2.circle(img,(92,38),10,(0,255,255),-1)
mask=cv2.inRange(cv2.cvtColor(img,cv2.COLOR_BGR2HSV),(20,130,120),(40,255,255))
m=cv2.moments(mask)
assert m['m10']/m['m00']==92 and m['m01']/m['m00']==38
print('PASS OpenCV',cv2.__version__,'synthetic yellow target')
