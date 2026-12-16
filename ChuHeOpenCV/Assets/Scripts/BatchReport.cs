using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ChuHe
{
    internal static class BatchReport
    {
        public static void Write(BatchTest batch){
            var s=batch.stats;
            string prefix=batch.config.field.kingA?"A":"";
            var b=new StringBuilder(@"<!doctype html><html lang='zh'><meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1'><title>楚河寻宝 · 批测报告</title>
<style>
*{box-sizing:border-box}body{background:#0b1420;color:#eef6ff;font:15px/1.55 'Microsoft YaHei UI',sans-serif;margin:auto;max-width:1120px;padding:28px}
h1{font-size:29px;margin:6px 0}h2{font-size:18px;margin:0 0 12px}header,.controls{display:flex;align-items:center;flex-wrap:wrap;gap:12px;justify-content:space-between}
p,small,th{color:#a1b9cc}a,.good{color:#55e6c3}.bad{color:#ffba76}
section,article{padding:20px;background:#142436;border-radius:12px;margin:14px 0}
.stats{display:grid;gap:10px;grid-template-columns:repeat(auto-fit,minmax(140px,1fr))}
article{margin:0}strong{display:block;font-size:25px;margin-top:4px;font-variant-numeric:tabular-nums}
.plot{overflow:auto}.bins{display:flex;align-items:end;height:240px;gap:10px;min-width:540px;border-bottom:1px solid #4a6176}
.bin{text-align:center;flex:1}.bar{background:#4ad6b6;border-radius:5px 5px 0 0;margin:5px auto 0;max-width:140px}
.bin:hover .bar{background:#ffbc76}.ticks{display:flex;min-width:540px;gap:10px}.ticks span{flex:1;text-align:center;font-size:13px;padding:8px 0;color:#bbcede}
table{border-collapse:collapse;width:100%;white-space:nowrap}td,th{text-align:right;padding:10px;border-bottom:1px solid #273d51;font-variant-numeric:tabular-nums}
th{position:sticky;top:0;background:#15263a}td:first-child,th:first-child{text-align:left}select{background:#21364a;color:white;padding:8px;border:0;border-radius:4px}
@media print{body,section,article,th{background:white;color:#132134}.bar{print-color-adjust:exact}}
</style><header><h1>楚河寻宝 · 批测报告</h1><a href='results.csv'>逐局 CSV</a></header>");
            string F(double n)=>s.count==0?"—":n.ToString("F2",CultureInfo.InvariantCulture)+" s";
            void Card(string key,string value)=>b.Append("<article><small>"+key+"</small><strong>"+value+"</strong></article>");
            b.Append($"<p>{batch.driver}　{batch.status}　结算 {batch.rows.Count} / {batch.planned} 局　起始编号 {prefix}{batch.first}　上限 {batch.timeout} s　{batch.config.width} × {batch.config.HeightPx} · {batch.config.fps} fps　实际耗时 {batch.elapsed:F1} s</p><div class='stats'>");
            Card("完赛率",batch.rows.Count==0?"—":(100.0*s.count/batch.rows.Count).ToString("F1")+"%");
            Card("平均总分",F(s.mean));Card("中位数",F(s.median));Card("P90",F(s.p90));Card("最佳",F(s.best));Card("超时", (batch.rows.Count-s.count)+" 局");
            if(!batch.python)b.Append($"</div><p><a style='color:#56e8c3' href='localization.csv'>定位误差 CSV</a>　打滑 {batch.config.slip:P0}　陀螺偏置 {batch.config.gyroDrift:F1} °/s　噪声 {batch.config.noise:F3}　含全程及寻宝、夺宝段对照</p>");
            else b.Append("</div>");
            b.Append("<section><h2>完赛成绩分布 · 秒，越低越好</h2>");
            if(s.count==0)b.Append("<p>暂无完赛记录</p>");
            else{
                b.Append("<div class='plot'><div class='bins'>");
                foreach(int v in s.bins)b.Append($"<div class='bin'>{v}<div class='bar' style='height:{(v==0?0:Math.Max(1,v*196/s.bins.Max()))}px'></div></div>");
                b.Append("</div><div class='ticks'>");
                for(int i=0;i<s.bins.Length;i++)b.Append($"<span>{s.low+i*s.step} – {s.low+(i+1)*s.step}</span>");
                b.Append("</div></div>");
            }
            b.Append($"<p>总分 = T1 + T2 + T3 + T4。每组含下界、不含上界，柱高表示局数。{s.count} 局完赛，其中 {s.penalized} 局有罚时。超时只计入完赛率，中断时未结算的局不参与统计。</p></section>");
            b.Append(@"<section><div class='controls'><h2>逐局明细</h2><select id='filter' aria-label='筛选'><option>全部</option><option>超时</option><option>完赛有罚时</option></select></div>
<div style='overflow:auto;max-height:570px'><table><thead><tr><th>种子</th><th>棋子 / 信标</th><th>状态</th><th>阶段</th><th>压灯</th><th>逐次灭灯前暗灯</th><th>当前暗灯</th><th>累计暗灯</th><th>T1</th><th>T2</th><th>T3</th><th>T4</th><th>总分 s</th><th>探索 s</th><th>夺宝 s</th><th>全程 s</th><th>里程 m</th></tr></thead><tbody>");
            foreach(var r in batch.rows.OrderBy(x=>x.seed)){
                int flag=!r.done?1:r.t2+r.t3+r.t4>0?2:0;
                b.Append($"<tr data-flag='{flag}'><td>{prefix}{r.seed}</td><td>{r.pieces} / {r.pads}</td><td class='{(flag==0?"good":"bad")}'>{(r.done?"完赛":"超时")}</td><td>{Trial.Stages[(int)r.stage]}</td><td>{r.presses}</td><td>{r.darkBefore}</td><td>{r.darkPending}</td><td>{r.darkTotal}</td><td>{r.t1:F2}</td><td>{r.t2}</td><td>{r.t3}</td><td>{r.t4}</td><td>{(r.done?r.score.ToString("F2"):"—")}</td><td>{r.explore:F2}</td><td>{r.collect:F2}</td><td>{r.time:F2}</td><td>{r.metres:F2}</td></tr>");
            }
            b.Append(@"</tbody></table></div></section><script>document.getElementById('filter').onchange=function(){for(let r of document.querySelectorAll('tbody tr'))r.hidden=this.selectedIndex>0&&+r.dataset.flag!==this.selectedIndex}</script></html>");
            File.WriteAllText(Path.Combine(batch.folder,"report.html"),b.ToString(),new UTF8Encoding(false));
        }
    }
}
