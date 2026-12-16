using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    // No world, state, map file, random seed, referee IDs or lighting sequence enter this class.
    // Inputs are remembered observations, odometry, public stage transitions and IR direction.
    public sealed partial class Navigator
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
        int peek=-1,look=-1,inspect=-1,onArrival=-1;
        double dwell,waiting,clock;
        readonly double[,] cooldown=new double[90,90];
        bool cooling;
        // The illuminated digit predicts a location, never permission to cross it.
        int Hint(){
            return map.expected>0?Array.IndexOf(map.ids,map.expected):-1;
        }
        // If exactly one observed plate has no number, inspect it first.
        // This is a search hypothesis, never a substitute for a red pulse.
        int Candidate(){
            if(map.red>=0)return map.red;
            int lamp=Hint();
            if(lamp>=0||map.expected<=0)return lamp;
            for(int j=0;j<90;j++){
                if(map.kind[j]!=Feature.Beacon||map.ids[j]!=0||checkedLamp[j])continue;
                if(lamp>=0)return -1;
                lamp=j;
            }
            return lamp;
        }
        bool pushing;
        V pushAxis,pushOrigin;
        public bool ReachedExit(V pose){
            if(!pushing)return false;
            double edge=Abs(pushAxis.x)>.5?Max(1,4*map.cell+.14):4.5*map.cell+.14;
            return V.Dot(pose,pushAxis)>edge;
        }
        // Require a reachable backing cell and a fully observed clear lane to an edge.
        // Prefer fewer contacts and shorter pushes over a short drive to the backing cell.
        bool PlanPush(int from){
            int king=map.king,stand=-1;
            double best=double.MaxValue;
            for(int d=0;d<4;d++){
                int back=Adj(king,(d+2)%4);
                if(back<0||!done[back]||!map.Open(back))continue;
                int steps=0,j=Adj(king,d);
                while(j>=0&&map.Open(j)){steps++;j=Adj(j,d);}
                if(j>=0)continue;
                double score=steps*100+cost[back];
                if(score>=best)continue;
                best=score;stand=back;
            }
            if(stand<0)return false;
            if(from!=stand){Route(from,stand,"对准黑将");return true;}
            pushOrigin=nodes[king];
            pushAxis=(pushOrigin-nodes[stand]).Unit;
            if((here-nodes[stand]).Length>.008){
                goal=stand;path.Add(nodes[stand]);action="校准推将位置";revision++;return true;
            }
            pushing=true;goal=king;action=Abs(pushAxis.x)>.5?"横推黑将出界":"推将出界";revision++;
            return true;
        }
        public bool FrontierExhausted {get;private set;}
        bool TightPitch=>map.cell<.225;
        // The first real lamp can be behind a piece. Until a pulse is seen
        // the visit phase may have ended without a visible stage transition.
        // A completed survey of known pads does not imply that collection has begun.
        bool AvoidPad(int j)=>last==Phase.Collect&&map.kind[j]==Feature.Beacon;
        Phase last;
        int passes,pressedGoal=-1;
        V here;
        double yaw;
        const double epsilon=.003;
        readonly bool vision;
        // One switch per race for paired benchmarks. Neither branch reads referee state.
        public static readonly string Policy=Environment.GetEnvironmentVariable("CHUHE_NAV")??"v36";
        bool Directed=>vision&&Policy!="classic"&&Policy!="rolling";
        bool Rolling=>vision&&!TightPitch&&Policy!="classic"&&Policy!="directed";
        public int guidedViews,extensions,transitPlans,darkEntries;
        public bool DarkUsed {get;private set;}
        // Called once on entry, never on a camera flash, stop or replan.
        internal void Contact(bool confirmedLit){
            DarkUsed=!confirmedLit;
            if(!confirmedLit)darkEntries++;
        }
        public Navigator(Survey observations,bool sensorPilot=false){vision=sensorPilot;map=observations;nodes=map.points;}
        public bool InContact=>pushing;
        public void CancelRoute(){
            Stop();peek=onArrival=-1;waiting=dwell=0;
            Array.Clear(checkedLamp,0,90);
            FrontierExhausted=false;
        }
        public void Stop(){path.Clear();look=inspect=goal=-1;velocity=new V();turn=0;action="停车";revision++;}
        static double Heading(V v)=>Atan2(v.x,v.z)/V.Rad;
        static double Wrap(double a)=>a-360*Floor((a+180)/360);
        static double Limit(double v,double m)=>Max(-m,Min(m,v));
        bool Face(V target){
            double err=Wrap(Heading(target-here)-yaw);
            turn=vision&&Abs(err)<.55?0:Limit(15*err,Min(220,Sqrt(Abs(err)*1900)));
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
        // Rank views by optimistic distance to a seen but unreachable plate.
        // This flood never supplies waypoints. Search still treats unknown as solid.
        readonly int[] remaining=new int[90],queue=new int[90];
        void EstimateRemaining(){
            Array.Clear(remaining,0,90);
            if(!vision||last!=Phase.Explore)return;
            int head=0,tail=0;
            for(int j=0;j<90;j++)if(map.kind[j]==Feature.Beacon&&!map.crossed[j]&&!done[j]){
                queue[tail++]=j;remaining[j]=1;
            }
            if(tail==0)return;
            while(head<tail){
                int j=queue[head++];
                for(int d=0;d<4;d++){
                    int k=Adj(j,d);
                    if(k<0||remaining[k]!=0)continue;
                    Feature f=map.kind[k];
                    if(f!=Feature.Empty&&f!=Feature.Beacon&&f!=Feature.Unknown)continue;
                    queue[tail++]=k;remaining[k]=remaining[j]+1;
                }
            }
            for(int j=0;j<90;j++)if(remaining[j]==0)remaining[j]=90;
        }
        int Missing(int j){
            int best=-1;double da=double.MaxValue;
            for(int d=0;d<4;d++){
                int k=Adj(j,d);
                if(k<0||map.kind[k]!=Feature.Unknown)continue;
                if(clock<cooldown[j,k]){cooling=true;continue;}
                double a=Abs(Wrap(d*90-yaw))+200*remaining[k];
                if(a<da){da=a;best=k;}
            }
            return best;
        }
        // The mecanum base keeps its heading. Only the camera turns.
        // The swept footprint is the convex hull of the start/end boxes.
        static double BoxDistance(V p){
            double x=Max(0,Abs(p.x)-Trial.HalfW),z=Max(0,Abs(p.z)-Trial.HalfL);
            return Sqrt(x*x+z*z);
        }
        public static double SweepGap(V a,V b,V p){
            V v=b-a,w=p-a;
            double best=Min(BoxDistance(w),BoxDistance(p-b));
            if(best<=0||v.Length<1e-9)return best;
            // A segment intersects the box iff projections overlap on X, Z
            // and its normal. Outside, the nearest feature is an endpoint
            // against a face, or a corner against the segment.
            if(Abs(2*w.x-v.x)<=2*Trial.HalfW+Abs(v.x)&&
               Abs(2*w.z-v.z)<=2*Trial.HalfL+Abs(v.z)&&
               Abs(w.x*v.z-w.z*v.x)<=Trial.HalfW*Abs(v.z)+Trial.HalfL*Abs(v.x))return 0;
            for(int i=-1;i<=1;i+=2)for(int k=-1;k<=1;k+=2)
                best=Min(best,Gap(a,b,p+new V(i*Trial.HalfW,k*Trial.HalfL)));
            return best;
        }
        public static double Gap(V a,V b,V p){
            V v=b-a,w=p-a;
            double t=Max(0,Min(1,V.Dot(v,w)/Max(1e-12,V.Dot(v,v))));
            return (w-v*t).Length;
        }
        // A single grid diagonal crosses the perpendicular segment between
        // its two flank cells at the midpoint. Compare free span with the
        // body's projection on that normal, not the wheel track.
        internal static bool FitsSlot(V centres,double halfWidth,double halfLength,double margin){
            double gap=centres.Length-.20;
            if(gap<=.050000001)return false;
            V n=centres.Unit;
            return gap>=2*(Abs(n.x)*halfWidth+Abs(n.z)*halfLength+margin);
        }
        internal bool Clear(V a,V b,int from,int to,bool strict=false,int via=-1,double margin=0){
            // Obstacles are 100 mm radius. Even the narrow side of this car
            // cannot fit in a prohibited <=50 mm slot. Unknown cells are solid.
            double buffer=Min((strict?.011:.006)+margin,Max(0,map.cell-Trial.HalfL-.1005));
            for(int j=0;j<90;j++){
                Feature k=map.kind[j];
                if(k==Feature.Empty)continue;
                if(k==Feature.Beacon&&(j==from||j==to||j==via||!AvoidPad(j)))continue;
                V p=map.objects[j];
                if(p.x<Min(a.x,b.x)-.25||p.x>Max(a.x,b.x)+.25||
                   p.z<Min(a.z,b.z)-.25||p.z>Max(a.z,b.z)+.25)continue;
                if(k==Feature.Beacon){
                    if(Gap(a,b,p)<.153+margin)return false;
                }else if(SweepGap(a,b,p)<.1+buffer)return false;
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
                if(j!=from&&AvoidPad(j))continue;
                for(int d=0;d<8;d++){
                    int k=Adj(j,d);
                    if(!map.Open(k)||done[k])continue;
                    double c=best+map.cell*(d>=4?1.414214:1);
                    if(c>=cost[k])continue;
                    if(d>=4){
                        // The two flanking nodes are the closest obstacles on a
                        // one-cell diagonal. Longer lines are checked in Route.
                        int left=Adj(j,d-4),right=Adj(j,(d-3)%4);
                        if(!map.Open(left)&&!map.Open(right)&&
                           !FitsSlot(map.objects[left]-map.objects[right],Trial.HalfW,Trial.HalfL,0))continue;
                        if(!Clear(nodes[j],nodes[k],j,k,true))continue;
                    }
                    cost[k]=c;prev[k]=j;
                }
            }
        }
        void Route(int start,int end,string why){
            peek=-1;goal=end;action=why;revision++;
            var raw=new List<int>();
            for(int j=end;j!=start;j=prev[j])raw.Add(j);
            raw.Reverse();
            var bends=new List<V>{here};
            int from=start;
            for(int k=0;k<raw.Count;){
                int next=raw.Count-1;
                V origin=bends[bends.Count-1];
                while(next>k&&!Clear(origin,nodes[raw[next]],from,raw[next],true))next--;
                V step=nodes[raw[next]]-nodes[from];
                if(Abs(step.x)>.02&&Abs(step.z)>.02)shortcuts++;
                from=raw[next];bends.Add(nodes[from]);k=next+1;
            }
            for(int k=1;k+1<bends.Count;k++){
                V mid=bends[k],a=mid+(bends[k-1]-mid).Unit*.096,b=mid+(bends[k+1]-mid).Unit*.096;
                var curve=new List<V>{a};bool safe=true;
                for(int m=1;m<=7;m++){
                    double f=m/7.0;V p=a*((1-f)*(1-f))+mid*(2*f*(1-f))+b*(f*f);
                    if(!Clear(curve[m-1],p,start,end,true)){safe=false;break;}
                    curve.Add(p);
                }
                if(safe){path.AddRange(curve);curves++;}else path.Add(mid);
            }
            if(end!=start)path.Add(nodes[end]);
        }
        // Work backwards from the predicted lamp when its neighbours are cut
        // off. Only the observation ranking can see through unknown cells.
        // The actual route ends on a reachable, surveyed empty square.
        bool OpenApproach(int from,int lamp){
            if(lamp<0||checkedLamp[lamp]||map.kind[lamp]!=Feature.Beacon)return false;
            for(int d=0;d<4;d++){
                int k=Adj(lamp,d);
                if(k>=0&&done[k]&&map.kind[k]==Feature.Empty)return false;
            }
            Array.Clear(remaining,0,90);
            int head=0,tail=0;
            queue[tail++]=lamp;remaining[lamp]=1;
            while(head<tail){
                int j=queue[head++];
                for(int d=0;d<4;d++){
                    int k=Adj(j,d);
                    if(k<0||remaining[k]!=0)continue;
                    if(map.kind[k]!=Feature.Empty&&map.kind[k]!=Feature.Unknown)continue;
                    queue[tail++]=k;remaining[k]=remaining[j]+1;
                }
            }
            double best=double.MaxValue;
            int dest=-1,view=-1;
            for(int j=0;j<90;j++){
                if(!done[j]||j!=from&&map.kind[j]!=Feature.Empty)continue;
                for(int d=0;d<4;d++){
                    int k=Adj(j,d);
                    if(k<0||map.kind[k]!=Feature.Unknown||remaining[k]==0||clock<cooldown[j,k])continue;
                    double rotation=Abs(Wrap(d*90-yaw))/220;
                    double rank=cost[j]+map.cell*remaining[k]+.14*Max(0,rotation-cost[j]/.85);
                    if(rank<best){best=rank;dest=j;view=k;}
                }
            }
            if(dest<0)return false;
            if(dest==from)Scan(view,false);
            else {Route(from,dest,"探明灯路");peek=view;}
            guidedViews++;
            return true;
        }
        void Scan(int target,bool test){
            look=target;inspect=test?target:-1;dwell=waiting=0;revision++;
            goal=target;action=test?"等待红光":"转向观察";
        }
        // Optional single straight transit. Compare with the best ordinary
        // grid route. Never relax the search graph or a second segment.
        bool Transit(int from){
            if(!Directed||Policy=="no_transit"||TightPitch||DarkUsed||passes==0||last!=Phase.Collect||
               (nodes[from]-here).Length>.012)return false;
            int target=map.red>=0?map.red:Hint();
            if(target<0||target==from||checkedLamp[target]||map.kind[target]!=Feature.Beacon)return false;
            bool lit=map.red==target;
            int n=lit?1:4;
            double best=1e5;
            for(int d=0;d<n;d++){
                int k=lit?target:Adj(target,d);
                if(k>=0&&(lit||map.kind[k]==Feature.Empty))best=Min(best,cost[k]);
            }
            best-=.12;
            int dest=-1;
            for(int d=0;d<n;d++){
                int k=lit?target:Adj(target,d);
                if(k<0||(!lit&&map.kind[k]!=Feature.Empty))continue;
                double length=(nodes[k]-here).Length;
                if(length>=best)continue;
                for(int j=0;j<90;j++){
                    if(j==from||j==target||map.kind[j]!=Feature.Beacon||
                       Gap(here,nodes[k],nodes[j])>.05)continue;
                    if(!Clear(here,nodes[k],from,k,true,j))continue;
                    best=length;dest=k;break;
                }
            }
            if(dest<0)return false;
            peek=-1;goal=dest;onArrival=lit?-1:target;
            path.Add(nodes[goal]);action="借道一盏暗灯";revision++;transitPlans++;
            return true;
        }
        bool Plan(int from,V infrared){
            FrontierExhausted=false;cooling=false;
            if(Policy=="junction"&&ObserveCorner(from))return true;
            Search(from);
            if(Transit(from))return true;
            if(last==Phase.Collect&&map.red>=0&&from!=map.red&&done[map.red]){
                Route(from,map.red,"接近亮灯");return true;
            }
            if(last==Phase.Push&&map.king>=0&&PlanPush(from))return true;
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
                if(Directed&&OpenApproach(from,Candidate()))return true;
                // IR only changes the inspection order. A measured red pulse is
                // required before driving over a plate, including repeated targets.
                for(int j=0;j<90;j++){
                    if(map.kind[j]!=Feature.Beacon||checkedLamp[j]||(map.red>=0&&j!=map.red))continue;
                    for(int d=0;d<4;d++){
                        int k=Adj(j,d);
                        if(k<0||!done[k]||map.kind[k]!=Feature.Empty)continue;
                        double c=cost[k]-.65*V.Dot(infrared,(nodes[j]-here).Unit);
                        if(vision&&k!=from){
                            V incoming=(nodes[k]-nodes[prev[k]]).Unit;
                            c+=.095*(1-V.Dot(incoming,(nodes[j]-nodes[k]).Unit));
                        }
                        c+=.00065*Abs(Wrap(Heading(nodes[j]-nodes[k])-yaw));
                        if(map.expected>0){
                            if(map.ids[j]==map.expected)c-=30;
                            else if(map.ids[j]!=0)c+=3;
                        }
                        if(c<best){dest=k;next=j;best=c;}
                    }
                }
                if(dest>=0){
                    if(dest==from)Scan(next,true);
                    else{Route(from,dest,"复查灯位");onArrival=next;}
                    return true;
                }
            }
            // Both palaces are public candidates. Never infer which contains
            // the king. Prefer an observation position along a known corridor.
            if(last==Phase.Push&&map.king<0){
                foreach(int target in new[]{4,85,13,76}){
                    if(map.kind[target]!=Feature.Unknown)continue;
                    for(int d=0;d<4;d++){
                        int j=Adj(target,d);
                        if(j<0||!done[j]||cost[j]>=best)continue;
                        if(clock<cooldown[j,target]){cooling=true;continue;}
                        best=cost[j];dest=j;next=target;
                    }
                }
                if(dest>=0){
                    if(dest==from)Scan(next,false);
                    else Route(from,dest,"观察将位");
                    return true;
                }
            }
            EstimateRemaining();
            for(int j=0;j<90;j++){
                if(!done[j]||(AvoidPad(j)&&j!=from))continue;
                int k=Missing(j);
                if(k<0)continue;
                // Charge only the camera rotation that cannot overlap the drive.
                double rotate=Abs(Wrap(Heading(nodes[k]-nodes[j])-yaw))/220;
                double score=cost[j]+.86*map.cell*remaining[k]+(vision?.12*Max(0,rotate-cost[j]/.85):0);
                for(int d=0;d<8;d++){
                    int neighbour=Adj(j,d);
                    if(neighbour>=0&&map.kind[neighbour]==Feature.Unknown)
                        score-=map.cell*(vision?(d<4?.26:.11):(d<4?.23:.10));
                }
                if(last==Phase.Collect)score-=.25*V.Dot(infrared,(nodes[k]-here).Unit);
                if(score<best){dest=j;next=k;best=score;}
            }
            if(dest>=0){
                if(dest==from)Scan(next,false);
                else {Route(from,dest,"前往视野边缘");peek=next;}
                return true;
            }
            if(cooling){
                int retreat=-1;
                for(int j=0;j<90;j++)if(j!=from&&done[j]&&map.kind[j]==Feature.Empty&&
                    (retreat<0||cost[j]<cost[retreat]))retreat=j;
                if(retreat>=0){Route(from,retreat,"变换视角");return true;}
                action="重新扫描";goal=-1;return false;
            }
            Array.Clear(checkedLamp,0,90);
            FrontierExhausted=last==Phase.Explore;
            action="重新扫描";goal=-1;return false;
        }
        // A corner behind us may become an isolated blind spot. Inspect
        // once from the last plate when the intervening cells are known.
        readonly bool[] cornerTried=new bool[90];
        bool ObserveCorner(int from){
            if(!vision||TightPitch||last!=Phase.Explore||map.red>=0||
               map.kind[from]!=Feature.Beacon||!map.crossed[from])return false;
            foreach(int j in new[]{0,8,81,89}){
                V ray=nodes[j]-here;
                if(map.kind[j]!=Feature.Unknown||cornerTried[j]||ray.Length>.59||ray.Length<.30||
                   Abs(Wrap(Heading(ray)-yaw))>115)continue;
                int x=j%9==0?1:-1,z=j<9?9:-9;
                if(map.kind[j+x]!=Feature.Empty||map.kind[j+z]!=Feature.Empty||
                   !map.Open(j+x+z))continue;
                cornerTried[j]=true;Scan(j,false);action="补看角落";return true;
            }
            return false;
        }
        // Preserve a decision point at a junction with two unseen exits.
        internal bool Junction(int a,int b){
            V side=(nodes[b]-nodes[a]).Rot(90);
            int left=map.Index(nodes[a]-side),right=map.Index(nodes[a]+side);
            return left>=0&&right>=0&&map.kind[left]==Feature.Unknown&&map.kind[right]==Feature.Unknown;
        }
        // A frontier is a viewpoint, not a mandatory stop. Once the image
        // resolves the next cell, carry straight on if braking is still possible.
        void ExtendView(){
            if(!Rolling||path.Count!=1||peek<0||goal<0||map.kind[goal]!=Feature.Empty||
               map.kind[peek]==Feature.Unknown||map.red>=0||last!=Phase.Explore)return;
            V leg=nodes[goal]-here;
            if(leg.Length<.02||leg.Length>.24)return;
            int from=map.Index(here);
            if(from<0)return;
            int dest=-1;
            double best=.88;
            for(int j=0;j<90;j++){
                if(map.kind[j]!=Feature.Beacon||map.crossed[j])continue;
                V to=nodes[j]-here;
                double align=V.Dot(leg.Unit,to.Unit);
                if(align<=best||to.Length>.70||to.Length<leg.Length+.12)continue;
                if(!Clear(here,nodes[j],from,j,true))continue;
                best=align;dest=j;
            }
            if(dest>=0){
                goal=dest;peek=-1;path[0]=nodes[dest];action="顺路探访";extensions++;revision++;
                return;
            }
            // Extend at most one cell at a time, with another observation
            // ahead. Never carry on past an already reachable unvisited plate.
            if(map.kind[peek]!=Feature.Empty||V.Dot(leg.Unit,(nodes[peek]-nodes[goal]).Unit)<.96)return;
            for(int j=0;j<90;j++)if(map.kind[j]==Feature.Beacon&&!map.crossed[j])return;
            int further=peek+(peek-goal);
            if(further<0||further>=90||map.kind[further]!=Feature.Unknown||
               (nodes[further]-nodes[peek]).Length>map.cell+.001||clock<cooldown[peek,further])return;
            if(!Clear(here,nodes[peek],from,peek,true))return;
            if(Policy=="junction"&&Junction(goal,peek))return;
            goal=peek;peek=further;path[0]=nodes[goal];extensions++;revision++;action="连续探路";
        }
        void Follow(){
            ExtendView();
            V to=path[0]-here;
            double dist=to.Length;
            while(path.Count>1&&dist<.010){
                path.RemoveAt(0);to=path[0]-here;dist=to.Length;
            }
            // Brake for the next corner, not every short sample of a curve.
            double end=0;
            if(path.Count>1){
                V next=path[1]-path[0];
                double align=V.Dot(to.Unit,next.Unit);
                if(TightPitch)end=next.Length<.06 ? .225 : .085;
                else if(align<.65)end=.085;
                else if(Rolling&&next.Length<.06){
                    // The curve is sampled every few centimetres. Limit lateral
                    // acceleration using the change of tangent, not sample count.
                    double sine=Sqrt(Max(0,(1-Min(1,align))*.5));
                    double radius=next.Length/Max(.01,2*sine);
                    end=Min(.43,Max(.285,Sqrt(1.7*radius)));
                }else end=next.Length<.06 ? .285 : .22;
            }
            // A 20 cm pitch leaves just 1 mm beside the long edge.
            double speed=TightPitch?Min(.74,Min(dist*17+end,Sqrt(5*dist+end*end))):
                vision?Min(.98,Min(dist*19+end,Sqrt(5.7*dist+end*end))):Min(.95,Min(dist*20+end,Sqrt(5.4*dist+end*end)));
            // Look through the imminent corner, then hold the target in view
            // during the readable approach. Do not spin back after crossing it.
            int focus=onArrival>=0&&(map.red<0||map.red==onArrival)?onArrival:goal;
            if(peek>=0&&map.kind[peek]==Feature.Unknown&&(nodes[goal]-here).Length<(vision?.49:.32))focus=peek;
            if(vision&&last==Phase.Collect&&map.red<0&&onArrival<0&&(!Directed||peek<0)&&Hint()>=0)focus=Hint();
            V aim=nodes[focus];
            double range=(aim-here).Length;
            if(range>.17){
                if(range>.65&&path.Count>1&&(!vision||onArrival<0&&last!=Phase.Collect)){
                    foreach(var point in path)if((point-here).Length>.34){aim=point;break;}
                }
                Face(aim);
            }else if(Directed&&last==Phase.Collect&&map.red==focus&&map.nextDigit>0){
                int future=Array.IndexOf(map.ids,map.nextDigit);
                if(future>=0&&future!=focus)Face(nodes[future]);
            }
            bool reading=last==Phase.Explore&&map.kind[focus]==Feature.Beacon&&map.ids[focus]==0||
                         last==Phase.Collect&&map.red==focus&&map.nextDigit<0;
            if(reading&&range>.18&&range<.53){
                double error=Abs(Wrap(Heading(aim-here)-yaw));
                // Leave time for two digit samples even after a fast approach.
                double target=vision?(error>15?.075:.40):(error>15?.055:.32);
                if(!TightPitch)speed=Min(speed,Sqrt(target*target+5.2*Max(0,range-.315)));
                else if(range<.39)speed=Min(speed,range<.325?(error>15?.045:.21):.35);
            }
            velocity=to.Unit*speed;
        }
        // After the observed press, a clear forward approach to the next
        // inspection cell can replace braking to a stop at the plate centre.
        void Depart(){
            if(!vision||TightPitch||last!=Phase.Collect||map.red>=0||path.Count!=1||
               goal<0||goal!=pressedGoal||map.kind[goal]!=Feature.Beacon||onArrival>=0||
               (path[0]-here).Length>.068)return;
            int target=Hint();
            if(target<0||target==goal||checkedLamp[target])return;
            double best=double.MaxValue;
            int dest=-1;
            for(int d=0;d<4;d++){
                int k=Adj(target,d);
                if(k<0||map.kind[k]!=Feature.Empty)continue;
                V leg=nodes[k]-here;
                if(V.Dot(leg.Unit,(path[0]-here).Unit)<.25||!Clear(here,nodes[k],goal,k,true))continue;
                // The motors keep moving toward the pad centre during the turn.
                // Check both limits of the departure instead of assuming an
                // instantaneous change of wheel speed at the trigger line.
                if(Directed&&!Clear(nodes[goal],nodes[k],goal,k,true))continue;
                double score=leg.Length+.095*(1-V.Dot(leg.Unit,(nodes[target]-nodes[k]).Unit));
                if(score<best){best=score;dest=k;}
            }
            if(dest>=0){
                goal=dest;path[0]=nodes[dest];onArrival=target;pressedGoal=-1;
                action="连续复查";revision++;
            }
        }
        // During an in-motion shortcut the old velocity decays at 3.2 m/s².
        // Reserve lateral stopping distance in addition to straight-line clearance.
        bool CanRedirect(V target,int index){
            double alignment=V.Dot((path[0]-here).Unit,(target-here).Unit);
            if(alignment<=(TightPitch ? .985 : vision ? .65 : .82))return false;
            double margin=Min(.038,Max(0,1-alignment*alignment)/6.4);
            return Clear(here,target,map.Index(here),index,true,-1,margin);
        }
        public void Drive(V pose,double heading,Phase stage,int accepted,double period,V infrared){
            clock+=Trial.Step;here=pose;yaw=heading;velocity=new V();turn=0;
            if(stage!=last||accepted!=passes){
                pressedGoal=accepted>passes?goal:-1;
                if(last==Phase.Explore&&stage==Phase.Collect){
                    path.Clear();goal=peek=-1;
                }
                last=stage;passes=accepted;Array.Clear(checkedLamp,0,90);
                look=inspect=onArrival=-1;revision++;
            }
            if(stage==Phase.Exit||pushing){
                if(!pushing)return;
                Face(here+pushAxis);
                V side=new V(pushAxis.z,-pushAxis.x);
                double error=V.Dot(pushOrigin-here,side);
                velocity=pushAxis*(Abs(pushAxis.x)>.5?.30:.43)+side*Limit(error*9,.23);
                if(stage==Phase.Exit)action="驶离棋盘";
                return;
            }
            Depart();
            // When an optical pulse has already confirmed the target, an
            // aligned approach need not stop at the inspection waypoint.
            if(path.Count>0&&(!TightPitch||path.Count==1)&&stage==Phase.Collect&&map.red>=0&&(vision?goal!=map.red:map.red==onArrival)&&
               CanRedirect(nodes[map.red],map.red)){
                goal=map.red;path.Clear();path.Add(nodes[goal]);onArrival=-1;action="接近亮灯";revision++;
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
                    if(dwell<period*.5+.085&&waiting<period+2){waiting+=.01;return;}
                    checkedLamp[inspect]=true;
                }else if(inspect<0&&map.kind[look]==Feature.Unknown){
                    Face(nodes[look]);waiting+=Trial.Step;
                    dwell=Abs(Wrap(Heading(nodes[look]-here)-yaw))<7?dwell+Trial.Step:0;
                    if(dwell<.24&&waiting<1.45)return;
                    cooldown[from,look]=clock+4;
                }
                inspect=look=-1;
            }
            if(!Plan(from,infrared))turn=100;
            else if(vision&&path.Count>0)Follow();
            else if(vision&&look>=0)Face(nodes[look]);
        }
    }
}
