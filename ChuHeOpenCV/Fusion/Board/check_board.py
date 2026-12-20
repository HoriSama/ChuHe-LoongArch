"""Read-only board and local adapter check. No deployment or camera access."""
import socket,shutil,sys
from deploy import cfg,pc,host,shell,here
if sys.version_info<(3,10) or not shutil.which('pwsh'):raise SystemExit('Need Python >= 3.10 and PowerShell 7')
with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as s:
    s.bind((pc,0))
print('PC address OK',pc,'target',host,'mode',cfg['opencv'])
if not (here.parents[1]/'Build/ChuHe.exe').is_file():print('Missing Build/ChuHe.exe')
cmd="uname -m; hostname; df -h /tmp; ip -4 addr; command -v python3 g++ timeout; g++ --version | head -1; ls /dev/video*; command -v gst-launch-1.0"
if cfg['opencv']=='system':cmd+='; pkg-config --modversion opencv4; pkg-config --libs opencv4'
else:cmd+='; ls /usr/lib64/libopencv_core.so*'
print(shell(cmd,1500))
