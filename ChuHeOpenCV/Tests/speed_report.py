"""Compare complete runs, including logs, simulated timing and referee data."""
import csv
import re
import sys
import time
from pathlib import Path
from statistics import median

from performance import profiles, read, require, stats, text

names=dict(zip(profiles,('标准','综合干扰','弱光噪声','过曝眩光','运动模糊','局部遮挡')))
versions=('v3.14.0','v3.15.0')
metrics={'bytes':('图像载荷','MB',1e6),'decode_ms':('客机处理','ms',1),
         'mean_ms':('图像往返','ms',1),'wall_s':('整场实际用时','s',1)}

def validate(row):
    stamp,batch=row['stamp'],row['batch']
    require(stamp.isdigit() and re.fullmatch(r'\d+_\d+_\d+',batch),stamp,batch)
    u=text(Path('Logs')/f'Unity-{stamp}.txt')
    g=text(Path('Logs')/f'Loong-{stamp}.txt')
    require('CAR_EXIT=0' in g and 'IMAGING '+row['profile'] in u,stamp)
    a=stats(u,'RGB_STATS')
    require(all(row[k]==v for k,v in a.items()) and all(a[k]==v for k,v in stats(g,'RGB_EXIT').items()),stamp)
    require(stats(g,'OPTICS_EXIT')['adjusted']==row['adjusted'],stamp)
    audit=stats(u,'CV_AUDIT')
    require(audit['matched']==row['matched'] and audit['wrong']==row['wrong']=='0' and int(row['matched'])>0,stamp)
    n=int(a['frames'])
    require(n>0 and int(a['original'])==n*640*480*3 and int(a['missing'])==0 and
            sum(int(a.get(k,0)) for k in ['rle','indexed','raw'])==n and
            0<int(a['bytes'])<=int(a['original']) and float(row['wall_s'])>0,stamp)
    if row['version']==versions[1]:
        require(0<float(row['p95_ms'])<=float(row['max_ms']) and float(row['encode_ms'])>=0,stamp)
        if row['profile'] in ('dim','mixed','glare'):require(int(a['indexed'])>0,stamp)
    result,=read(Path('Build/Captures/Batch')/batch/'results.csv')
    require(result['status']=='done' and result['presses']==result['beacons']=='6' and
            result['seed']=='317' and result['score_s']==row['score_s'] and result['elapsed_s']==row['sim_s']
            and all(float(result[k])==0 for k in ('T2','T3','T4')),result)
    return result

def compare(folders):
    groups={v:{m:[] for m in profiles} for v in versions}
    seen=set()
    baseline={}
    for folder in folders:
        rows=read(folder/'speed.csv')
        require(tuple(r['profile'] for r in rows)==profiles and len({r['version'] for r in rows})==1,folder)
        for r in rows:
            mode=r['profile']
            result=validate(r)
            require(r['stamp'] not in seen,'repeated run',r['stamp'])
            seen.add(r['stamp'])
            key=[r[k] for k in ('sim_s','score_s','matched','adjusted','frames','views','observations','candidates')]
            key+=[result[k] for k in ('dark_before','dark_total','phase','presses')]
            require(baseline.setdefault(mode,key)==key,'changed race',mode,key,baseline[mode])
            groups[r['version']][mode].append(r)
    repeats=len(groups[versions[0]]['clean'])
    require(repeats>0 and len(seen)==repeats*12,'paired runs required')
    rows=[]
    for m in profiles:
        old,new=(groups[v][m] for v in versions)
        r=dict(profile=m,runs_per_version=repeats,matched_per_run=new[0]['matched'],sim_s=new[0]['sim_s'])
        for k in metrics:
            x,y=(median(float(t[k]) for t in group) for group in (old,new))
            r['old_'+k],r['new_'+k],r['saving_pct_'+k]=x,y,round(100*(1-y/x),2)
        for k in ('p95_ms','encode_ms','indexed','raw','rle'):
            r['new_'+k]=median(float(t[k]) for t in new)
        rows.append(r)
    return rows,groups

def render(dest,rows,groups):
    with (dest/'comparison.csv').open('w',encoding='utf-8-sig',newline='') as f:
        writer=csv.DictWriter(f,fieldnames=rows[0].keys())
        writer.writeheader()
        writer.writerows(rows)
    n=rows[0]['runs_per_version']
    page="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>楚河寻宝 · 联仿性能对照</title><style>
body{margin:4vw auto;padding:0 4%;max-width:1130px;background:#101d2a;color:#f1f6fc;font:16px/1.65 "Microsoft YaHei",sans-serif}
h1{font-size:30px;margin:.2em 0}small,p,summary{color:#b5cadb}b,a,.down{color:#66e2cf}.up{color:#ffc68b}
button{padding:8px 15px;margin:5px 7px 4px 0;color:#d8e3ee;border:1px solid #446377;background:#192f40;border-radius:6px;cursor:pointer}
button[aria-pressed=true]{background:#63e5d1;color:#0c2330}
table{width:100%;white-space:nowrap;border-collapse:collapse;text-align:right;font-variant-numeric:tabular-nums}
th,td{padding:10px;border-bottom:1px solid #314859}th:first-child,td:first-child{text-align:left}
th{font-size:14px;color:#b5cadb}section{overflow:auto}td.chart{width:35%}i{display:block;height:7px;margin:4px 0;border-radius:3px;background:#7795af}i+i{background:#63e5d1}
summary{cursor:pointer;margin:20px 0}h2{font-size:20px;margin-top:32px}a{white-space:nowrap}</style>
<small>楚河寻宝　/　QEMU LA464　/　640 × 480　/　317 号图</small>
<h1>联仿性能对照</h1>"""
    page+=f'<p>每版每场景 {n} 次，取中位数。两版共 <b>{12*n} 场零罚时完赛</b>，确认读数无误。灰蓝代表 v3.14，青色代表 v3.15。</p>'
    for k,(label,unit,scale) in metrics.items():
        page+=f'<button data-id="{k}">{label}</button>'
    for k,(label,unit,scale) in metrics.items():
        page+=f'<section id="{k}"><table><tr><th>场景</th><th>{label}（{unit}）</th><th>v3.14</th><th>v3.15</th><th>变化</th></tr>'
        limit=max(r[j+k] for r in rows for j in ('old_','new_'))
        for r in rows:
            x,y=r['old_'+k],r['new_'+k]
            pct=-r['saving_pct_'+k]
            page+=f"""<tr><td>{names[r['profile']]}</td><td class="chart"><i style="width:{100*x/limit:.2f}%"></i><i style="width:{100*y/limit:.2f}%"></i></td>
<td>{x/scale:.2f}</td><td>{y/scale:.2f}</td><td class="{'up' if pct>0 else 'down'}">{pct:+.1f}%</td></tr>"""
        page+='</table></section>'
    page+="""
<p>负值表示减少。图像载荷只含编码后的像素数据。客机处理计时从消息 96 校验通过后开始，包含解码、曝光、分类与任务响应。图像往返还包括传输和校验，不含主机编码、后续目标识别与规划。整场实际用时包含程序启动、虚拟机引导、比赛与退出。</p>
<h2>v3.15 各阶段耗时与原始记录</h2><section><table><tr><th>场景</th><th>编码均值 ms</th><th>往返 P95 ms</th><th>仿真秒</th><th>v3.14</th><th>v3.15</th></tr>"""
    for r in rows:
        m=r['profile']
        page+=f"""<tr><td>{names[m]}</td><td>{r['new_encode_ms']:.2f}</td><td>{r['new_p95_ms']:.2f}</td><td>{r['sim_s']}</td>"""
        for v in versions:
            page+='<td>'+' · '.join(f"""<a href="../Unity-{a['stamp']}.txt">{i}</a>""" for i,a in enumerate(groups[v][m],1))+'</td>'
        page+='</tr>'
    page+='''</table></section><p>每次运行分别计算均值和百分位，再对各次结果取中位数。点击轮次查看日志。主机负载和冷启动会影响计时，结果仅适用于本机仿真。</p>
<a href="comparison.csv">查看汇总 CSV</a>
<script>
const buttons=document.querySelectorAll("button[data-id]");
function show(id){for(const b of buttons){document.getElementById(b.dataset.id).hidden=b.dataset.id!==id;b.setAttribute("aria-pressed",b.dataset.id===id)}}
for(const b of buttons)b.onclick=()=>show(b.dataset.id);
show("wall_s");
</script></html>'''
    (dest/'index.html').write_text(page,encoding='utf8')

if __name__=='__main__':
    folders=[Path(x) for x in sys.argv[1:]]
    rows,groups=compare(folders)
    dest=Path('Logs')/('Performance-'+str(time.time_ns()))
    dest.mkdir()
    render(dest,rows,groups)
    print('PERFORMANCE_PASS',dest,rows[0]['runs_per_version']*12)
