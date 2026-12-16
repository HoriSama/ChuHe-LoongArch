"""Build a local catalogue. Replay data is parsed as JSON, never executed here."""
import json, html, sys, webbrowser, base64, subprocess
from pathlib import Path
from collections import Counter
from urllib.parse import quote

root=Path(__file__).resolve().parent
archive=root/"Build/Captures/Replays"
def header(folder):
    raw=(folder/"state.js").read_text(encoding="utf8")
    if not raw.startswith("raceState(") or not raw.endswith(");"):raise ValueError(folder)
    return json.loads(raw[len("raceState("):-2])
def frames(folder,h):
    for i in range(h["chunks"]):
        raw=(folder/f"part{i}.js").read_text(encoding="utf8")
        start=f"raceChunk({i},"
        if not raw.startswith(start) or not raw.endswith(");"):raise ValueError(folder)
        yield from json.loads(raw[len(start):-2])
def summary(folder,verify=False):
    h=header(folder)
    n=steps=reads=wrong=0
    prev=None
    lastTick=0
    visits=[]
    for f in frames(folder,h):
        n+=1
        if verify:
            import cv2,numpy as np
            jpg=base64.b64decode(f["image"],validate=True)
            img=cv2.imdecode(np.frombuffer(jpg,dtype=np.uint8),cv2.IMREAD_COLOR)
            assert img is not None and img.shape[:2]==(h['height'],h['width']),n
            assert len(f['ir'])==len(f['tof'])==8 and len(f['enc'])==4
            assert len(f['observations'])%4==0
            if prev:assert f["t"]>prev["t"] and f["frame"]==prev["frame"]+1
        for q in f["ticks"]:
            if verify:
                assert abs(q['t']-lastTick-.01)<1e-5 and q['t']<=f['t']+.0001,q['seq']
                assert len(q["w"])==4 and all(abs(w["pwm"])<=1000 for w in q["w"])
            lastTick=q["t"]
            steps+=1
        if f['read']>=0:
            reads+=1
            if f["read"] not in h["pads"] or h["pads"].index(f["read"])>=len(f["display"]) or f["digit"]!=f["display"][h["pads"].index(f["read"])]:wrong+=1
        # The previous camera observation is held until the next one arrives.
        if prev and prev["target"]>=0 and visits:
            visits[-1]['actions'][prev["action"]]+=f['t']-prev['t']
            if prev['pressed']<f['pressed']:
                visits[-1]['end']=f['t']
                if 'darkLast' in f:visits[-1]['dark']=f['darkLast']
        if f['target']>=0 and (not prev or f['target']!=prev['target'] or f['pressed']!=prev['pressed']):
            visits.append(dict(node=h["pads"][f["target"]],start=f['t'],actions=Counter()))
        prev=f
    if not prev or n!=h['frames']:raise ValueError("incomplete frames")
    if verify:
        assert h['status']=='done' and prev['phase']==4 and prev['pressed']==len(visits)
        assert abs(lastTick-prev['t'])<.0001 and steps==round(prev["t"]*100)
        assert reads>0 and not wrong and not prev['collision'] and not prev['violation']
        if 'darkTotal' in prev:
            dark=[r['dark'] for r in visits]
            assert sum(dark)+prev['dark']==prev['darkTotal']
            assert sum(max(0,v-1) for v in dark+[prev['dark']])==prev['violation']
            print('DARK_PASS',dark,'total',prev['darkTotal'])
        print('REPLAY_PASS',folder.name,n,'frames',steps,'control steps',reads,'matched',wrong,'wrong',round(prev['t'],2),'s')
        for run in visits:
            print(run['node'],round(run['start'],2),round(run['end'],2),round(run['end']-run['start'],2),{k:round(v,2) for k,v in run['actions'].items()})
    return h,prev,visits
def catalogue():
    archive.mkdir(parents=True,exist_ok=True)
    rows=[]
    for folder in sorted(archive.iterdir(),reverse=True):
        if not folder.is_dir() or not (folder/'state.js').exists():continue
        try:
            h,f,runs=summary(folder)
            labels=dict(live='录制中或中断',exit='中途退出',done='已完赛',stopped='手动停录',limit='容量限制',reset='已重开',fault='故障停车')
            uri=quote(folder.name)+'/index.html'
            size=sum(p.stat().st_size for p in folder.glob('*.js'))/1048576
            completed=[r for r in runs if 'end' in r]
            delay='—'
            if completed:
                r=max(completed,key=lambda a:a['end']-a['start'])
                delay=f"""<a href="{uri}#t={r['start']:.3f}">格 {r['node']} · {r['end']-r['start']:.2f} s</a>"""
            rows.append(f"""<tr><td><a href="{uri}">{html.escape(h['started'])}</a></td><td>{html.escape(str(h.get('mapId') or h['seed']))}</td><td>{html.escape(h['driver'])}</td><td>{labels[h['status']]}</td><td>{f['t']:.2f} s</td><td>{f['pressed']}</td><td>{f.get('darkTotal','—')}</td><td>{delay}</td><td>{h['frames']}</td><td>{size:.1f} MiB</td></tr>""")
        except (OSError,KeyError,IndexError,ValueError) as e:print('Skipped',folder.name,e)
    file=archive/'Replays.html'
    file.write_text("""<!doctype html><html lang=zh-CN><meta charset=utf-8><title>楚河寻宝 · 录像库</title>
<style>body{background:#0a1018;color:#eef5ff;font:15px/1.65 "Segoe UI","Microsoft YaHei",sans-serif;max-width:1300px;margin:5vh auto;padding:24px}p,th{color:#a4bbd0}a{color:#61e5be;text-decoration:none}a:hover{text-decoration:underline}table{border-collapse:collapse;width:100%;background:#121d2a}td,th{text-align:left;padding:14px 10px;border-bottom:1px solid #26364a;white-space:nowrap}tr:hover{background:#203448}div{overflow:auto}</style><h1>楚河寻宝 · 录像库</h1><p>点击开始时间打开整局录像，点击最慢信标从该次激活开始查看。再次运行 OpenReplays.cmd 可更新列表。</p>
<div><table><thead><tr><th>开始时间</th><th>地图</th><th>驾驶器</th><th>状态</th><th>时长</th><th>按下</th><th>累计暗灯</th><th>最慢信标</th><th>画面数</th><th>数据大小</th></tr></thead><tbody>"""+(''.join(rows) or '<tr><td colspan=10>尚无录像。请先启动一次联合仿真单局。</td></tr>')+'</tbody></table></div></html>',encoding='utf8')
    print('CATALOGUE',len(rows),file)
    return file
if __name__=='__main__':
    if 'test' in sys.argv:
        previous=set(archive.glob("*/state.js"))
        subprocess.run([sys.executable,str(root/'launch.py'),'loongcv','audit','seed','155'],check=True)
        fresh=set(archive.glob("*/state.js"))-previous
        if len(fresh)!=1:raise RuntimeError("Expected one new recording. Check capacity and Unity log.")
        folder=fresh.pop().parent
        if header(folder)['seed']!=155:raise ValueError(folder)
        summary(folder,True)
    elif 'check' in sys.argv:
        if len(sys.argv)>2:folder=Path(sys.argv[2])
        else:folder=next(p for p in sorted(archive.glob('*/state.js'),reverse=True) if header(p.parent)['status']=='done').parent
        summary(folder,True)
    file=catalogue()
    if len(sys.argv)==1:webbrowser.open(file.as_uri())
