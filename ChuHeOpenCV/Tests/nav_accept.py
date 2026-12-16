"""Cross-check the navigation release data against fresh runs of TestNavigation.cmd."""
import re
from pathlib import Path
import sys
import nav_compare as c

def validate(group,required):
    if set(group)!=set(required):
        raise ValueError('Unexpected seed set')
    for n,row in group.items():
        if not row['done'] or row['penalty'] or row['wrong'] or not row['matched']:
            raise ValueError(f'Incomplete or penalized map, or vision audit error on {n}')
        counts=list(map(int,row['dark_before'].split('|')))
        if len(counts)!=6 or max(counts)>1 or row['dark_pending'] or sum(counts)!=row['dark_total']:
            raise ValueError(f'Unexpected per-lamp counts on {n}')

def series(pattern,policy,expected):
    c.traces.clear()
    group=c.runs(pattern)
    validate(group,expected)
    for f in c.folder.glob(pattern):
        raw=c.txt(f)
        num=re.search(r'Unity-\d+\.txt',raw)
        if not num or 'CAR_EXIT=0' not in raw:continue
        if not re.search('^NAV_POLICY '+policy+'$',c.txt(c.logs/num[0]),re.M):
            raise ValueError(f'Unexpected policy in {f}')
    if group.keys()!=c.traces.keys():raise ValueError('Decision log incomplete')
    for n,decisions in c.traces.items():
        times=[s[0] for s in decisions]
        if times!=sorted(times) or times[-1]>group[n]['elapsed_s']+.01:raise ValueError(n)
    print(policy,pattern,'PASS',len(group),'maps',sum(r['matched'] for r in group.values()),'matched',
          sum(r['dark_total'] for r in group.values()),'dark entries')
    return group,c.traces.copy()

def main():
    fixed=set(range(43,55))|set(range(155,167))
    all_maps=fixed|set(range(301,401))
    released,steps=series('rules36-*.log','v36',all_maps)
    series('junction36-*.log','junction',all_maps)
    a,da=series('hold-v36-*.log','v36',range(501,526))
    b,db=series('hold-junction-*.log','junction',range(501,526))
    print('Holdout identical metrics',sum(a[n]==b[n] for n in a),
          'identical decision traces',sum(da[n]==db[n] for n in a),'total decisions',sum(map(len,da.values())))
    launcher=Path(sys.argv[1]) if len(sys.argv)>1 else c.folder/'test-launcher.txt'
    logs=re.findall(r'^START (run-\d+) (?:v36 )?(?:43|155) 12$',c.txt(launcher),re.M)
    if len(logs)!=2 or len(set(logs))!=1:raise ValueError('Missing launcher batches')
    fresh,traces=series(logs[0]+'-*.log','v36',fixed)
    diff=[n for n in fixed if fresh[n]!=released[n] or traces[n]!=steps[n]]
    if diff:raise ValueError(f'Changed metrics or decisions on {diff}')
    print('RELEASE_PASS 24 launcher races reproduce the archived results and decision logs')
if __name__=='__main__':main()
