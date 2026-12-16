#pragma once
#include "localization.hpp"
#include <limits>
#include <memory>

// Vision-guided navigation. World axes are fixed to the public grid.
// Only the guest's tracker, observed survey and mission inputs are available.
namespace navigation {
using localization::V;
using localization::Tracker;
using std::array;
using std::vector;
using std::min;
using std::max;
using std::abs;
inline double dot(V a,V b){return a.dot(b);}
constexpr uint32_t type=94;
enum class Policy:uint8_t { V36, Classic, Rolling, Directed, NoTransit, Junction };
enum class Action:int32_t {
    Observe, Align, Centre, PushSide, PushOut, StopCar, Approach, Flash,
    ScanView, TransitOne, ApproachLit, Visit, Recheck, FindKing, Frontier,
    Shift, Rescan, Corner, Extend, ContinueLine, DepartEarly, Leave
};

struct Planner {
    const Tracker &map;
    array<V,90> nodes{};
    array<int,90> prev{},remaining{},queue{};
    array<double,90> cost{};
    array<bool,90> done{},checkedLamp{},cornerTried{};
    array<array<double,90>,90> cooldown{};
    vector<V> path;
    Policy policy=Policy::V36;
    Action action=Action::Observe;
    int goal=-1,revision=0,curves=0,shortcuts=0;
    int peek=-1,look=-1,inspect=-1,onArrival=-1;
    int guidedViews=0,extensions=0,transitPlans=0,darkEntries=0;
    int last=mapping::Explore,passes=0,pressedGoal=-1;
    V velocity,here,pushAxis,pushOrigin;
    double turn=0,dwell=0,waiting=0,clock=0,yaw=0;
    bool cooling=false,pushing=false,FrontierExhausted=false,DarkUsed=false;
    static constexpr double halfW=.084,halfL=.099,epsilon=.003,stepTime=.01;

    explicit Planner(const Tracker &tracker):map(tracker){
        for(int i=0;i<90;i++)nodes[i]=map.point(i);
    }
    static int field(uint8_t v){return v==mapping::missing?-1:v;}
    int expected()const{return field(map.out.expected);}
    int nextDigit()const{return field(map.out.next);}
    int red()const{return field(map.out.red);}
    int kingNode()const{return field(map.out.king);}
    bool open(int j)const{return j>=0&&j<90&&map.open(j);}
    bool crossed(int j)const{return map.out.flags[j]&8;}
    bool visible(int j)const{return map.out.flags[j]&16;}
    bool TightPitch()const{return map.cell<.225;}
    bool Directed()const{return policy!=Policy::Classic&&policy!=Policy::Rolling;}
    bool Rolling()const{return !TightPitch()&&policy!=Policy::Classic&&policy!=Policy::Directed;}
    bool AvoidPad(int j)const{return last==mapping::Collect&&map.kind[j]==mapping::Beacon;}
    // The illuminated digit predicts a location, never permission to cross it.
    int Hint(){
        return expected()>0?map.owner(expected()):-1;
    }
    // If exactly one observed plate has no number, inspect it first.
    // This is a search hypothesis, never a substitute for a red pulse.
    int Candidate(){
        if(red()>=0)return red();
        int lamp=Hint();
        if(lamp>=0||expected()<=0)return lamp;
        for(int j=0;j<90;j++){
            if(map.kind[j]!=mapping::Beacon||map.out.ids[j]!=0||checkedLamp[j])continue;
            if(lamp>=0)return -1;
            lamp=j;
        }
        return lamp;
    }
    // Require a reachable backing cell and a fully observed clear lane to an edge.
    // Prefer fewer contacts and shorter pushes over a short drive to the backing cell.
    bool PlanPush(int from){
        int king=kingNode(),stand=-1;
        double best=std::numeric_limits<double>::max();
        for(int d=0;d<4;d++){
            int back=Adj(king,(d+2)%4);
            if(back<0||!done[back]||!open(back))continue;
            int steps=0,j=Adj(king,d);
            while(j>=0&&open(j)){steps++;j=Adj(j,d);}
            if(j>=0)continue;
            double score=steps*100+cost[back];
            if(score>=best)continue;
            best=score;stand=back;
        }
        if(stand<0)return false;
        if(from!=stand){Route(from,stand,Action::Align);return true;}
        pushOrigin=nodes[king];
        pushAxis=(pushOrigin-nodes[stand]).unit();
        if((here-nodes[stand]).len()>.008){
            goal=stand;path.push_back(nodes[stand]);action=Action::Centre;revision++;return true;
        }
        pushing=true;goal=king;action=abs(pushAxis.x)>.5?Action::PushSide:Action::PushOut;revision++;
        return true;
    }
    // Called once on entry, never on a camera flash, stop or replan.
    void Contact(bool confirmedLit){
        DarkUsed=!confirmedLit;
        if(!confirmedLit)darkEntries++;
    }
    void CancelRoute(){
        Stop();peek=onArrival=-1;waiting=dwell=0;
        checkedLamp.fill(false);
        FrontierExhausted=false;
    }
    void Stop(){path.clear();look=inspect=goal=-1;velocity=V{};turn=0;action=Action::StopCar;revision++;}
    static double Heading(V v){return atan2(v.x,v.z)/localization::rad;}
    static double Wrap(double a){return a-360*floor((a+180)/360);}
    static double Limit(double v,double m){return max(-m,min(m,v));}
    bool Face(V target){
        double err=Wrap(Heading(target-here)-yaw);
        turn=abs(err)<.55?0:Limit(15*err,min(220.,sqrt(abs(err)*1900)));
        return abs(err)<2;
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
    void EstimateRemaining(){
        remaining.fill(0);
        if(last!=mapping::Explore)return;
        int head=0,tail=0;
        for(int j=0;j<90;j++)if(map.kind[j]==mapping::Beacon&&!crossed(j)&&!done[j]){
            queue[tail++]=j;remaining[j]=1;
        }
        if(tail==0)return;
        while(head<tail){
            int j=queue[head++];
            for(int d=0;d<4;d++){
                int k=Adj(j,d);
                if(k<0||remaining[k]!=0)continue;
                int f=map.kind[k];
                if(f!=mapping::Floor&&f!=mapping::Beacon&&f!=mapping::Unknown)continue;
                queue[tail++]=k;remaining[k]=remaining[j]+1;
            }
        }
        for(int j=0;j<90;j++)if(remaining[j]==0)remaining[j]=90;
    }
    int Missing(int j){
        int best=-1;double da=std::numeric_limits<double>::max();
        for(int d=0;d<4;d++){
            int k=Adj(j,d);
            if(k<0||map.kind[k]!=mapping::Unknown)continue;
            if(clock<cooldown[j][k]){cooling=true;continue;}
            double a=abs(Wrap(d*90-yaw))+200*remaining[k];
            if(a<da){da=a;best=k;}
        }
        return best;
    }
    // The mecanum base keeps its heading. Only the camera turns.
    // The swept footprint is the convex hull of the start/end boxes.
    static double BoxDistance(V p){
        double x=max(0.,abs(p.x)-halfW),z=max(0.,abs(p.z)-halfL);
        return sqrt(x*x+z*z);
    }
    static double SweepGap(V a,V b,V p){
        V v=b-a,w=p-a;
        double best=min(BoxDistance(w),BoxDistance(p-b));
        if(best<=0||v.len()<1e-9)return best;
        // A segment intersects the box iff projections overlap on X, Z
        // and its normal. Outside, the nearest feature is an endpoint
        // against a face, or a corner against the segment.
        if(abs(2*w.x-v.x)<=2*halfW+abs(v.x)&&
           abs(2*w.z-v.z)<=2*halfL+abs(v.z)&&
           abs(w.x*v.z-w.z*v.x)<=halfW*abs(v.z)+halfL*abs(v.x))return 0;
        for(int i=-1;i<=1;i+=2)for(int k=-1;k<=1;k+=2)
            best=min(best,Gap(a,b,p+V{i*halfW,k*halfL}));
        return best;
    }
    static double Gap(V a,V b,V p){
        V v=b-a,w=p-a;
        double t=max(0.,min(1.,dot(v,w)/max(1e-12,dot(v,v))));
        return (w-v*t).len();
    }
    // A single grid diagonal crosses the perpendicular segment between
    // its two flank cells at the midpoint. Compare free span with the
    // body's projection on that normal, not the wheel track.
    static bool FitsSlot(V centres,double halfWidth,double halfLength,double margin){
        double gap=centres.len()-.20;
        if(gap<=.050000001)return false;
        V n=centres.unit();
        return gap>=2*(abs(n.x)*halfWidth+abs(n.z)*halfLength+margin);
    }
    bool Clear(V a,V b,int from,int to,bool strict=false,int via=-1,double margin=0){
        // Obstacles are 100 mm radius. Even the narrow side of this car
        // cannot fit in a prohibited <=50 mm slot. Unknown cells are solid.
        double buffer=min((strict?.011:.006)+margin,max(0.,map.cell-halfL-.1005));
        for(int j=0;j<90;j++){
            int k=map.kind[j];
            if(k==mapping::Floor)continue;
            if(k==mapping::Beacon&&(j==from||j==to||j==via||!AvoidPad(j)))continue;
            V p=nodes[j];
            if(p.x<min(a.x,b.x)-.25||p.x>max(a.x,b.x)+.25||
               p.z<min(a.z,b.z)-.25||p.z>max(a.z,b.z)+.25)continue;
            if(k==mapping::Beacon){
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
                if(!open(k)||done[k])continue;
                double c=best+map.cell*(d>=4?1.414214:1);
                if(c>=cost[k])continue;
                if(d>=4){
                    // The two flanking nodes are the closest obstacles on a
                    // one-cell diagonal. Longer lines are checked in Route.
                    int left=Adj(j,d-4),right=Adj(j,(d-3)%4);
                    if(!open(left)&&!open(right)&&
                       !FitsSlot(nodes[left]-nodes[right],halfW,halfL,0))continue;
                    if(!Clear(nodes[j],nodes[k],j,k,true))continue;
                }
                cost[k]=c;prev[k]=j;
            }
        }
    }
    void Route(int start,int end,Action why){
        peek=-1;goal=end;action=why;revision++;
        vector<int> raw;
        for(int j=end;j!=start;j=prev[j]){
            localization::require(j>=0&&j<90&&raw.size()<90);
            raw.push_back(j);
        }
        std::reverse(raw.begin(),raw.end());
        vector<V> bends{here};
        int from=start;
        for(int k=0;k<int(raw.size());){
            int next=int(raw.size())-1;
            V origin=bends.back();
            while(next>k&&!Clear(origin,nodes[raw[next]],from,raw[next],true))next--;
            V step=nodes[raw[next]]-nodes[from];
            if(abs(step.x)>.02&&abs(step.z)>.02)shortcuts++;
            from=raw[next];bends.push_back(nodes[from]);k=next+1;
        }
        for(int k=1;k+1<int(bends.size());k++){
            V mid=bends[k],a=mid+(bends[k-1]-mid).unit()*.096,b=mid+(bends[k+1]-mid).unit()*.096;
            vector<V> curve{a};bool safe=true;
            for(int m=1;m<=7;m++){
                double f=m/7.0;V p=a*((1-f)*(1-f))+mid*(2*f*(1-f))+b*(f*f);
                if(!Clear(curve[m-1],p,start,end,true)){safe=false;break;}
                curve.push_back(p);
            }
            if(safe){path.insert(path.end(),curve.begin(),curve.end());curves++;}else path.push_back(mid);
        }
        if(end!=start)path.push_back(nodes[end]);
    }
    // Work backwards from the predicted lamp when its neighbours are cut
    // off. Only the observation ranking can see through unknown cells.
    // The actual route ends on a reachable, surveyed empty square.
    bool OpenApproach(int from,int lamp){
        if(lamp<0||checkedLamp[lamp]||map.kind[lamp]!=mapping::Beacon)return false;
        for(int d=0;d<4;d++){
            int k=Adj(lamp,d);
            if(k>=0&&done[k]&&map.kind[k]==mapping::Floor)return false;
        }
        remaining.fill(0);
        int head=0,tail=0;
        queue[tail++]=lamp;remaining[lamp]=1;
        while(head<tail){
            int j=queue[head++];
            for(int d=0;d<4;d++){
                int k=Adj(j,d);
                if(k<0||remaining[k]!=0)continue;
                if(map.kind[k]!=mapping::Floor&&map.kind[k]!=mapping::Unknown)continue;
                queue[tail++]=k;remaining[k]=remaining[j]+1;
            }
        }
        double best=std::numeric_limits<double>::max();
        int dest=-1,view=-1;
        for(int j=0;j<90;j++){
            if(!done[j]||(j!=from&&map.kind[j]!=mapping::Floor))continue;
            for(int d=0;d<4;d++){
                int k=Adj(j,d);
                if(k<0||map.kind[k]!=mapping::Unknown||remaining[k]==0||clock<cooldown[j][k])continue;
                double rotation=abs(Wrap(d*90-yaw))/220;
                double rank=cost[j]+map.cell*remaining[k]+.14*max(0.,rotation-cost[j]/.85);
                if(rank<best){best=rank;dest=j;view=k;}
            }
        }
        if(dest<0)return false;
        if(dest==from)Scan(view,false);
        else {Route(from,dest,Action::Approach);peek=view;}
        guidedViews++;
        return true;
    }
    void Scan(int target,bool test){
        look=target;inspect=test?target:-1;dwell=waiting=0;revision++;
        goal=target;action=test?Action::Flash:Action::ScanView;
    }
    // Optional single straight transit. Compare with the best ordinary
    // grid route. Never relax the search graph or a second segment.
    bool Transit(int from){
        if(!Directed()||policy==Policy::NoTransit||TightPitch()||DarkUsed||passes==0||last!=mapping::Collect||
           (nodes[from]-here).len()>.012)return false;
        int target=red()>=0?red():Hint();
        if(target<0||target==from||checkedLamp[target]||map.kind[target]!=mapping::Beacon)return false;
        bool lit=red()==target;
        int n=lit?1:4;
        double best=1e5;
        for(int d=0;d<n;d++){
            int k=lit?target:Adj(target,d);
            if(k>=0&&(lit||map.kind[k]==mapping::Floor))best=min(best,cost[k]);
        }
        best-=.12;
        int dest=-1;
        for(int d=0;d<n;d++){
            int k=lit?target:Adj(target,d);
            if(k<0||(!lit&&map.kind[k]!=mapping::Floor))continue;
            double length=(nodes[k]-here).len();
            if(length>=best)continue;
            for(int j=0;j<90;j++){
                if(j==from||j==target||map.kind[j]!=mapping::Beacon||
                   Gap(here,nodes[k],nodes[j])>.05)continue;
                if(!Clear(here,nodes[k],from,k,true,j))continue;
                best=length;dest=k;break;
            }
        }
        if(dest<0)return false;
        peek=-1;goal=dest;onArrival=lit?-1:target;
        path.push_back(nodes[goal]);action=Action::TransitOne;revision++;transitPlans++;
        return true;
    }
    bool Plan(int from,V infrared){
        FrontierExhausted=false;cooling=false;
        if(policy==Policy::Junction&&ObserveCorner(from))return true;
        Search(from);
        if(Transit(from))return true;
        if(last==mapping::Collect&&red()>=0&&from!=red()&&done[red()]){
            Route(from,red(),Action::ApproachLit);return true;
        }
        if(last==mapping::Push&&kingNode()>=0&&PlanPush(from))return true;
        int dest=-1,next=-1;double best=1e5;
        if(last==mapping::Explore){
            for(int j=0;j<90;j++)if(j!=from&&done[j]&&map.kind[j]==mapping::Beacon&&!crossed(j)){
                double score=cost[j]+.0008*abs(Wrap(Heading(nodes[j]-here)-yaw));
                // Prefer an approach that also opens new sight lines.
                for(int d=0;d<8;d++){
                    int n=Adj(j,d);
                    if(n>=0&&map.kind[n]==mapping::Unknown)score-=.026;
                }
                if(score<best){best=score;dest=j;}
            }
            if(dest>=0){Route(from,dest,Action::Visit);return true;}
        }
        if(last==mapping::Collect){
            if(Directed()&&OpenApproach(from,Candidate()))return true;
            // IR only changes the inspection order. A measured red pulse is
            // required before driving over a plate, including repeated targets.
            for(int j=0;j<90;j++){
                if(map.kind[j]!=mapping::Beacon||checkedLamp[j]||(red()>=0&&j!=red()))continue;
                for(int d=0;d<4;d++){
                    int k=Adj(j,d);
                    if(k<0||!done[k]||map.kind[k]!=mapping::Floor)continue;
                    double c=cost[k]-.65*dot(infrared,(nodes[j]-here).unit());
                    if(k!=from){
                        V incoming=(nodes[k]-nodes[prev[k]]).unit();
                        c+=.095*(1-dot(incoming,(nodes[j]-nodes[k]).unit()));
                    }
                    c+=.00065*abs(Wrap(Heading(nodes[j]-nodes[k])-yaw));
                    if(expected()>0){
                        if(map.out.ids[j]==expected())c-=30;
                        else if(map.out.ids[j]!=0)c+=3;
                    }
                    if(c<best){dest=k;next=j;best=c;}
                }
            }
            if(dest>=0){
                if(dest==from)Scan(next,true);
                else{Route(from,dest,Action::Recheck);onArrival=next;}
                return true;
            }
        }
        // Both palaces are candidates. Never infer which contains
        // the king. Prefer an observation position along a known corridor.
        if(last==mapping::Push&&kingNode()<0){
            for(int target:{4,85,13,76}){
                if(map.kind[target]!=mapping::Unknown)continue;
                for(int d=0;d<4;d++){
                    int j=Adj(target,d);
                    if(j<0||!done[j]||cost[j]>=best)continue;
                    if(clock<cooldown[j][target]){cooling=true;continue;}
                    best=cost[j];dest=j;next=target;
                }
            }
            if(dest>=0){
                if(dest==from)Scan(next,false);
                else Route(from,dest,Action::FindKing);
                return true;
            }
        }
        EstimateRemaining();
        for(int j=0;j<90;j++){
            if(!done[j]||(AvoidPad(j)&&j!=from))continue;
            int k=Missing(j);
            if(k<0)continue;
            // Charge only the camera rotation that cannot overlap the drive.
            double rotate=abs(Wrap(Heading(nodes[k]-nodes[j])-yaw))/220;
            double score=cost[j]+.86*map.cell*remaining[k]+.12*max(0.,rotate-cost[j]/.85);
            for(int d=0;d<8;d++){
                int neighbour=Adj(j,d);
                if(neighbour>=0&&map.kind[neighbour]==mapping::Unknown)
                    score-=map.cell*(d<4?.26:.11);
            }
            if(last==mapping::Collect)score-=.25*dot(infrared,(nodes[k]-here).unit());
            if(score<best){dest=j;next=k;best=score;}
        }
        if(dest>=0){
            if(dest==from)Scan(next,false);
            else {Route(from,dest,Action::Frontier);peek=next;}
            return true;
        }
        if(cooling){
            int retreat=-1;
            for(int j=0;j<90;j++)if(j!=from&&done[j]&&map.kind[j]==mapping::Floor&&
                (retreat<0||cost[j]<cost[retreat]))retreat=j;
            if(retreat>=0){Route(from,retreat,Action::Shift);return true;}
            action=Action::Rescan;goal=-1;return false;
        }
        checkedLamp.fill(false);
        FrontierExhausted=last==mapping::Explore;
        action=Action::Rescan;goal=-1;return false;
    }
    // A corner behind us may become an isolated blind spot. Inspect
    // once from the last plate when the intervening cells are known.
    bool ObserveCorner(int from){
        if(TightPitch()||last!=mapping::Explore||red()>=0||
           map.kind[from]!=mapping::Beacon||!crossed(from))return false;
        for(int j:{0,8,81,89}){
            V ray=nodes[j]-here;
            if(map.kind[j]!=mapping::Unknown||cornerTried[j]||ray.len()>.59||ray.len()<.30||
               abs(Wrap(Heading(ray)-yaw))>115)continue;
            int x=j%9==0?1:-1,z=j<9?9:-9;
            if(map.kind[j+x]!=mapping::Floor||map.kind[j+z]!=mapping::Floor||
               !open(j+x+z))continue;
            cornerTried[j]=true;Scan(j,false);action=Action::Corner;return true;
        }
        return false;
    }
    // Preserve a decision point at a junction with two unseen exits.
    bool Junction(int a,int b){
        V side=(nodes[b]-nodes[a]).rot(90);
        int left=map.index(nodes[a]-side),right=map.index(nodes[a]+side);
        return left>=0&&right>=0&&map.kind[left]==mapping::Unknown&&map.kind[right]==mapping::Unknown;
    }
    // A frontier is a viewpoint, not a mandatory stop. Once the image
    // resolves the next cell, carry straight on if braking is still possible.
    void ExtendView(){
        if(!Rolling()||path.size()!=1||peek<0||goal<0||map.kind[goal]!=mapping::Floor||
           map.kind[peek]==mapping::Unknown||red()>=0||last!=mapping::Explore)return;
        V leg=nodes[goal]-here;
        if(leg.len()<.02||leg.len()>.24)return;
        int from=map.index(here);
        if(from<0)return;
        int dest=-1;
        double best=.88;
        for(int j=0;j<90;j++){
            if(map.kind[j]!=mapping::Beacon||crossed(j))continue;
            V to=nodes[j]-here;
            double align=dot(leg.unit(),to.unit());
            if(align<=best||to.len()>.70||to.len()<leg.len()+.12)continue;
            if(!Clear(here,nodes[j],from,j,true))continue;
            best=align;dest=j;
        }
        if(dest>=0){
            goal=dest;peek=-1;path[0]=nodes[dest];action=Action::Extend;extensions++;revision++;
            return;
        }
        // Extend at most one cell at a time, with another observation
        // ahead. Never carry on past an already reachable unvisited plate.
        if(map.kind[peek]!=mapping::Floor||dot(leg.unit(),(nodes[peek]-nodes[goal]).unit())<.96)return;
        for(int j=0;j<90;j++)if(map.kind[j]==mapping::Beacon&&!crossed(j))return;
        int further=peek+(peek-goal);
        if(further<0||further>=90||map.kind[further]!=mapping::Unknown||
           (nodes[further]-nodes[peek]).len()>map.cell+.001||clock<cooldown[peek][further])return;
        if(!Clear(here,nodes[peek],from,peek,true))return;
        if(policy==Policy::Junction&&Junction(goal,peek))return;
        goal=peek;peek=further;path[0]=nodes[goal];extensions++;revision++;action=Action::ContinueLine;
    }
    void Follow(){
        ExtendView();
        V to=path[0]-here;
        double dist=to.len();
        while(path.size()>1&&dist<.010){
            path.erase(path.begin());to=path[0]-here;dist=to.len();
        }
        // Brake for the next corner, not every short sample of a curve.
        double end=0;
        if(path.size()>1){
            V next=path[1]-path[0];
            double align=dot(to.unit(),next.unit());
            if(TightPitch())end=next.len()<.06 ? .225 : .085;
            else if(align<.65)end=.085;
            else if(Rolling()&&next.len()<.06){
                // The curve is sampled every few centimetres. Limit lateral
                // acceleration using the change of tangent, not sample count.
                double sine=sqrt(max(0.,(1-min(1.,align))*.5));
                double radius=next.len()/max(.01,2*sine);
                end=min(.43,max(.285,sqrt(1.7*radius)));
            }else end=next.len()<.06 ? .285 : .22;
        }
        // A 20 cm pitch leaves just 1 mm beside the long edge.
        double speed=TightPitch()?min(.74,min(dist*17+end,sqrt(5*dist+end*end))):
            min(.98,min(dist*19+end,sqrt(5.7*dist+end*end)));
        // Look through the imminent corner, then hold the target in view
        // during the readable approach. Do not spin back after crossing it.
        int focus=onArrival>=0&&(red()<0||red()==onArrival)?onArrival:goal;
        if(peek>=0&&map.kind[peek]==mapping::Unknown&&(nodes[goal]-here).len()<.49)focus=peek;
        if(last==mapping::Collect&&red()<0&&onArrival<0&&(!Directed()||peek<0)&&Hint()>=0)focus=Hint();
        V aim=nodes[focus];
        double range=(aim-here).len();
        if(range>.17){
            if(range>.65&&path.size()>1&&(onArrival<0&&last!=mapping::Collect)){
                for(V point:path)if((point-here).len()>.34){aim=point;break;}
            }
            Face(aim);
        }else if(Directed()&&last==mapping::Collect&&red()==focus&&nextDigit()>0){
            int future=map.owner(nextDigit());
            if(future>=0&&future!=focus)Face(nodes[future]);
        }
        bool reading=(last==mapping::Explore&&map.kind[focus]==mapping::Beacon&&map.out.ids[focus]==0)||
                     (last==mapping::Collect&&red()==focus&&nextDigit()<0);
        if(reading&&range>.18&&range<.53){
            double error=abs(Wrap(Heading(aim-here)-yaw));
            // Leave time for two digit samples even after a fast approach.
            double target=error>15?.075:.40;
            if(!TightPitch())speed=min(speed,sqrt(target*target+5.2*max(0.,range-.315)));
            else if(range<.39)speed=min(speed,range<.325?(error>15?.045:.21):.35);
        }
        velocity=to.unit()*speed;
    }
    // After the observed press, a clear forward approach to the next
    // inspection cell can replace braking to a stop at the plate centre.
    void Depart(){
        if(TightPitch()||last!=mapping::Collect||red()>=0||path.size()!=1||
           goal<0||goal!=pressedGoal||map.kind[goal]!=mapping::Beacon||onArrival>=0||
           (path[0]-here).len()>.068)return;
        int target=Hint();
        if(target<0||target==goal||checkedLamp[target])return;
        double best=std::numeric_limits<double>::max();
        int dest=-1;
        for(int d=0;d<4;d++){
            int k=Adj(target,d);
            if(k<0||map.kind[k]!=mapping::Floor)continue;
            V leg=nodes[k]-here;
            if(dot(leg.unit(),(path[0]-here).unit())<.25||!Clear(here,nodes[k],goal,k,true))continue;
            // The motors keep moving toward the pad centre during the turn.
            // Check both limits of the departure instead of assuming an
            // instantaneous change of wheel speed at the trigger line.
            if(Directed()&&!Clear(nodes[goal],nodes[k],goal,k,true))continue;
            double score=leg.len()+.095*(1-dot(leg.unit(),(nodes[target]-nodes[k]).unit()));
            if(score<best){best=score;dest=k;}
        }
        if(dest>=0){
            goal=dest;path[0]=nodes[dest];onArrival=target;pressedGoal=-1;
            action=Action::DepartEarly;revision++;
        }
    }
    // Match Navigator.CanRedirect. Bound lateral drift during a moving retarget.
    bool CanRedirect(V target,int index){
        double alignment=dot((path[0]-here).unit(),(target-here).unit());
        if(alignment<=(TightPitch() ? .985 : .65))return false;
        double margin=min(.038,max(0.,1-alignment*alignment)/6.4);
        return Clear(here,target,map.index(here),index,true,-1,margin);
    }
    void Drive(V pose,double heading,int stage,int accepted,double period,V infrared){
        clock+=stepTime;here=pose;yaw=heading;velocity=V{};turn=0;
        if(stage!=last||accepted!=passes){
            pressedGoal=accepted>passes?goal:-1;
            if(last==mapping::Explore&&stage==mapping::Collect){
                path.clear();goal=peek=-1;
            }
            last=stage;passes=accepted;checkedLamp.fill(false);
            look=inspect=onArrival=-1;revision++;
        }
        if(stage==mapping::Exit||pushing){
            if(!pushing)return;
            Face(here+pushAxis);
            V side=V{pushAxis.z,-pushAxis.x};
            double error=dot(pushOrigin-here,side);
            velocity=pushAxis*(abs(pushAxis.x)>.5?.30:.43)+side*Limit(error*9,.23);
            if(stage==mapping::Exit)action=Action::Leave;
            return;
        }
        Depart();
        // When an optical pulse has already confirmed the target, an
        // aligned approach need not stop at the inspection waypoint.
        if(path.size()>0&&(!TightPitch()||path.size()==1)&&stage==mapping::Collect&&red()>=0&&goal!=red()&&
           CanRedirect(nodes[red()],red())){
            goal=red();path.clear();path.push_back(nodes[goal]);onArrival=-1;action=Action::ApproachLit;revision++;
        }
        if(path.size()>0){
            if(path.size()!=1||(path[0]-here).len()>epsilon){Follow();return;}
            path.clear();goal=-1;
            if(onArrival>=0&&red()<0)Scan(onArrival,true);
            onArrival=-1;
        }
        int from=map.index(pose);
        if(from<0)return;
        if(look>=0){
            if(inspect>=0&&red()<0){
                if(Face(nodes[inspect])&&visible(inspect))dwell+=.01;
                else dwell=0;
                if(dwell<period*.5+.085&&waiting<period+2){waiting+=.01;return;}
                checkedLamp[inspect]=true;
            }else if(inspect<0&&map.kind[look]==mapping::Unknown){
                Face(nodes[look]);waiting+=stepTime;
                dwell=abs(Wrap(Heading(nodes[look]-here)-yaw))<7?dwell+stepTime:0;
                if(dwell<.24&&waiting<1.45)return;
                cooldown[from][look]=clock+4;
            }
            inspect=look=-1;
        }
        if(!Plan(from,infrared))turn=100;
        else if(path.size()>0)Follow();
        else if(look>=0)Face(nodes[look]);
    }
};

// PLN1 contains mission mode and measured camera/IR inputs. Neither pose,
// goal, map, route nor requested velocity can be provided by the caller.
struct Output {
    V body;
    double panRate;
    V pushAxis;
    Action action;
    int32_t goal,revision,curves,shortcuts,guided,extensions,transits,dark,flags;
};
static_assert(sizeof(Output)==80&&sizeof(V)==16);
constexpr size_t maxPoints=720;
struct Service {
    std::unique_ptr<Planner> routes[2];
    int epoch[2]{};
    bool blocked[2]{};
    unsigned steps=0,decisions=0,transits=0,departures=0,pushes=0,sidePushes=0,resets=0,cancels=0;
    void update(unsigned slot,Tracker &t,bool fresh,bool recovering){
        if(fresh){
            routes[slot]=std::make_unique<Planner>(t);
            epoch[slot]=0;resets++;
        }
        localization::require(bool(routes[slot]));
        auto &p=*routes[slot];
        if(t.epoch!=epoch[slot]){
            epoch[slot]=t.epoch;p.CancelRoute();cancels++;
        }
        if(t.out.contact!=mapping::None)p.Contact(t.out.contact==mapping::Lit);
        if(t.s.status==localization::Fixed)p.revision++;
        blocked[slot]=(recovering&&t.s.status!=localization::Fixed)||t.bad||
                      t.s.status==localization::Lost||t.s.status==localization::Encoder;
    }
    Output drive(localization::Input in,const vector<V>* &points){
        using localization::require;
        require(in.read<uint32_t>()==0x314e4c50);
        unsigned slot=in.read<uint8_t>(),reserved=in.read<uint8_t>(),policy=in.read<uint8_t>();
        require(slot<2&&!reserved&&policy<=5&&in.read<uint8_t>()==0);
        double pan=in.number(),period=in.number();
        V ir{in.number(),in.number()};
        require(in.p==in.end&&routes[slot]&&!blocked[slot]&&abs(pan)<1e10&&
                period>0&&period<=10&&ir.len()<1.00001);
        auto &p=*routes[slot];
        const auto &t=p.map;
        require(t.launched);
        int oldRevision=p.revision,oldTransits=p.transitPlans;
        bool wasPushing=p.pushing;
        p.policy=Policy(policy);
        p.Drive(t.s.pos,t.s.yaw+pan,int(t.out.phase),t.out.accepted,period,ir);
        require(p.path.size()<=maxPoints&&p.goal>=-1&&p.goal<90&&
                p.velocity.len()<=1.01&&abs(p.turn)<=220.001);
        steps++;
        if(p.revision!=oldRevision){
            decisions++;
            if(p.action==Action::DepartEarly)departures++;
        }
        transits+=p.transitPlans-oldTransits;
        if(!wasPushing&&p.pushing){
            pushes++;
            if(abs(p.pushAxis.x)>.5)sidePushes++;
        }
        points=&p.path;
        return {p.velocity.rot(-t.s.yaw),p.turn,p.pushAxis,p.action,p.goal,p.revision,
                p.curves,p.shortcuts,p.guidedViews,p.extensions,p.transitPlans,p.darkEntries,
                (p.DarkUsed?1:0)|(p.pushing?2:0)|(p.FrontierExhausted?4:0)};
    }
    void report()const{
        std::printf("PLAN_EXIT steps=%u decisions=%u transits=%u departures=%u pushes=%u side=%u resets=%u cancels=%u\n",
            steps,decisions,transits,departures,pushes,sidePushes,resets,cancels);
    }
};
inline void tests(){
    int testIndex=0;
    auto require=[&](bool ok){
        ++testIndex;
        if(!ok){std::printf("PLAN_TEST_FAIL case=%d\n",testIndex);throw std::runtime_error("planner test");}
    };
    Tracker t;
    t.cell=.25;
    for(int j=0;j<90;j++)t.note(j,mapping::Floor,0);
    for(int j:{39,40,41})t.note(j,mapping::Beacon,0);
    Planner p(t);
    p.Drive(t.point(38),90,mapping::Explore,0,.4,{});
    require(p.goal==39&&p.velocity.x>0);
    require(p.Clear(t.point(38),t.point(42),38,42,true));
    p.CancelRoute();
    t.out.red=41;
    p.Drive(t.point(38),90,mapping::Collect,1,.4,{});
    require(!p.Clear(t.point(38),t.point(41),38,41,true,39)&&p.transitPlans==0);
    p.CancelRoute();
    t.note(40,mapping::Floor,0);
    p.Drive(t.point(38),90,mapping::Collect,1,.4,{});
    if(p.transitPlans!=1)std::printf("PLAN_TEST transit=%d goal=%d cost=%.4f\n",p.transitPlans,p.goal,p.cost[41]);
    require(p.transitPlans==1&&p.goal==41);
    p.Contact(false);p.CancelRoute();
    p.Drive(t.point(38),90,mapping::Collect,1,.4,{});
    require(p.DarkUsed&&p.transitPlans==1);
    p.Contact(true);require(!p.DarkUsed);
    t.out.red=mapping::missing;
    t.note(13,mapping::Black,0);t.note(4,mapping::White,0);t.note(22,mapping::White,0);
    Planner push(t);
    push.Drive(t.point(12),0,mapping::Push,2,.4,{});
    // The first tick selects the push axis. The next tick engages the drive.
    require(push.pushing&&push.pushAxis.x>.99&&push.velocity.len()==0);
    push.Drive(t.point(12),0,mapping::Push,2,.4,{});
    require(push.velocity.x>0&&abs(push.velocity.z)<1e-10);
    require(!push.Clear(t.point(3),t.point(5),3,5,true));
    require(!Planner::FitsSlot({.25,0},.084,.099,0));
    t.note(14,mapping::White,0);
    Planner boxed(t);
    boxed.Drive(t.point(12),0,mapping::Push,2,.4,{});
    require(!boxed.pushing);
    Tracker bend;
    bend.cell=.25;
    for(int j=0;j<90;j++)bend.note(j,j==4?mapping::Black:mapping::Floor,0);
    Planner corner(bend);
    corner.here={.425,-1.126};
    corner.path.push_back(bend.point(5));
    require(corner.Clear(corner.here,bend.point(36),6,36,true));
    require(!corner.CanRedirect(bend.point(36),36));
    puts("PLAN_UNIT_PASS explore diagonal clearance one-dark two-dark recovery side-push blocked");
}
} // namespace navigation
