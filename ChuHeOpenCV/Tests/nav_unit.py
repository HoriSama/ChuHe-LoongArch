"""Run the controller-level tests using the same Mono compiler as the Unity build."""
import os
from pathlib import Path
import subprocess as sp
import sys
import cv2

root=Path(__file__).resolve().parents[1]
os.chdir(root)
mono=Path('C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/MonoBleedingEdge')
runner=mono/'bin/mono.exe'
compiler=mono/'lib/mono/4.5/csc.exe'
out=Path('Logs/V36')
out.mkdir(exist_ok=True,parents=True)
sp.run([sys.executable,'-B','-m','unittest','discover','-s','Tests','-p','test_*.py'],check=True)
for name in ('red','last'):
    frame=cv2.imread(f'Samples/OpenCV/{name}_rgb.png')
    cv2.cvtColor(frame,cv2.COLOR_BGR2RGB).tofile(f'Logs/{name}.rgb')
sources=sorted(p for p in Path('Assets/Scripts').glob('*.cs') if p.name not in ('Lab.cs','LoongDrive.cs'))
exe=out/'NavigationRegression.exe'
sp.run([runner,compiler,'/nologo','/out:'+str(exe),*sources,'Tests/VisionRegression.cs'],check=True)
for policy in ('v36','junction','no_transit'):
    sp.run([runner,exe],env=dict(os.environ,CHUHE_NAV=policy),check=True)
