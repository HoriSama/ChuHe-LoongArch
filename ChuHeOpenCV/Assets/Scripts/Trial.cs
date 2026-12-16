using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    // SI units. +Z north, +X east. Body coordinates are right / up / forward.
    public struct V
    {
        public double x,y,z;
        public V(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
        public V(double x,double z):this(x,0,z){}
        public const double Rad=PI/180;
        public V Rot(double degrees){double a=degrees*Rad,c=Cos(a),s=Sin(a);return new V(x*c+z*s,y,z*c-x*s);}
        public double Length=>Sqrt(x*x+y*y+z*z);
        public V Unit=>this/Max(Length,1e-10);
        public static V operator +(V a,V b)=>new V(a.x+b.x,a.y+b.y,a.z+b.z);
        public static V operator -(V a,V b)=>new V(a.x-b.x,a.y-b.y,a.z-b.z);
        public static V operator *(V a,double f)=>new V(a.x*f,a.y*f,a.z*f);
        public static V operator /(V a,double f)=>a*(1/f);
        public static double Dot(V a,V b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        public static V Cross(V a,V b)=>new V(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
    }
    [Serializable] public class Setup
    {
        public int seed=42, count=6, extraPieces=9, width=640, fps=25, port=9321;
        public FieldRules field=new FieldRules();
        public double slip,gyroDrift;
        public double cell=.25, height=.14, pitch=22, fov=62, flashHz=2.5, discDiameter=.2,
            irGain=1, noise=0, exposure=1, triggerHeight=.08;
        public bool showNext=true, broadcastActiveId=false, lastFirst=true, repeat=false, optics=false;
        public int imaging;
        public double inverseK1=.13, vignette=.22, grain=2;
        public string order="",map="";
        public Setup Copy(){
            var copy=(Setup)MemberwiseClone();copy.field=field.Copy();return copy;
        }
        public int HeightPx=>width*3/4;
        public void Validate(){
            if(field==null)field=new FieldRules();
            field.Validate();
            inverseK1=Trial.Clamp(inverseK1,-.16,.5);vignette=Trial.Clamp(vignette,0,.8);grain=Trial.Clamp(grain,0,30);
            count=Max(1,Min(9,count)); extraPieces=Max(0,Min(16,extraPieces)); width=Max(160,Min(1280,width/8*8));
            fps=Max(5,Min(60,fps));port=Max(1024,Min(65535,port));
            cell=Trial.Clamp(cell,.20,.25);height=Trial.Clamp(height,.09,.15);pitch=Trial.Clamp(pitch,0,75);
            fov=Trial.Clamp(fov,30,110);flashHz=Trial.Clamp(flashHz,.25,12);discDiameter=Trial.Clamp(discDiameter,.1,.2);
            slip=Trial.Clamp(slip,0,.08);gyroDrift=Trial.Clamp(gyroDrift,-3,3);
            irGain=Trial.Clamp(irGain,0,20);noise=Trial.Clamp(noise,0,.1);exposure=Trial.Clamp(exposure,.3,2);
            triggerHeight=Trial.Clamp(triggerHeight,0,.08);
        }
    }
    public enum Phase { Explore, Collect, Push, Exit, Done }
    public enum Mode { Manual, Demo, Remote }
    public struct Disc { public V pos; public int id; public bool seen,inside; }
    public struct Stone {public V pos,home; public bool penalized,royal; }
    public class State
    {
        public V car,speed;
        public double heading,turn,clock,t1,pan,lampStart;
        public double cameraHeading=>heading+pan;
        public bool started;
        public Stone[] stones; public Disc[] discs;
        public double[] distance=new double[4];
        public int[] sequence;
        public int visited,index,collisions,violations,dark,activationLimit;
        // Referee counters. A plate held down for several ticks is one entry.
        public List<int> darkBefore=new List<int>();
        public int darkTotal;
        public int LastDark=>darkBefore.Count==0?-1:darkBefore[darkBefore.Count-1];
        public Phase phase;
        public bool earlyLamps;
        // Early practice keeps Explore scoring, with a light to find from the start.
        public Phase Guidance=>phase==Phase.Explore&&earlyLamps?Phase.Collect:phase;
        public int Target=>Guidance==Phase.Collect?sequence[index]:-1;
        public int T2=>phase<Phase.Exit?30:0;
        public int T3=>collisions*30;
        public int T4=>violations*30;
        public double Score=>t1+T2+T3+T4;
        public State Copy(){
            var c=(State)MemberwiseClone(); c.stones=(Stone[])stones.Clone(); c.discs=(Disc[])discs.Clone();
            c.distance=(double[])distance.Clone();c.darkBefore=new List<int>(darkBefore);return c;
        }
    }
    public partial class Trial
    {
        public Setup cfg;
        public State s;
        public Mode mode;
        public bool paused,batchRun;
        // Explicit test only. Keep the sensors running past the referee boundary
        // to exercise the guest's independent estimate of full chassis clearance.
        internal bool testGuestFinish;
        public double scale=1,limit=.45;
        public V command;
        public double yawCommand,externalPanRate;
        public const double HalfW=.084, HalfL=.099, Wheel=.030, Lever=.143, Step=.01;
        public const double Underbody=.032;
        public double EdgeX=>Max(1,4*cfg.cell+.14);
        public double EdgeZ=>4.5*cfg.cell+.14;
        public static readonly string[] Stages={"寻宝","夺宝","擒将","驶离","完成"};
        public static readonly string[] Modes={"手动","演示","外部"};
        public static readonly V[] Eyes=BeaconGeometry.Triggers;
        public static double Clamp(double x,double lo,double hi)=>Max(lo,Min(x,hi));
        // Only active beacons, indexed independently of the shuffled IDs.
        static readonly int[] StandardPads={31,28,34,56,60,76,40,64,70};
        int[] Pads;
        public string layoutError="";
        public bool custom;
        public bool TargetNorth {get; private set;}
        int Approach=>TargetNorth?76:13;
        bool LoadMap(out List<int> stones){
            stones=new List<int>();
            if(string.IsNullOrWhiteSpace(cfg.map))return false;
            var rows=cfg.map.Trim().Split('/');
            var pads=new List<int>();var origins=new List<int>();
            if(rows.Length!=10)return false;
            int target=-1;
            for(int y=0;y<10;y++){
                if(rows[y].Length!=9)return false;
                for(int x=0;x<9;x++){
                    int j=(9-y)*9+x;
                    char symbol=rows[y][x];
                    switch(symbol){
                        // For old two-K maps the southern K takes precedence.
                        case 'K':if(j!=4&&j!=85&&j!=13&&j!=76)return false;if(target>=0&&(target!=85||j!=4))return false;target=j;break;
                        case '.':break;
                        case '#':stones.Add(j);break;
                        case 'o':pads.Add(j);break;
                        case 'S':origins.Add(j);break;
                        default:return false;
                    }
                }
            }
            if(target<0)target=4;
            if(origins.Count!=1||pads.Count<1||pads.Count>9
                ||stones.Contains(target)||pads.Contains(target)||origins.Contains(target))return false;
            stones.Insert(0,target);
            TargetNorth=target>=76;
            Pads=pads.ToArray();start=origins[0];return true;
        }
        static readonly int[] Starts={13,10,16};
        static readonly int[] Wall={20,24,37,43,47,51,66,68};
        public V Node(int i)=>new V((i%9-4)*cfg.cell,(i/9-4.5)*cfg.cell);
        public Trial(Setup settings){cfg=settings;Reset(settings.seed);}
        int start;
        public bool[] blocked;
        public void Reset(int seed){
            cfg.seed=seed;cfg.Validate(); var rnd=new Random(seed);
            TargetNorth=RandomField&&drawnNorth;
            List<int> mapStones=null;
            custom=!RandomField&&LoadMap(out mapStones);
            if(RandomField)Pads=drawnPads;
            else if(!custom){
                Pads=new int[cfg.count];Array.Copy(StandardPads,Pads,cfg.count);
            }
            layoutError=!RandomField&&!custom&&!string.IsNullOrWhiteSpace(cfg.map)?"MAP ERROR":"";
            s=new State{discs=new Disc[Pads.Length]};
            if(!custom){start=Starts[rnd.Next(Starts.Length)];if(!RandomField&&Pads.Length<3)start=13;}
            if(RandomField&&special&&start==13)start=rnd.Next(2)==0?10:16;
            s.car=Node(start); blocked=new bool[90];
            int[] ids=new int[Pads.Length]; for(int i=0;i<ids.Length;i++)ids[i]=i+1;
            Shuffle(ids,rnd);
            for(int i=0;i<ids.Length;i++)s.discs[i]=new Disc{pos=Node(Pads[i]),id=ids[i]};
            List<int> cells;
            if(RandomField)cells=DrawStones(rnd);
            else{
                cells=custom?mapStones:new List<int>{4};
                if(!custom)cells.AddRange(Wall);
                foreach(int j in cells)blocked[j]=true;
                if(!custom)foreach(int j in Candidates(rnd)){
                    if(cells.Count>=1+Wall.Length+cfg.extraPieces)break;
                    if(blocked[j]||j==85||Array.IndexOf(StandardPads,j)>=0||j==13||j==22||j==10||j==16||j==19||j==25||j==49||j==67)continue;
                    blocked[j]=true;
                    if(Connected())cells.Add(j);else blocked[j]=false;
                }
            }
            if(custom&&!Connected())layoutError="DEMO LIMITED";
            s.stones=new Stone[cells.Count];
            for(int i=0;i<cells.Count;i++)s.stones[i]=new Stone{pos=Node(cells[i]),home=Node(cells[i]),royal=i==0};
            mode=Mode.Manual;paused=false; ClearDrive(); trail.Clear();trail.Add(s.car);history.Clear();ticks=0;
            if(cfg.field.lightAtStart&&cfg.field.activationCount>0)BeginCollect(-1);
            NewSurvey();Remember();
        }
        static void Shuffle(int[] a,Random r){for(int i=a.Length-1;i>0;i--){int k=r.Next(i+1),v=a[i];a[i]=a[k];a[k]=v;}}
        // Shuffling complete rounds guarantees coverage, also when the board
        // has a random number of beacons. Truncate only the last round.
        int lampShuffle;
        static int[] RandomActivations(int size,int count,Random r){
            int[] result=new int[count],round=new int[size];
            for(int j=0;j<size;j++)round[j]=j;
            for(int start=0;start<count;start+=size){
                Shuffle(round,r);
                if(start>0&&size>1&&round[0]==result[start-1]){
                    int k=r.Next(1,size),tmp=round[0];round[0]=round[k];round[k]=tmp;
                }
                Array.Copy(round,0,result,start,Min(size,count-start));
            }
            return result;
        }
        Random LampRandom()=>new Random(unchecked((cfg.seed^92835)+lampShuffle*104729));
        public void ReshuffleLamps(){
            // Keep R/2/4/5 reproducible on the same field until explicitly redrawn.
            int size=s.discs.Length;
            if(size<=1)return;
            int old=RandomActivations(size,1,LampRandom())[0];
            do{lampShuffle=unchecked(lampShuffle+1);}
            while(RandomActivations(size,1,LampRandom())[0]==old);
        }
        void BeginCollect(int last){
            int count=cfg.field.activationCount;
            if(count>0){
                s.activationLimit=Min(count,FieldRules.MaxActivations);
                s.sequence=RandomActivations(s.discs.Length,s.activationLimit,LampRandom());
                s.earlyLamps=last<0;
                s.phase=s.earlyLamps?Phase.Explore:Phase.Collect;
                s.lampStart=s.clock;
                return;
            }
            var r=new Random(cfg.seed^92835);var a=new List<int>();
            foreach(char c in cfg.order??"")if(c>='1'&&c<='9')for(int i=0;i<s.discs.Length;i++)if(s.discs[i].id==c-'0')a.Add(i);
            if(a.Count==0){
                int[] seq=new int[s.discs.Length];for(int k=0;k<seq.Length;k++)seq[k]=k;
                Shuffle(seq,r);
                if(cfg.lastFirst){int p=Array.IndexOf(seq,last);seq[p]=seq[0];seq[0]=last;}
                foreach(int k in seq){a.Add(k);if(cfg.repeat&&r.NextDouble()<.4)a.Add(r.Next(seq.Length));}
                if(cfg.repeat&&a.Count==seq.Length)a.Add(a[0]);
            }
            s.sequence=a.ToArray();s.phase=Phase.Collect;s.lampStart=s.clock;
        }
        public int Display(int i){
            if(s.phase>=Phase.Push)return 0;
            if(s.Target>=0&&!cfg.showNext&&cfg.broadcastActiveId)return s.discs[s.Target].id;
            if(s.Target==i&&cfg.showNext)return s.index+1<s.sequence.Length?s.discs[s.sequence[s.index+1]].id:0;
            return s.discs[i].id;
        }
        public bool Red(int i)=>i>=0 && s.Target==i && ((s.clock-s.lampStart)*cfg.flashHz+1e-9)%1<.5;
        public void Pass(int i){
            if(s.phase==Phase.Explore&&!s.discs[i].seen){
                s.discs[i].seen=true;
                if(++s.visited==s.discs.Length&&!s.earlyLamps){BeginCollect(i);return;}
            }
            if(s.Guidance!=Phase.Collect)return;
            if(i==s.Target){
                s.darkBefore.Add(s.dark);
                s.dark=0;s.lampStart=s.clock;
                if(++s.index==s.sequence.Length)s.phase=Phase.Push;
            }else if(s.phase==Phase.Collect){
                s.darkTotal++;
                if(++s.dark>=2)s.violations++;
            }
        }
        public void CheckPlates(){
            for(int i=0;i<s.discs.Length;i++){
                bool hit=false;
                foreach(var eye in Eyes){
                    V p=(s.discs[i].pos+eye-s.car).Rot(-s.heading);
                    if(Abs(p.x)<.070&&Abs(p.z)<.087&&Underbody-BeaconGeometry.TriggerY<=cfg.triggerHeight){hit=true;break;}
                }
                if(hit&&!s.discs[i].inside)Pass(i);
                s.discs[i].inside=hit;
            }
        }
        public double wheelScale=1;
        public Action<Trial> actuator; public Action stopMotor;
        public void ClearDrive(){stopMotor?.Invoke();command=new V();yawCommand=externalPanRate=0;nav?.Stop();}
        public void Brake(){ClearDrive();s.pan=0;s.speed=new V();s.turn=0;mode=Mode.Manual;if(Pure)NewSurvey();}
        public void SetDrive(double right,double forward,double yaw){
            V v=new V(right,forward);command=v/Max(1,v.Length);yawCommand=Clamp(yaw,-250,250);
        }
        public void Wheels(double fl,double fr,double rl,double rr){
            SetDrive((-fl+fr+rl-rr)/4,(fl+fr+rl+rr)/4,(fl-fr+rl-rr)/4/Lever/V.Rad);
        }
        public void Tick(){
            if(paused||s.phase==Phase.Done)return;
            if(mode==Mode.Demo)Demo();
            if(mode==Mode.Remote)s.pan+=externalPanRate*Step;
            V previous=s.car;int accepted=s.index;Phase previousStage=s.phase;
            if(command.Length+Abs(yawCommand)>1e-6)s.started=true;
            s.clock+=Step;
            if(s.started&&s.phase<Phase.Push)s.t1+=Step;
            if(actuator!=null)actuator(this);else{
            V diff=command-s.speed; s.speed+=diff.Unit*Min(diff.Length,Step*3.2);
            s.turn+=Clamp(yawCommand-s.turn,-900*Step,900*Step);
            double omega=s.turn*V.Rad*Lever, x=s.speed.x,z=s.speed.z;
            s.distance[0]+=(z-x+omega)*Step;s.distance[1]+=(z+x-omega)*Step;
            s.distance[2]+=(z+x+omega)*Step;s.distance[3]+=(z-x-omega)*Step;
            }
            s.car+=s.speed.Rot(s.heading+s.turn*.5*Step)*(Step*(1-cfg.slip));
            s.heading+=s.turn*Step;
            s.car.x=Clamp(s.car.x,-EdgeX-.52,EdgeX+.52);s.car.z=Clamp(s.car.z,-EdgeZ-.52,EdgeZ+.52);
            Resolve(); CheckPlates();
            if(Pure){
                // Integrate the signed pulses for this step before the RGB frame
                // is rendered. Deliver a synchronous simulated IMU sample with the pulses.
                for(int i=0;i<4;i++)pulses[i]=(long)Round(s.distance[i]*1024/(2*PI*Wheel));
                pilot.wheelScale=wheelScale;
                pilot.Motion(pulses,Sample.Rate(s.turn,cfg.gyroDrift,cfg.noise,(int)Round(s.clock/Step)),Step);
            }else if(!cvActive){
                survey.distance+=(s.car-previous).Length;
                if(previousStage!=s.phase||accepted!=s.index)survey.AdvanceLamp();
                if(!cameraFrames&&s.clock+1e-7>=captureAt)Observe();
                int nearest=survey.Index(s.car);
                if(nearest>=0&&survey.kind[nearest]==Feature.Beacon&&(s.car-survey.points[nearest]).Length<.06&&!survey.crossed[nearest]){
                    survey.crossed[nearest]=true;survey.changes.Add(nearest+"=crossed");
                }
            }
            if(s.phase==Phase.Exit&&Outside(s.car,FootX,FootZ)&&
               (!testGuestFinish||(pilot.stage==Phase.Done&&pilot.command.Length==0))){s.phase=Phase.Done;ClearDrive();s.speed=new V();s.turn=0;mode=Mode.Manual;}
            if(batchRun)return;
            if((s.car-trail[trail.Count-1]).Length>.025)trail.Add(s.car);
            if(++ticks%5==0)Remember();
        }
        double FootX=>Abs(Cos(s.heading*V.Rad))*HalfW+Abs(Sin(s.heading*V.Rad))*HalfL;
        double FootZ=>Abs(Cos(s.heading*V.Rad))*HalfL+Abs(Sin(s.heading*V.Rad))*HalfW;
        bool Outside(V p,double x,double z)=>Abs(p.x)>EdgeX+x||Abs(p.z)>EdgeZ+z;
        // Planar contact solver. Rounded cylinder vs oriented rectangular chassis, then cylinder pairs.
        public void Resolve(){
            Stone[] list=s.stones;
            for(int iter=0;iter<6;iter++){
                bool any=false;
                for(int i=0;i<list.Length;i++){
                    V p=(list[i].pos-s.car).Rot(-s.heading);
                    V d=p-new V(Clamp(p.x,-HalfW,HalfW),Clamp(p.z,-HalfL,HalfL));
                    if(d.Length<.1-1e-7){any=true;V push=(d.Length<1e-8?p.Unit:d.Unit).Rot(s.heading)*(.1-d.Length);
                        list[i].pos+=push*.84;s.car-=push*.16;}
                    for(int j=0;j<i;j++){
                        d=list[i].pos-list[j].pos;
                        if(d.Length>=.2-1e-7)continue;
                        any=true;V move=d.Unit*((.2-d.Length)*.5);list[i].pos+=move;list[j].pos-=move;
                    }
                }
                if(!any)break;
            }
            for(int i=0;i<list.Length;i++){
                bool royal=list[i].royal;
                if(!list[i].penalized&&(!royal||s.phase<Phase.Push)&&(list[i].home-list[i].pos).Length>(royal?.001:.10)){
                    list[i].penalized=true;s.collisions++;
                }
                if(royal&&s.phase==Phase.Push&&Outside(list[i].pos,.1,.1)&&(list[i].pos-s.car).Length<.26)s.phase=Phase.Exit;
            }
        }
        public List<V> trail=new List<V>();
        List<State> history=new List<State>();int ticks;
        void Remember(){if(history.Count==601)history.RemoveAt(0);history.Add(s.Copy());}
        public void Rewind(int frames=20){
            int idx=Max(0,history.Count-1-frames);s=history[idx].Copy();
            history.RemoveRange(idx+1,history.Count-idx-1);
            trail.Clear();foreach(var h in history)trail.Add(h.car);
            mode=Mode.Manual;ClearDrive();s.pan=0;NewSurvey();paused=true;
        }
    }
}

