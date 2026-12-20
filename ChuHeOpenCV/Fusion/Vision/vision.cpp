// Public grid dimensions and observed feature classes only. No judge or true pose.
#include "mission.hpp" 
#include <opencv2/core.hpp>
#include <opencv2/imgproc.hpp>
#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <array>
#include <vector>
#include <chrono>
#include <stdexcept>
#include <cstdint>
#include <arpa/inet.h>
#include <unistd.h>
#include <netinet/tcp.h>
#if defined(CHUHE_LOONGOS452) && CV_VERSION_MINOR >= 10
// The LoongOS 4.5.2 library exports the original six-argument overload.
namespace cv {void GaussianBlur(InputArray,OutputArray,Size,double,double,int);}
#endif
using namespace std;
using Clock=chrono::steady_clock;
constexpr uint32_t magic=0x3156434c;
constexpr int samples=276;
enum Feature:uint8_t {Unknown,Floor,White,Black,Beacon};
struct Result { uint8_t kind=0,lit=0; int8_t digit=-1; uint8_t confidence=0; };
struct Header {uint32_t id,seq,bytes,count;};
struct Tile {
    int32_t flags,width,height,x,y,w,h,reserved;
    // camera-relative displacement in the axes of the estimated grid
    double gain,dx,dz,fx,fz,cp,sp,dy,focal,warp;
};
static_assert(sizeof(Tile)==112&&sizeof(Result)==4&&sizeof(Header)==16);
static uint32_t crc(const void* ptr,size_t n){
    static const auto table=[](){
        array<uint32_t,1024> t{};
        for(unsigned i=0;i<256;i++){
            uint32_t k=i;
            for(int b=0;b<8;b++)k=(k>>1)^((k&1)?0xedb88320u:0);
            t[i]=k;
        }
        for(unsigned i=256;i<t.size();i++){
            uint32_t k=t[i-256];t[i]=t[k&255]^(k>>8);
        }
        return t;
    }();
    auto p=static_cast<const uint8_t*>(ptr);
    uint32_t v=~0u;
    // Slice four bytes per iteration on the little-endian LoongArch guest.
    while(n>=4){
        uint32_t word;memcpy(&word,p,4);word^=v;
        v=table[768+(word&255)]^table[512+((word>>8)&255)]^
          table[256+((word>>16)&255)]^table[word>>24];
        p+=4;n-=4;
    }
    while(n--)v=table[(v^*p++)&255]^(v>>8);
    return ~v;
}
static void require(bool ok){if(!ok)throw runtime_error("invalid vision input");}
struct Masks {
    cv::Mat r,g,b,other,diff,hot,dark,valid;
    void segment(const cv::Mat& rgb,double high,double contrast,double black){
        cv::Mat parts[4];
        cv::split(rgb,parts);
        r=parts[0];g=parts[1];b=parts[2];valid=parts[3];
        cv::max(g,b,other);
        cv::subtract(r,other,diff);
        cv::threshold(diff,hot,contrast,255,cv::THRESH_BINARY);
        cv::Mat bright;
        cv::threshold(r,bright,high,255,cv::THRESH_BINARY);
        cv::bitwise_and(hot,bright,hot);
        cv::max(other,r,bright);
        cv::threshold(bright,dark,ceil(black)-1,255,cv::THRESH_BINARY_INV);
        if(!valid.empty()){
            cv::bitwise_and(hot,valid,hot);
            cv::bitwise_and(dark,valid,dark);
        }
    }
};
static int project(const Tile& t,double x,double z){
    x+=t.dx;z+=t.dz;
    double f=t.fx*x+t.fz*z,depth=t.cp*f+t.sp*t.dy;
    if(depth<.012)return -1;
    double a=(t.fz*x-t.fx*z)/depth,b=(t.cp*t.dy-t.sp*f)/depth,scale=t.focal;
    if(t.warp!=0){
        double k=t.warp*(a*a+b*b),u=1;
        for(int i=0;i<6;i++)u-=(u+k*u*u*u-1)/max(.25,1+3*k*u*u);
        scale*=u;
    }
    double px=floor(t.width*.5+scale*a)-t.x,py=floor(t.height*.5+scale*b)-t.y;
    if(!(px>=0&&py>=0&&px<t.w&&py<t.h))return -1;
    return int(py)*t.w+int(px);
}
constexpr int masks[]={63,6,91,79,102,109,125,7,127,111};
constexpr double sx[]={65,102,102,65,28,28,65},sy[]={37,68.5,131.5,163,131.5,68.5,100};
static void digit(const Tile& t,const cv::Mat& patch,Result& out){
    Masks m;
    m.segment(patch,min(160.,105*t.gain),min(90.,60*t.gain),min(140.,85*t.gain));
    if(cv::countNonZero(m.hot)<3)return;
    double loss[10];fill_n(loss,10,99.);
    for(int x=-5;x<=5;x++)for(int z=-5;z<=5;z++){
        double cx=x*.0006,cz=z*.0006;
        int bezel=0,spill=0;
        for(int sign:{-1,1})for(int j=-1;j<=1;j++){
            int a=project(t,cx+.0053*sign,cz+.008*j);
            int b=project(t,cx+.003*j,cz+.0087*sign);
            if(a<0||b<0){bezel=-100;continue;}
            bezel+=(m.dark.data[a]!=0)+(m.dark.data[b]!=0);
            // Reject shifted templates that crop off a lit stroke. Check for
            // black pixels just beyond the physical 13 x 20 mm display.
            int c=project(t,cx+.0071*sign,cz+.006*j);
            int d=project(t,cx+.003*j,cz+.0106*sign);
            spill+=(c>=0&&m.dark.data[c])+(d>=0&&m.dark.data[d]);
        }
        if(bezel<6)continue;
        double penalty=(12-bezel)*.125+spill*.08+.012*sqrt(x*x+z*z),v[7];
        for(int k=0;k<7;k++){
            bool horizontal=k%3==0;int hits=0;
            for(int j=-2;j<=2;j++){
                int i=project(t,cx+(sx[k]-65+(horizontal?9*j:0))*.0001,
                              cz+(100-sy[k]-(horizontal?0:8*j))*.0001);
                if(i<0){penalty=99;break;}
                hits+=m.hot.data[i]!=0;
            }
            v[k]=hits*.2;
        }
        for(int d=0;d<10;d++){
            double e=penalty;
            for(int k=0;k<7;k++){
                double r=v[k]-((masks[d]>>k)&1);
                e+=r*r;
            }
            loss[d]=min(loss[d],e);
        }
    }
    int best=int(min_element(loss,loss+10)-loss);
    double first=loss[best];loss[best]=99;
    double gap=*min_element(loss,loss+10)-first;

    if(first<=.82&&gap>=.19){
        out.digit=best;
        out.confidence=uint8_t(min(255.,round(gap*100)));
    }
}
static Result recognize(const Tile& t,const cv::Mat& pixels,const cv::Mat& patch){
    Masks m;m.segment(pixels,100*t.gain,45*t.gain,75*t.gain);
    enum Color {Miss,Red,Blue,Dark,Pale,Other};
    auto ink=[&](int i){
        if(!m.valid.data[i])return Miss;
        if(m.hot.data[i])return Red;
        double r=m.r.data[i]/t.gain,g=m.g.data[i]/t.gain,b=m.b.data[i]/t.gain;
        if(b>r*1.65&&b>39&&g>r*1.25)return Blue;
        if(m.dark.data[i])return Dark;
        if(min({r,g,b})>min(152.,235/t.gain)&&abs(r-b)<40)return Pale;
        return Other;
    };
    int dark=0,lit=0,white=0,blue=0,rim=0;
    for(int i=0;i<9;i++)dark+=ink(i)==Dark||ink(i)==Red;
    for(int i=0;i<12;i++){
        lit+=ink(9+i)==Red;white+=ink(9+i)==Pale;
        blue+=ink(21+i)==Blue;rim+=ink(33+i)==Pale;
    }
    Result out;
    if((t.flags&1)||(dark>=5&&lit+white>=7&&cv::countNonZero(m.hot.colRange(45,254))>=3)){
        if(lit+white<3||dark<2)return out;
        out.kind=Beacon;out.lit=lit>=2;
        if(!patch.empty()){
            digit(t,patch,out);
            // One bounded unsharp pass on ambiguous crops. Keep the original
            // bezel, margin and two-frame checks for the recovered hypothesis.
            if(out.digit<0&&patch.total()<=65536&&patch.rows>=5&&patch.cols>=5){
                cv::Mat smooth,sharp;
#if defined(CHUHE_LOONGOS452) && CV_VERSION_MINOR >= 10
                void (*blur45)(cv::InputArray,cv::OutputArray,cv::Size,double,double,int)=cv::GaussianBlur;
                blur45(patch,smooth,cv::Size(5,5),1.2,0,cv::BORDER_DEFAULT);
#else
                cv::GaussianBlur(patch,smooth,cv::Size(5,5),1.2);
#endif
                cv::addWeighted(patch,2.2,smooth,-1.2,0.,sharp);
                digit(t,sharp,out);
            }
        }
    }else if(ink(254)==Pale&&blue>=3&&dark<=1&&rim<10)out.kind=Floor;
    else if(t.flags&2){
        int n=0,pale=0,black=0;
        for(int i=255;i<samples;i++){
            Color c=ink(i);n+=c!=Miss;pale+=c==Pale;black+=c==Dark;
        }
        if(n>=10&&max(pale,black)>=n*.9)out.kind=black>pale?Black:White;
    }
    return out;
}
#include "frame.hpp"
static int test(){
    require(crc("123456789",9)==0xcbf43926u);
    camera::tests();
    mission::tests();navigation::tests();mapping::tests();localization::tests();
    Tile t{};t.width=t.height=1024;t.w=t.h=1024;t.gain=1;t.dz=.22;
    t.fz=1;t.cp=.86;t.sp=.51;t.dy=.131;t.focal=1600;t.flags=1;
    cv::Mat pixels(1,samples,CV_8UC4,cv::Scalar(0,0,0,255));
    pixels.colRange(9,21).setTo(cv::Scalar(230,230,230,255));
    cv::Mat small(1,samples,CV_8UC4,cv::Scalar(0,0,0,0));
    require(recognize(t,small,{}).kind==Unknown);
    cv::Mat patch(t.h,t.w,CV_8UC3,cv::Scalar(0,0,0));
    require(recognize(t,pixels,patch).digit==-1);
    // Same annotated crops before and after exposure correction.
    int wrong[2]={},miss[2]={},correct[2]={};
    cv::RNG rng(314);
    for(int d=0;d<10;d++){
        patch.setTo(cv::Scalar(240,240,240));
        vector<cv::Point> corners;
        for(int i=0;i<4;i++){
            int v=project(t,(i==0||i==3?-.0065:.0065),i<2?-.010:.010);
            corners.emplace_back(v%t.w,v/t.w);
        }
        cv::fillConvexPoly(patch,corners,cv::Scalar(0,0,0));
        for(int k=0;k<7;k++)if(masks[d]&(1<<k)){
            vector<cv::Point> segment;
            double hw=k%3==0?.0032:.0008,hh=k%3==0?.0008:.0026;
            for(int j=0;j<4;j++){
                int i=project(t,(sx[k]-65)*.0001+(j==0||j==3?-hw:hw),
                              (100-sy[k])*.0001+(j<2?-hh:hh));
                segment.emplace_back(i%t.w,i/t.w);
            }
            cv::fillConvexPoly(patch,segment,cv::Scalar(255,5,5));
        }
        Tile zoom=t;zoom.x=zoom.y=432;zoom.w=zoom.h=160;
        for(int scene=0;scene<5;scene++){
            cv::Mat crop=patch(cv::Rect(432,432,160,160)).clone();
            if(scene==1||scene==4){
                crop.convertTo(crop,-1,scene==1?.4:.57,scene==1?0:9);
                cv::Mat grain(crop.size(),CV_16SC3),sum;
                rng.fill(grain,cv::RNG::NORMAL,cv::Scalar::all(0),cv::Scalar::all(4));
                cv::add(crop,grain,sum,cv::noArray(),CV_16SC3);
                sum.convertTo(crop,CV_8UC3);
            }
            if(scene==2)crop.convertTo(crop,-1,1.28,94);
            if(scene>=3)cv::blur(crop,crop,cv::Size(5,1));
            for(int pass=0;pass<2;pass++){
                if(pass)camera::compensate(crop,1);
                int value=recognize(zoom,pixels,crop).digit;
                if(value<0)miss[pass]++;
                else if(value!=d)wrong[pass]++;
                else correct[pass]++;
            }
        }
        Result result=recognize(t,pixels,patch);
        if(result.digit!=d){printf("DIGIT_FAIL expected=%d read=%d\n",d,int(result.digit));return 2;}
    }
    printf("OPTICS_BENCH samples=50 before=%d wrong=%d missed=%d after=%d wrong=%d missed=%d\n",
           correct[0],wrong[0],miss[0],correct[1],wrong[1],miss[1]);
    require(correct[1]>correct[0]&&wrong[1]==0&&miss[1]==0);
    cv::Mat blocked(160,160,CV_8UC3,cv::Scalar::all(18));
    require(!camera::compensate(blocked,1)&&recognize(t,pixels,blocked).digit==-1);
    puts("OPTICS_UNIT_PASS");
    pixels.colRange(9,12).setTo(cv::Scalar(255,0,0,255));
    require(recognize(t,pixels,{}).lit);
    t.flags=2;pixels.setTo(cv::Scalar(0,0,0,255));
    require(recognize(t,pixels,{}).kind==Black);
    pixels.setTo(cv::Scalar(255,255,255,255));
    require(recognize(t,pixels,{}).kind==White);
    pixels.colRange(21,33).setTo(cv::Scalar(20,70,180,255));
    pixels.colRange(33,45).setTo(cv::Scalar(0,0,0,255));
    require(recognize(t,pixels,{}).kind==Floor);
    puts("CV_UNIT_PASS 0..9 blank missing red black white floor");
    return 0;
}
static bool transfer(int fd,void* buf,size_t size,bool write){
    auto p=static_cast<uint8_t*>(buf);
    while(size){
        ssize_t n=write?send(fd,p,size,MSG_NOSIGNAL):recv(fd,p,size,0);
        if(n<0&&errno==EINTR)continue;
        if(n<=0)return false;
        p+=n;size-=n;
    }
    return true;
}
#ifdef CHUHE_BOARD
#include "socket.hpp"
#endif
int main(int argc,char**argv){
    setbuf(stdout,nullptr);cv::setNumThreads(1);cv::setUseOptimized(true);
    printf("LOONG_CV OpenCV=%s C++ RGB\n",cv::getVersionString().c_str());
    if(argc==2&&!strcmp(argv[1],"--test"))return test();
#ifdef CHUHE_BOARD
    int fd=boardSocket(),one=1;
    if(fd<0)return 4;
#else
    int fd=socket(AF_INET,SOCK_STREAM,0),one=1;
    sockaddr_in addr{};addr.sin_family=AF_INET;addr.sin_port=htons(18625);
    inet_pton(AF_INET,"10.0.2.2",&addr.sin_addr);
    if(connect(fd,(sockaddr*)&addr,sizeof addr))return 4;
#endif
    setsockopt(fd,IPPROTO_TCP,TCP_NODELAY,&one,sizeof one);
    uint32_t hello=magic;
    if(!transfer(fd,&hello,4,true))return 5;
    unsigned seq=0,candidates=0,digits=0,beacons=0,stones=0;
    camera::Service sensor;
    mission::Service scheduler;
    navigation::Service planner;
    localization::Service tracker;unsigned cvSeq=0,mapFrames=0,mapTiles=0;
    vector<uint8_t> buf;
    for(;;){
        Header req{};
        if(!transfer(fd,&req,sizeof req,false))break;
        if(req.id!=magic||req.seq!=seq+1||req.bytes>4194304||req.count==91||req.count>camera::detect)return 6;
        seq++;
        // Keep the high water mark between tiny control messages and large frames.
        const size_t packet=sizeof req+req.bytes+4;
        if(buf.size()<packet)buf.resize(packet);
        memcpy(buf.data(),&req,sizeof req);
        if(!transfer(fd,buf.data()+sizeof req,req.bytes+4,false))return 7;
        uint32_t sum;memcpy(&sum,buf.data()+packet-4,4);
        if(crc(buf.data(),packet-4)!=sum)return 8;
        if(!req.count){
            if(req.bytes)return 9;
            break;
        }
        if(req.count==camera::capture){
            try{
                auto start=Clock::now();
                auto *p=buf.data()+16;
                require(req.bytes>=112&&p[4]<2&&p[5]==mission::Image&&!p[6]&&!p[7]);
                unsigned k=p[4];
                auto& f=sensor.receive(k,{p+48,p+req.bytes},tracker.slots[k]);
                p[6]=f.hi;p[7]=f.lo;
                auto state=scheduler.call({p,p+48},tracker,planner);
                auto &lane=sensor.lanes[k];
                if(state.op==localization::Opening)lane.save();
                array<uint8_t,68> b{};
                Header h{magic,seq,48,camera::capture};
                memcpy(b.data(),&h,16);memcpy(b.data()+16,&state,40);
                b[56]=f.hi;b[57]=f.lo;b[58]=lane.mask;
                uint32_t us=chrono::duration_cast<chrono::microseconds>(Clock::now()-start).count();
                memcpy(b.data()+60,&us,4);
                auto hash=crc(b.data(),64);memcpy(b.data()+64,&hash,4);
                if(!transfer(fd,b.data(),b.size(),true))return 21;
            }catch(const exception &e){printf("FRAME_ERROR %s\n",e.what());return 22;}
            continue;
        }
        if(req.count==camera::detect){
            try{
                auto start=Clock::now();
                auto *p=buf.data()+16;
                require(req.bytes==4&&p[0]<2&&p[1]<=8&&!p[2]&&!p[3]);
                unsigned k=p[0];
                auto &t=tracker.slots[k];
                auto hits=sensor.observe(k,p[1],t,scheduler.lanes[k]);
                unsigned n=hits.size();
                if(n){mapFrames++;mapTiles+=n;cvSeq++;}
                for(auto hit:hits){
                    auto v=hit.result;
                    candidates++;digits+=v.digit>=0;beacons+=v.kind==Beacon;
                    stones+=v.kind==White||v.kind==Black;
                }
                uint32_t size=8+8*n+sizeof t.out;
                Header h{magic,seq,size,camera::detect};
                array<uint8_t,20+8+90*8+sizeof t.out> b{};
                memcpy(b.data(),&h,16);memcpy(b.data()+16,&n,4);
                uint32_t us=chrono::duration_cast<chrono::microseconds>(Clock::now()-start).count();
                memcpy(b.data()+20,&us,4);
                if(n)memcpy(b.data()+24,hits.data(),8*n);
                memcpy(b.data()+24+8*n,&t.out,sizeof t.out);
                auto sum=crc(b.data(),16+size);
                if(n&&mapFrames==70&&argc==2){
                    if(!strcmp(argv[1],"drivecar-cv-delay"))usleep(950000);
                    if(!strcmp(argv[1],"drivecar-cv-crc"))sum^=1;
                }
                memcpy(b.data()+16+size,&sum,4);
                if(!transfer(fd,b.data(),20+size,true))return 23;
            }catch(const exception &e){printf("DETECT_ERROR %s\n",e.what());return 24;}
            continue;
        }
        if(req.count==mission::type){
            try{
                auto *p=buf.data()+16;
                auto state=scheduler.call({p,p+req.bytes},tracker,planner);
                array<uint8_t,20+sizeof state> b{};
                Header h{magic,seq,sizeof state,mission::type};
                memcpy(b.data(),&h,16);memcpy(b.data()+16,&state,sizeof state);
                auto sum=crc(b.data(),b.size()-4);
                if(scheduler.ticks==320&&argc==2&&!strcmp(argv[1],"drivecar-cv-mission"))sum^=1;
                memcpy(b.data()+b.size()-4,&sum,4);
                if(!transfer(fd,b.data(),b.size(),true))return 19;
            }catch(const exception &e){printf("MISSION_ERROR %s\n",e.what());return 20;}
            continue;
        }
        if(req.count==navigation::type){
            try{
                const vector<localization::V> *points=nullptr;
                const auto *p=buf.data()+16;
                if(req.bytes<8)return 17;
                scheduler.authorize(p[4]);
                auto route=planner.drive({p,p+req.bytes},points);
                size_t size=sizeof route+points->size()*sizeof(localization::V);
                Header h{magic,seq,uint32_t(size),navigation::type};
                if(buf.size()<20+size)buf.resize(20+size);
                memcpy(buf.data(),&h,16);
                memcpy(buf.data()+16,&route,sizeof route);
                if(!points->empty())memcpy(buf.data()+16+sizeof route,points->data(),size-sizeof route);
                auto check=crc(buf.data(),16+size);
                if(planner.steps==150&&argc==2&&!strcmp(argv[1],"drivecar-cv-plan"))check^=1;
                memcpy(buf.data()+16+size,&check,4);
                if(!transfer(fd,buf.data(),20+size,true))return 18;
            }catch(const exception &e){printf("PLAN_ERROR %s\n",e.what());return 17;}
            continue;
        }
        if(req.count==localization::type){
            array<uint8_t,16+sizeof(localization::Result)+sizeof(mapping::Snapshot)+sizeof(mission::State)+4> response{};
            memcpy(response.data(),&req,16);
            try{
                const auto *p=buf.data()+16;
                if(req.bytes<12||p[4]>=2)return 14;
                if(p[6]&localization::Fresh)sensor.reset(p[4]);
                auto &lane=sensor.lanes[p[4]];
                if(lane.full&&(p[5]==localization::Opening||p[5]==localization::Frame||p[5]==localization::Sweep))require(lane.ready);
                auto state=scheduler.pose({p,p+req.bytes},tracker,planner,lane.full);
                auto result=tracker.slots[tracker.slot].s;
                memcpy(response.data()+response.size()-4-sizeof state,&state,sizeof state);
                memcpy(response.data()+16,&result,sizeof result);
                const auto &survey=tracker.slots[tracker.slot].out;
                memcpy(response.data()+16+sizeof result,&survey,sizeof survey);
            }catch(const exception &e){printf("POSE_ERROR %s\n",e.what());return 14;}
            auto sum=crc(response.data(),response.size()-4);
            if(tracker.ticks==300&&argc==2&&!strcmp(argv[1],"drivecar-cv-pose"))sum^=1;
            memcpy(response.data()+response.size()-4,&sum,4);
            if(!transfer(fd,response.data(),response.size(),true))return 15;
            continue;
        }
        cvSeq++;
        auto start=Clock::now();
        uint8_t *p=buf.data()+sizeof req,*end=p+req.bytes;
        // Mapped frames carry sensor-space patches only. Recover the observed node
        // from the patch displacement and the guest's current estimated camera origin.
        unsigned count=req.count;
        localization::Tracker *map=nullptr;
        double stamp=0,ir=0;
        bool replay=false,next=false;
        int lastNode=-1;
        if(req.count==localization::mapType){
            if(end-p<24)return 16;
            memcpy(&count,p,4);
            if(!count||count>90||p[4]>1||p[5]!=0||p[6]>1||p[7]>1)return 16;
            map=&tracker.slots[p[4]];
            if(!map->launched||map->bad)return 16;
            if(!scheduler.lanes[p[4]].observe)return 16;
            map->begin(map->out.phase);map->clearImage();
            replay=p[6];next=p[7];
            memcpy(&stamp,p+8,8);memcpy(&ir,p+16,8);p+=24;
            if(!isfinite(stamp)||!isfinite(ir)||stamp<0)return 16;
            mapFrames++;mapTiles+=count;
        }
        array<uint32_t,95+sizeof(mapping::Snapshot)/4> answer{magic,seq,count,0};
        for(unsigned k=0;k<count;k++){
            if(size_t(end-p)<sizeof(Tile)+4*samples)return 9;
            Tile t;memcpy(&t,p,sizeof t);p+=sizeof t;
            if(!(t.gain>=.3&&t.gain<=3&&t.width>=160&&t.width<=1280&&
                 t.height==t.width*3/4&&t.w>=0&&t.h>=0&&t.w<=t.width&&t.h<=t.height&&
                 t.x>=0&&t.y>=0&&t.x<=t.width-t.w&&t.y<=t.height-t.h))return 10;
            cv::Mat pixels(1,samples,CV_8UC4,p);p+=4*samples;
            if(end-p<3*t.w*t.h)return 11;
            cv::Mat tile(t.h,t.w,CV_8UC3,p);p+=3*t.h*t.w;
            if(map){
                using localization::V;
                V front{t.fx,t.fz},d{t.dx,t.dz};
                if(!isfinite(d.len())||!isfinite(front.len())||abs(front.len()-1)>1e-6)return 16;
                V pos=map->s.pos,landmark=pos+front*.073+d;
                int j=map->index(landmark),here=map->index(pos);
                if(j<=lastNode||(landmark-map->point(j)).len()>1e-6)return 16;
                lastNode=j;
                bool adjacent=here>=0&&(pos-map->point(here)).len()<=.025&&
                    (map->point(j)-pos).len()<=map->cell+.028&&front.dot(d)>=d.len()*.952;
                t.flags=(map->kind[j]==mapping::Beacon?1:0)|(adjacent?2:0);
            }
            Result result=recognize(t,pixels,tile);
            if(map)map->observe(lastNode,result.kind,result.lit,result.digit,stamp,replay,next,ir);
            memcpy(&answer[4+k],&result,4);
            candidates++;digits+=result.digit>=0;beacons+=result.kind==Beacon;
            stones+=result.kind==White||result.kind==Black;
        }
        if(p!=end)return 12;
        answer[3]=chrono::duration_cast<chrono::microseconds>(Clock::now()-start).count();
        unsigned words=4+count;
        if(map){
            scheduler.lanes[buf[20]].sync(*map);
            memcpy(&answer[words],&map->out,sizeof map->out);
            words+=sizeof map->out/4;
        }
        answer[words]=crc(answer.data(),4*words);
        // Explicit test boots only. Exercise Unity's real stop path while moving.
        if(cvSeq==70&&argc==2){
            if(!strcmp(argv[1],"drivecar-cv-delay"))usleep(950000);
            if(!strcmp(argv[1],"drivecar-cv-crc"))answer[words]^=1;
        }
        if(!transfer(fd,answer.data(),4*(words+1),true))return 13;
    }
    sensor.report();scheduler.report();planner.report();
    for(unsigned k=0;k<2;k++)tracker.slots[k].report(k);
    printf("MAP_EXIT frames=%u tiles=%u live_known=%u batch_known=%u\n",mapFrames,mapTiles,
           tracker.slots[0].out.known,tracker.slots[1].out.known);
    printf("POSE_EXIT ticks=%u images=%u starts=%u fixes=%u\n",tracker.ticks,tracker.images,tracker.starts,tracker.fixes);
    printf("CV_EXIT candidates=%u digits=%u beacons=%u stones=%u\n",candidates,digits,beacons,stones);
    close(fd);
    return 0;
}
