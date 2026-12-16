using System;
using System.Linq;
using static System.Math;

namespace ChuHe
{
    public abstract partial class Panel
    {
        const int ink=0x1b2c3d,coral=0xff8569;
        void BatchNumber(BatchTest b,int id,int y,string name,ref int value,int delta,int min,int max){
            Text(name,50,y,16,white,true);
            bool editing=b.field==id;
            if(Button("−",155,y-18,39,36,false,21)&&!b.running){b.field=0;value=Max(min,value-delta);}
            Rect(200,y-18,109,36,editing?mint:bar);
            Rect(202,y-16,105,32,bg);
            Text(editing?b.input+"|":value.ToString(),254,y,16,editing?mint:white,true,true);
            if(!b.running&&click&&mx>=200&&mx<=309&&Abs(my-y)<18){b.field=id;b.input="";}
            if(Button("+",315,y-18,39,36,false,20)&&!b.running){b.field=0;value=Min(max,value+delta);}
        }
        void BatchControls(BatchTest b){
            var c=d.t.cfg;var f=c.field;
            Rect(30,89,346,785,card);
            Text("测试设置",50,119,20,white,true);
            Text(b.running?"本批参数已锁定":"点击数字可键入",231,119,14,dim);
            Rect(49,146,307,1,line);
            Text("驾驶算法",50,173,15,dim);
            if(Button(b.useBoard&&d.t.visionLink!=null?"5    龙芯 CV":"5    C# 视觉",50,194,147,43,!b.python)&&!b.running)b.python=false;
            if(Button("6    OpenCV",207,194,147,43,b.python)&&!b.running)b.python=true;
            BatchNumber(b,1,276,"测试局数",ref b.total,10,1,10000);
            int i=0;
            foreach(int n in new[]{10,30,100,500}){
                if(Button(n.ToString()+" 局",50+78*i++,308,70,32,b.total==n,14)&&!b.running){b.total=n;b.field=0;}
            }
            BatchNumber(b,2,382,d.t.cfg.field.kingA?"起始编号 A":"起始编号",ref b.seed,1,0,999999999);
            BatchNumber(b,3,437,"时限 / 秒",ref b.limit,30,1,3600);
            Text("相机  "+c.fps+" fps",50,484,15,dim);
            if(b.bindBoard!=null&&Button(b.useBoard?"龙芯闭环  单路":"快速仿真  本机",188,465,166,35,b.useBoard,14)&&!b.running)
                b.useBoard=!b.useBoard;
            if(Button("快速  "+Min(320,c.width)+" px",50,511,147,39,b.fast,15)&&!b.running)b.fast=true;
            if(Button("原图  "+c.width+" px",207,511,147,39,!b.fast,15)&&!b.running)b.fast=false;
            Text(b.fast?"低分辨率可能影响读数，建议用原图复测":"使用当前车载图像分辨率与传感器设置",50,575,14,dim);
            Rect(49,603,307,1,line);
            Text("随机场地",50,633,17,white,true);
            if(Button("场地设置   F3",222,615,132,36,false,14))d.Key("F3");
            string pieces=f.randomPieces?f.minPieces+"–"+f.maxPieces:f.pieces.ToString();
            string pads=f.randomBeacons?f.minBeacons+"–"+f.maxBeacons:f.beacons.ToString();
            Text("棋子  "+pieces+"      信标  "+pads,50,676,16,dim);
            string lamps=f.activationCount==0?"原规则":(f.lightAtStart?"开局亮":"遍历后亮")+"  "+f.activationCount+" 次";
            Text("灯序  "+lamps,50,709,16,dim);
            string prefix=d.t.cfg.field.kingA?"A":"";
            Text("地图  "+prefix+b.seed+"  –  "+prefix+(b.seed+b.total-1),50,742,15,mint);
            if(b.running){
                if(Button("停止并保存    Space",50,774,304,54,false,18))b.Stop();
            }else if(Button("开始批测    × "+b.total,50,774,304,54,true,19))b.Start(d.sess);
            Text(b.running?"只保留已经结算的场次":"点明细中的种子可填入单局复测",202,852,14,dim,false,true);
        }
        void BatchCard(int index,string label,string value,int color){
            int x=394+206*index;
            Rect(x,89,192,98,card);
            Text(label,x+16,114,15,dim);
            Text(value,x+16,153,25,color,true);
        }
        void Distribution(BatchTest b){
            var s=b.stats;int count=b.rows.Count,miss=count-s.count;
            string Seconds(double n)=>s.count==0?"—":n.ToString("F2")+" s";
            BatchCard(0,"完赛率",count==0?"—":(100.0*s.count/count).ToString("F1")+"%",mint);
            BatchCard(1,"平均总分",Seconds(s.mean),white);
            BatchCard(2,"中位数",Seconds(s.median),white);
            BatchCard(3,"P90",Seconds(s.p90),amber);
            BatchCard(4,"最佳成绩",Seconds(s.best),mint);
            Rect(394,202,1016,328,card);
            Text("成绩分布",414,232,20,white,true);
            Text("裁判总分 / 秒    越低越好",533,234,15,dim);
            Text("完赛  "+s.count+"     其中有罚时  "+s.penalized,912,233,16,mint);
            Text("超时  "+miss,1261,233,16,miss>0?coral:dim,true);
            const int x0=465,x1=1382,y0=285,y1=452;
            int top=s.count==0?4:Max(4,(s.bins.Max()+3)/4*4);
            for(int j=0;j<=4;j++){
                double y=y1-(y1-y0)*j*.25;
                Rect(x0,y,x1-x0,1,line);Text((top*j/4).ToString(),438,y,14,dim,false,true);
            }
            Text("局",438,262,13,dim,false,true);
            if(s.count==0){
                Text(count>0?"暂无完赛成绩，查看下方超时记录":b.running?"正在运行，首局结算后显示分布":"选择左侧算法和局数，开始后将实时绘图",900,366,18,dim,true,true);
                Text("超时局单独统计，不计入成绩分布。",416,505,14,dim);
                return;
            }
            double w=(x1-x0)/(double)s.bins.Length;
            int hover=-1;
            for(int i=0;i<s.bins.Length;i++){
                double x=x0+(i+.5)*w,h=(double)s.bins[i]*(y1-y0)/top,bw=Min(120,w*.74);
                bool over=Abs(mx-x)<w/2&&my>=y0-18&&my<=y1+32;
                if(over){hover=i;if(click&&s.bins[i]>0){b.selected=b.selected==i?-1:i;b.metric=b.page=0;}}
                bool highlight=i==b.selected||over;
                if(h>0){
                    Rect(x-bw/2,y1-h,bw,h,highlight?amber:b.selected<0?0x2cb799:0x265b60);
                    Rect(x-bw/2,y1-h,bw,Min(h,3),highlight?0xffdbab:mint);
                    Text(s.bins[i].ToString(),x,y1-h-13,15,white,true,true);
                }
                string label=(s.low+s.step*i)+"–"+(s.low+s.step*(i+1));
                Text(label,x,473,label.Length>8?11:13,highlight?amber:dim,false,true);
            }
            int pick=hover>=0?hover:b.selected;
            string note=pick>=0?"["+ (s.low+s.step*pick)+", "+(s.low+s.step*(pick+1))+") 秒      "+s.bins[pick]+" 局      占完赛 "+(100.0*s.bins[pick]/s.count).ToString("F1")+"%":
                "每组 "+s.step+" 秒，含下界、不含上界。点击柱形筛选下方明细。";
            Text(note,416,505,14,pick>=0?amber:dim);
            Text("T1 + T2 + T3 + T4",1213,505,14,dim);
        }
        void BatchRows(BatchTest b){
            Rect(394,545,1016,329,card);
            Text("逐局明细",414,575,19,white,true);
            string[] modes={"全部","超时","有罚时","最慢优先"};
            for(int j=0;j<modes.Length;j++)
                if(Button(modes[j],540+j*93,559,86,32,b.selected<0&&b.metric==j,14)){
                    b.selected=-1;b.metric=j;b.page=0;
                }
            var list=b.rows.AsEnumerable();
            if(b.selected>=0)list=list.Where(r=>r.done&&b.stats.Bin(r.score)==b.selected);
            if(b.metric==1)list=list.Where(r=>!r.done);
            if(b.metric==2)list=list.Where(r=>r.done&&r.t2+r.t3+r.t4>0);
            if(b.metric==3)list=list.Where(r=>r.done).OrderByDescending(r=>r.score);
            else list=list.Reverse();
            var items=list.ToList();
            const int size=6;
            int pages=Max(1,(items.Count+size-1)/size);
            if(Button("上一页",1139,559,74,32,false,14))b.page--;
            if(Button("下一页",1317,559,74,32,false,14))b.page++;
            b.page=Max(0,Min(b.page,pages-1));
            Text((b.page+1)+" / "+pages,1264,575,14,white,false,true);
            Text("共 "+items.Count+" 局",997,575,14,dim);
            Rect(409,602,986,34,ink);
            string[] names={b.running?"种子":"种子 · 复测","棋子 / 信标","阶段","压灯/暗灯","T1 / s","罚时 / s","总分 / s","全程 / s","里程 / m"};
            int[] columns={469,593,694,778,878,987,1094,1202,1328};
            for(int i=0;i<names.Length;i++)Text(names[i],columns[i],619,14,dim,false,true);
            int y=656;
            foreach(var r in items.Skip(b.page*size).Take(size)){
                bool overSeed=!b.running&&Abs(mx-columns[0])<53&&Abs(my-y)<17;
                if(overSeed){
                    Rect(columns[0]-50,y-14,100,28,bar);
                    if(click){b.field=0;b.total=1;b.seed=r.seed;}
                }
                Text((b.config!=null&&b.config.field.kingA?"A":"")+r.seed,columns[0],y,14,overSeed?mint:blue,true,true);
                Text(r.pieces+" / "+r.pads,columns[1],y,15,white,false,true);
                Text(r.done?"完成":Trial.Stages[(int)r.stage]+"超时",columns[2],y,14,r.done?mint:coral,false,true);
                Text(r.presses+" / "+r.darkTotal,columns[3],y,15,white,false,true);
                Text(r.t1.ToString("F2"),columns[4],y,15,white,false,true);
                int penalty=r.t2+r.t3+r.t4;
                Text(r.done?"+"+penalty:"—",columns[5],y,15,penalty>0?amber:dim,false,true);
                Text(r.done?r.score.ToString("F2"):"—",columns[6],y,16,r.done?mint:dim,true,true);
                Text(r.time.ToString("F2"),columns[7],y,15,white,false,true);
                Text(r.metres.ToString("F2"),columns[8],y,15,white,false,true);
                Rect(413,y+18,975,1,bar);
                y+=36;
            }
            if(items.Count==0)Text(b.rows.Count==0?"等待测试结果":"当前筛选条件下没有记录",904,748,17,dim,false,true);
        }
        void DrawBatch(){
            BatchTest b=d.batch;
            Text("算法批测",30,40,27,white,true);
            Text(b.config==null?b.status:b.driver+"   "+b.status,177,41,16,b.error==""?mint:coral,true);
            int total=b.planned>0?b.planned:b.total;
            Text(b.rows.Count+" / "+total+" 局",400,29,16,white,true);
            double duration=b.elapsed;
            if(b.error!=""){
                string message=b.error.Replace('\n',' ').Replace('\r',' ');
                Text(message.Length>39?message.Substring(0,39)+"…":message,535,29,14,coral,true);
            }else{
                Text("用时 "+Time(duration),550,29,15,dim);
                if(b.running&&b.rows.Count>0)
                    Text("预计剩余 "+Time(duration*(total-b.rows.Count)/b.rows.Count),700,29,15,dim);
                if(b.config!=null)Text(b.config.width+" px",919,29,15,blue);
            }
            Rect(400,54,584,6,bar);
            if(b.progress>0)Rect(400,54,584*Min(1,b.progress/total),6,mint);
            if(!b.running&&b.folder!=""&&System.IO.File.Exists(System.IO.Path.Combine(b.folder,"report.html"))){
                if(Button("打开报告",1011,22,116,42,false,15))b.Open(true);
            }
            if(b.folder!=""&&Button("结果目录",1137,22,116,42,false,15))b.Open(false);
            if(Button(b.running?"停止   F4":"返回   F4",1264,22,146,42,false,16))d.Key("F4");
            BatchControls(b);
            Distribution(b);
            BatchRows(b);
        }
    }
}
