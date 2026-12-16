import os,socket,struct,subprocess as sp,sys,zlib,time
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
def encode(*a):
 b=struct.pack('<'+'i'*len(a),*a)
 return b+struct.pack('<I',zlib.crc32(b))
def reply(s):
 b,peer=s.recvfrom(100)
 assert len(b)==36 and zlib.crc32(b[:-4])==struct.unpack('<I',b[-4:])[0]
 return peer,struct.unpack('<8iI',b)[:-1]
with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s,open('Logs/udp-test.txt','wb') as out:
 s.bind(('127.0.0.1',18623));s.settimeout(30)
 p=sp.Popen([sys.executable,'Fusion/linux.py','drivecar'],stdout=out,stderr=sp.STDOUT)
 peer,hello=reply(s)
 assert hello[:2]==(0x31444d43,0)
 for n,(name,cmd,sign) in enumerate([('forward',(300,0,0),(1,1,1,1)),('right',(0,300,0),(-1,1,1,-1)),('CW',(0,0,1000),(1,-1,1,-1))],1):
  s.sendto(encode(0x32464843,n,n*10,1,*cmd,0,0,0,0,0,1400),peer)
  _,r=reply(s)
  assert r[1]==n and r[7]==0 and all(x*y>0 for x,y in zip(r[2:6],sign))
  print('PASS',name,r[2:6])
 b=encode(0x32464843,4,40,0,300,0,0,0,0,0,0,0,1500)
 s.sendto(b[:-1]+bytes([b[-1]^1]),peer)
 _,r=reply(s)
 assert r[2:]==(0,0,0,0,0,1)
 print('PASS CRC fault',r[2:])
 p.wait(15)
log=Path('Logs/watchdog-'+str(time.time_ns())+'.txt').resolve()
p=sp.Popen(['Build/ChuHe.exe','-loong','-verify','-logFile',str(log)])
try:
 for i in range(250):
  if log.exists() and 'FUSION_READY' in log.read_text(errors='replace'):break
  time.sleep(.1)
 with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s:
  s.settimeout(5)
  s.sendto(encode(0x31444d43,0,0,0,0,0,0,0),('127.0.0.1',18623))
  req,ep=s.recvfrom(100)
  assert len(req)==56
  s.sendto(encode(0x31444d43,1,300,300,300,300,1,0),ep)
  s.recvfrom(100)
  p.wait(8)
  assert 'FUSION_STOP timeout PWM=0,0,0,0' in log.read_text(errors='replace')
  print('PASS Unity timeout')
finally:
 if p.poll()==None:p.terminate()


