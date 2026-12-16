"""Build or verify the guest, checking the in-guest exit marker after poweroff."""
import os,sys,time,subprocess as sp
from pathlib import Path
os.chdir(Path(__file__).resolve().parents[2])
Path("Logs").mkdir(exist_ok=True)
py=sys.executable
def guest(mode,*markers):
    log=Path(f"Logs/{mode}-{time.time_ns()}.txt")
    print(mode,log,flush=True)
    with log.open("wb") as f:
        sp.run([py,"Fusion/linux.py",mode],stdout=f,stderr=sp.STDOUT,check=True)
    data=log.read_text(encoding="utf-8",errors="replace")
    print(*data.splitlines()[-7:],sep="\n",flush=True)
    for marker in ("CAR_EXIT=0",*markers):
        if marker not in data:raise RuntimeError(f"{marker} missing in {log}")
def replay(stress=False):
    log=Path(f"Logs/replay-{time.time_ns()}.txt")
    print("replay",log,flush=True)
    import cv2
    if stress:
        import numpy as np
        rng=np.random.default_rng(22034)
    for name in ("red","last"):
        rgb=cv2.cvtColor(cv2.imread("Samples/OpenCV/"+name+"_rgb.png"),cv2.COLOR_BGR2RGB)
        rgb.tofile("Logs/"+name+".rgb")
        if stress:
            for scene,gain in (("dim",.50),("bright",1.55),("blur",1.)):
                img=cv2.GaussianBlur(rgb,(5,5),1.1) if scene=="blur" else rgb
                for k in (0,1):
                    noisy=np.clip(img*gain+rng.normal(0,5,rgb.shape),0,255).astype(np.uint8)
                    noisy.tofile(f"Logs/{name}-{scene}{k}.rgb")
    mono=Path("C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/MonoBleedingEdge")
    sources=sorted(p for p in Path("Assets/Scripts").glob("*.cs") if p.name not in ("Lab.cs","LoongDrive.cs"))
    exe="Tests/VisionRegression.exe"
    sp.run([mono/"bin/mono.exe",mono/"lib/mono/4.5/csc.exe","/nologo","/out:"+exe,*sources,"Tests/VisionRegression.cs"],check=True)
    with log.open("wb") as f:
        with sp.Popen([mono/"bin/mono.exe",exe,"--loongcv",*(["--stress"] if stress else [])],
                      stdout=f,stderr=sp.STDOUT) as h:
            for _ in range(250):
                if b"CV_REPLAY_READY" in log.read_bytes():break
                if h.poll() is not None:raise RuntimeError(log)
                time.sleep(.1)
            else:raise TimeoutError(log)
            guest("cvreplay","CV_EXIT")
            rc=h.wait(15)
    data=log.read_text(encoding="utf-8-sig",errors="replace")
    print(*[s for s in data.splitlines() if s.startswith(("PASS ","CV_STATS "))],sep="\n",flush=True)
    scenes=("dim","bright","blur") if stress else ("offset",)
    for s in data.splitlines():
        if " cases correct=" in s:print(s)
    if rc or any("LA464 "+scene+" cases" not in data for scene in scenes) or "CV_STATS " not in data:raise RuntimeError(log)
if __name__=="__main__":
    mode=sys.argv[1] if len(sys.argv)>1 else "test"
    if mode=="setup":
        sp.run([py,"Fusion/Vision/fetch.py"],check=True)
        guest("cvsetup","CV_SETUP_OK")
    elif mode=="build":guest("cvbuild","PALETTE_UNIT_PASS","OPTICS_UNIT_PASS","RGB_UNIT_PASS","MISSION_UNIT_PASS","PLAN_UNIT_PASS","MAP_UNIT_PASS","POSE_UNIT_PASS","CV_UNIT_PASS","CV_BUILD_OK")
    elif mode=="replay":replay()
    elif mode=="stress":replay(True)
    elif mode=="faults":
        for fault in ("plan","pose","delay","crc"):
            sp.run([py,"launch.py","loongcv","audit","cv-fault-"+fault],check=True)
    elif mode=="test":
        guest("cvtest","CV_UNIT_PASS")
        replay()
        replay(True)
        sp.run([py,"launch.py","loongcv","audit"],check=True)
    else:raise ValueError(mode)
