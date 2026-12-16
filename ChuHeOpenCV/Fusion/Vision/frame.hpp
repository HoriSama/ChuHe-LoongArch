#pragma once
// Included after the shared OpenCV recognizer. Both POS2 and the detector
// consume this camera frame. The only map available here is the local survey.
namespace camera {
using localization::Tracker;
using localization::V;
using localization::Input;
constexpr unsigned capture=96, detect=97;
constexpr double digitHeight=.00930;
using Bytes=vector<uint8_t>;

static uint8_t classifyScaled(int R,int G,int B,double gain){
    double r=R/gain,g=G/gain,b=B/gain;
    if(r>100&&r-max(g,b)>45)return localization::Red;
    if(b>r*1.65&&b>39&&g>r*1.25)return localization::Blue;
    if(max(r,max(g,b))<75)return localization::Dark;
    if(min(r,min(g,b))>min(152.,235/gain)&&abs(r-b)<40)return localization::Paint;
    if(r>=83&&r<128&&abs(b-r)<26)return localization::Grey;
    return localization::Other;
}

// Default gain uses the same thresholds with integer comparisons. This also
// bounds raw fallback cost on noisy images with very few repeated colours.
static uint8_t classify(int r,int g,int b,double gain){
    if(gain!=1.)return classifyScaled(r,g,b,gain);
    if(r>100&&r-max(g,b)>45)return localization::Red;
    if(b*20>r*33&&b>39&&g*4>r*5)return localization::Blue;
    if(max(r,max(g,b))<75)return localization::Dark;
    if(min(r,min(g,b))>152&&abs(r-b)<40)return localization::Paint;
    if(r>=83&&r<128&&abs(b-r)<26)return localization::Grey;
    return localization::Other;
}

// Estimate black veil and diffuse white from RGB only. Leave normal and
// featureless frames untouched. Saturated values cannot be reconstructed.
struct Exposure {
    static constexpr int hold=25; // one second at the default capture rate
    bool normal=false;
    int darkFrames=0;
    bool allow(bool dim,bool clear){
        if(!dim){darkFrames=0;if(clear)normal=true;return false;}
        // Brief views of the wall can lack white markings in normal light.
        if(normal&&++darkFrames<hold)return false;
        normal=false;
        return true;
    }
};
static bool correction(const cv::Mat& image,double gain,Exposure* history,uint8_t *table){
    int hist[256]={},n=0;
    for(int y=0;y<image.rows;y+=7){
        const auto *row=image.ptr<uint8_t>(y);
        for(int x=0;x<image.cols;x+=7){
            auto p=row+3*x;
            hist[min({p[0],p[1],p[2]})]++;n++;
        }
    }
    int low=0,high=255;
    for(int cut=n/1000;low<255&&cut>=hist[low];low++)cut-=hist[low];
    for(int cut=n/200;high>0&&cut>=hist[high];high--)cut-=hist[high];
    if(high-low<55){
        if(history)history->allow(false,false);
        return false;
    }
    double white=min(245*gain,255.);
    bool dim=high<white*.81;
    bool glare=high>=250&&low>=65&&low<=155;
    if(history)dim=history->allow(dim,!glare&&high>white*.92);
    if(!dim&&!glare)return false;
    double black=glare?max(0,low-9):0;
    double scale=dim?min(3.,white/high):.86;
    for(int i=0;i<256;i++)
        table[i]=glare&&i>=251?255:cv::saturate_cast<uint8_t>((i-black)*scale);
    return true;
}
static bool compensate(cv::Mat& image,double gain,Exposure* history=nullptr){
    uint8_t table[256];
    if(!correction(image,gain,history,table))return false;
    for(int y=0;y<image.rows;y++){
        auto p=image.ptr<uint8_t>(y);
        for(int i=0;i<3*image.cols;i++)p[i]=table[p[i]];
    }
    return true;
}
struct Frame {
    Exposure history;
    cv::Mat rgb;
    double gain=1,diameter=.2,pan=0;
    uint8_t hi=0,lo=0;
    bool next=false,adjusted=false;
    unsigned mode=0;
    // Expand exact RGB first so exposure sees the same 7x7 samples as raw and RLE.
    // Classify each palette colour once. Escapes retain their own RGB triple.
    void indexed(Input in,localization::Image& cam){
        constexpr size_t paletteBytes=255*3;
        const size_t n=rgb.total();
        const size_t size=in.end-in.p;
        require(size>=paletteBytes+n&&size<3*n&&(size-paletteBytes-n)%3==0);
        const auto *palette=in.p,*codes=palette+paletteBytes,*literal=codes+n;
        auto *dst=rgb.data;
        for(size_t i=0;i<n;i++,dst+=3){
            unsigned code=codes[i];
            if(code==255){
                require(literal!=in.end);
                memcpy(dst,literal,3);literal+=3;
            }else memcpy(dst,palette+code*3,3);
        }
        require(literal==in.end);
        uint8_t table[256],labels[255];
        adjusted=correction(rgb,gain,&history,table);
        if(!adjusted)for(int j=0;j<256;j++)table[j]=j;
        for(int j=0;j<255;j++){
            auto *p=palette+j*3;
            labels[j]=classify(table[p[0]],table[p[1]],table[p[2]],gain);
        }
        dst=rgb.data;
        for(size_t i=0;i<n;i++,dst+=3){
            if(adjusted){
                dst[0]=table[dst[0]];dst[1]=table[dst[1]];dst[2]=table[dst[2]];
            }
            unsigned code=codes[i];
            cam.ink[i]=code==255?classify(dst[0],dst[1],dst[2],gain):labels[code];
        }
    }
    void load(Input in,localization::Image& cam,bool launched){
        int w=in.read<int32_t>();
        mode=in.read<uint8_t>();auto flag=in.read<uint8_t>();
        require(w>=160&&w<=1280&&w%8==0&&mode<=3&&flag<=1&&!in.read<uint16_t>());
        next=flag;
        cam.w=w;cam.h=w*3/4;cam.height=in.number();
        double pitch=in.number(),vfov=in.number();
        gain=in.number();cam.warp=in.number();diameter=in.number();pan=cam.pan=in.number();
        require(cam.height>.01&&cam.height<2&&abs(pitch)<=90&&vfov>1&&vfov<179&&
                gain>=.3&&gain<=3&&abs(cam.warp)<5&&diameter>.02&&diameter<1&&abs(pan)<1e10);
        cam.cp=cos(pitch*localization::rad);cam.sp=sin(pitch*localization::rad);
        cam.focal=cam.h*.5/tan(vfov*localization::rad*.5);
        hi=lo=0;adjusted=false;
        if(mode==2){require(in.p==in.end);rgb.release();cam.ink.clear();return;}
        rgb.create(cam.h,w,CV_8UC3);
        const size_t count=rgb.total();
        cam.ink.resize(count);
        auto *dst=rgb.data;
        if(mode==3)indexed(in,cam);
        else if(mode==0){
            require(size_t(in.end-in.p)==3*count);
            memcpy(dst,in.p,3*count);
            adjusted=compensate(rgb,gain,&history);
            int prior=-1;uint8_t ink=0;
            for(size_t i=0;i<count;i++,dst+=3){
                int packed=dst[0]|dst[1]<<8|dst[2]<<16;
                if(packed!=prior){prior=packed;ink=classify(dst[0],dst[1],dst[2],gain);}
                cam.ink[i]=ink;
            }
        }else{
            size_t i=0;
            while(in.p<in.end){
                uint32_t v=in.read<uint32_t>();
                size_t n=(v>>24)+1;
                require(n<=count-i);
                uint8_t r=v,g=v>>8,b=v>>16;
                memset(cam.ink.data()+i,classify(r,g,b,gain),n);
                i+=n;
                if(r==g&&g==b){memset(dst,r,3*n);dst+=3*n;}
                else if(n>=16){
                    dst[0]=r;dst[1]=g;dst[2]=b;
                    for(size_t j=1;j<n;j*=2)memcpy(dst+3*j,dst,3*min(j,n-j));
                    dst+=3*n;
                }else for(size_t j=0;j<n;j++){*dst++=r;*dst++=g;*dst++=b;}
            }
            require(i==count);
        }
        if(mode==1&&(adjusted=compensate(rgb,gain,&history))){
            const auto *p=rgb.data;
            for(size_t i=0;i<count;i++,p+=3)cam.ink[i]=classify(p[0],p[1],p[2],gain);
        }
        // Same sparse brightness test as the previous camera transport.
        lo=255;
        for(size_t k=0;k<3*count;k+=213){
            lo=min(lo,rgb.data[k]);hi=max(hi,rgb.data[k]);
            if(hi>=4&&(launched||hi-lo>25))break;
        }
    }
};
struct Lane {
    Frame current;
    array<Frame,8> opening;
    uint8_t mask=0;
    bool full=false,ready=false;
    void save(){
        int sector=int(nearbyint(remainder(current.pan,360.)/45));
        int k=(sector+8)%8;
        if((mask&(1<<k))&&opening[k].rgb.size()==current.rgb.size())return;
        if(abs(remainder(current.pan-sector*45,360.))>6)return;
        opening[k]=current;opening[k].rgb=current.rgb.clone();
        mask|=1<<k;
    }
};
struct Hit {Result result;uint32_t node;};
static_assert(sizeof(Hit)==8);
struct Detector {
    const Frame& frame;
    const Tracker& t;
    const localization::Image& cam;
    V front,right,eye;
    bool replay;
    Detector(const Frame& f,const Tracker& tracker,bool cached):
        frame(f),t(tracker),cam(t.cam),front(V{0,1}.rot(t.s.yaw+f.pan)),right{front.z,-front.x},
        eye(t.s.pos+front*.073),replay(cached){}
    int pixel(V point,double height)const{
        V d=point-eye;
        double f=front.dot(d),dy=cam.height-height,z=cam.cp*f+cam.sp*dy;
        if(z<.012)return -1;
        double a=right.dot(d)/z,b=(cam.cp*dy-cam.sp*f)/z,scale=cam.focal;
        if(cam.warp!=0){
            double k=cam.warp*(a*a+b*b),u=1;
            for(int i=0;i<6;i++)u-=(u+k*u*u*u-1)/max(.25,1+3*k*u*u);
            scale*=u;
        }
        double x=floor(cam.w*.5+scale*a+1e-8),y=floor(cam.h*.5+scale*b+1e-8);
        if(!(x>=1&&x<cam.w-1&&y>=1&&y<cam.h-1))return -1;
        return int(y)*cam.w+int(x);
    }
    Result evaluate(V point,V d,double range,bool known,bool adjacent)const{
        Tile a{};a.width=cam.w;a.height=cam.h;a.gain=frame.gain;
        a.dx=d.x;a.dz=d.z;a.fx=front.x;a.fz=front.z;a.cp=cam.cp;a.sp=cam.sp;
        a.dy=cam.height-digitHeight;a.focal=cam.focal;a.warp=cam.warp;
        a.flags=int(known)|(int(adjacent)<<1);
        cv::Mat patch;
        if(!replay&&range<=min(.32,.216*sqrt(cam.w/320.))){
            int x=cam.w,y=cam.h,endX=0,endY=0;
            for(int i=-2;i<=2;i++)for(int j=-2;j<=2;j++){
                int p=pixel(point+V{i*.005,j*.007},digitHeight);
                if(p<0)continue;
                x=min(x,p%cam.w);y=min(y,p/cam.w);
                endX=max(endX,p%cam.w);endY=max(endY,p/cam.w);
            }
            if(endX&&endY){
                a.x=max(1,x-5);a.y=max(1,y-5);
                a.w=min(cam.w-1,endX+6)-a.x;a.h=min(cam.h-1,endY+6)-a.y;
                patch=frame.rgb(cv::Rect(a.x,a.y,a.w,a.h));
            }
        }
        array<uint8_t,4*samples> data{};
        unsigned n=0;
        auto sample=[&](V p,double h=0){
            int k=pixel(p,h);
            if(k>=0){memcpy(data.data()+n,frame.rgb.data+3*k,3);data[n+3]=255;}
            n+=4;
        };
        for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)sample(point+V{i*.004,j*.0065},digitHeight);
        static const auto ring=[](){
            array<V,12> v;
            for(int i=0;i<12;i++)v[i]=V{0,1}.rot(30*i);
            return v;
        }();
        for(auto dir:ring)sample(point+dir*.0175,.00945);
        for(auto dir:ring)sample(point+dir*.060);
        for(auto dir:ring)sample(point+dir*min(.061,frame.diameter*.4),.008);
        for(int i=-5;i<=5;i++)for(int j=-9;j<=9;j++)sample(point+V{i*.001,j*.001},digitHeight);
        sample(point);
        V lateral=V{d.z,-d.x}.unit();
        for(int i=-3;i<=3;i++)for(int j=0;j<3;j++)sample(point+lateral*(i*.026),cam.height-range*(.04+j*.11));
        require(n==data.size());
        return recognize(a,cv::Mat(1,samples,CV_8UC4,data.data()),patch);
    }
    vector<Hit> run()const{
        require(!frame.rgb.empty()&&frame.rgb.cols==cam.w&&frame.rgb.rows==cam.h);
        vector<Hit> out;
        int here=t.index(t.s.pos);
        bool centered=here>=0&&(t.s.pos-t.point(here)).len()<=.025;
        for(unsigned j=0;j<90;j++){
            bool known=t.kind[j]==mapping::Beacon;
            if(!known&&t.kind[j]!=mapping::Unknown)continue;
            V point=t.point(j),d=point-eye;
            double range=d.len();
            if(range<.10||range>.62||front.dot(d)<range*.78)continue;
            bool adj=centered&&(point-t.s.pos).len()<=t.cell+.028&&front.dot(d)>=range*.952;
            out.push_back({evaluate(point,d,range,known,adj),j});
        }
        return out;
    }
};

struct Service {
    Lane lanes[2];
    unsigned frames=0,raw=0,runs=0,indexed=0,missing=0,views=0,observations=0,objects=0;
    uint64_t bytes=0,original=0;
    unsigned corrected=0;
    void reset(unsigned k){lanes[k]=Lane{};}
    Frame& receive(unsigned k,Input in,Tracker& t){
        auto& l=lanes[k];auto &f=l.current;
        f.load(in,t.cam,t.launched);
        l.full=true;l.ready=f.hi>=4;
        corrected+=f.adjusted;frames++;raw+=!f.mode;runs+=f.mode==1;indexed+=f.mode==3;missing+=f.mode==2;
        bytes+=in.end-in.p-64;original+=3*f.rgb.total();
        return f;
    }
    vector<Hit> observe(unsigned k,int sector,Tracker &t,mission::Lane &m){
        auto& l=lanes[k];
        require(l.full&&t.launched&&m.observe&&!t.bad&&sector>=0&&sector<=8);
        bool replay=sector<8;
        if(replay)require(l.mask&(1<<sector));
        else require(l.ready);
        Frame& f=replay?l.opening[sector]:l.current;
        auto hits=Detector(f,t,replay).run();
        if(!hits.empty()){
            t.begin(t.out.phase);t.clearImage();
            for(const auto &h:hits){
                auto v=h.result;
                t.observe(h.node,v.kind,v.lit,v.digit,m.now,replay,f.next,m.peak);
            }
            m.sync(t);
        }
        if(replay){f.rgb.release();l.mask&=~(1<<sector);views++;}
        else{l.ready=false;observations++;}
        objects+=hits.size();
        return hits;
    }
    void report()const{
        printf("OPTICS_EXIT adjusted=%u frames=%u\n",corrected,frames);
        printf("RGB_EXIT frames=%u raw=%u rle=%u indexed=%u missing=%u bytes=%llu original=%llu views=%u observations=%u candidates=%u\n",
               frames,raw,runs,indexed,missing,(unsigned long long)bytes,(unsigned long long)original,views,observations,objects);
    }
};
inline void tests(){
    require(classify(230,0,0,1)==localization::Red&&classify(10,60,160,1)==localization::Blue&&
            classify(255,255,255,1)==localization::Paint&&classify(100,100,100,1)==localization::Grey&&
            classify(10,10,10,1)==localization::Dark);
    for(int r=0;r<=255;r++)for(int g:{0,74,75,152,153,255,r*5/4,r*5/4+1})
        for(int blue=0;blue<=255;blue++)
            if(g<=255)require(classify(r,g,blue,1.)==classifyScaled(r,g,blue,1.));
    Exposure history;
    require(history.allow(true,false));
    require(!history.allow(false,true));
    for(int i=1;i<Exposure::hold;i++)require(!history.allow(true,false));
    require(history.allow(true,false));
    Tracker t;
    Bytes b(64,0);b[0]=160;
    double coeff[]={.14,22,62,1,0,.2,0};
    memcpy(b.data()+8,coeff,sizeof coeff);
    Frame f;
    b[4]=1;
    for(int i=0;i<75;i++)b.insert(b.end(),{20,80,190,255});
    f.load({b.data(),b.data()+b.size()},t.cam,false);
    require(f.rgb.total()==19200&&t.cam.ink.back()==localization::Blue&&f.rgb.data[57599]==190);
    auto reference=f.rgb.clone();
    auto expected=t.cam.ink;
    Bytes bytes(b.begin(),b.begin()+64);bytes[4]=0;
    bytes.insert(bytes.end(),reference.data,reference.data+57600);
    f.load({bytes.data(),bytes.data()+bytes.size()},t.cam,false);
    require(memcmp(f.rgb.data,reference.data,57600)==0&&t.cam.ink==expected);
    // Exercise first/last escapes, full palette, exposure and all colour classes.
    for(int light:{0,1,2}){
        Bytes packed(b.begin(),b.begin()+64);packed[4]=3;
        Bytes raw(bytes.begin(),bytes.begin()+64),literals;
        for(int i=0;i<765;i++){
            int h=(i/3*71+i%3*17)%256;
            packed.push_back(light==1?h/2:light==2?95+h*160/255:h);
        }
        for(int i=0;i<19200;i++){
            int j=i%256;
            if(i==0||i==19199)j=255;
            packed.push_back(j);
            for(int c=0;c<3;c++){
                uint8_t x=j<255?packed[64+3*j+c]:uint8_t(111+30*c);
                raw.push_back(x);if(j==255)literals.push_back(x);
            }
        }
        packed.insert(packed.end(),literals.begin(),literals.end());
        Frame pair[2];localization::Image a[2];
        pair[0].load({raw.data(),raw.data()+raw.size()},a[0],false);
        pair[1].load({packed.data(),packed.data()+packed.size()},a[1],false);
        require(pair[0].adjusted==pair[1].adjusted&&pair[0].hi==pair[1].hi&&pair[0].lo==pair[1].lo);
        require(memcmp(pair[0].rgb.data,pair[1].rgb.data,57600)==0&&a[0].ink==a[1].ink);
        for(int delta:{-10000,-3,-1,3}){
            Bytes bad=packed;bad.resize(bad.size()+delta);bool rejected=false;
            try{pair[1].load({bad.data(),bad.data()+bad.size()},a[1],false);}
            catch(const runtime_error&){rejected=true;}
            require(rejected);
        }
    }
    puts("PALETTE_UNIT_PASS lossless exposure classes bounds");
    Lane l;l.current=f;l.save();require(l.mask==1);
    f.rgb.setTo(cv::Scalar(0,0,0));require(l.opening[0].rgb.data[0]==20);
    for(int extra:{-1,4}){
        Bytes bad=b;bad.resize(bad.size()+extra);
        bool fail=false;
        try{f.load({bad.data(),bad.data()+bad.size()},t.cam,false);}catch(const runtime_error&){fail=true;}
        require(fail);
    }
    b.resize(64);b[4]=0;b.resize(64+57600,0);
    f.load({b.data(),b.data()+b.size()},t.cam,true);
    require(f.hi==0);
    t.s.pos=t.point(40);auto hits=Detector(f,t,false).run();
    require(!hits.empty());
    bool black=false;
    for(auto &h:hits)if(h.node==49&&h.result.kind==Black)black=true;
    require(black);
    puts("RGB_UNIT_PASS rgb24 rle gain black-frame projection piece opening truncated overflow");
}
} // namespace camera
