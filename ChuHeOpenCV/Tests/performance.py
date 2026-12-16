"""Timed LA464 runs. Keep the executable, disk and protocol of each version together."""
import csv, os, re, subprocess, sys, time
from pathlib import Path

root=Path(__file__).resolve().parents[1]
os.chdir(root)
profiles=('clean','mixed','dim','glare','motion','cover')
def require(value,*details):
    if not value:raise ValueError(details)
def text(p):
    return p.read_text(encoding='utf-8-sig',errors='replace')
def read(p):
    return list(csv.DictReader(text(p).splitlines()))
def stats(s,tag):
    line,=[v for v in s.splitlines() if v.startswith(tag+' ')]
    return dict(re.findall(r'(\w+)=([\d.]+)',line))

def collect_old(app,stamp,batch):
    # Keep the two logs and race CSV for offline comparisons after moving a report.
    require(stamp.isdigit() and re.fullmatch(r'\d+_\d+_\d+',batch),'invalid run identifier')
    for relative in (f'Logs/Unity-{stamp}.txt',f'Logs/Loong-{stamp}.txt',
                     f'Build/Captures/Batch/{batch}/results.csv'):
        dst=root/relative
        src=(app/relative).read_bytes()
        if dst.exists():
            require(dst.read_bytes()==src,'conflicting archive',dst)
            continue
        dst.parent.mkdir(exist_ok=True,parents=True)
        with dst.open('xb') as f:f.write(src)

def run(mode,folder,app):
    env={k:v for k,v in os.environ.items() if not k.startswith('CHUHE_')}
    env['CHUHE_IMAGING']=mode
    out=folder/(mode+'.log')
    print('Starting',mode,folder,flush=True)
    with out.open('xb') as f:
        start=time.perf_counter()
        subprocess.run([sys.executable,'-B','-X','utf8','Tests/nav_series.py','manual','v36','317+1'],
                       cwd=app,stdout=f,stderr=subprocess.STDOUT,env=env,check=True)
        wall=time.perf_counter()-start
    stamp,batch=re.search(r'END Unity-(\d+).txt (\d+_\d+_\d+) launch 0 review \[\]',text(out)).groups()
    u=text(app/f'Logs/Unity-{stamp}.txt')
    g=text(app/f'Logs/Loong-{stamp}.txt')
    a=stats(u,'RGB_STATS')
    require('CAR_EXIT=0' in g and 'IMAGING '+mode in u and all(a[k]==v for k,v in stats(g,'RGB_EXIT').items()),mode)
    audit=stats(u,'CV_AUDIT')
    result,=read(app/'Build/Captures/Batch'/batch/'results.csv')
    require(result['status']=='done' and result['presses']==result['beacons']=='6' and
            audit['wrong']=='0' and int(audit['matched'])>0 and all(float(result[k])==0 for k in ('T2','T3','T4')),mode)
    row=dict(profile=mode,version=text(app.parent/'VERSION').strip(),stamp=stamp,batch=batch,wall_s=round(wall,3),
             sim_s=result['elapsed_s'],score_s=result['score_s'],matched=audit['matched'],wrong=audit['wrong'],
             adjusted=stats(g,'OPTICS_EXIT')['adjusted'],**a)
    if app!=root:collect_old(app,stamp,batch)
    print(row,flush=True)
    return row

def measure(old=None,repeat=1):
    # Reverse the order on alternate pairs. The two versions never share a VM.
    require(repeat>0,'positive repeat count required')
    measured=[]
    for cycle in range(repeat):
        apps=[root] if old is None else [old,root]
        folders={}
        for app in apps:
            folder=Path('Logs')/('Speed-'+str(time.time_ns()))
            folder.mkdir()
            folders[app]=folder
            print(text(app.parent/'VERSION').strip(),folder,flush=True)
        for i,mode in enumerate(profiles):
            for app in (apps if (cycle+i)%2==0 else apps[::-1]):
                folder=folders[app]
                row=run(mode,folder,app)
                with (folder/'speed.csv').open('a',encoding='utf-8-sig',newline='') as f:
                    writer=csv.DictWriter(f,fieldnames=row)
                    if i==0:writer.writeheader()
                    writer.writerow(row)
        measured.extend(folders.values())
        print('SPEED_PASS',cycle+1,flush=True)
    return measured

if __name__=='__main__':
    old=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else None
    if old is not None:
        require(old!=root and text(old.parent/'VERSION').strip()=='v3.14.0',"Expected old ChuHeOpenCV folder")
    measured=measure(old,int(sys.argv[2]) if len(sys.argv)>2 else 1)
    folders=measured if old else [Path('Logs/Speed-1797422132235840100'),*measured]
    if all((p/'speed.csv').exists() for p in folders) and (old or len(measured)==1):
        subprocess.run([sys.executable,'-B','-X','utf8','Tests/speed_report.py',*folders],check=True)
