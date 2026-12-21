import socket,struct,sys,time,subprocess,base64
from pathlib import Path
import numpy as np
import cv2
project=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(project/'Clients'))
sys.path.insert(0,str(project/'Fusion/Board'))
from deploy import cfg,host,pc,shell
from vision import Pilot

def frames(sock):
    data=bytearray()
    while True:
        chunk=sock.recv(65536)
        if not chunk: raise EOFError('DV20 disconnected')
        data.extend(chunk)
        if len(data)>2000000: raise ValueError('bad JPEG stream')
        while True:
            i=data.find(b'\xff\xd8')
            j=data.find(b'\xff\xd9',i+2)
            if i<0 or j<0:break
            jpg=bytes(data[i:j+2])
            del data[:j+2]
            yield jpg

def camera_pipeline(device,mode,run=shell):
    if mode not in ('auto','mjpeg','raw'):
        raise ValueError('preview_mode must be auto, mjpeg or raw')
    source=f'gst-launch-1.0 -q v4l2src device={device}'
    jpeg='image/jpeg,width=640,height=480,framerate=30/1'
    if mode=='auto':
        probe=f'timeout 4 {source} num-buffers=3 ! {jpeg} ! fakesink sync=false'
        for attempt in range(2):
            result=run(f'{probe} >/dev/null 2>&1 && echo MJPEG_OK || echo MJPEG_FAILED',1100 if not attempt else 4500)
            if 'MJPEG_OK' in result.splitlines():
                mode='mjpeg'
                break
            if 'MJPEG_FAILED' in result.splitlines():
                mode='raw'
                break
            # A slow first probe can still own the device. Do not send another
            # command until the serial prompt has returned.
            if not attempt:time.sleep(3.2)
        if mode=='auto':raise RuntimeError('Camera probe did not return')
    caps=jpeg if mode=='mjpeg' else 'video/x-raw,width=640,height=480 ! jpegenc quality=84'
    print('CAMERA_MODE',mode,caps,flush=True)
    return f'{source} ! {caps} ! fdsink fd=1 sync=false'

def start_camera():
    cmd=camera_pipeline(cfg['camera'],cfg.get('preview_mode','auto'))
    code=f'''import socket,subprocess
with socket.socket() as s:
    s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
    s.bind(("{host}",18628))
    s.listen(1)
    s.settimeout(40)
    print("CAM_READY",flush=True)
    c,a=s.accept()
    if a[0]!="{pc}":raise ValueError(a)
    with c:subprocess.run({cmd!r}.split(),stdout=c,check=True)
'''
    log=f'/tmp/chuhe/preview-{time.time_ns()}.log'
    payload=base64.b64encode(code.encode()).decode()
    shell(f'''mkdir -p /tmp/chuhe && python3 -c 'import base64;exec(base64.b64decode("{payload}"))' </dev/null >{log} 2>&1 &''',650)
    status=shell('cat '+log)
    if 'CAM_READY' not in status.splitlines():raise RuntimeError(status)

def main():
    pilot=Pilot()
    with socket.socket() as server:
        server.bind(('127.0.0.1',18629))
        server.listen(1)
        server.settimeout(35)
        exe=project/'Build/ChuHe.exe'
        if not exe.is_file():raise FileNotFoundError('Run BuildUnity.cmd first')
        logs=project/'Logs'
        logs.mkdir(exist_ok=True)
        log=logs/f'camera-{time.time_ns()}.log'
        start_camera()
        player=subprocess.Popen([str(exe),'-dv20','-screen-fullscreen','0','-screen-width','1440','-screen-height','900','-logFile',str(log)],cwd=project)
        print('Unity',player.pid,log,flush=True)
        ui,_=server.accept()
        with ui,socket.create_connection((host,18628),5,source_address=(pc,0)) as cam:
            ui.settimeout(3)
            cam.settimeout(6)
            for n,jpg in enumerate(frames(cam),1):
                bgr=cv2.imdecode(np.frombuffer(jpg,np.uint8),cv2.IMREAD_COLOR)
                if bgr is None:continue
                mask,_=pilot.update(dict(width=bgr.shape[1],ir=[0]*8,tof_m=[1]*8),cv2.cvtColor(bgr,cv2.COLOR_BGR2RGB))
                view=cv2.cvtColor(mask,cv2.COLOR_GRAY2BGR)
                ok,out=cv2.imencode('.jpg',np.hstack((bgr,view)),[cv2.IMWRITE_JPEG_QUALITY,90])
                if ok:ui.sendall(struct.pack('<I',out.size)+out.tobytes())
                if n==1 or n%300==0:print('DV20',n,bgr.shape,'mask pixels',cv2.countNonZero(mask),flush=True)
if __name__=='__main__':
    try:main()
    except (ConnectionResetError,ConnectionAbortedError,BrokenPipeError):pass
