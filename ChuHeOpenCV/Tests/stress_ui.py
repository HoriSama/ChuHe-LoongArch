"""Desktop console for paired stress runs. No external UI dependencies."""
import datetime
import json
import os
import random
import subprocess
import sys
import time
import tkinter as tk
from tkinter import ttk, messagebox
from stress import ROOT, MONO, sample

BASE = ROOT/'Logs/Stress316'
VERSION = (ROOT.parent/'VERSION').read_text().strip()
FONT = 'Microsoft YaHei UI'
DARK, BLUE, TEAL = '#142d40', '#22557b', '#007967'


def load(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def plan(series, mode, seed, quick, board):
    def maps(count):
        n = int(count)
        if not 1 <= n <= 10000:
            raise ValueError
        ids = sample(seed,n)
        if series == 0:
            return ids
        return ids[:n] if series == 1 else ids[n:]
    return dict(version=VERSION,seed=seed,geometry=[] if mode==1 else maps(quick),
                board=[] if mode==0 else maps(board))


class Panel(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title('楚河寻宝   /   压力测试中心   '+VERSION)
        # Keep the controls visible on laptops with high display scaling.
        self.tk.call('tk','scaling',min(float(self.tk.call('tk','scaling')),1.4))
        self.geometry('1050x'+str(min(730,max(660,self.winfo_screenheight()-95))))
        self.minsize(920,660)
        self.configure(bg='#edf3f7')
        self.option_add('*Font', (FONT,10))
        style = ttk.Style()
        style.theme_use('clam')
        style.configure('.',font=(FONT,10))
        style.configure('Treeview',rowheight=27,background='white')
        style.configure('TButton',padding=(8,5))
        style.configure('Go.TButton',background=TEAL,foreground='white')
        style.map('Go.TButton',background=[('active','#006254'),('disabled','#9facba')])
        style.configure('TProgressbar',background='#19b89e',troughcolor='#d8e5eb')
        self.proc = self.out = None
        self.protocol('WM_DELETE_WINDOW',self.close_panel)
        header = tk.Frame(self,bg=DARK)
        header.pack(fill='x')
        tk.Label(header,text='楚河寻宝   /   压力测试中心',font=(FONT,16,'bold'),bg=DARK,fg='white').pack(side='left',padx=22,pady=12)
        tk.Label(header,text=VERSION+'    •    Unity   ×   LA464',bg=DARK,fg='#8ce6d9').pack(side='right',padx=24)
        tabs=ttk.Notebook(self)
        tabs.pack(fill='both',expand=True,padx=14,pady=12)
        main=tk.Frame(tabs,bg='white')
        hist=tk.Frame(tabs,bg='white')
        tabs.add(main,text='    运行监测    ')
        tabs.add(hist,text='    历史与复测    ')
        self.tabs=tabs
        left=tk.Frame(main,bg='white',padx=18,pady=12)
        left.pack(side='left',fill='y')
        self.fields=[]
        def label(text,size=10,color=DARK):
            w=tk.Label(left,text=text,bg='white',fg=color,anchor='w',font=(FONT,size,'bold'))
            w.pack(fill='x',pady=4)
            return w
        def field(name,values=None,default=''):
            row=tk.Frame(left,bg='white')
            row.pack(fill='x',pady=4)
            tk.Label(row,text=name,bg='white',fg=DARK,width=10,anchor='w').pack(side='left')
            if values:
                box=ttk.Combobox(row,values=values,state='readonly',width=20)
                box.current(0)
            else:
                box=ttk.Entry(row,width=22)
                box.insert(0,default)
            box.pack(side='right',expand=True,fill='x')
            self.fields.append(box)
            return box
        label('测试方案',13)
        self.family=field('地图系列',['混合配对','普通地图','A 系列'])
        self.mode=field('测试模式',['几何快测','龙芯联仿','快测 + 联仿'])
        if not (MONO/'bin/mono.exe').exists():
            self.mode.current(1)
        self.quick=field('快测 / 每类',default='100')
        self.board=field('联仿 / 每类',default='1')
        self.seed=field('随机种子')
        self.note=label('',9,BLUE)
        self.note.configure(wraplength=320,justify='left')
        self.mode.bind('<<ComboboxSelected>>',self.form)
        self.form()
        row=tk.Frame(left,bg='white')
        row.pack(fill='x',pady=8)
        def button(text,cmd,go=False):
            b=ttk.Button(row,text=text,command=cmd,style='Go.TButton' if go else 'TButton',width=8)
            b.pack(side='left',fill='x',expand=True,padx=2)
            return b
        self.go=button('开始测试',self.start,True)
        self.hold=button('暂停',self.pause)
        self.stop=button('停止',self.cancel)
        self.progress=ttk.Progressbar(left,length=305)
        self.progress.pack(fill='x',pady=8)
        self.status=label('就绪  ·  等待开始',12,TEAL)
        self.count=label('完成 0    失败 0    通过率 —')
        self.elapsed=label('本阶段预计剩余 —',10,BLUE)
        self.detail=label('暂停或停止将在当前地图结束后生效。',9,BLUE)
        self.detail.configure(wraplength=320,justify='left')
        row=tk.Frame(left,bg='white')
        row.pack(fill='x',pady=6)
        self.result=button('本次报告',lambda:self.open_file(self.out/'index.html'))
        button('记录目录',lambda:self.open_file(self.out or BASE))
        self.result.configure(state='disabled')
        self.hold.configure(state='disabled')
        self.stop.configure(state='disabled')
        self.caption=tk.Label(main,text='赛场预览    ·    等待地图',bg=DARK,fg='white',anchor='w',padx=16,pady=10)
        self.caption.pack(fill='x')
        self.canvas=tk.Canvas(main,bg=DARK,highlightthickness=0)
        self.canvas.pack(fill='both',expand=True)
        self.canvas.bind('<Configure>',lambda e:self.paint(self.frame))
        self.frame=None
        self.last=''
        self.path=[]
        bar=tk.Frame(hist,bg='white')
        bar.pack(fill='x',pady=10)
        for text,cmd in [('刷新',self.history),('打开报告',self.view),('查看失败现场',self.failure),
                         ('重跑清单',lambda:self.rerun(False)),('只测失败',lambda:self.rerun(True))]:
            ttk.Button(bar,text=text,command=cmd).pack(side='left',padx=4)
        self.compare=tk.Label(hist,text='按 Ctrl 选两条记录可对比通过率',bg='white',fg=BLUE)
        self.compare.pack(side='bottom',pady=10)
        self.table=ttk.Treeview(hist,show='headings',columns=list('abcdefg'))
        for k,title,w in zip('abcdefg',['时间','版本','种子','快测 / 联仿计划','已记录','失败','状态'],[145,90,110,120,85,75,100]):
            self.table.heading(k,text=title)
            self.table.column(k,width=w,anchor='center')
        scroll=ttk.Scrollbar(hist,command=self.table.yview)
        self.table.configure(yscrollcommand=scroll.set)
        scroll.pack(side='right',fill='y')
        self.table.pack(fill='both',expand=True)
        self.table.bind('<Double-1>',lambda e:self.view())
        self.table.bind('<<TreeviewSelect>>',self.compare_rows)
        tabs.bind('<<NotebookTabChanged>>',lambda e:self.history() if tabs.index('current') else None)
        BASE.mkdir(parents=True,exist_ok=True)

    def form(self,*_):
        m=self.mode.current()
        self.quick.configure(state='disabled' if m==1 else 'normal')
        self.board.configure(state='disabled' if m==0 else 'normal')
        self.note.configure(text='种子留空自动随机。混合模式总数翻倍。\n'+
            ('快测使用理想位姿，预览抽样显示。' if m==0 else '联仿逐图启动 QEMU，请先退出比赛。'))

    def start(self):
        try:
            seed=int(self.seed.get().strip() or random.getrandbits(32))
            p=plan(self.family.current(),self.mode.current(),seed,self.quick.get(),self.board.get())
        except ValueError:
            return messagebox.showwarning('检查参数','每类场数须为 1 到 10000 的整数，种子须为整数或留空。')
        self.begin(p)

    def begin(self,p):
        if self.proc:
            return messagebox.showinfo('运行中','请等待当前任务结束。')
        if p['board'] and len(p['board'])>50 and not messagebox.askyesno('长时间联仿',
                f'将逐图启动龙芯虚拟机，共 {len(p["board"])} 场。继续吗？'):
            return
        if p['geometry'] and not (MONO/'bin/mono.exe').is_file():
            return messagebox.showerror('缺少 Mono','请改用龙芯联仿，或按安装说明设置 CHUHE_MONO。')
        self.out=BASE/str(time.time_ns())
        self.out.mkdir()
        p['version']=VERSION
        (self.out/'manifest.json').write_text(json.dumps(p))
        with (self.out/'worker.log').open('wb') as log:
            self.proc=subprocess.Popen([str(ROOT_PY),'-B','-u','-X','utf8','Tests/stress_worker.py',str(self.out)],
                cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
        self.tabs.select(0)
        self.plan=p
        self.total=len(p['geometry'])+len(p['board'])
        self.progress.configure(maximum=self.total,value=0)
        self.stage=''
        self.count.configure(text=f'0 / {self.total}    等待测试')
        self.elapsed.configure(text='阶段剩余约 —')
        self.frame=None
        self.last=''
        self.paint(None)
        self.caption.configure(text='正在准备测试')
        self.status.configure(text='启动中')
        self.result.configure(state='disabled')
        for b in self.fields+[self.go]:b.configure(state='disabled')
        for b in [self.hold,self.stop]:b.configure(state='normal')
        self.hold.configure(text='暂停')
        self.after(200,self.poll)

    def pause(self):
        f=self.out/'control.pause'
        if f.exists():
            f.unlink()  # Only this run's pause flag.
            self.hold.configure(text='暂停')
        else:
            f.touch()
            self.hold.configure(text='继续')

    def cancel(self):
        (self.out/'control.stop').touch()
        self.hold.configure(state='disabled')
        self.stop.configure(state='disabled')

    def close_panel(self):
        if self.proc:
            if messagebox.askyesno('停止测试','当前地图跑完后停止并保存报告？请等待停止后再关闭面板。'):
                self.cancel()
            return
        self.destroy()

    def poll(self):
        ended=self.proc.poll() is not None
        out=self.out
        try:
            state,x,n,bad=load(out/'progress.json')
            if state!=self.stage:
                self.stage=state
                self.since=time.monotonic()
                self.base=n
            if state=='geometry':
                for f in out.glob('part*/geometry.csv'):
                    lines=f.read_bytes().split(b'\n')[1:-1]
                    n+=len(lines)
                    bad+=sum(b',done,' not in line for line in lines)
            target=len(self.plan['geometry']) if state=='geometry' else self.total
            secs=(time.monotonic()-self.since)*(target-n)/max(1,n-self.base)
            eta=f'{int(secs)//60} 分 {int(secs)%60} 秒' if n>self.base else '估算中'
            title=dict(geometry='几何快测',board='龙芯联仿',done='全部通过',review='请查看报告',stopped='已停止')[state]
            if not ended:
                if (out/'control.stop').exists():title='等待本图结束后停止'
                elif (out/'control.pause').exists():title='暂停中 · 当前地图跑完后等待'
            self.status.configure(text=title)
            self.progress.configure(value=n)
            rate=f'{100*(n-bad)/n:.1f}%' if n else '—'
            self.count.configure(text=f'{n} / {self.total}    失败 {bad}    通过率 {rate}')
            self.elapsed.configure(text='种子 '+str(self.plan['seed']) if ended else '阶段剩余约 '+eta)
            self.detail.configure(text='当前地图 '+x+'  ·  暂停和停止在本图结束后生效' if x else '种子 '+str(self.plan['seed'])+'   ·   '+title)
            if (out/'index.html').exists():self.result.configure(state='normal')
            parts=(out/'live.txt').read_text(encoding='utf8').split('|')
            if len(parts)==8 and (not x or x==parts[0]):
                self.paint(parts)
            elif x:
                self.caption.configure(text='正在启动地图 '+x)
                self.frame=None
                self.paint(None)
        except (OSError,ValueError,IndexError,TypeError):
            pass
        if not ended:
            self.after(220,self.poll)
            return
        self.proc=None
        self.hold.configure(text='暂停')
        for b in self.fields+[self.go]:
            b.configure(state='readonly' if isinstance(b,ttk.Combobox) else 'normal')
        self.form()
        for b in [self.hold,self.stop]:b.configure(state='disabled')
        if self.stage not in ('done','review','stopped'):
            self.status.configure(text='启动或运行失败')
            self.detail.configure(text='打开记录目录，查看 worker.log')
        self.history()

    def paint(self,parts):
        c=self.canvas
        c.delete('all')
        w,h=c.winfo_width(),c.winfo_height()
        s=min(w/3.2,h/3.15)
        def xy(x,z):return w/2+float(x)*s,h/2-float(z)*s
        c.create_rectangle(*xy(-1.14,1.265),*xy(1.14,-1.265),outline='#6c91a5',width=2,fill='#1c3b50')
        for i in range(90):
            a,b=xy((i%9-4)*.25,(i//9-4.5)*.25)
            c.create_oval(a-2,b-2,a+2,b+2,fill='#7393a5',outline='')
        if not parts:
            c.create_text(w/2,h/2,text='等待赛场数据',fill='white',font=(FONT,15))
            return
        key,sec,phase,k,car,stones,discs,action=parts
        if key!=self.last:
            self.last=key
            self.path=[]
        self.frame=parts
        self.caption.configure(text=f'地图 {key}    {sec} s    灭灯 {k}/6    {action}')
        def circle(point,color,text):
            a,b=xy(*point)
            r=.095*s
            c.create_oval(a-r,b-r,a+r,b+r,fill=color,outline='')
            if text:c.create_text(a,b,text=text,fill='white',font=(FONT,10,'bold'))
        for i,p in enumerate(stones.split()):
            circle(p.split(','),'#c5d8de' if i else '#091015','' if i else '将')
        for p in discs.split():
            a,b,j=p.split(',')
            circle((a,b),'#b34b55',j)
        if not self.path or self.path[-1]!=car:self.path.append(car)
        if len(self.path)>1:
            c.create_line(*[xy(*p.split(',')) for p in self.path],fill='#65ddd0',width=2)
        a,b=xy(*car.split(','))
        c.create_rectangle(a-.084*s,b-.099*s,a+.084*s,b+.099*s,fill='#ffb54c',outline='white')
        c.create_text(w/2,h-18,text='橙色为车身   ·   青色为采样轨迹   ·   红色为信标编号',fill='#bee2e7')

    def history(self):
        self.table.delete(*self.table.get_children())
        for f in sorted(BASE.glob('*/manifest.json'),key=lambda x:x.stat().st_mtime,reverse=True):
            d=f.parent
            try:
                p=load(f)
                summary=load(d/'summary.json') if (d/'summary.json').exists() else {}
                n=sum(g['finished'] for g in summary.get('groups',{}).values())
                state='已完成' if summary.get('complete') else '未完成'
                if summary.get('inject'):state='留档自测'
                if self.proc and d==self.out:state='运行中'
                if not summary:
                    n=sum(max(0,len(q.read_bytes().splitlines())-1) for q in d.glob('part*/geometry.csv'))
                stamp=datetime.datetime.fromtimestamp(f.stat().st_mtime).strftime('%m-%d %H:%M:%S')
                self.table.insert('', 'end', iid=d.name,values=(stamp,p.get('version','未标记'),p['seed'],
                    str(len(p['geometry']))+' / '+str(len(p['board'])),n,len(summary['failures']) if summary else '—',state))
            except (OSError,ValueError,KeyError):continue

    def compare_rows(self,*_):
        selected=self.table.selection()
        text='按 Ctrl 选两条已完成记录，对比通过率'
        if len(selected)==2:
            values=[self.table.item(k,'values') for k in selected]
            if all(v[6]=='已完成' and int(v[4]) for v in values):
                text='     对比     '.join(f'{v[1]}   {v[0]}   {100*(1-int(v[5])/int(v[4])):.2f}%' for v in values)
                text+='    请核对种子与计划'
        self.compare.configure(text=text)

    def selected(self):
        keys=self.table.selection()
        if len(keys)==1:return BASE/keys[0]
        messagebox.showinfo('历史记录','请先选择一条记录。')

    def open_file(self,f):
        if f.exists():os.startfile(f)
        else:messagebox.showinfo('尚无报告','本轮尚未生成报告。可以重跑原清单。')

    def view(self):
        d=self.selected()
        if d:self.open_file(d/'index.html')

    def failure(self):
        d=self.selected()
        if not d:return
        rows=load(d/'summary.json')['failures'] if (d/'summary.json').exists() else []
        if not rows:return messagebox.showinfo('失败现场','当前没有已归档的失败图。')
        win=tk.Toplevel(self)
        win.title('双击查看失败现场')
        box=tk.Listbox(win,width=48,height=15)
        box.pack()
        for r in rows:box.insert('end',r['map']+'   '+r['layer']+'   '+r['status'])
        box.bind('<Double-1>',lambda e:self.open_file(d/rows[box.nearest(e.y)].get('view','index.html')))

    def rerun(self,failed):
        d=self.selected()
        if not d:return
        p=load(d/'manifest.json')
        if failed:
            rows=load(d/'summary.json')['failures'] if (d/'summary.json').exists() else []
            if not rows:return messagebox.showinfo('复测','没有已归档的失败图。')
            for layer in ('geometry','board'):
                p[layer]=[r['map'] for r in rows if r['layer']==layer]
        self.begin(p)


ROOT_PY=sys.executable.replace('pythonw.exe','python.exe')
if __name__=='__main__':
    Panel().mainloop()
