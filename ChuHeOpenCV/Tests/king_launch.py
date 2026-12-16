"""Start the A layout without a console. Use F3 to change maps in Unity."""
from pathlib import Path
import os
import subprocess
import sys
import time

def main():
    root=Path(__file__).resolve().parents[1]
    logs=root/"Logs"
    logs.mkdir(exist_ok=True)
    output=logs/f"king-launch-{time.time_ns()}.log"
    python=Path(sys.executable).with_name("python.exe")
    with output.open("xb") as log:
        result=subprocess.call([str(python),"-B","launch.py","loongcv","dual","seed","125"],
            env=dict(os.environ,CHUHE_KING="cycle",CHUHE_NAV="v36"),
            cwd=root,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    if result:
        import ctypes
        ctypes.windll.user32.MessageBoxW(None,"启动或运行失败，请查看日志 "+str(output),"楚河寻宝",16)
    return result

if __name__=="__main__":
    sys.exit(main())
