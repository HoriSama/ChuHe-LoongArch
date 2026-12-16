from pathlib import Path
import subprocess
import os

os.chdir(Path(__file__).resolve().parents[1])
mono=Path('C:/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Data/MonoBleedingEdge')
runner=mono/'bin/mono.exe'
sources=sorted(p for p in Path('Assets/Scripts').glob('*.cs') if p.name not in ('Lab.cs','LoongDrive.cs'))
out=Path('Logs/PushChecks.exe')
out.parent.mkdir(exist_ok=True)
subprocess.run([runner,mono/'lib/mono/4.5/csc.exe','/nologo','/out:'+str(out),*sources,'Tests/PushChecks.cs'],check=True)
subprocess.run([runner,out],check=True)
