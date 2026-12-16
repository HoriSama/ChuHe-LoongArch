#pragma once
#include "mapping.hpp"
// C++17, no OpenCV or Unity dependencies. Metres, seconds, clockwise degrees from +Z.
// The only absolute positions are generated here from public grid spacing.
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <vector>

namespace localization {
using namespace std;
constexpr double rad=3.14159265358979323846/180;
struct V {
    double x=0,z=0;
    V operator+(V b) const{return {x+b.x,z+b.z};}
    V operator-(V b) const{return {x-b.x,z-b.z};}
    V operator*(double k) const{return {x*k,z*k};}
    double dot(V b) const{return x*b.x+z*b.z;}
    double len() const{return sqrt(dot(*this));}
    V unit()const{return *this*(1/std::max(len(),1e-10));}
    V rot(double a) const{
        double c=cos(a*rad),s=sin(a*rad);
        return {x*c+z*s,z*c-x*s};
    }
};
enum Ink:uint8_t {None,Blue,Paint,Dark,Grey,Red,Other};
enum Status {Ok,Check,Boundary,RangeConflict,Lost,Encoder,Candidate,Fixed,Hold,NoMatch};
struct Result {
    V pos;
    double yaw=0,speed=0,bias=0,age=1e9,xx=9e-6,zz=9e-6,xz=0;
    V delta;
    double margin=0,imu=0;
    int32_t ranges=0,grids=0,reject=0,drops=0,status=0,scans=0,samples=0,station=-1;
};
static_assert(sizeof(Result)==136);
inline void require(bool ok){if(!ok)throw runtime_error("invalid localization data");}
struct Input {
    const uint8_t *p,*end;
    template<class T>T read(){
        require(size_t(end-p)>=sizeof(T));
        T v;memcpy(&v,p,sizeof(T));p+=sizeof(T);return v;
    }
    double number(){double x=read<double>();require(isfinite(x));return x;}
};
struct Image {
    int w=0,h=0;
    double height=0,cp=0,sp=0,focal=0,warp=0,pan=0;
    V front,right,eye;
    vector<uint8_t> ink;
    void view(double angle,V pos={}){
        front=V{0,1}.rot(angle);right={front.z,-front.x};eye=pos+front*.073;
    }
    void load(Input &in){
        w=in.read<int>();h=w*3/4;
        require(w>=160&&w<=1280);
        height=in.number();cp=in.number();sp=in.number();focal=in.number();warp=in.number();pan=in.number();
        require(height>0&&height<2&&abs(cp)<=1&&abs(sp)<=1&&focal>0&&focal<10000&&abs(warp)<5&&abs(pan)<1e10);
        ink.resize(w*h);
        // One class and a 13-bit run length minus one. Validate exact decoded size.
        size_t i=0;
        while(i<ink.size()){
            unsigned code=in.read<uint16_t>(),n=(code>>3)+1;
            require((code&7)<=Other&&i+n<=ink.size());
            memset(ink.data()+i,code&7,n);i+=n;
        }
    }
    Ink at(V p,double y=0) const{
        V d=p-eye;double f=front.dot(d),dy=height-y,z=cp*f+sp*dy;
        if(z<.012)return None;
        double a=right.dot(d)/z,b=(cp*dy-sp*f)/z,scale=focal;
        if(warp!=0){
            double k=warp*(a*a+b*b),u=1;
            for(int i=0;i<6;i++)u-=(u+k*u*u*u-1)/max(.25,1+3*k*u*u);
            scale*=u;
        }
        // A centre-line ray maps to an integer pixel. Stabilize the side
        // of that boundary across Mono and libm after inverse rotation.
        double x=floor(w*.5+scale*a+1e-8),r=floor(h*.5+scale*b+1e-8);
        if(!(x>=1&&x<w-1&&r>=1&&r<h-1))return None;
        return Ink(ink[int(r)*w+int(x)]);
    }
};
struct Tracker : mapping::Survey {
    Result s;
    Image cam;
    double cell=.25,clock=0,motionDt=.01;
    bool launched=false;
    int still=0,biasSamples=0,bad=0,frames=0,values=0;
    array<double,3> scores{};
    array<int64_t,4> prev{};
    array<double,8> range{},beams{};

    array<double,90> recent{};
    V point(int i)const{return {(i%9-4)*cell,(i/9-4.5)*cell};}
    int index(V p)const{
        double x=nearbyint(p.x/cell+4),z=nearbyint(p.z/cell+4.5);
        return x<0||x>8||z<0||z>9?-1:int(z)*9+int(x);
    }
    bool stone(int j)const{return kind[j]==2||kind[j]==3;}
    bool open(int j)const{return kind[j]==1||kind[j]==4;}
    static double offset(int i){return i%4==0?.099:i%2==0?.084:.113;}
    double width()const{return max(1.,4*cell+.14);}
    double height()const{return 4.5*cell+.14;}
    double turn(double wheel,double gyro,double dt,bool stopped){
        if(!(abs(gyro)<=460)){still=0;s.drops++;return wheel;}
        still=stopped&&abs(gyro)<4?min(50,still+1):0;
        if(still>0&&(!launched||still>=12)){
            s.bias+=(gyro-s.bias)/min(100,++biasSamples);return 0;
        }
        double measured=(gyro-s.bias)*dt;
        if(abs(measured-wheel)>.2){
            if(stopped)return measured;
            s.drops++;return wheel;
        }
        return .65*wheel+.35*measured;
    }
    void motion(array<int64_t,4> ticks,double gyro,double dt,double scale,bool recovery,bool canStop){
        require(dt>0&&dt<=.25&&scale>.1&&scale<3);
        motionDt=dt;double d[4];bool jump=false;
        for(int i=0;i<4;i++){
            d[i]=double(ticks[i])-double(prev[i]);jump|=abs(d[i])>2048;
        }
        prev=ticks;
        if(jump||abs(d[0]+d[1]-d[2]-d[3])>64){
            s.reject++;fill(d,d+4,0.);
            if(launched&&canStop){s.status=Encoder;recovery=true;}
        }
        double k=scale*2*(180*rad)*.030/4096;
        double wheel=(d[0]-d[1]+d[2]-d[3])*k/.143/rad,old=s.yaw;
        if(abs(gyro)<=460)s.imu+=(gyro-s.bias)*dt;
        s.yaw+=turn(wheel,gyro,dt,!d[0]&&!d[1]&&!d[2]&&!d[3]);
        s.delta=V{-d[0]+d[1]+d[2]-d[3],d[0]+d[1]+d[2]+d[3]}.rot((old+s.yaw)*.5)*k;
        s.speed=s.delta.len()/dt;
        if(!launched||recovery)return;
        s.age+=dt;
        double q=s.delta.len()*.00012+dt*1e-7;
        s.xx=min(.0025,s.xx+q);s.zz=min(.0025,s.zz+q);
        s.pos=s.pos+s.delta;
    }
    void locate(){
        for(int i=-16;i<=16;i++)for(int k=4;k<28;k++){
            V q=cam.front*(.05*k)+cam.right*(.041*i);
            Ink c=cam.at(q);
            if(c!=Grey&&c!=Blue)continue;
            values++;
            for(int a=0;a<3;a++){
                V p=point(10+3*a)+q;
                bool inside=abs(p.x)<width()&&abs(p.z)<height();
                scores[a]+=inside==(c==Blue)?1:-1;
            }
        }
        for(int i:{-1,1})for(int j:{-1,1})for(double a=.13;a<cell-.025;a+=.012){
            Ink c=cam.at({a*i,a*j});
            if(c==Paint)scores[1]+=.45;
            if(c==Blue)scores[1]-=.65;
        }
        frames++;
    }
    void commit(){
        if(frames<8||values<=100)return;
        int best=int(max_element(scores.begin(),scores.end())-scores.begin());
        for(int i=0;i<3;i++)if(best!=i&&scores[best]-scores[i]<5)return;
        launched=true;s.station=10+best*3;s.pos=point(s.station);
    }
    void correct(V n,double innovation,double sigma,bool grid){
        double u=s.xx*n.x+s.xz*n.z,v=s.xz*n.x+s.zz*n.z;
        double var=n.x*u+n.z*v+sigma*sigma;
        if(!(abs(innovation)<=min(.035,4*sqrt(var)))){s.reject++;return;}
        double e=abs(innovation)<(grid?.0016:.0006)?0:innovation;
        V shift=V{u,v}*(e/var);
        s.pos=s.pos+shift*(1/max(1.,shift.len()/.009));
        s.xx-=u*u/var;s.xz-=u*v/var;s.zz-=v*v/var;s.age=0;
        if(grid)s.grids++;else s.ranges++;
    }
    void matchRanges(bool push){
        for(int i=0;i<8;i++){
            double r=range[i];
            if(!(r>.012&&r<1.2)){if(r!=1.5)s.reject++;continue;}
            V dir=V{0,1}.rot(s.yaw+i*45),origin=s.pos+dir*offset(i);
            double first=1e9;int hit=-1;
            for(int j=0;j<90;j++)if(stone(j)){
                V q=point(j)-origin;
                double depth=q.dot(dir),disc=.01-q.dot(q)+depth*depth;
                if(depth<=0||disc<0)continue;
                double t=depth-sqrt(disc);
                if(t<first){first=t;hit=j;}
            }
            if(hit<0||abs(first-r)>.044||(push&&kind[hit]==3)){s.reject++;continue;}
            V gap=point(hit)-(origin+dir*r),normal=gap*(1/max(gap.len(),1e-10));
            if(normal.dot(dir)<.60){s.reject++;continue;}
            correct(normal,gap.len()-.10,.0045+.002*r,false);
        }
    }
    bool stripe(V mid,V axis,double &shift){
        double d=(mid-cam.eye).len();
        if(d<.13||d>.52||cam.front.dot(mid-cam.eye)<d*.78)return false;
        int first=0,last=0;
        for(int i=-21;i<=21;i++){
            Ink c=cam.at(mid+axis*(i*.002),.00015);
            if(c==Paint){
                if(i<=-20||i>=20||last)return false;
                if(!first)first=i+22;
            }else if(c==Blue){
                if(first&&!last)last=i+21;
            }else return false;
        }
        if(!first||last-first<6||last-first>12)return false;
        shift=-(first+last-44)*.001;return true;
    }
    void grid(bool x){
        V axis=x?V{1,0}:V{0,1},tangent={axis.z,axis.x};
        double offsets[270];int n=0;
        for(int i=0;i<90;i++){
            if(x?(i>=81||(i/9==4&&i%9!=0&&i%9!=8)):i%9==8)continue;
            V mid=point(i)+tangent*(cell*.5);
            if((mid-cam.eye).len()>.57)continue;
            for(int k=-1;k<=1;k++)if(stripe(mid+tangent*(k*cell*.12),axis,offsets[n]))n++;
        }
        if(n<3)return;
        sort(offsets,offsets+n);
        double center=offsets[n/2];int support=0;
        for(int j=0;j<n;j++)if(abs(offsets[j]-center)<.0035)support++;
        if(support*3<n*2){s.reject++;return;}
        correct(axis,center,.003,true);
    }
    int edgeMisses()const{
        int miss=0;
        for(int k=-3;k<=3;k++){
            int count=0;V ray=cam.front+cam.right*(k*.17);
            for(int r=0;r<14;r++){
                V p=cam.eye+ray*(.17+r*.055);
                double edge=max(abs(p.x)-width(),abs(p.z)-height());
                if(abs(edge)<.065)continue;
                Ink c=cam.at(p);
                if((edge>0&&c==Blue)||(edge<0&&c==Grey))count++;
            }
            if(count>=2)miss++;
        }
        return miss;
    }
    void remember(){
        for(int i=0;i<8;i++){
            double r=range[i];
            if(!(r>.01&&r<1.25))continue;
            V dir=V{0,1}.rot(s.yaw+45*i),end=s.pos+dir*(r+offset(i));
            int j=index(end);
            if(j<0||open(j))continue;
            V gap=point(j)-end;
            if(abs(gap.len()-.10)<.012&&dir.dot(gap)>.06)recent[j]=clock+.35;
        }
    }
    void monitor(){
        int conflict=0;
        for(int i=0;i<8;i++){
            double r=range[i];
            if(!(r>.01&&r<=1.5))continue;
            V ray=V{0,1}.rot(s.yaw+i*45);
            bool inconsistent=false;
            if(r<1.4){
                V end=s.pos+ray*(r+offset(i));
                int j=index(end);
                inconsistent=j<0||open(j)||abs((end-point(j)).len()-.10)>.038;
            }
            for(int j=0;j<90;j++){
                if(!stone(j)&&recent[j]<=clock)continue;
                V q=point(j)-s.pos;
                double depth=q.dot(ray);
                if(depth>.16&&depth<.9&&q.dot(q)-depth*depth<.0049&&r+offset(i)>depth+.04){
                    inconsistent=true;break;
                }
            }
            conflict+=inconsistent;
        }
        int edge=edgeMisses();
        bad=(conflict>=2||edge>=3||(edge&&conflict))?bad+1:0;
        if(bad>=2)s.status=edge>=3?Boundary:RangeConflict;
        else if(bad)s.status=Check;
        else if(s.age>2&&sqrt(s.xx+s.zz)>.024)s.status=Lost;
    }
    // Accumulate stationary scans in body coordinates. Keep the previous
    // candidate across sweeps, but never across two recovery attempts.
    int epoch=0,beamCount=0;
    bool candidate=false;
    V prior;
    double priorYaw=0,lastPan=0,arc=0;
    vector<V> paint,inside,outside,edges;
    void resetSweep(){
        paint.clear();inside.clear();outside.clear();edges.clear();
        beams.fill(0);beamCount=0;arc=0;
    }
    void restart(int id){
        epoch=id;bad=0;candidate=false;s.scans=s.samples=0;s.margin=0;
        recent.fill(0);resetSweep();
    }
    void capture(){
        if(beamCount){
            double step=remainder(cam.pan-lastPan,360.);
            if(step<2)return;
            if(step>45){resetSweep();return;}
            arc+=step;
        }
        lastPan=cam.pan;
        cam.view(cam.pan);
        for(int r=0;r<22;r++){
            double depth=.14+.024*r;
            int span=int(depth*.59/.004),begin=0;
            Ink last=None;
            for(int k=-span;k<=span;k++){
                Ink c=cam.at(cam.eye+cam.front*depth+cam.right*(.004*k),.00015);
                if(c==Paint&&last==Blue)begin=k+1000;
                if(c!=Paint){
                    int start=begin-1000;
                    if(c==Blue&&begin&&k-start>=3&&k-start<=15)
                        paint.push_back(cam.eye+cam.front*depth+cam.right*((start+k-1)*.002));
                    begin=0;
                }
                last=c;
            }
        }
        for(int k=-2;k<=2;k++){
            Ink prevInk=None;
            V ray=cam.front+cam.right*(k*.21);
            for(int r=0;r<20;r++){
                V p=cam.eye+ray*(.19+r*.067);Ink color=cam.at(p);
                if(color==Blue)inside.push_back(p);
                if(color==Grey){
                    outside.push_back(p);
                    if(prevInk==Blue)edges.push_back(p-ray*.0335);
                }
                prevInk=color;
            }
        }
        for(int i=0;i<8;i++)if(range[i]>=0&&range[i]<=1.5)beams[i]+=range[i];
        beamCount++;
        if(arc<350)return;
        s.scans++;s.samples=int(paint.size());
        V p;double yaw=0;
        bool found=solve(p,yaw);
        resetSweep();
        if(found&&candidate&&(p-prior).len()<.012&&abs(remainder(yaw-priorYaw,360.))<1.5){
            s.pos=(prior+p)*.5;s.yaw=priorYaw+.5*remainder(yaw-priorYaw,360.);
            s.xx=s.zz=16e-6;s.xz=0;s.age=0;bad=0;s.status=Fixed;
        }else{
            prior=p;priorYaw=yaw;candidate=found;
            s.status=s.scans>=4?Hold:found?Candidate:NoMatch;
        }
    }
    static constexpr int bins=96;
    int bin(double x)const{return (int(nearbyint(x*bins/cell))%bins+bins)%bins;}
    int peak(const int *h,double &offset)const{
        int best=0,idx=0;
        for(int i=0;i<bins;i++){
            int n=h[(i+bins-1)%bins]+h[i]+h[(i+1)%bins];
            if(n>best){idx=i;best=n;}
        }
        offset=idx*cell/bins;return best;
    }
    bool fit(double &angle,double &x,double &z)const{
        if(paint.size()<55)return false;
        int best=0;
        for(int a=0;a<90;a++){
            int hx[bins]{},hz[bins]{};
            double si=sin(a*rad),co=cos(a*rad);
            for(V p:paint){hx[bin(p.x*co+p.z*si)]++;hz[bin(p.z*co-p.x*si)]++;}
            double ox,oz;
            int nx=peak(hx,ox),nz=peak(hz,oz);
            if(min(nx,nz)<12||nx+nz<=best)continue;
            best=nx+nz;angle=a;x=ox;z=oz;
        }
        if(best<paint.size()*.32)return false;
        for(int iter=0;iter<4;iter++){
            double rx=0,rz=0,dx=0,dz=0,d2=0,dr=0;
            int nx=0,nz=0;
            for(V q:paint){
                V p=q.rot(angle);
                double a=remainder(p.x-x,cell),b=remainder(p.z-z,cell);
                if(abs(a)<.006){nx++;rx+=a;dx+=p.z;dr+=a*p.z;d2+=p.z*p.z;}
                if(abs(b)<.006){nz++;rz+=b;dz-=p.x;dr-=b*p.x;d2+=p.x*p.x;}
            }
            if(nx<15||nz<15)return false;
            double den=d2-dx*dx/nx-dz*dz/nz;
            if(den<.3)return false;
            double step=-(dr-rx*dx/nx-rz*dz/nz)/den;
            angle+=step/rad;x+=(rx+step*dx)/nx;z+=(rz+step*dz)/nz;
        }
        return true;
    }
    double score(V p,double yaw,const vector<V>&blue,const vector<V>&grey,int &hits)const{
        hits=0;int misses=0;
        double w=width(),h=height();
        for(V q:blue)if(abs(p.x+q.x)>w+.015||abs(p.z+q.z)>h+.015)misses++;
        for(V q:grey)if(abs(p.x+q.x)<w-.02&&abs(p.z+q.z)<h-.02)misses++;
        double quality=-240.*misses/(blue.size()+grey.size());
        for(int i=0;i<8;i++){
            double r=beams[i]/beamCount;
            if(!(r>.01&&r<=1.5))continue;
            V dir=V{0,1}.rot(yaw+45*i),origin=p+dir*offset(i);
            double expected=1.5;
            for(int j=0;j<90;j++)if(stone(j)){
                V d=point(j)-origin;
                double a=d.dot(dir),b=.01-d.dot(d)+a*a;
                if(a>0&&b>=0)expected=min(expected,a-sqrt(b));
            }
            if(expected<1.45&&abs(expected-r)<.024){hits++;quality+=5;}
            else if(expected+.045<r)quality-=5;
            else if(r<1.4){
                int j=index(origin+dir*r);
                if(j<0||open(j))quality-=2;
            }
        }
        if(!s.drops&&abs(remainder(yaw-s.imu,360.))<15)quality+=5;
        return quality;
    }
    bool solve(V &result,double &yaw){
        s.margin=0;
        double angle=0,x=0,z=0;
        if(inside.size()<80||!fit(angle,x,z))return false;
        double best=-1e9,second=best;
        int support=0;
        for(int k=0;k<4;k++){
            double a=angle+90*k;
            V phase=V{x,z}.rot(90*k);
            vector<V> blue=inside,grey=outside;
            for(V &v:blue)v=v.rot(a);
            for(V &v:grey)v=v.rot(a);
            for(int i=-5;i<=5;i++)for(int j=-5;j<=5;j++){
                V p={i*cell-phase.x,(j+.5)*cell-phase.z};
                int idx=index(p);
                if(idx<0||stone(idx))continue;
                int hits;
                double q=score(p,a,blue,grey,hits);
                if(q>best){second=best;best=q;support=hits;result=p;yaw=a;}
                else second=max(second,q);
            }
        }
        if(second<=-1e9)return false;
        s.margin=best-second;
        if(best<0||s.margin<3)return false;
        if(support)return true;
        if(s.drops||abs(remainder(yaw-s.imu,360.))>=15)return false;
        int vertical=0,horizontal=0;
        for(V q:edges){
            V e=result+q.rot(yaw);
            double ex=abs(e.x)-width(),ez=abs(e.z)-height();
            if(abs(ex)<.05&&ez<-.07)vertical++;
            if(abs(ez)<.05&&ex<-.07)horizontal++;
        }
        return vertical>=3&&horizontal>=3;
    }
};
// A single connection services the live trial and a separate, sequential F4 lane.
constexpr uint32_t type=92, mapType=93;
enum Op:uint8_t {Motion=1,Opening,Commit,Frame,Sweep,Blind,Init};
enum Flag:uint8_t {Fresh=1,CanStop=2,Recovering=4,Push=8,Moving=16};
struct Service {
    Tracker slots[2];
    unsigned slot=0;
    unsigned ticks=0,images=0,fixes=0,starts=0;
    Result call(Input in,bool recovering=false,bool contact=false,bool prepared=false){
        require(in.read<uint32_t>()==0x32534f50);
        slot=in.read<uint8_t>();unsigned op=in.read<uint8_t>(),flags=in.read<uint8_t>();
        require(slot<2&&op>=Motion&&op<=Init&&flags<=Fresh);
        require(in.read<uint8_t>()==0 && in.read<int32_t>()==0);
        Tracker &t=slots[slot];
        if(flags&Fresh){
            t.report(slot);
            t=Tracker{};t.cell=in.number();require(t.cell>=.19&&t.cell<=.26);
        }
        t.begin(t.out.phase);
        if(recovering)flags|=Recovering;
        if(!contact&&t.out.phase<mapping::Exit)flags|=CanStop;
        if(t.out.phase>=mapping::Push)flags|=Push;
        auto &s=t.s;s.status=Ok;
        if(op==Init){require(flags&Fresh);}
        else if(op==Motion){
            array<int64_t,4> enc;
            for(auto &v:enc)v=in.read<int64_t>();
            double gyro=in.read<double>(),dt=in.number(),scale=in.number();
            t.motion(enc,gyro,dt,scale,flags&Recovering,flags&CanStop);
            if(t.launched&&!(flags&Recovering)&&s.status!=Encoder&&!t.bad){
                int j=t.index(s.pos);
                V offset=j<0?V{}:(t.point(j)-s.pos).rot(-s.yaw);
                t.track(j,offset.x,offset.z);
            }
            ticks++;
        }else if(op==Commit){
            require(!t.launched);
            t.clock=in.number();
            t.commit();
            if(t.launched)t.note(s.station,mapping::Floor,t.clock);
            if(t.launched){starts++;printf("POSE_START slot=%u station=%d frames=%d\n",slot,s.station,t.frames);}
        }else if(op==Opening){
            require(!t.launched);
            if(!prepared)t.cam.load(in);
            t.cam.view(s.yaw+t.cam.pan,t.s.pos);t.locate();images++;
        }else{
            require(t.launched);
            t.clock=in.number();
            for(auto &v:t.range)v=in.read<double>();
            t.clearImage();
            if(op==Blind)t.matchRanges(flags&Push);
            else{
                if(!prepared)t.cam.load(in);
                images++;
                if(op==Sweep){
                    require(flags&Recovering);t.capture();
                    if(s.status==Fixed){
                        fixes++;
                        printf("POSE_FIXED scans=%d margin=%.2f x=%.5f z=%.5f yaw=%.4f\n",s.scans,s.margin,s.pos.x,s.pos.z,s.yaw);
                    }
                }else{
                    require(!(flags&Recovering));
                    t.cam.view(s.yaw+t.cam.pan,s.pos);
                    if(flags&CanStop)t.monitor();
                    if(s.status==Ok){
                        t.matchRanges(flags&Push);
                        t.remember();
                        t.cam.eye=s.pos+t.cam.front*.073;t.grid(true);t.grid(false);
                    }
                }
            }
        }
        require(in.p==in.end);
        return s;
    }
};
inline void tests(){
    Tracker t;
    for(int j=0;j<150;j++)t.motion({},1.5,.01,1,false,true);
    require(abs(t.s.bias-1.5)<1e-8&&t.s.yaw==0);
    t.frames=10;t.values=300;t.commit();require(!t.launched);
    t.scores[1]=6;t.commit();require(t.s.station==13);
    auto z=t.s.pos.z;
    t.motion({100,100,100,100},NAN,.01,1,false,true);
    require(t.s.drops==1&&abs(t.s.pos.z-z-100*2*(180*rad)*.03/1024)<1e-10);
    t.motion({3000,100,100,100},0,.01,1,false,true);require(t.s.status==Encoder);
    t.s.pos=t.point(40);t.kind[49]=2;t.range[0]=.056;t.matchRanges(false);
    require(t.s.ranges==1&&t.s.pos.z<t.point(40).z);
    t.correct({1,0},.1,.003,true);require(t.s.grids==0);
    t.correct({1,0},.002,.003,true);require(t.s.grids==1);
    t.s.pos=t.point(40);t.range[0]=.401;t.s.status=Ok;
    t.monitor();require(t.s.status==Ok);
    t.range[2]=.166;t.monitor();require(t.s.status==Check);
    t.monitor();require(t.s.status==RangeConflict);
    t.restart(1);
    for(int i=0;i<240&&t.s.status!=Hold;i++){t.cam.pan=i*7.2;t.capture();}
    require(t.s.status==Hold&&t.s.scans==4);
    bool invalid=false;
    uint8_t bad[4]{};
    try{Service{}.call({bad,bad+4});}catch(const runtime_error&){invalid=true;}
    require(invalid);
    puts("POSE_UNIT_PASS bias encoder launch TOF grid outlier conflict ambiguity protocol");
}
} // namespace localization
