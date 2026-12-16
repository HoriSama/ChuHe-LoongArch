import subprocess as sp,os,datetime,sys
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
q='C:/Program Files/qemu/qemu-img.exe'
disk='vm/data.qcow2'
stamp=datetime.datetime.now().strftime('dev-%Y%m%d-%H%M%S')
copy='vm/'+stamp+'.qcow2'
def run(*args):sp.check_call([q,*args])
if Path(copy).exists():raise FileExistsError(copy)
run('check',disk)
run('snapshot','-c',stamp,disk)
run('snapshot','-l',disk)
run('convert','-O','qcow2',disk,copy)
run('check',copy)
run('compare',disk,copy)
print('Backup',copy,flush=True)
with open('logs/restore.txt','wb') as log:
 sp.run([sys.executable,'vm.py','builddev'],env=dict(os.environ,CHUHE_COPY=copy),stdout=log,stderr=sp.STDOUT,check=True)
txt=Path('logs/restore.txt').read_text(errors='replace')
for s in ['PERSIST_OK','100% tests passed','FAILURES=0','CAR_EXIT=0']:
 if s not in txt:raise RuntimeError(s)
print('PASS restored disk boot and build')
