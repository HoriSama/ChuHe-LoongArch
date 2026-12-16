import socket,struct,zlib,subprocess as sp,time,os
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
addr=('127.0.0.1',18622)
def packet(*fields):
 b=struct.pack('<'+'i'*len(fields),*fields)
 return b+struct.pack('<I',zlib.crc32(b))
def unity(fault):
 log=Path('logs/watch'+str(fault)+'.txt').resolve()
 p=sp.Popen(['build/Sim/River.exe','-batchmode','-nographics','-check','-logFile',str(log)])
 try:
  with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s:
   s.settimeout(.15)
   for _ in range(60):
    s.sendto(packet(0x31444d43,0,0,0,0,0,0,0),addr)
    try:
     if len(s.recv(100))==48:break
    except TimeoutError:pass
   else:raise TimeoutError()
   s.sendto(packet(0x31444d43,1,400,400,400,400,1,0),addr)
   assert len(s.recv(100))==48
   if fault==1:s.sendto(b'broken',addr)
   p.wait(8)
   assert f'STOP fault={fault} frame=2 pwm=0,0,0,0' in log.read_text(errors='replace')
   print('PASS Unity zero PWM fault',fault,flush=True)
 finally:
  if p.poll() is None:p.terminate()
def guest(fault):
 log=Path('logs/rx'+str(fault)+'.txt')
 with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s,log.open('wb') as f:
  s.bind(addr);s.settimeout(35)
  p=sp.Popen(['python','vm.py','drivecar'],stdout=f,stderr=sp.STDOUT)
  b,peer=s.recvfrom(100)
  assert len(b)==36
  s.sendto(packet(0x31534e53,1,20,0,0,0,0,0,900,0,1200),peer)
  assert any(struct.unpack('<8iI',s.recv(100))[2:6])
  if fault==2:s.sendto(packet(0x31534e53,2,40,0,0,0,0,0,-1,0,1200),peer)
  b=s.recv(100)
  assert struct.unpack('<8iI',b)[2:8]==(0,0,0,0,0,fault) and zlib.crc32(b[:-4])==struct.unpack('<I',b[-4:])[0]
  p.wait(15)
 assert 'CAR_EXIT='+str(fault) in log.read_text(errors='replace')
 print('PASS QEMU zero PWM fault',fault,flush=True)
if __name__=='__main__':
 unity(4);unity(1);guest(4);guest(2)

