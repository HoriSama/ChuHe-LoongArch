"""Compare completed normal races only, never a fault or recovery demo."""
from validate import check
from pathlib import Path
import json,sys,re
runs=Path(__file__).resolve().parent/'runs'
def read(mode,seed):
    p=sorted(runs.glob(f'{mode}{seed}-*/result.json'))[-1]
    row=json.loads(p.read_text())
    if not check(p.parent).items()<=row.items():raise ValueError(p)
    lines=(p.parent/'unity.log').read_text(errors='replace').splitlines()
    row['ref']=next(x for x in lines if x.startswith('REF '))
    row['motion']=[x for x in lines if x.startswith('FUSION step=')]
    row['rgb']=float(re.search(r' mean_ms=([\d.]+)',next(x for x in lines if x.startswith('RGB_STATS ')))[1])
    return row
def compare(seed):
    a,b=[read(m,seed) for m in ('board','qemu')]
    if a['ref']!=b['ref']:raise ValueError('Different maps')
    print(seed,'sim',a['sim'],b['sim'],'wall',a['wall'],b['wall'],'RGB ms',a['rgb'],b['rgb'],'sampled motion equal',a['motion']==b['motion'],'counts equal',all(a[k]==b[k] for k in ['frames','ticks','plans','digits','mapFrames']))
if __name__=='__main__':
    for seed in map(int,sys.argv[1:] or [317,42,43]):compare(seed)
