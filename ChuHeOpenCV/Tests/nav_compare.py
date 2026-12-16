"""Pair runs by seed. Keep timeout rows, compare duration on common finishes only."""
from pathlib import Path
from statistics import mean
from math import ceil
import json,csv,re,sys,os
root=Path(__file__).resolve().parents[1]
os.chdir(root)
logs=Path('Logs')
folder=logs/'V36'
def read(f):
    with f.open(encoding="utf-8-sig",newline='') as fh:return list(csv.DictReader(fh))
def add(rows,table,audits=None):
    for row in rows:
        n=int(row['seed'])
        if n in table:raise ValueError(f'Duplicate {n}')
        ok,bad=(int(row.get('confirmed',0)),int(row.get('wrong',0))) if audits is None else audits[n]
        item={k:float(row[k]) if row[k] else None for k in ('elapsed_s','explore_s','collect_s','score_s','distance_m')}
        item.update(seed=n,done=int(row.get('done',row.get('status')=='done')),
                    penalty=int(row['penalty']) if 'penalty' in row else sum(int(row[k]) for k in ('T2','T3','T4')),
                    matched=ok-bad if audits is None else ok,wrong=bad)
        if 'presses' in row and item['done'] and row['presses']!=row['beacons']:raise ValueError(f'Press count {n}')
        if 'dark_before' in row:
            counts=[int(x) for x in row['dark_before'].split('|') if x]
            pending=int(row['dark_pending'])
            if (len(counts)!=int(row['presses']) or min(counts+[pending])<0
                    or sum(counts)+pending!=int(row['dark_total'])
                    or sum(max(0,v-1) for v in counts+[pending])*30!=int(row['T4'])):
                raise ValueError(f"Inconsistent dark entries and penalty on map {n}")
            item.update(dark_before=row['dark_before'],dark_total=int(row['dark_total']),dark_pending=pending)
        table[n]=item
def audit(log):
    return {int(n):(int(ok),int(bad)) for n,ok,bad in re.findall(r'^CV_AUDIT seed=(\d+) matched=(\d+) wrong=(\d+)',log,re.M)}
def settings(parent):
    c=json.loads((parent/'settings.json').read_text(encoding='utf8'))
    del c['seed']
    return c
def txt(file):return file.read_text(encoding='utf8',errors='replace')
def initial():
    old={}
    expected=settings(root/'Build/Captures/Batch/20261216_005459_5961613')
    for d,num in [('20261216_005459_5961613','1797353693715369500'),('20261216_005600_1077971','1797353754446722500')]:
        if settings(root/'Build/Captures/Batch'/d)!=expected:raise ValueError('baseline settings '+d)
        add(read(root/'Build/Captures/Batch'/d/'results.csv'),old,audit(txt(logs/f'Unity-{num}.txt')))
    for d,num in [('20261216_014739_6506008','1797356852768115800'),('20261216_015342_4709535','1797357218197893400'),('20261216_020024_8076022','1797357619697900000')]:
        if settings(folder/'Classic/Captures/Batch'/d)!=expected:raise ValueError('baseline settings '+d)
        add(read(folder/'Classic/Captures/Batch'/d/'results.csv'),old,audit(txt(logs/f'Unity-{num}.txt')))
    return old
traces={}
def runs(pattern,with_steps=True):
    table={}
    for f in sorted(folder.glob(pattern)):
        raw=txt(f)
        name=re.search(r'Unity-(\d+)\.txt',raw)
        if not name:continue
        log=txt(logs/name[0])
        match=re.search(r'^BENCH C\+\+ OpenCV / LA464 (.+)$',log,re.M)
        if not match or 'CV_EXIT' not in raw or 'CAR_EXIT=0' not in raw:continue
        batch=root/'Build/Captures/Batch'/Path(match[1].strip()).name
        trace=batch/'decisions.csv'
        if with_steps and trace.is_file():
            for row in read(trace):
                seq=traces.setdefault(int(row['seed']),[])
                if len(row['grid'])!=90:raise ValueError('bad observation grid')
                seq.append([float(row['time']),row['stage'],row['action'],int(row['from']),
                            int(row['goal']),int(row['expected']),int(row['red']),row['ids'],row['grid']])
        if settings(batch)!=settings(root/'Build/Captures/Batch/20261216_005459_5961613'):raise ValueError('different settings '+str(batch))
        add(read(batch/'results.csv'),table,audit(log))
    return table
def quant(a):return sorted(a)[ceil(.95*len(a))-1]
def summarize(title,old,new,keys):
    paired=sorted(set(keys)&old.keys()&new.keys())
    valid=[s for s in paired if new[s]['done'] and old[s]['done']]
    print(title,'n=',len(paired),'common=',len(valid))
    if not valid:return
    for name,group in (('old',old),('new',new)):
        print(name,'failed',[n for n in paired if not group[n]['done']],'penalty',[n for n in paired if group[n]['penalty']],'numbers',sum(group[n]['matched'] for n in paired),'wrong',[(n,group[n]['wrong']) for n in paired if group[n]['wrong']])
        print('avg/P95',*[key+':'+str(round(mean(group[n][key] for n in valid),3))+'/'+str(quant([group[n][key] for n in valid])) for key in ('elapsed_s','explore_s','collect_s','score_s','distance_m')])
    changes=sorted((round(old[s]['elapsed_s']-new[s]['elapsed_s'],2),s) for s in valid)
    print('faster',sum(diff>0 for diff,s in changes),'slower',sum(diff<0 for diff,s in changes),'worst',changes[:4],'best',changes[-4:])
def recording(seed,row,secondary=False):
    # Offer only verified replays with matching finish time and dark counts.
    # Recordings were collected separately. Match the actual navigation
    # policy even when both controllers finished in the very same time.
    suffix='-junction' if secondary else ''
    result=logs/'V36'/f'check{seed}{suffix}.txt'
    source=logs/'V36'/f'record-{seed}{suffix}.log'
    if result.is_file() and source.is_file():
        launch=txt(source)
        unity=re.search(r'Unity-\d+\.txt',launch)
        if not unity or 'CAR_EXIT=0' not in launch:return ''
        policy='junction' if secondary else 'v36'
        if not re.search('^NAV_POLICY '+policy+'$',txt(logs/unity[0]),re.M):return ''
        name=verified_replay(result,seed,row)
        if name:return name
    return ''
def verified_replay(result,seed,row):
    if not result.is_file():return ''
    raw=txt(result)
    check=re.search(r'REPLAY_PASS ([0-9-]+) .*? ([0-9.]+) s',raw)
    dark=re.search(r'DARK_PASS (.+) total ',raw)
    if not check or not dark or not check[1].endswith('-'+str(seed)):return ''
    if abs(float(check[2])-row['elapsed_s'])>.005:return ''
    if '|'.join(map(str,json.loads(dark[1])))!=row.get('dark_before'):return ''
    name=check[1]
    if (root/'Build/Captures/Replays'/name/'index.html').exists():return name
    return ''
def export(old,new,safe,transit=None,secondary=False,junction=None):
    merged=[dict(seed=n,**{f'{label}_{k}':v for label,tab in [('old',old),('new',new)] for k,v in tab[n].items() if k!='seed'}) for n in sorted(old.keys()&new.keys())]
    for row in merged:
        n=row['seed']
        row['no_transit_s']=safe[n]['elapsed_s'] if n in safe else None
        normal=(transit or new)[n]
        row['transit_s']=normal['elapsed_s']
        for label,version in (('straight',normal),('junction',(junction or {}).get(n))):
            for name in ('explore_s','collect_s','elapsed_s'):
                row[label+'_'+name]=version[name] if version else None
        row['replay']=recording(n,new[n],secondary)
        row['planned_transits']=sum(1 for step in traces.get(n,[]) if '借道' in step[2])
    page='alternate' if secondary else 'index'
    filename='alternate.csv' if secondary else 'paired.csv'
    with (folder/filename).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,merged[0].keys());w.writeheader();w.writerows(merged)
    template=Path('Tests/nav_report.html')
    html=txt(template).replace('/*RACE_DATA*/[]',json.dumps(merged))
    html=html.replace('/*STEPS*/{}',json.dumps(traces,ensure_ascii=False).replace('</','<\\/'))
    if secondary:html=html.replace('paired.csv','alternate.csv')
    html=html.replace('/*ALT*/false','true' if secondary else 'false')
    (folder/(page+'.html')).write_text(html,encoding='utf8')
if __name__=='__main__':
    old=initial()
    safe=runs('final36-*.log',False)
    transit=runs('rules36-*.log',False)
    new=runs(sys.argv[1] if len(sys.argv)>1 else 'rules36-*.log')
    summarize('fixed',old,new,range(43,167))
    summarize('extra',old,new,range(301,401))
    if new.keys()==old.keys() and len(old)==124:
        summarize('common finishes',old,new,new)
        summarize('transit vs no transit',safe,transit,transit)
        if new!=transit:summarize('exploration refinement',transit,new,new)
        if not all(traces.get(n) for n in new):raise RuntimeError('Missing decision traces')
        print('dark entries',sum(r.get('dark_total',0) for r in new.values()),
              'seeds',[n for n in sorted(new) if new[n].get('dark_total')])
        junction=runs('junction36-*.log',False)
        if new!=transit and new!=junction:
            raise ValueError('Use archived v36 or junction series for the published comparison')
        if new.keys()!=junction.keys() or safe.keys()!=new.keys() or transit.keys()!=new.keys():
            raise ValueError('Incomplete policy comparison')
        export(old,new,safe,transit,new==junction,junction)
        traces.clear()
        other=runs('junction36-*.log' if new==transit else 'rules36-*.log')
        if other.keys()==old.keys():
            summarize('junction vs default',transit,junction,transit)
            export(old,other,safe,transit,other==junction,junction)
        a=runs('hold-v36-*.log',False)
        b=runs('hold-junction-*.log',False)
        if set(a)==set(b)==set(range(501,526)):
            summarize('check 501-525, straight vs junction',a,b,a)
            with (folder/'holdout.csv').open('w',encoding='utf-8-sig',newline='') as f:
                rows=[dict(seed=n,**{k+'_'+key:v for k,t in [('straight',a),('junction',b)]
                     for key,v in t[n].items() if key!='seed'}) for n in sorted(a)]
                w=csv.DictWriter(f,rows[0].keys());w.writeheader();w.writerows(rows)
    else:print('Incomplete series. Previous report left intact.')
    print('received',len(new),'/ 124')
