using System;
using static System.Math;
namespace ChuHe
{
    public class Display
    {
        public Session sess;
        public readonly BatchTest batch=new BatchTest();
        public bool batchPage;
        public Optics optics=new Optics();
        public Trial t=>sess.sim;
        public World world;
        public int view,threshold=135,side;
        public bool settings,fieldPage,focus,snap,refresh=true;
        public string[] Views={"原始图像","灰度","二值化","红色掩膜"};
        public string[] Side={"俯视","跟车","处理图"};
        public Display(Session sess){this.sess=sess;world=new World(t);}
        public enum Pick { Random, Next, Number }
        public Pick pick;
        public string digits="";
        public bool EditingNumber=>settings&&fieldPage&&!batchPage&&pick==Pick.Number;
        readonly Random rng=new Random();
        public int NextNumber=>t.KingA!=t.cfg.field.kingA?1:
            (t.RandomField?t.MapNumber:t.cfg.seed)>=999999999?1:Max(1,(t.RandomField?t.MapNumber:t.cfg.seed)+1);
        public void NumberKey(char ch){
            if(!EditingNumber)return;
            sess.fieldNotice="";
            if(ch=='\r'||ch=='\n'){Key("M");return;}
            if(ch=='\b'){if(digits.Length>0)digits=digits.Substring(0,digits.Length-1);}
            else if(ch=='a'||ch=='A'){t.cfg.field.kingA=true;digits="";}
            else if(ch>='0'&&ch<='9'&&digits.Length<9)digits+=ch;
        }
        public void Key(string k){
            if(k=="F4"||batchPage){
                if(!batchPage){
                    if(batch.config==null)batch.python=sess.cv!=null;
                    batchPage=true;batch.field=0;
                }else if(k=="F4"||k=="Esc"){
                    if(batch.running)batch.Stop();
                    else{batchPage=false;refresh=true;}
                }else if(k=="F3"&&!batch.running){
                    batchPage=false;settings=fieldPage=true;focus=false;refresh=true;
                }else if(k=="Space"&&batch.running)batch.Stop();
                else batch.Input(k);
                return;
            }
            Setup c=t.cfg;
            bool python=sess.cv!=null;
            bool race=sess.Driver!=null;
            switch(k){
                case "1":case "Space":sess.EndCv();t.Brake();break;
                case "2":t.SetFog(false);sess.Reset(false,true);break;
                case "5":case "6":sess.Reset();sess.Compete(k=="6");side=0;focus=settings=fieldPage=false;break;
                case "4":t.fog=true;sess.Reset(false,true);side=0;focus=settings=fieldPage=false;break;
                case "F":if(race)break;t.SetFog(!t.fog);side=0;focus=settings=fieldPage=false;break;
                case "3":sess.Remote();break;
                case "P":t.paused=!t.paused;break;
                case "N":sess.Reset(true);break;
                case "M":
                    int id=NextNumber;
                    if(pick==Pick.Random){
                        do{id=rng.Next(1,1000000000);}while(id==(t.RandomField?t.MapNumber:c.seed));
                    }else if(pick==Pick.Number&&(!int.TryParse(digits,out id)||id<1)){
                        sess.fieldNotice="请输入 1 到 999999999 的地图编号。";
                        settings=fieldPage=true;focus=false;return;
                    }
                    sess.Reset(full:true,number:id);
                    sess.fieldNotice="";settings=fieldPage=focus=false;side=0;break;
                case "Preset":sess.Reset(restore:true);settings=fieldPage=focus=false;side=0;break;
                case "SaveField":sess.SaveField();break;
                case "R":sess.Reset();break;
                case "V":view=(view+1)%4;break;
                case "Tab":if(race){view=view==0?2:0;break;}side=t.fog?(side==2?0:2):(side+1)%3;break;
                case "B":sess.EndCv();t.Rewind();break;
                case "K":sess.ToggleRecording();break;
                case "J":snap=true;break;
                case "H":focus=!focus;settings=fieldPage=false;break;
                case "Imaging":c.imaging=(c.imaging+1)%Optics.Profiles.Length;refresh=true;break;
                case "F2":c.optics=!c.optics;break;
                case "F1":settings=!settings||fieldPage;fieldPage=focus=false;break;
                case "F3":settings=!settings||!fieldPage;fieldPage=settings;focus=false;
                    break;
                case "Esc":settings=fieldPage=focus=false;break;
                case "Step":t.paused=false;t.Tick();t.paused=true;break;
                case "[":t.scale=Max(.25,t.scale/2);break;
                case "]":t.scale=Min(2,t.scale*2);break;
                case "Blink":c.flashHz=c.flashHz>3?2.5:5;break;
                case "ID":
                    if(c.showNext){c.showNext=false;c.broadcastActiveId=true;}
                    else if(c.broadcastActiveId)c.broadcastActiveId=false;
                    else c.showNext=true;
                    t.survey.nextDigit=t.survey.expected=-1;
                    break;
                case "Lab":t.SetFog(false);sess.Reset(restore:t.RandomField);t.s.car=t.s.discs[0].pos-new V(0,.37);settings=fieldPage=false;
                    t.s.earlyLamps=false;t.s.phase=Phase.Collect;t.s.activationLimit=1;
                    t.s.sequence=new[]{0};t.s.index=0;t.s.lampStart=t.s.clock;t.NewSurvey();break;
            }
            if(race&&(k=="M"||k=="N"||k=="R"||k=="Preset")){
                sess.Compete(python);settings=fieldPage=focus=false;side=0;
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
            if(EditingNumber){if(t.mode==Mode.Manual)t.SetDrive(0,0,0);return;}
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
    public abstract partial class Panel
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
            Trial t=d.t;Setup c=t.cfg;var s=t.s;
            Phase displayed=t.DisplayStage;
            bool lookingForLamp=displayed==Phase.Collect||displayed==Phase.Explore&&s.earlyLamps;
            Rect(0,0,1440,900,bg);
            if(d.batchPage){DrawBatch();click=false;return;}
            if(d.focus){Image(d.view==0?0:1,120,0,1200,900);click=false;return;}
            Rect(30,26,36,36,mint);Rect(34,30,28,28,bg);
            for(int i=0;i<2;i++){Rect(42+i*10,26,2,36,mint);Rect(30,38+i*10,36,2,mint);}
            Rect(49,35,8,8,amber);
            Text("楚河寻宝",82,44,28,white,true);var driver=d.sess.Driver;
            Text(t.layoutError!=""?t.layoutError:t.RandomField?t.MapId:"原图 "+c.seed,226,45,16,mint,true);
            Btn("批测  F4","F4",345,26,102);
            if(driver==null)Text("TCP  "+d.sess.status,226,66,12,d.sess.status=="LINK"?mint:dim,true);
            else Text(t.s.phase==Phase.Done?"已结束":t.paused?"已暂停":d.sess.cv?.error.Length>0?"已停车":driver.localized?"运行中":"定位中",226,66,12,dim,true);
            for(int i=0;i<3;i++)Btn((i+1)+"  "+Trial.Modes[i],(i+1).ToString(),456+i*73,26,69,driver==null&&i==(int)t.mode&&!(i==1&&t.fog));
            Btn("4 迷雾","4",675,26,73,t.mode==Mode.Demo&&t.fog&&driver==null);
            Btn(t.visionLink!=null?"5  龙芯 CV":"5   C# 视觉","5",756,26,112,t.Pure);
            Btn("6   OpenCV","6",876,26,122,d.sess.cv!=null);
            Btn("场地 F3","F3",1007,26,84,d.settings&&d.fieldPage);
            if(Button("生成地图 M",1099,26,112,36,true)){
                click=false;
                d.Key("M");
                return;
            }
            Btn("参数 F1","F1",1219,26,84,d.settings&&!d.fieldPage);
            Btn(d.sess.recording?"停止录制 K":"录制 K","K",1311,26,99,d.sess.recording);
            if(driver!=null&&!d.settings)Competition(driver);
            else Standard(displayed,lookingForLamp);
            Sensors();
            click=false;
        }
        void Standard(Phase displayed,bool lookingForLamp){
            var t=d.t;var c=t.cfg;var s=t.s;
            Rect(30,87,800,650,card);Rect(850,87,560,650,card);
            if(d.settings&&d.fieldPage){FieldSettings();return;}
            Text("车载相机",50,112,19,white,true);
            Text(c.width+" × "+c.HeightPx+"    /    "+(c.height*100).ToString("F1")+" cm    /    "+c.pitch+"°    /    "+c.fov+"° VFOV",168,113,15,dim);
            Text(d.sess.recording?"● REC":d.sess.notice,528,112,15,amber,true);
            Btn(d.Views[d.view]+"   V","V",670,94,147);
            Image(d.view==0?0:1,30,137,800,600);
            if(!d.settings){
                Text(d.side==2?"图像处理":t.fog?"视觉地图":"场地监视",870,112,19,white,true);
                if(!lookingForLamp)Text(d.side==2?(d.view==0?"二值化":d.Views[d.view]):t.fog?"已知 "+t.survey.known+"/90    信标 "+t.survey.pads+"    "+s.speed.Length.ToString("F2")+" m/s":"棋子 "+s.stones.Length+"    信标 "+s.discs.Length+"     "+s.speed.Length.ToString("F2")+" m/s",989,112,15,dim);
                Btn((t.fog&&d.side==0?"迷雾":d.Side[d.side])+"   Tab","Tab",1250,94,145);
                if(d.side==2)Image(1,850,177,560,420);
                else Image(2,850,137,560,496);
                if(d.side==0)Map();
                if(lookingForLamp){
                    var m=t.survey;
                    string now=m.red>=0&&m.ids[m.red]>0?m.ids[m.red].ToString():"?";
                    string next=m.nextDigit==0?"0  末灯":m.nextDigit>0?m.nextDigit.ToString():"待识别";
                    string info=m.red<0?(m.expected>0?"寻找  "+m.expected+"  号灯":"搜索红光"):
                        "当前  "+now+(c.showNext?"    下一灯  "+next:c.broadcastActiveId?"    全盘同步":"    自身编号");
                    Text(info,984,112,16,amber,true);
                }
                Text(Trial.Stages[(int)displayed],873,t.fog?683:668,23,mint,true);
                if(t.fog){
                    string action=t.mode==Mode.Demo?t.nav.action:Trial.Modes[(int)t.mode]+"驾驶";
                    Text(action+"     "+t.survey.distance.ToString("F1")+" m",966,t.fog?683:668,17,white,true);
                    Rect(850,633,560,30,0x17293b);
                    string completed=s.index.ToString();
                    if(s.activationLimit>0)completed+="/"+s.activationLimit;
                    Text("已访 "+s.visited+"    熄灯 "+completed,871,648,15,mint);
                    Text("轨迹",1037,648,15,mint);
                    Text("规划",1089,648,15,amber);
                    Text(d.sess.navigation.failed?"日志写入失败":"路径日志  CSV",1151,648,15,d.sess.navigation.failed?amber:dim);
                    if(Button("关雾  F",1318,634,83,28,false,14))d.Key("F");
                }else Text("探索  "+s.visited+"/"+s.discs.Length+"     熄灯  "+s.index+"/"+(s.sequence==null?"–":s.sequence.Length.ToString()),966,t.fog?683:668,17,white);
                Text(Time(s.t1),1242,t.fog?683:668,24,white,true);
                Text("T2 +"+s.T2+"   T3 +"+s.T3+"   T4 +"+s.T4,873,710,14,dim);
                Text("暗灯 本次 "+s.dark+"  上次 "+(s.LastDark<0?"–":s.LastDark.ToString()),1056,710,14,s.dark>=2?0xff7662:s.dark==1?amber:mint);
                Text("总分   "+s.Score.ToString("F2")+" s",1239,710,17,amber,true);
            }else Settings();
        }
        void Sensors(){
            var t=d.t;var s=t.s;var v=d.sess.sample;
            var driver=d.sess.Driver;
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
            Text("航向  "+(driver?.heading??v.yaw).ToString("F1")+"°      "+(Abs(s.pan)>.001?"镜头  "+((driver?.CameraYaw??s.cameraHeading)%360).ToString("F1")+"°":"角速度  "+v.gyro.ToString("F1")+"°/s"),810,778,15,white);
            Text("ENC    "+string.Join("    ",v.ticks),810,811,15,dim);
            Btn(t.paused?"继续   P":"暂停   P","P",1133,778,105,t.paused);
            Btn("回退   B","B",1247,778,100);
            Text(t.scale+"×",1358,797,16,mint,true);
            if(driver!=null)Text((t.visionLink!=null?"5  龙芯 CV":"5  C# 视觉")+"     6  OpenCV    F3 设置    M 生成    N 重排    R 重跑    空格 制动    H 大图    J 抓拍    [ ] 倍速    F9 录停",32,868,16,dim);
            else Text("W S  前后    A D  横移    Q E  旋转    Shift  慢行    空格  制动    R 重置   N 重排   M 生成   F 迷雾   J 抓拍   H 大图   [ ] 倍速",32,868,16,dim);
            Text("帧   "+d.sess.frame,1292,868,16,blue,true);click=false;
        }
        void Metric(int x,string title,string value,int color){
            Text(title,x,539,16,dim,false,true);
            Text(value,x,580,25,color,true,true);
        }
        void Id(V pos,int id,int x,bool active){
            int u=x+176+(int)Round(pos.x*312/Display.MapSize);
            int v=293-(int)Round(pos.z*312/Display.MapSize);
            Rect(u-7,v-8,14,16,active?0xbb3427:bg);
            Text(id>0?id.ToString():"?",u,v,13,white,true,true);
        }
        void Competition(DriverView driver){
            var t=d.t;var c=t.cfg;var s=t.s;var map=driver.map;
            var cv=d.sess.cv;
            Rect(30,87,640,530,card);
            Text("车载相机",48,112,19,white,true);
            Text(c.width+" × "+c.HeightPx+"     镜头  "+(driver.CameraYaw%360).ToString("F0")+"°",160,113,15,dim);
            Text(d.sess.recording?"● REC":d.sess.notice,396,113,15,amber,true);
            Btn(d.Views[d.view]+"   V","V",507,94,147);
            Image(d.view==0?0:1,30,137,640,480);
            Rect(687,87,352,408,card);Rect(1058,87,352,408,card);
            Text("探索地图",703,112,19,white,true);
            Text("已知  "+map.known+" / 90",820,113,15,mint);
            Text(cv==null?(t.visionLink!=null?"龙芯 C++":"C#"):"OpenCV",948,113,15,dim,true);
            Text("场地俯视",1074,112,19,white,true);
            Text("棋子  "+s.stones.Length+"     信标  "+s.discs.Length,1211,113,15,dim);
            Image(2,687,137,352,312);Image(3,1058,137,352,312);
            for(int i=0;i<90;i++)if(map.kind[i]==Feature.Beacon)Id(map.points[i],map.ids[i],687,i==map.red);
            for(int i=0;i<s.discs.Length;i++)Id(s.discs[i].pos,s.discs[i].id,1058,t.Red(i));
            Rect(704,471,19,3,mint);Text("已行驶",730,473,14,mint);
            Rect(798,471,19,3,amber);Text("规划",824,473,14,amber);
            Rect(888,471,19,3,0xff5947);Text("识别到的亮灯",914,473,14,white);
            Text("仅供观察     地图  "+t.MapId,1074,473,15,dim);
            Rect(687,510,723,107,card);
            // Only use IDs from the driver. During a flash, its display can
            // announce a different ID. A missing own ID must stay unknown.
            bool fresh=driver.readNode>=0&&(driver.stage==Phase.Explore||map.red>=0)&&s.clock-driver.readAt<.65&&(map.red<0||driver.readNode==map.red);
            int current=map.red>=0?map.red:fresh&&driver.stage==Phase.Explore?driver.readNode:-1;
            string own=current<0?"—":map.ids[current]>0?map.ids[current].ToString():"?";
            string next=map.nextDigit==0?"末灯":map.nextDigit>0?map.nextDigit.ToString():"—";
            Metric(749,"当前信标",own,map.red>=0?0xff7662:white);
            Metric(868,"数码管读数",fresh?driver.readDigit.ToString():"—",white);
            Metric(988,"下一灯",next,amber);
            Rect(1048,531,1,64,line);
            Metric(1108,"发现信标",map.pads.ToString(),mint);
            Metric(1228,"已访问",driver.visited.ToString(),white);
            Metric(1348,"估计压灯",driver.accepted.ToString(),white);
            Rect(30,634,1380,103,card);
            bool done=s.phase==Phase.Done;
            string action=done?"已驶离":t.paused?"已暂停":driver.Action;
            bool error=cv!=null&&cv.error!="";
            Text(done?"完成":s.earlyLamps&&driver.stage==Phase.Collect?"寻宝":Trial.Stages[(int)driver.stage],49,667,23,mint,true);
            Text(error?"已停车":action,124,667,19,white,true);
            Text("里程  "+map.distance.ToString("F2")+" m",299,668,16,dim);
            Text(map.expected>0&&map.red<0?"寻找  "+map.expected+"  号灯":driver.Goal>=0?"目标交叉点  "+driver.Goal:"",481,668,16,amber);
            if(driver is VisionPilot pilot&&pilot.localized&&!d.sess.navigation.failed){
                if(pilot.Recovering)Text(pilot.recoveryReason+"   扫描 "+pilot.scanCount+" / 4   F10 重新定位   空格 制动",49,705,15,amber,true);
                else Text((pilot.remote==null?"":"龙芯 ")+pilot.FixStatus+"   X "+pilot.pose.x.ToString("F3")+"   Z "+pilot.pose.z.ToString("F3")+
                    " m   航向 "+pilot.heading.ToString("F1")+"°   测距 "+pilot.rangeUpdates+"   白线 "+pilot.gridUpdates,49,705,15,pilot.fixAge<.5?mint:amber,true);
            }else Text(error?cv.error:!driver.localized?"扫描发车位，定位后开始建图":cv==null?(d.sess.navigation.failed?"日志写入失败":"导航日志   Captures / Navigation"):"导航日志   Clients / Runs",49,705,16,error?amber:dim);
            Rect(670,652,1,66,line);
            Text("裁判计时    "+Time(s.t1),702,667,18,white,true);
            Text("压灯  "+s.index+" / "+(s.sequence==null?"—":s.sequence.Length.ToString())+"      总分  "+s.Score.ToString("F2")+" s",913,667,16,white);
            Text("T2  +"+s.T2+"       T3  +"+s.T3+"       T4  +"+s.T4,702,705,16,dim);
            string darkNow=s.phase==Phase.Collect?s.dark.ToString():"–";
            Text("灭灯前暗灯   本次 "+darkNow+"     上次 "+(s.LastDark<0?"–":s.LastDark.ToString())+"     累计 "+s.darkTotal,985,705,16,s.dark>=2?0xff7662:s.dark==1?amber:mint,true);
            Btn("同图重跑  R","R",1150,650,115);
            Btn("场地设置 F3","F3",1277,650,116);
        }
        void Map(){
            double k=496/Display.MapSize;
            V origin=new V(1130,385);
            Func<V,V> tr=p=>origin+new V(p.x,-p.z)*k;
            var t=d.t;
            var track=t.trail;
            V car=t.s.car;
            double yaw=t.s.cameraHeading;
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
                    d.sess.fieldNotice=t.s.Guidance==Phase.Explore&&!f.lightAtStart?"顺序已重抽，进入夺宝时生效。":"顺序已重抽，按 R 重开本局生效。";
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
        void MapPicker(FieldRules f){
            Rect(30,87,800,650,card);
            Text("地图生成",56,122,23,mint,true);
            Text("当前  "+(d.t.RandomField?d.t.MapId:"原图 "+d.t.cfg.seed),553,122,17,white,true);
            Rect(55,160,750,164,0x192b3b);
            Text("将位版本",78,192,18,white,true);
            if(Button("普通版",78,218,343,46,!f.kingA)){f.kingA=false;d.sess.fieldNotice="";}
            if(Button("A 版   ·   复杂将位",435,218,344,46,f.kingA)){f.kingA=true;d.sess.fieldNotice="";}
            Text(f.kingA?"底线或军营中央，含单子、整排和前后夹将。":"底线将，保留正面推将位置。",78,292,16,dim);
            Rect(55,340,750,260,0x192b3b);
            Text("地图编号",78,374,18,white,true);
            string[] labels={"随机","下一个","自己选择地图编号"};
            for(int i=0;i<3;i++)if(Button(labels[i],78+236*i,402,228,48,(int)d.pick==i)){
                d.pick=(Display.Pick)i;d.sess.fieldNotice="";d.digits="";
            }
            string prefix=f.kingA?"A":"";
            bool manual=d.pick==Display.Pick.Number;
            string value=manual?prefix+d.digits+" |":d.pick==Display.Pick.Next?prefix+d.NextNumber:"随机抽取";
            if(Button(value,78,471,228,50,manual,20)){
                d.pick=Display.Pick.Number;d.digits="";d.sess.fieldNotice="";
            }
            Text(manual?"键入编号，回车生成。点击输入框可重新输入。":
                d.pick==Display.Pick.Next?"按顺序递增，切换版本从 1 开始。":"每次重新抽取，跳过当前编号。",324,496,16,white);
            Text(manual?"可直接输入 A45。数字范围 1 – 999999999，退格删除。":"编号与生成设置相同，布局就相同。",78,561,16,dim);
            Text("生成后按 R 重跑本图。N 仅重排，带 * 的编号表示布局已调整。",60,647,16,dim);
            Text(f.kingA?"A 版按布局保留必要棋子，前后双排至少需要 7 枚。":"切换版本或修改数量后，点击右侧「生成地图」应用。",60,690,16,amber);
        }
        void FieldSettings(){
            var s=d.t.s;var f=d.t.cfg.field;
            MapPicker(f);
            Text("场地设置",874,118,20,mint,true);
            Text(d.t.fog&&d.sess.Driver==null?"本局已发现 "+d.t.survey.pads+" 个信标":"本局    棋子 "+s.stones.Length+"    信标 "+s.discs.Length,1003,119,16,white);
            Btn("返回   F3","F3",1275,101,114);
            CountRow(158,"棋子总数","含 1 枚黑棋",FieldRules.MaxPieces,ref f.randomPieces,ref f.pieces,ref f.minPieces,ref f.maxPieces);
            CountRow(319,"信标数量","编号 1 – 9",FieldRules.MaxBeacons,ref f.randomBeacons,ref f.beacons,ref f.minBeacons,ref f.maxBeacons);
            ActivationRow(f);
            string note=d.sess.fieldNotice;
            string hint=f.activationCount>0&&f.lightAtStart?"开局随机亮灯，完成后擒将。按 R 重开本局。":
                s.Guidance==Phase.Explore?"遍历全部信标后亮灯，本局生效。棋子和信标数量按 M 应用。":
                "灯序已锁定，修改后按 R 重开本局。场地数量按 M 应用。";
            Text(note==""?hint:note,879,626,15,note==""?dim:mint);
            if(Button("生成地图    M",874,654,215,52,true,18))d.Key("M");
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
            Btn(c.showNext?"亮盘显示下一编号":c.broadcastActiveId?"全盘显示当前亮灯编号":"各盘显示自身编号","ID",1094,506,283);
            Btn("单步  10 ms","Step",874,555,208);
            Btn("单灯标定场景","Lab",1094,555,283);
            Btn(c.optics?"镜头模拟   开  F2":"镜头模拟   关  F2","F2",874,604,208,c.optics);
            Btn("成像   "+Optics.Profiles[c.imaging]+"   ›","Imaging",1094,604,283,c.imaging!=0);
            Text("打滑 "+(c.slip*100).ToString("F0")+" %",875,665,15,white);
            if(Button("−",980,649,40,32))c.slip=Max(0,c.slip-.01);
            if(Button("+",1026,649,40,32))c.slip=Min(.08,c.slip+.01);
            Text("陀螺偏置 "+c.gyroDrift.ToString("F1")+" °/s",1095,665,15,white);
            if(Button("−",1290,649,40,32))c.gyroDrift=Max(-3,c.gyroDrift-.5);
            if(Button("+",1336,649,40,32))c.gyroDrift=Min(3,c.gyroDrift+.5);
            Btn("场地与数量   F3","F3",874,686,210);
            Text("F10   停车并全局重定位",1100,704,16,dim);
        }
    }
}
