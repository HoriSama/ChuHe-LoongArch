using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    // No world, state, map file, random seed, referee IDs or lighting sequence enter this class.
    // Inputs are remembered observations, odometry, public stage transitions and IR direction.
    public sealed class Navigator
    {
        readonly Survey map;
        readonly V[] nodes;
        readonly int[] prev=new int[90];
        readonly double[] cost=new double[90];
        readonly bool[] done=new bool[90],checkedLamp=new bool[90];
        readonly List<V> path=new List<V>();
        public IReadOnlyList<V> Path=>path;
        public string action="观察";
        public int goal=-1,revision,curves,shortcuts;
        public V velocity;
        public double turn;
        int look=-1,inspect=-1,onArrival=-1;
        double dwell,waiting;
        bool pushing;
        Phase last;
        int passes;
        V here;
        double yaw;
        const double epsilon=.0015;
        public Navigator(Survey observations){map=observations;nodes=map.points;}
        public void Stop(){path.Clear();look=inspect=goal=-1;velocity=new V();turn=0;action="停车";revision++;}
        static double Heading(V v)=>Atan2(v.x,v.z)/V.Rad;
        static double Wrap(double a)=>a-360*Floor((a+180)/360);
        static double Limit(double v,double m)=>Max(-m,Min(m,v));
        bool Face(V target){
            double err=Wrap(Heading(target-here)-yaw);
            turn=Limit(12*err,Min(212,Sqrt(Abs(err)*1400)));
            return Abs(err)<2;
        }
        static int Adj(int j,int d){
            switch(d){
                case 0:return j<81?j+9:-1;
                case 1:return j%9<8?j+1:-1;
                case 2:return j>=9?j-9:-1;
                case 3:return j%9>0?j-1:-1;
                default:int a=Adj(j,d-4);return a<0?-1:Adj(a,(d-3)%4);
            }
        }
        int Missing(int j){
            int best=-1;double da=1000;
            for(int d=0;d<4;d++){
                int k=Adj(j,d);
                if(k<0||map.kind[k]!=Feature.Unknown)continue;
                double a=Abs(Wrap(d*90-yaw));
                if(a<da){da=a;best=k;}
            }
            return best;
        }
        // Distance from a known obstacle (or a possible obstacle on an unseen
        // intersection) to the swept path. The moving rectangle fits in 130 mm.
        public static double Gap(V a,V b,V p){
            V v=b-a,w=p-a;
            double t=Max(0,Min(1,V.Dot(v,w)/Max(1e-12,V.Dot(v,v))));
            return (w-v*t).Length;
        }
        bool Clear(V a,V b,int from,int to,bool strict=false,bool skim=false){
            double normal=Min(map.cell-.0001,strict?.239:.232);
            for(int j=0;j<90;j++){
                Feature k=map.kind[j];
                if(k==Feature.Empty||j==from||j==to)continue;
                if(k==Feature.Beacon&&last==Phase.Explore)continue;
                double min=k==Feature.Beacon?.146:normal;
                // A small corner graze is permissible only against a previously
                // identified white piece. Never budget the full scoring tolerance.
                if(skim&&k==Feature.White&&((map.objects[j]-nodes[j]).Length<.02))min=Min(min,.225);
                V p=map.objects[j];
                if(p.x<Min(a.x,b.x)-min||p.x>Max(a.x,b.x)+min||p.z<Min(a.z,b.z)-min||p.z>Max(a.z,b.z)+min)continue;
                if(Gap(a,b,p)<min)return false;
            }
            return true;
        }
        void Search(int from){
            for(int i=0;i<90;i++){prev[i]=-1;done[i]=false;cost[i]=1e5;}
            cost[from]=0;prev[from]=from;
            while(true){
                double best=1e5;int j=-1;
                for(int k=0;k<90;k++)if(!done[k]&&cost[k]<best){best=cost[k];j=k;}
                if(j<0)return;
                done[j]=true;
                if(j!=from&&map.kind[j]==Feature.Beacon&&last==Phase.Collect)continue;
                for(int d=0;d<8;d++){
                    int k=Adj(j,d);
                    if(!map.Open(k)||done[k])continue;
                    double c=best+map.cell*(d>=4?1.414214:1);
                    if(c>=cost[k])continue;
                    if(d>=4&&!Clear(nodes[j],nodes[k],j,k))continue;
                    cost[k]=c;prev[k]=j;
                }
            }
        }
        void Route(int start,int end,string why){
            goal=end;action=why;revision++;
            var raw=new List<int>();
            for(int j=end;j!=start;j=prev[j])raw.Add(j);
            raw.Reverse();
            var bends=new List<V>{here};
            int from=start;
            for(int k=0;k<raw.Count;){
                int next=raw.Count-1;
                V origin=bends[bends.Count-1];
                while(next>k&&!Clear(origin,nodes[raw[next]],from,raw[next],true))next--;
                // Prefer full clearance. Accept a tighter line only when it removes
                // a detour of at least 15 cm around a bend.
                for(int j=raw.Count-1;j>next;j--){
                    V via=nodes[raw[next]],to=nodes[raw[j]];
                    double saved=(origin-via).Length+(via-to).Length-(origin-to).Length;
                    if(saved>.15&&Clear(origin,to,from,raw[j],true,true)){next=j;break;}
                }
                V step=nodes[raw[next]]-nodes[from];
                if(Abs(step.x)>.02&&Abs(step.z)>.02)shortcuts++;
                from=raw[next];bends.Add(nodes[from]);k=next+1;
            }
            for(int k=1;k+1<bends.Count;k++){
                V mid=bends[k],a=mid+(bends[k-1]-mid).Unit*.088,b=mid+(bends[k+1]-mid).Unit*.088;
                var curve=new List<V>{a};bool safe=true;
                for(int m=1;m<=7;m++){
                    double f=m/7.0;V p=a*((1-f)*(1-f))+mid*(2*f*(1-f))+b*(f*f);
                    if(!Clear(curve[m-1],p,start,end)){safe=false;break;}
                    curve.Add(p);
                }
                if(safe){path.AddRange(curve);curves++;}else path.Add(mid);
            }
            if(end!=start)path.Add(nodes[end]);
        }
        void Scan(int target,bool test){
            look=target;inspect=test?target:-1;dwell=waiting=0;revision++;
            goal=target;action=test?"等待红光":"转向观察";
        }
        bool Plan(int from,V infrared){
            Search(from);
            if(last==Phase.Collect&&map.red>=0&&from!=map.red&&done[map.red]){
                Route(from,map.red,"接近亮灯");return true;
            }
            if(last==Phase.Push&&map.king>=0){
                int approach=map.king+(nodes[map.king].z>0?-9:9);
                if(from==approach){
                    pushing=true;goal=map.king;action="推将出界";revision++;return true;
                }
                if(done[approach]){Route(from,approach,"对准黑将");return true;}
            }
            int dest=-1,next=-1;double best=1e5;
            if(last==Phase.Explore){
                for(int j=0;j<90;j++)if(j!=from&&done[j]&&map.kind[j]==Feature.Beacon&&!map.crossed[j]){
                    double score=cost[j]+.0008*Abs(Wrap(Heading(nodes[j]-here)-yaw));
                    // Prefer an approach that also opens new sight lines.
                    for(int d=0;d<8;d++){
                        int n=Adj(j,d);
                        if(n>=0&&map.kind[n]==Feature.Unknown)score-=.026;
                    }
                    if(score<best){best=score;dest=j;}
                }
                if(dest>=0){Route(from,dest,"探访信标");return true;}
            }
            if(last==Phase.Collect){
                // IR only changes the inspection order. A measured red pulse is
                // required before driving over a plate, including repeated targets.
                for(int j=0;j<90;j++){
                    if(map.kind[j]!=Feature.Beacon||checkedLamp[j]||(map.red>=0&&j!=map.red))continue;
                    for(int d=0;d<4;d++){
                        int k=Adj(j,d);
                        if(k<0||!done[k]||map.kind[k]!=Feature.Empty)continue;
                        double c=cost[k]-.65*V.Dot(infrared,(nodes[j]-here).Unit);
                        c+=.00065*Abs(Wrap(Heading(nodes[j]-nodes[k])-yaw));
                        if(map.expected>0&&map.ids[j]==map.expected)c-=30;
                        if(c<best){dest=k;next=j;best=c;}
                    }
                }
                if(dest>=0){
                    if(dest==from)Scan(next,true);
                    else{Route(from,dest,"复查灯位");onArrival=next;}
                    return true;
                }
            }
            for(int j=0;j<90;j++){
                if(!done[j]||cost[j]>=best||(map.kind[j]==Feature.Beacon&&last==Phase.Collect&&j!=from))continue;
                int k=Missing(j);
                if(k>=0){dest=j;next=k;best=cost[j];}
            }
            if(dest>=0){
                if(dest==from)Scan(next,false);
                else Route(from,dest,"前往视野边缘");
                return true;
            }
            Array.Clear(checkedLamp,0,90);
            action="重新扫描";goal=-1;return false;
        }
        void Follow(){
            V to=path[0]-here;
            double dist=to.Length;
            if(path.Count>1&&dist<.009){
                path.RemoveAt(0);to=path[0]-here;dist=to.Length;
            }
            double end=path.Count==1?0:Min(.26,(path[1]-path[0]).Length<.06?.20:.075);
            double speed=Min(.59,Min(dist*14+end,Sqrt(4.5*dist+end*end)));
            // Look through the imminent corner, then hold the target in view
            // during the readable approach. Do not spin back after crossing it.
            int focus=onArrival>=0&&map.red<0?onArrival:goal;
            V aim=nodes[focus];
            double range=(aim-here).Length;
            if(range>.17){
                if(range>.65&&path.Count>1){
                    foreach(var point in path)if((point-here).Length>.34){aim=point;break;}
                }
                Face(aim);
            }
            bool reading=last==Phase.Explore&&map.kind[focus]==Feature.Beacon&&map.ids[focus]==0||
                         last==Phase.Collect&&map.red==focus&&map.nextDigit<0;
            if(reading&&range>.2&&range<.39)speed=Min(speed,.37);
            velocity=to.Unit*speed;
        }
        public void Drive(V pose,double heading,Phase stage,int accepted,double period,V infrared){
            here=pose;yaw=heading;velocity=new V();turn=0;
            if(stage!=last||accepted!=passes){
                last=stage;passes=accepted;Array.Clear(checkedLamp,0,90);
                look=inspect=onArrival=-1;revision++;
            }
            if(stage==Phase.Exit||pushing){
                Face(new V(0,goal>=0&&nodes[goal].z>0?2:-2));
                int sign=goal>=0&&nodes[goal].z>0?1:-1;
                velocity=new V(Limit(-here.x*9,.23),sign*.37);
                if(stage==Phase.Exit)action="驶离棋盘";
                return;
            }
            if(path.Count>0){
                if(path.Count!=1||(path[0]-here).Length>epsilon){Follow();return;}
                path.Clear();goal=-1;
                if(onArrival>=0&&map.red<0)Scan(onArrival,true);
                onArrival=-1;
            }
            int from=map.Index(pose);
            if(from<0)return;
            if(look>=0){
                if(inspect>=0&&map.red<0){
                    if(Face(nodes[inspect])&&map.visible[inspect])dwell+=.01;
                    else dwell=0;
                    if(dwell<period+.075&&waiting<period+2){waiting+=.01;return;}
                    checkedLamp[inspect]=true;
                }else if(inspect<0&&map.kind[look]==Feature.Unknown){
                    Face(nodes[look]);waiting+=.01;
                    if(waiting>2)action="检查镜头俯角";
                    return;
                }
                inspect=look=-1;
            }
            if(!Plan(from,infrared))turn=100;
        }
    }
}
