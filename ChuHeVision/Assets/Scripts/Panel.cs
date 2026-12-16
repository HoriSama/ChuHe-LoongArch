using System;
using static System.Math;
namespace ChuHe
{
    public class Display
    {
        public Session sess;
        public Optics optics=new Optics();
        public Trial t=>sess.sim;
        public World world;
        public int view,threshold=135,side;
        public bool settings,fieldPage,focus,snap,refresh=true;
        public string[] Views={"原始图像","灰度","二值化","红色掩膜"};
        public string[] Side={"俯视","跟车","处理图"};
        public Display(Session sess){this.sess=sess;world=new World(t);}
        public void Key(string k){
            Setup c=t.cfg;
            switch(k){
                case "1":t.Brake();break;
                case "2":t.SetFog(false);sess.Reset(false,true);break;
                case "5":sess.Reset();t.StartVision();side=0;focus=settings=fieldPage=false;break;
                case "4":t.fog=true;sess.Reset(false,true);side=0;focus=settings=fieldPage=false;break;
                case "F":if(t.Pure)break;t.SetFog(!t.fog);side=0;focus=settings=fieldPage=false;break;
                case "3":sess.Remote();break;
                case "Space":t.Brake();break;
                case "P":t.paused=!t.paused;break;
                case "N":sess.Reset(true);break;
                case "M":sess.Reset(full:true);settings=fieldPage=focus=false;side=0;break;
                case "Preset":sess.Reset(restore:true);settings=fieldPage=focus=false;side=0;break;
                case "SaveField":sess.SaveField();break;
                case "R":sess.Reset();break;
                case "V":view=(view+1)%4;break;
                case "Tab":side=t.fog?(side==2?0:2):(side+1)%3;break;
                case "B":t.Rewind();break;
                case "K":sess.ToggleRecording();break;
                case "J":snap=true;break;
                case "H":focus=!focus;settings=fieldPage=false;break;
                case "F2":c.optics=!c.optics;break;
                case "F1":settings=!settings||fieldPage;fieldPage=focus=false;break;
                case "F3":settings=!settings||!fieldPage;fieldPage=settings;focus=false;break;
                case "Esc":settings=fieldPage=focus=false;break;
                case "Step":t.paused=false;t.Tick();t.paused=true;break;
                case "[":t.scale=Max(.25,t.scale/2);break;
                case "]":t.scale=Min(2,t.scale*2);break;
                case "Blink":c.flashHz=c.flashHz>3?2.5:5;break;
                case "ID":c.showNext=!c.showNext;break;
                case "Lab":t.SetFog(false);sess.Reset(restore:t.RandomField);t.s.car=t.s.discs[0].pos-new V(0,.37);settings=fieldPage=false;
                    t.s.earlyLamps=false;t.s.phase=Phase.Collect;t.s.activationLimit=1;
                    t.s.sequence=new[]{0};t.s.index=0;t.s.lampStart=t.s.clock;t.NewSurvey();break;
            }
            if(world.seed!=c.seed||k=="M"||k=="Preset"||k=="Lab")world=new World(t);
            refresh=true;
        }
        public void Adjust(int row,int dir){
            Setup c=t.cfg;
            switch(row){
                case 0:c.height+=dir*.005;break;
                case 1:c.pitch+=dir*2;break;
                case 2:c.fov+=dir*2;break;
                case 3:c.exposure+=dir*.1;break;
                case 4:threshold=(int)Trial.Clamp(threshold+dir*5,0,255);break;
                case 5:c.irGain+=dir*.25;break;
                case 6:c.noise+=dir*.005;break;
                case 7:t.limit=Trial.Clamp(t.limit+dir*.05,.1,1);break;
            }
            c.Validate();refresh=true;
        }
        public void Keys(bool w,bool s,bool a,bool d,bool q,bool e,bool shift){
            if(t.mode!=Mode.Manual)return;
            double vel=t.limit*(shift?.32:1);
            t.SetDrive((d?vel:0)-(a?vel:0),(w?vel:0)-(s?vel:0),((e?1:0)-(q?1:0))*(shift?39:115));
        }
        public void Process(byte[] rgb,byte[] dst,int type){
            for(int i=0;i<rgb.Length;i+=3){
                int r=rgb[i],g=rgb[i+1],b=rgb[i+2],l=(77*r+150*g+29*b)>>8;
                if(type==2)l=l>=threshold?255:0;
                if(type==3)l=r>112&&r-Max(g,b)>55?255:0;
                dst[i]=dst[i+1]=dst[i+2]=(byte)l;
            }
        }
        public V Eye=>t.s.car+new V(0,t.cfg.height,.073).Rot(t.s.cameraHeading);
        public V Chase=>t.s.car+new V(0,.56,-.57).Rot(t.s.heading);
        public const double MapSize=2.93;
    }
    // Shared operator display. The camera is sampled before these overlays are drawn.
    public abstract class Panel
    {
        public Display d;
        public abstract void Rect(double x,double y,double w,double h,int color);
        public abstract void Text(string str,double x,double y,int size,int color,bool bold=false,bool center=false);
        public abstract void Image(int id,double x,double y,double w,double h);
        public abstract void Line(double x,double y,double a,double b,int color,double width=2);
        public double mx,my;
        public bool click;
        const int bg=0x0a121c,card=0x121f2d,bar=0x203244,line=0x293d50,white=0xf0f6f9,dim=0x96aec2,mint=0x56e8c3,amber=0xffb567,blue=0x8bafef;
        bool Button(string label,double x,double y,double w,double h,bool active=false,int size=16){
            bool hover=mx>x&&mx<x+w&&my>y&&my<y+h;
            Rect(x,y,w,h,active?mint:hover?0x38516a:bar);Text(label,x+w/2,y+h/2,size,active?bg:white,true,true);
            return hover&&click;
        }
        void Btn(string label,string key,int x,int y,int w,bool active=false){
            if(Button(label,x,y,w,36,active))d.Key(key);
        }
        static string Time(double t)=>((int)t/60).ToString("00")+":"+(t%60).ToString("00.00");
        public void Draw(){
            Trial t=d.t;Setup c=t.cfg;var s=t.s; var v=d.sess.sample;
            Phase displayed=t.DisplayStage;
            bool lookingForLamp=displayed==Phase.Collect||displayed==Phase.Explore&&s.earlyLamps;
            Rect(0,0,1440,900,bg);
            if(d.focus){Image(d.view==0?0:1,120,0,1200,900);click=false;return;}
            Rect(30,26,36,36,mint);Rect(34,30,28,28,bg);
            for(int i=0;i<2;i++){Rect(42+i*10,26,2,36,mint);Rect(30,38+i*10,36,2,mint);}
            Rect(49,35,8,8,amber);
            Text("楚河寻宝",82,44,28,white,true);Text("CHUHE   /   VISION LAB",222,46,15,mint,true);
            if(t.Pure)Text("视觉导航",410,45,15,mint,true);else Text(t.fog?"迷雾开启":t.layoutError!=""?t.layoutError:t.RandomField?"随机  "+c.seed:t.custom?"MAP  "+c.seed:"SEED  "+c.seed,414,45,15,t.fog?mint:t.layoutError==""?dim:amber,true);
            for(int i=0;i<3;i++)Btn((i+1)+"  "+Trial.Modes[i],(i+1).ToString(),502+i*73,26,69,i==(int)t.mode&&!(i==1&&t.fog));
            Btn("4 迷雾","4",721,26,66,t.mode==Mode.Demo&&t.fog&&!t.Pure);
            Btn("5 纯视觉","5",791,26,86,t.Pure);
            Text("TCP   "+d.sess.status,886,45,15,d.sess.status=="LINK"?mint:dim,true);
            Btn("场地   F3","F3",1007,26,107,d.settings&&d.fieldPage);
            Btn("参数   F1","F1",1123,26,107,d.settings&&!d.fieldPage);
            Btn(d.sess.recording?"停止录制   K":"录制数据   K","K",1239,26,171,d.sess.recording);
            Rect(30,87,800,650,card);Rect(850,87,560,650,card);
            Text("车载相机",50,112,19,white,true);
            Text(c.width+" × "+c.HeightPx+"    /    "+(c.height*100).ToString("F1")+" cm    /    "+c.pitch+"°    /    "+c.fov+"° VFOV",168,113,15,dim);
            Text(d.sess.recording?"● REC":d.sess.notice,528,112,15,amber,true);
            Btn(d.Views[d.view]+"   V","V",670,94,147);
            Image(d.view==0?0:1,30,137,800,600);
            if(!d.settings){
                Text(d.side==2?"图像处理":t.Pure?"自主建图":t.fog?"视觉地图":"场地监视",870,112,19,white,true);
                if(!lookingForLamp)Text(d.side==2?(d.view==0?"二值化":d.Views[d.view]):t.fog?"已知 "+t.survey.known+"/90    信标 "+t.survey.pads+"    "+(t.Pure?t.pilot.speed:s.speed.Length).ToString("F2")+" m/s":"棋子 "+s.stones.Length+"    信标 "+s.discs.Length+"     "+(t.Pure?t.pilot.speed:s.speed.Length).ToString("F2")+" m/s",989,112,15,dim);
                Btn((t.fog&&d.side==0?"迷雾":d.Side[d.side])+"   Tab","Tab",1250,94,145);
                if(d.side==2)Image(1,850,177,560,420);
                else Image(2,850,137,560,496);
                if(d.side==0)Map();
                if(lookingForLamp){
                    var m=t.survey;
                    string now=m.red>=0&&m.ids[m.red]>0?m.ids[m.red].ToString():"?";
                    string next=m.nextDigit==0?"0  末灯":m.nextDigit>0?m.nextDigit.ToString():"待识别";
                    string info=m.red<0?(m.expected>0?"寻找  "+m.expected+"  号灯":"搜索红光"):
                        "当前  "+now+(c.showNext?"    下一灯  "+next:"    自身编号");
                    Text(info,984,112,16,amber,true);
                }
                Text(Trial.Stages[(int)displayed],873,t.fog?683:668,23,mint,true);
                if(t.fog){
                    string action=t.mode==Mode.Demo?t.nav.action:Trial.Modes[(int)t.mode]+"驾驶";
                    Text(action+"     "+t.survey.distance.ToString("F1")+" m",966,t.fog?683:668,17,white,true);
                    Rect(850,633,560,30,0x17293b);
                    string completed=(t.Pure?t.pilot.accepted:s.index).ToString();
                    if(s.activationLimit>0)completed+="/"+s.activationLimit;
                    Text("已访 "+(t.Pure?t.pilot.visited:s.visited)+"    熄灯 "+completed,871,648,15,mint);
                    Text("轨迹",1037,648,15,mint);
                    Text("规划",1089,648,15,amber);
                    Text(d.sess.navigation.failed?"日志写入失败":"路径日志  CSV",1151,648,15,d.sess.navigation.failed?amber:dim);
                    if(t.Pure)Text("估计地图",1324,648,14,mint);else if(Button("关雾  F",1318,634,83,28,false,14))d.Key("F");
                }else Text("探索  "+s.visited+"/"+s.discs.Length+"     熄灯  "+s.index+"/"+(s.sequence==null?"–":s.sequence.Length.ToString()),966,t.fog?683:668,17,white);
                Text(Time(s.t1),1242,t.fog?683:668,24,white,true);
                Text("T2  +"+s.T2+"       T3  +"+s.T3+"       T4  +"+s.T4,873,710,16,dim);
                Text("总分   "+s.Score.ToString("F2")+" s",1239,710,17,amber,true);
            }else if(d.fieldPage)FieldSettings();else Settings();
            Rect(30,754,1380,85,card);
            Text("红外强度",49,778,15,mint,true);
            Text("测距 / cm",49,811,15,dim);
            string[] angles={"前","右前","右","右后","后","左后","左","左前"};
            for(int i=0;i<8;i++){
                int x=152+79*i;
                Text(angles[i],x,777,14,white);
                Rect(x,793,59,4,line);if(v.ir[i]>.005)Rect(x,793,59*v.ir[i],4,mint);
                Text(v.range[i]>=1.4999?"≥150":(v.range[i]*100).ToString("F1"),x,817,15,v.range[i]<.12?amber:dim);
            }
            Rect(790,769,1,55,line);
            Text("航向  "+(t.Pure?t.pilot.heading:v.yaw).ToString("F1")+"°      "+(Abs(s.pan)>.001?"镜头  "+((t.Pure?t.pilot.CameraYaw:s.cameraHeading)%360).ToString("F1")+"°":"角速度  "+v.gyro.ToString("F1")+"°/s"),810,778,15,white);
            Text("ENC    "+string.Join("    ",v.ticks),810,811,15,dim);
            Btn(t.paused?"继续   P":"暂停   P","P",1133,778,105,t.paused);
            Btn("回退   B","B",1247,778,100);
            Text(t.scale+"×",1358,797,16,mint,true);
            Text("W S  前后    A D  横移    Q E  旋转    Shift  慢行    空格  制动    R  重置    N  保留灯位    M  全随机    F  迷雾    J  抓拍    H  大图    [  ]  倍速",32,868,16,dim);
            Text("帧   "+d.sess.frame,1292,868,16,blue,true);click=false;
        }
        void Map(){
            double k=496/Display.MapSize;
            V origin=new V(1130,385);
            Func<V,V> tr=p=>origin+new V(p.x,-p.z)*k;
            var t=d.t;
            if(t.Pure&&!t.pilot.localized)return;
            var track=t.Pure?t.pilot.trail:t.trail;
            V car=t.Pure?t.pilot.pose:t.s.car;
            double yaw=t.Pure?t.pilot.CameraYaw:t.s.cameraHeading;
            V u=tr(track[0]);
            for(int i=1;i<track.Count;i++){
                V a=tr(track[i]);
                if(a.z>138&&a.z<632&&u.z>138&&u.z<632&&a.x>850&&a.x<1410&&u.x>850&&u.x<1410)Line(u.x,u.z,a.x,a.z,0x2ad1ac,2);
                u=a;
            }
            u=tr(car);
            foreach(V node in t.nav.Path){V a=tr(node);Line(u.x,u.z,a.x,a.z,amber,2);u=a;}
            // Overlay only. The fog view draws IDs read from previous camera frames.
            for(int j=0;j<90;j++){
                int id=t.survey.ids[j];
                if(!t.fog){
                    id=0;
                    foreach(var disc in t.s.discs)if(t.survey.Index(disc.pos)==j){id=disc.id;break;}
                }else if(t.survey.kind[j]!=Feature.Beacon)continue;
                if(!t.fog&&id==0)continue;
                V at=tr(t.survey.points[j]);
                Rect(at.x-7,at.z-10,14,20,bg);
                Text(id==0?"?":id.ToString(),at.x,at.z,16,white,true,true);
            }
            var p=tr(car);
            if(p.x>866&&p.x<1394&&p.z>155&&p.z<615){
                for(int j=-1;j<=1;j+=2){V tip=tr(car+new V(0,.163).Rot(yaw)),wing=tr(car+new V(.045*j,.11).Rot(yaw));Line(tip.x,tip.z,wing.x,wing.z,mint,3);}
            }
        }
        void Stepper(int x,int y,string title,ref int number,int floor,int ceiling){
            Text(title,x,y,16,dim);
            int change=0;
            if(Button("−",x+54,y-18,39,36,false,20))change=-1;
            if(Button("+",x+165,y-18,39,36,false,20))change=1;
            if(change!=0){
                number=Max(floor,Min(ceiling,number+change));
                d.sess.fieldNotice="";d.refresh=true;
            }
            Text(number.ToString(),x+129,y,21,white,true,true);
        }
        void CountRow(int y,string title,string hint,int limit,ref bool random,ref int number,ref int low,ref int high){
            Rect(873,y,514,147,0x192b3b);
            Text(title,892,y+35,19,white,true);
            Text(hint,991,y+36,14,dim);
            bool before=random;
            if(Button("固定",1124,y+16,88,38,!random))random=false;
            if(Button("范围随机",1220,y+16,148,38,random))random=true;
            if(before!=random){d.sess.fieldNotice="";d.refresh=true;}
            Rect(892,y+70,476,1,line);
            if(random){
                Stepper(892,y+108,"最少",ref low,1,high);
                Stepper(1157,y+108,"最多",ref high,low,limit);
            }else{
                Stepper(892,y+108,"数量",ref number,1,limit);
                Text("可选  1 – "+limit,1217,y+108,15,dim);
            }
        }
        int previousCount;
        void ActivationRow(FieldRules f){
            var t=d.t;
            bool custom=f.activationCount>0;
            int count=f.activationCount;
            Rect(873,480,514,122,0x192b3b);
            Text("亮灯总次数",892,511,18,white,true);
            bool restore=Button("原规则",1022,493,87,36,!custom);
            if(restore){
                if(custom)previousCount=count;
                count=0;
            }
            if(Button("自定次数",1117,493,108,36,custom)&&!custom)
                count=previousCount>0?previousCount:(f.randomBeacons?f.maxBeacons:f.beacons);
            if(custom){
                if(Button("重抽顺序",1233,493,135,36)){
                    t.ReshuffleLamps();d.refresh=true;
                    d.sess.fieldNotice=t.s.Guidance==Phase.Explore&&!f.lightAtStart?"顺序已重抽，进入夺宝时生效。":"顺序已重抽，按 R 或 5 开新局生效。";
                }
                if(Button("−10",891,549,58,36))count-=10;
                if(Button("−",956,549,46,36,false,20))count--;
                if(Button("+",1064,549,46,36,false,20))count++;
                if(Button("+10",1117,549,58,36))count+=10;
                if(!restore)count=FieldRules.Bound(count,FieldRules.MaxActivations);
                Text(count.ToString(),1033,567,21,mint,true,true);
                bool early=f.lightAtStart;
                if(Button("开局亮",1189,549,86,36,early,15))f.lightAtStart=true;
                if(Button("遍历后",1282,549,86,36,!early,15))f.lightAtStart=false;
                if(early!=f.lightAtStart){d.sess.fieldNotice="";d.refresh=true;}
            }else{
                Text("默认每灯一次。选“自定次数”可设 1 – 99 次，首灯也随机。",892,565,15,dim);
            }
            if(count!=f.activationCount){
                f.activationCount=count;d.sess.fieldNotice="";d.refresh=true;
            }
        }
        void FieldSettings(){
            var s=d.t.s;var f=d.t.cfg.field;
            Text("场地设置",874,118,20,mint,true);
            Text(d.t.fog?"本局已发现 "+d.t.survey.pads+" 个信标":"本局    棋子 "+s.stones.Length+"    信标 "+s.discs.Length,1003,119,16,white);
            Btn("返回   F3","F3",1275,101,114);
            CountRow(158,"棋子总数","含 1 枚黑棋",FieldRules.MaxPieces,ref f.randomPieces,ref f.pieces,ref f.minPieces,ref f.maxPieces);
            CountRow(319,"信标数量","编号 1 – 9",FieldRules.MaxBeacons,ref f.randomBeacons,ref f.beacons,ref f.minBeacons,ref f.maxBeacons);
            ActivationRow(f);
            string note=d.sess.fieldNotice;
            string hint=f.activationCount>0&&f.lightAtStart?"开局随机亮灯，完成后擒将。按 R 或 5 开新局。":
                s.Guidance==Phase.Explore?"遍历全部信标后亮灯，本局生效。棋子和信标数量按 M 应用。":
                "灯序已锁定，修改后按 R 或 5 开新局。场地数量按 M 应用。";
            Text(note==""?hint:note,879,626,15,note==""?dim:mint);
            if(Button("生成新场地    M",874,654,215,52,true,18))d.Key("M");
            if(Button("保存设置",1100,654,138,52))d.Key("SaveField");
            if(Button("恢复原图",1249,654,138,52))d.Key("Preset");
        }
        void Settings(){
            Setup c=d.t.cfg;
            string[] keys={"镜头高度  cm","下俯角  °","垂直视场角  °","曝光倍率","二值化阈值","红外增益","传感器噪声","手动速度  m/s"};
            double[] vals={c.height*100,c.pitch,c.fov,c.exposure,d.threshold,c.irGain,c.noise,d.t.limit};
            Rect(850,92,560,645,card);Text("相机与传感器",874,118,19,mint,true);Btn("返回   F1","F1",1275,101,114);
            for(int i=0;i<8;i++){
                int y=165+43*i;Text(keys[i],876,y,17,white);Text(vals[i].ToString("0.###"),1227,y,17,white,true,true);
                if(Button("−",1100,y-16,57,32))d.Adjust(i,-1);
                if(Button("+",1320,y-16,57,32))d.Adjust(i,1);
            }
            Btn("红光   "+c.flashHz+" Hz","Blink",874,506,208);
            Btn(c.showNext?"亮盘显示下一编号":"亮盘显示自身编号","ID",1094,506,283);
            Btn("单步  10 ms","Step",874,555,208);
            Btn("单灯标定场景","Lab",1094,555,283);
            Btn(c.optics?"镜头模拟   开  F2":"镜头模拟   关  F2","F2",874,604,208,c.optics);
            Text("径向畸变、暗角与亮度噪声",1100,623,16,dim);
            Text("演示会重开本局。回退 1 秒后按 P 恢复手动驾驶。",876,667,16,dim);
            Btn("场地与数量   F3","F3",874,686,210);
            Text("M   随机棋子与信标位置",1100,704,16,dim);
        }
    }
}
