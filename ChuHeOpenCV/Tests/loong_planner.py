"""Run planner, map and localization comparisons, or recheck a pair of saved logs."""
import csv, os, re, subprocess, sys, time
from pathlib import Path
root=Path(__file__).resolve().parents[1]
os.chdir(root)
out=Path('Logs')/('PlanReport-'+str(time.time_ns()))
out.mkdir()
def run(script):
    env=dict(os.environ,CHUHE_COMPARE_PLAN='1',CHUHE_COMPARE_POSE='1',CHUHE_COMPARE_MAP='1',
             CHUHE_POSE_TEST='',CHUHE_RECOVERY_TEST='',CHUHE_KING='',CHUHE_DISPLACEMENT_DEMO='')
    log=out/(script+'.log')
    print('Running',script,log,flush=True)
    with log.open('wb') as stream:
        subprocess.run([sys.executable,'-B','-X','utf8','Tests/'+script+'.py'],env=env,
                       stdout=stream,stderr=subprocess.STDOUT,check=True)
    return log
def read(path):
    with path.open(encoding='utf-8-sig',newline='') as f:return list(csv.DictReader(f))
def record(data,tag):
    lines=[s for s in data.splitlines() if s.startswith(tag+' ')]
    if len(lines)!=1:raise ValueError((tag,lines))
    return {k:float(v) for k,v in re.findall(r'(\w+)=([\d.]+)',lines[0])}
def write(file,records):
    with (out/file).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=records[0]);w.writeheader();w.writerows(records)
def launch_report(script,logs):
    result=subprocess.run([sys.executable,'-B','-X','utf8','Tests/'+script+'.py',*logs],
        check=True,stdout=subprocess.PIPE,encoding='utf8')
    print(result.stdout,flush=True)
    return Path(result.stdout.strip().splitlines()[-1].split('Logs'+os.sep)[-1]).as_posix()
logs=sys.argv[1:] or [run('recovery'),run('localization_report')]
if len(logs)!=2:raise ValueError('Expected recovery and localization report logs')
maps=launch_report('loong_map',logs)
poses=launch_report('loong_pose',logs)
base=Path("Build/Captures/Batch")
# Archived races before the planner migration. The comparison is optional when
# copying this project without the original Windows test history.
archive=Path('Logs/MapReport-1797394038619306800/boards.csv')
old={(r['scenario'],r['map']):r['batch'] for r in read(archive)} if archive.is_file() else {}
batches=[];runs=[]
for group in read(Path('Logs')/maps.replace('index.html','checks.csv')):
    stamp=group['stamp'];scenario=group['scenario']
    guest=Path('Logs/Loong-'+stamp+'.txt').read_text(encoding='utf8',errors='replace')
    host=Path('Logs/Unity-'+stamp+'.txt').read_text(encoding='utf8',errors='replace')
    g=record(guest,'PLAN_EXIT');h=record(host,'PLAN_STATS')
    folder=re.search(r'^BENCH C\+\+ OpenCV / LA464 .*?(\d+_\d+_\d+)\s*$',host,re.M)[1]
    races=read(base/folder/'results.csv')
    loc=read(base/folder/'localization.csv')
    if (base/folder/'navigation.txt').read_text().strip()!='v36':raise ValueError(('wrong policy',folder))
    if not (g['steps']==h['steps']==h['checks']>0 and g['pushes']==len(races)==len(loc)==g['resets']
        and h['mismatches']==0 and h['point_mm']<=.001 and h['speed_mps']<=1e-6 and h['pan_dps']<=1e-4
        and 'PLAN_LINK LA464 PLN1' in host and 'PLAN_DIFF' not in host):
        raise ValueError((stamp,g,h))
    if g['cancels']!=(len(races) if scenario not in ('正常对照','打滑与噪声') else 0):
        raise ValueError(('unexpected cancellations',stamp,g))
    batches.append(dict(stamp=stamp,scenario=scenario,maps=' / '.join(r['map'] for r in loc),**{**g,**h}))
    for race,position in zip(races,loc):
        number=position['map']
        history=[int(n) for n in race['dark_before'].split('|')]+[int(race['dark_pending'])]
        if (len(history)!=int(race['presses'])+1 or not set(history)<={0,1}
            or sum(history)!=int(race['dark_total'])):raise ValueError((number,history))
        prior=old.get((scenario,number),'')
        ref=base/prior/'results.csv'
        delta=''
        if prior and ref.is_file():
            baseline=next(r for r in read(ref) if r['seed']==race['seed'])
            delta=round(float(race['score_s'])-float(baseline['score_s']),2)
        runs.append(dict(map=number,scenario=scenario,batch=folder,stamp=stamp,elapsed=race['elapsed_s'],
            score=race['score_s'],distance=race['distance_m'],dark=race['dark_before'],prior=prior,delta_s=delta))
def total(key):return int(sum(b[key] for b in batches))
if (len(runs)!=19 or len({(r['scenario'],r['map']) for r in runs})!=19
    or total('cancels')!=11 or total('side')<1 or total('transits')<1):
    raise ValueError('insufficient coverage')
write("checks.csv",batches);write("races.csv",runs)
mean=sum(b['mean_ms']*b['steps'] for b in batches)/total('steps')
peak=max(b['max_ms'] for b in batches)
page=f"""<!DOCTYPE html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>楚河寻宝 · 龙芯自主规划</title><style>
body{{background:#0d1923;color:#dfedf7;max-width:1120px;margin:30px auto;padding:0 22px;font:15px/1.7 "Microsoft YaHei",sans-serif}}
a,b,small{{color:#58e1c6}}a{{text-decoration:none}}a:hover{{text-decoration:underline}}h1{{margin:4px 0}}p{{color:#b0c6d6}}h2{{margin:28px 0 5px;font-size:19px}}
table{{width:100%;border-collapse:collapse;white-space:nowrap;font-variant-numeric:tabular-nums}}
th,td{{padding:8px 10px;text-align:right;border-bottom:1px solid #294351}}th{{background:#183245}}td:first-child,th:first-child{{text-align:left}}
tr:hover{{background:#193242}}div{{overflow:auto}}.stats{{display:flex;gap:32px;flex-wrap:wrap;padding:14px 0;border-block:1px solid #294351}}
.stats b{{display:block;font-size:24px}}.stats span{{color:#aec9d9}}</style>
<small>楚河寻宝　/　LA464 · PLN1</small><h1>龙芯自主路径规划</h1>
<p>控制指令来自龙芯。原 C# 规划器使用相同的估计位置、地图与任务阶段独立复算。对照含重复地图，不等同于随机地图成功率。</p>
<div class="stats"><span><b>{len(runs)} / 19</b>零罚时完赛</span><span><b>{total('checks'):,}</b>逐步核对</span><span><b>{total('mismatches')}</b>规划差异</span><span><b>{total('cancels')}</b>失位撤销路线</span><span><b>{total('side')}</b>横推将</span></div>
<p><a href="../{maps}">建图回放</a>　<a href="../{poses}">定位对照</a>　<a href="checks.csv">规划核对 CSV</a>　<a href="races.csv">逐局数据 CSV</a></p>
<h2>每局表现</h2><p>分差为龙芯规划成绩减去移植前同条件的成绩，单位为秒。暗灯列按每次灭灯前经过的暗灯数排列。点击地图查看决策记录，点击场景查看比赛结果。</p>
<div><table><tr><th>地图</th><th>场景</th><th>里程 m</th><th>完赛 s</th><th>成绩 s</th><th>分差 s</th><th>暗灯</th></tr>"""
for r in runs:
    path='../../Build/Captures/Batch/'+r['batch']
    diff='—' if r['delta_s']=='' else f"{r['delta_s']:+.2f}"
    page+=f"""<tr><td><a href="{path}/decisions.csv">{r['map']}</a></td><td><a href="{path}/report.html">{r['scenario']}</a></td>
<td>{r['distance']}</td><td>{r['elapsed']}</td><td>{r['score']}</td><td>{diff}</td><td>{r['dark'].replace('|',' · ')}</td></tr>"""
page+=f"""</table></div><h2>客机执行与通信</h2><p>规划请求平均往返 {mean:.3f} 毫秒，最大 {peak:.3f} 毫秒。此处仅统计规划消息，不能代表整个控制周期。点击场景查客机日志，点击核对次数查 Unity 日志。</p>
<div><table><tr><th>场景</th><th>地图</th><th>核对次数</th><th>决策变化</th><th>借道规划</th><th>横推</th><th>路径点差 mm</th><th>速度差 m/s</th><th>云台差 °/s</th></tr>"""
for b in batches:
    page+=f"""<tr><td><a href="../Loong-{b['stamp']}.txt">{b['scenario']}</a></td><td>{b['maps']}</td>
<td><a href="../Unity-{b['stamp']}.txt">{int(b['checks'])}</a></td><td>{int(b['decisions'])}</td>
<td>{int(b['transits'])}</td><td>{int(b['side'])}</td><td>{b['point_mm']:.8f}</td><td>{b['speed_mps']:.9f}</td><td>{b['pan_dps']:.8f}</td></tr>"""
(out/"index.html").write_text(page+"</table></div></html>",encoding='utf8')
print("PASS",len(runs),total("steps"),total("transits"),total("side"),mean,peak,out.resolve()/"index.html")

