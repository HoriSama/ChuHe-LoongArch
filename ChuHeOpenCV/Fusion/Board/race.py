from validate import check
import argparse,threading,os,sys,time,subprocess,socket,select,re,struct,zlib,json
from time import perf_counter as now
from deploy import here,host,shell,deploy,pc
root=here.parents[1]
def require(ok,msg):
    if not ok:raise RuntimeError(msg)

def relay(folder,key,fault,drop):
    with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as net,socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as ui:
        net.bind((pc,18623))
        net.connect((host,18624))
        ui.connect(('127.0.0.1',18623))
        net.settimeout(6)
        mode='drivecar-cv-crc' if fault else ''
        cmd=f'cd {folder} && (timeout 175 ./vision {mode} >{key}.cv 2>&1 & v=$!; timeout 175 ./servo >{key}.pid 2>&1; e=$?; wait $v; echo $? $e >{key}.rc) </dev/null >/dev/null 2>&1 &'
        shell(cmd,240)
        first=net.recv(128)
        require(len(first)==36 and struct.unpack_from('<i',first,4)[0]==0,'servo handshake')
        with socket.create_connection((host,18627),4,source_address=(pc,0)) as cv,socket.create_connection(('127.0.0.1',18625),4) as unity:
            for s in (cv,unity):s.setsockopt(socket.IPPROTO_TCP,socket.TCP_NODELAY,1)
            ui.send(first)
            start=now()
            delays=[]
            retries=0
            peers={cv:unity,unity:cv}
            stop=False
            while peers or not stop:
                if fault and not peers:
                    net.settimeout(3)
                    packet=net.recv(128)
                    stopmsg=struct.unpack('<8iI',packet)
                    require(stopmsg[2:6]==(0,0,0,0) and stopmsg[7]==4 and zlib.crc32(packet[:-4])==stopmsg[-1],stopmsg)
                    break
                ready=select.select(list(peers)+([] if stop else [ui]),[],[],6)[0]
                require(ready,'idle')
                for s in ready:
                    if s==ui:
                        req=ui.recv(128)
                        require(len(req)==56,'request size')
                        seq,flags=struct.unpack_from('<ixxxxi',req,4)
                        t=now()
                        if flags==3:
                            net.send(req)
                            continue
                        # Three 40 ms windows fit within the Unity 250 ms watchdog.
                        for attempt in range(3):
                            if attempt:retries+=1
                            received=False
                            net.send(req)
                            end=now()+.04
                            while now()<end:
                                net.settimeout(max(.001,end-now()))
                                try:a=net.recv(128)
                                except socket.timeout:break
                                fields=struct.unpack('<8iI',a)
                                require(fields[0]==0x31444d43 and zlib.crc32(a[:-4])==fields[-1] and fields[7]==0,fields)
                                if fields[1]==seq-1:continue
                                require(fields[1]==seq==len(delays)+1,fields)
                                if drop and seq==350 and not attempt:continue
                                received=True
                                break
                            if received:break
                        else:raise TimeoutError(f'No PWM for step {seq}')
                        delays.append((now()-t)*1000)
                        if flags==2:
                            require(fields[2:7]==(0,0,0,0,2),'stop')
                            stop=True
                        else:ui.send(a)
                    elif s in peers:
                        b=s.recv(131072)
                        if b:peers[s].sendall(b)
                        else:
                            peers.pop(s).shutdown(socket.SHUT_WR)
                require(now()-start<165,'race timeout')
            return len(delays)-1,round(sorted(delays)[int(len(delays)*.95)],3),retries
def race(seed,folder,recover=False,fault=False,drop=False):
    label='drop' if drop else 'crc' if fault else 'recover' if recover else ''
    key=('board' if folder else 'qemu')+label+str(seed)+'-'+time.strftime('%Y%m%d-%H%M%S')
    print(key,flush=True)
    out=here/'runs'/key
    out.mkdir(parents=True)
    log=out/'unity.log'
    env={k:v for k,v in os.environ.items() if not k.startswith('CHUHE_')}
    env.update(CHUHE_LOONG_EXTERNAL='0',CHUHE_IMAGING='clean',CHUHE_WHEEL_SCALE='0.997')
    if recover:env['CHUHE_DISPLACEMENT_DEMO']='1'
    def read():return log.read_text(errors='replace') if log.exists() else ''
    t=now()
    u=subprocess.Popen([str(root/'Build/ChuHe.exe'),'-loong','-loongCV','-raceAudit','-raceSeed',str(seed),'-noReplay','-screen-fullscreen','0','-screen-width','1152','-screen-height','720','-logFile',str(log)],cwd=root,env=env)
    while 'FUSION_READY' not in read():
        require(now()-t<22 and u.poll()==None,read()[-400:])
        time.sleep(.05)
    times={}
    def monitor():
        with log.open(errors='replace') as f:
            while now()-t<180:
                line=f.readline()
                if not line:
                    if u.poll()!=None:break
                    time.sleep(.01)
                if 'QEMU_LINKED' in line:times['linked']=now()
                if 'AUDIT_END' in line:
                    times['end']=now()
                    break
    watcher=threading.Thread(target=monitor,daemon=True)
    watcher.start()
    guest=out/'guest.log'
    if folder:
        try:counts=relay(folder,key,fault,drop)
        finally:
            time.sleep(.5)
            msg=shell(f'cd {folder} && cat {key}.rc && grep --color=never -E "^(LOONG_CV|[A-Z]+_EXIT|MISSION_LOST|MISSION_FIXED)" {key}.cv && tail -2 {key}.pid',1500)
            guest.write_text(msg)
            print(msg,flush=True)
    else:
        with guest.open('w') as f:
            q=subprocess.Popen([sys.executable,'Fusion/linux.py','drivecar-cv'],cwd=root,stdout=f,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
        q.wait(timeout=190)
    u.wait(timeout=20)
    watcher.join(3)
    if fault:
        require(u.returncode==9 and counts[0]>100 and 'FUSION_TIMEOUT PWM=0' in msg and 'vision sequence or CRC' in read() and 'FUSION_STOP vision link PWM=0,0,0,0' in read() and 'AUDIT_END Done' not in read(),'fault stop failed')
        print('CRC_STOP_PASS',key,flush=True)
        return
    require(u.returncode==0 and (folder or q.returncode==0),'abnormal process exit')
    result=check(out)
    if recover:
        g=re.sub(r'\x1b\[[0-9;]*[a-zA-Z]','',guest.read_text(errors='replace'))
        require('DEMO displacement' in read() and '\nMISSION_LOST ' in g and '\nMISSION_FIXED ' in g and re.search(r'POSE_EXIT .* fixes=[1-9]',g),'no confirmed recovery')
    result.update(seed=seed,wall=round(times['end']-times['linked'],3),total=round(times['end']-t,3))
    if folder:
        require(counts[0]==round(result['sim']*100),counts)
        if drop:require(counts[2]>0,'missing injected retry')
        result.update(pwm=counts[0],udp_p95_ms=counts[1],retries=counts[2])
    (out/'result.json').write_text(json.dumps(result,indent=2))
    print('PASS',key,result,flush=True)
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('seeds',nargs='*',type=int)
    parser.add_argument('--qemu',action='store_true')
    modes=parser.add_mutually_exclusive_group()
    modes.add_argument('--recover',action='store_true')
    modes.add_argument('--crc',action='store_true')
    modes.add_argument('--drop',action='store_true')
    args=parser.parse_args()
    if (args.crc or args.drop) and args.qemu:parser.error('Use launch.py for QEMU fault tests')
    if any(not 0<=x<=999999999 for x in args.seeds):parser.error('Invalid map')
    folder=None if args.qemu else deploy()
    for seed in args.seeds or [317]:race(seed,folder,args.recover,args.crc,args.drop)
