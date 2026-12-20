import json,socket,sys,time
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'Board'))
from deploy import deploy,shell,host,pc,cfg

def test():
    folder=deploy(camera=True)
    log=folder+'/camera-'+str(time.time_ns())+'.log'
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s:
        s.bind((pc,18630))
        s.settimeout(12)
        shell(f"timeout 30 {folder}/camera_cv {cfg['camera']} {pc} >{log} 2>&1 </dev/null &")
        try:
            for n in range(1,31):
                packet,addr=s.recvfrom(512)
                r=json.loads(packet)
                x,y=r['cx'],r['cy']
                if (addr[0]!=host or r['frame']!=n or not 0<=r['red']<=640*480 or
                    not ((0<=x<640 and 0<=y<480) if r['red'] else (x,y)==(-1,-1))):
                    raise ValueError((addr,r))
        finally:
            time.sleep(.5)
            report=shell('tail -5 '+log)
            print(report)
    if 'CAMERA_OK frames=30 size=640x480' not in report:raise RuntimeError('board capture failed')
    print('UDP_CAMERA_PASS 30/30')
if __name__=='__main__':test()
