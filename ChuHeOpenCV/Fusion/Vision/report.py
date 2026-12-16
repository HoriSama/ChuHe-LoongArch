"""Build a local scorecard from one or more completed Unity benchmark logs."""
from pathlib import Path
import csv,json,os,re,sys,statistics as stats
os.chdir(Path(__file__).resolve().parents[2])
def read(path):
    with open(path,encoding="utf-8-sig",newline="") as f:return list(csv.DictReader(f))
baseline={(int(r['seed']),r['driver']):r for r in read('Logs/final12-paired.csv')}
out=[]
for file in sys.argv[1:]:
    log=Path(file).read_text(encoding="utf-8",errors="replace")
    folder=Path(next(s.split(" / LA464 ",1)[1].strip() for s in log.splitlines() if s.startswith("BENCH C++ OpenCV / LA464 ")))
    audit={int(seed):(int(ok),int(err)) for seed,ok,err in re.findall(r'CV_AUDIT seed=(\d+) matched=(\d+) wrong=(\d+)',log)}
    for r in read(folder/'results.csv'):
        seed=int(r['seed'])
        good,wrong=audit[seed]
        done=r['status']=='done' and r['presses']==r['beacons']
        row=dict(seed=seed,confirmed=good+wrong,wrong=wrong,done=int(done),penalty=sum(int(r[k]) for k in ('T2','T3','T4')))
        for k in ('elapsed_s','explore_s','collect_s','score_s','distance_m'):row[k]=float(r[k]) if r[k] else None
        for name,label in [('C#','cs'),('OpenCV','py')]:
            old=baseline.get((seed,name))
            row[label]=float(old['LA464_elapsed_s']) if old else None
        out.append(row)
    print(folder.name,next(s for s in log.splitlines() if s.startswith("CV_STATS ")))
if not out or len({r["seed"] for r in out})!=len(out):raise ValueError("Supply Unity logs with distinct seeds")
for title,rows in [('paired',[r for r in out if r['cs']]),('other',[r for r in out if not r['cs']]),('all',out)]:
    if not rows:continue
    print(title,len(rows),{k:sum(r[k] for r in rows) for k in ('confirmed','wrong','done','penalty')})
    for k in ('elapsed_s','explore_s','collect_s','score_s','distance_m','cs','py'):
        if all(r[k]!=None for r in rows):
            print(k,round(stats.mean(r[k] for r in rows),3),'max',max((r[k],r["seed"]) for r in rows))
with open('Logs/LoongCV.csv','w',encoding='utf-8-sig',newline='') as f:
    w=csv.DictWriter(f,fieldnames=out[0])
    w.writeheader()
    w.writerows(out)
html="""<!doctype html><html lang=zh-CN><meta charset=utf-8><title>楚河寻宝 · 龙芯视觉验收</title>
<style>
*{box-sizing:border-box}body{max-width:1100px;margin:auto;padding:4vw 3vw;background:#f4f6f8;color:#122d42;font:15px/1.65 "Microsoft YaHei",sans-serif;font-variant-numeric:tabular-nums}
small,h1,p{margin:0 0 12px}small,a{color:#08766b}h1{font-size:29px}button{cursor:pointer;border:1px solid #cbd7dd;border-radius:7px;background:white;padding:8px 14px;color:inherit;margin:3px}button.on{background:#14334d;color:white}#metrics{display:flex;gap:20px;flex-wrap:wrap;margin:22px 0;background:white;padding:16px 25px;border-radius:12px;justify-content:space-between}
b{display:block;font-size:23px}section{overflow:auto}table{background:white;border-collapse:collapse;width:100%;white-space:nowrap}td,th{text-align:right;padding:8px 12px;border-bottom:1px solid #e5ecf0}td:first-child,th:first-child{text-align:left}tr:hover{background:#eef9f7}i{height:12px;display:inline-block}.bars{min-width:200px;text-align:left}.x{background:#148779}.y{background:#4177bb}.z{background:#c7d0d9}em{font-style:normal;margin-right:14px}em i{width:12px;margin-right:6px}footer{color:#4e6575;padding:18px 0;font-size:14px}select{font:inherit;padding:5px;border:1px solid #cbd7dd;border-radius:6px}
</style>
<small>楚河寻宝　 /　 QEMU LA464　 /　 OpenCV 4.13.0</small>
<h1>龙芯 C++ 视觉 · 赛场实测</h1>
<p>按种子对照探索与夺宝用时。所有时间均为仿真秒，罚时已计入计分成绩。</p>
<div id="groups"><button class=on>全部地图</button><button>有历史对照</button><button>新增地图</button>　排序 <select id="sort"><option value=seed>种子编号</option><option value=elapsed_s>全程最慢</option><option value=explore_s>探索最慢</option><option value=collect_s>夺宝最慢</option></select></div>
<div id="metrics"></div>
<p><em><i class=x></i>探索</em><em><i class=y></i>夺宝</em><em><i class=z></i>其余阶段</em></p>
<section><table><thead><tr><th>种子</th><th class=bars>全程分段</th><th>探索</th><th>夺宝</th><th>全程</th><th>计分</th><th>误读 / 确认</th><th>C# 全程</th><th>Python 全程</th></tr></thead><tbody id="grid"></tbody></table></section>
<footer>确认数包含连续多帧对同一信标的重复读取，未统计所有可见但未读出的画面。历史记录来自同种子的旧版 C# 和 Python 视觉，两者也使用 LA464 底盘。横线表示无对照或未完赛。<br><a href="LoongCV.csv">导出数据</a>　<a href="final12-paired.csv">历史对照</a></footer>
<script>
const data=DATASET, max=Math.max(...data.map(r=>r.elapsed_s)), buttons=[...document.querySelectorAll('button')], sortBy=document.querySelector('#sort');
let group=0;
function draw(){
const rows=data.filter(r=>!group||(group===1?!!r.cs:!r.cs)), key=sortBy.value;
rows.sort((a,b)=>key==='seed'?a.seed-b.seed:b[key]-a[key]);
buttons.forEach((b,i)=>b.classList.toggle('on',group===i));
const sum=k=>rows.reduce((s,r)=>s+r[k],0),fmt=x=>x==null?'—':(Math.round(x*100+1e-9)/100).toFixed(2),avg=k=>fmt(sum(k)/rows.length);
document.querySelector('#metrics').innerHTML=rows.length?[
 ['零罚完赛',rows.filter(r=>r.done&&!r.penalty).length+' / '+rows.length],['平均全程',avg('elapsed_s')+' s'],['平均探索',avg('explore_s')+' s'],['平均夺宝',avg('collect_s')+' s'],['误读 / 确认',sum('wrong')+' / '+sum('confirmed')]].map(([n,x])=>'<div>'+n+'<b>'+x+'</b></div>').join(''):'无数据';
const bar=(c,x)=>'<i class="'+c+'" style="width:'+100*x/max+'%"></i>';
document.querySelector('#grid').innerHTML=rows.map(r=>'<tr><td>'+r.seed+'</td><td class=bars>'+bar('x',r.explore_s)+bar('y',r.collect_s)+bar('z',Math.max(0,r.elapsed_s-r.explore_s-r.collect_s))+'</td>'+[fmt(r.explore_s),fmt(r.collect_s),fmt(r.elapsed_s),fmt(r.score_s),r.wrong+' / '+r.confirmed,fmt(r.cs),fmt(r.py)].map(x=>'<td>'+x+'</td>').join('')+'</tr>').join('');
}
buttons.forEach((b,i)=>b.onclick=()=>{group=i;draw()});sortBy.onchange=draw;draw();
</script></html>"""
Path("Logs/LoongCV.html").write_text(html.replace('DATASET',json.dumps(out)),encoding="utf-8")
