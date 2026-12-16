from pathlib import Path
import os,sys,time,subprocess as sp,shutil,csv
root=Path(__file__).resolve().parent
os.chdir(root)
name=sys.argv[1]
path=Path(sys.argv[2]).resolve() if len(sys.argv)>2 else root
log=(root/'Logs'/('bench-'+name+'.txt'))
env=dict(os.environ,CHUHE_PYTHON=sys.executable)
sp.run([path/'Build/ChuHe.exe','-batchmode','-benchVision','-logFile',log],cwd=path,env=env,check=True,timeout=1200)
for line in log.read_text(errors='replace').splitlines():
 if line.startswith('BENCH '):
  _,alg,folder=line.strip().split(' ',2)
  f=Path(folder)/'results.csv'
  shutil.copyfile(f,root/'Logs'/f'{name}-{alg}.csv')
  print(f.read_text(encoding='utf-8-sig'))
