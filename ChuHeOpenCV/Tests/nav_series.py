"""Reproducible paired navigation sweeps. Each chunk boots a new simulated controller."""
import sys,os,subprocess as sp,csv,re
from pathlib import Path
root=Path(__file__).resolve().parents[1]
os.chdir(root)
out=root/'Logs'/'V36'
out.mkdir(exist_ok=True,parents=True)
def run(label,policy,first,count):
    file=out/f"{label}-{first}.log"
    if not 1<=count<=10000 or not 0<=first<=999999999:raise ValueError("Invalid seed or count")
    env=dict(os.environ,CHUHE_SEED=str(first),CHUHE_N=str(count),CHUHE_TRACE_SEED="all",CHUHE_NAV=policy)
    env.pop('CHUHE_ONLY',None)
    print('START',label,first,count,flush=True)
    with file.open('xb') as fp:
        ret=sp.run([sys.executable,'launch.py','loongcv','series'],env=env,stdout=fp,stderr=sp.STDOUT)
    m=re.search(r'Unity-\d+\.txt',file.read_text(encoding='utf8',errors='replace'))
    if not m:raise RuntimeError(f"Launch failed. See {file}")
    name=m.group()
    log=(root/'Logs'/name).read_text(encoding='utf8',errors='replace')
    match=re.search('^BENCH C\\+\\+ OpenCV / LA464 (.+)$',log,re.M)
    if not match or 'FUSION_STOP' in log or 'CV_STOP' in log or 'CV_STATS' not in log:
        raise RuntimeError(f"Simulation interrupted. See {name}")
    folder=Path(match[1].strip())
    with open(folder/'results.csv',encoding='utf-8-sig') as fp: rows=list(csv.DictReader(fp))
    if [int(r['seed']) for r in rows]!=list(range(first,first+count)):
        raise ValueError(f"Missing seed in {folder}")
    if (folder/'navigation.txt').read_text().strip()!=policy:
        raise ValueError(f"Wrong policy in {folder}")
    errors=[r['seed'] for r in rows if r['status']!='done' or r['presses']!=r['beacons'] or any(float(r[k]) for k in ('T2','T3','T4'))]
    dark=0
    for row in rows:
        history=[int(x) for x in row['dark_before'].split('|') if x]+[int(row['dark_pending'])]
        if (len(history)!=int(row['presses'])+1 or sum(history)!=int(row['dark_total'])
                or min(history)<0 or sum(max(0,n-1) for n in history)*30!=int(row['T4'])):
            raise ValueError('Dark entry mismatch '+row['seed'])
        dark+=sum(history)
    print('END',name,folder.name,'launch',ret.returncode,'review',errors,'dark',dark,flush=True)
    print('Results:',folder/'report.html',flush=True)
    return ret.returncode or int(bool(errors))
if __name__=='__main__':
    label,policy,*ranges=sys.argv[1:]
    if policy not in ('classic','rolling','directed','v36','junction','no_transit') or not ranges or not re.fullmatch('[a-zA-Z0-9_-]+',label):
        raise ValueError('Use label policy start+count ...')
    if label=='manual':
        import time
        label='run-'+str(time.time_ns())
    failed=False
    for spec in ranges:
        start,num=map(int,spec.split('+'))
        if run(label,policy,start,num):failed=True
    sys.exit(1 if failed else 0)
