#pragma once
#include "planner.hpp"

// One scheduler per live/batch lane. The estimator, survey and planner are
// resident. No phase, recovery permission, judge state or route enters MIS1.
namespace mission {
using localization::Tracker;
using localization::V;
using localization::require;
using navigation::Planner;
constexpr uint32_t type=95,magic=0x3153494d;
enum Event {Tick=1,Image,Manual};
enum Action {Idle,Wait,Confirm,Check,Brake,Scan,Verify,Park,Launch,Commit,Plan,Finished};
enum Cause {Normal,Operator,Jump,Camera,Counter,Boundary,Range,Lost};
struct State {
    double pan=0,settled=0;
    int32_t phase=0,action=0,flags=0,epoch=0,cause=0,op=0;
};
static_assert(sizeof(State)==40);
struct Lane {
    bool active=false,recover=false,hold=false,check=false,canPlan=false;
    double now=0,last=-1,lastSample=-1,blind=-1,sweep=0,since=0,settled=0,peak=0;
    V rolling,anchor;
    double yaw=0;
    int good=0,cause=Normal,pending=0,phase=0;
    unsigned slot=0;
    bool observe=false;
    void sync(Tracker &t){
        require(t.out.phase>=phase&&t.out.phase<=phase+1);
        if(t.out.phase!=phase){
            phase=t.out.phase;
            std::printf("MISSION_PHASE slot=%u t=%.3f phase=%d accepted=%d visited=%d\n",
                        slot,now,phase,t.out.accepted,t.out.visited);
        }
    }
    void save(const Tracker &t){anchor=t.s.pos;yaw=t.s.yaw;}
    bool request(Tracker &t,const Planner &p,int why){
        if(!t.launched||t.out.phase>=mapping::Exit||p.pushing)return false;
        recover=true;hold=check=observe=canPlan=false;since=now;settled=0;rolling={};
        cause=why;t.restart(t.epoch+1);t.clearVotes();
        std::printf("MISSION_LOST slot=%u t=%.3f cause=%d epoch=%d phase=%d dark=%d\n",
                    slot,now,why,t.epoch,t.out.phase,p.DarkUsed);
        return true;
    }
    State state(Tracker &t,int action=Idle,double rate=0){
        sync(t);
        return {rate,settled,phase,action,int(recover)|(int(check)<<1)|(int(hold)<<2)|
            (int(t.candidate)<<3)|(int(observe)<<4),t.epoch,cause,pending};
    }
    void infrared(Tracker &t){
        if(t.out.phase==mapping::Explore&&peak>.065)t.out.phase=mapping::Collect;
    }
    void image(Tracker &t,const Planner &p,int hi,int lo){
        bool fresh=t.launched&&now>lastSample;
        if(fresh)lastSample=now;
        if(hi<4){
            if(fresh&&!recover&&!check)pending=localization::Blind;
            if(t.launched&&blind<0)blind=now;
            good=0;last=-1;t.clearVotes();t.clearImage();
            return;
        }
        if(t.launched&&last>=0&&now-last>.32&&blind<0)blind=last;
        last=now;
        if(blind>=0){
            if(!fresh||++good<3)return;
            if(now-blind>.85||recover)request(t,p,Camera);
            blind=-1;good=0;
        }
        if(!t.launched){
            if(hi-lo>25)pending=localization::Opening;
        }else if(recover){
            if(fresh&&!hold&&settled>=.18)pending=localization::Sweep;
        }else if(fresh)pending=localization::Frame;
        else if(!check){observe=true;infrared(t);}
    }
    State drive(Tracker &t,const Planner &p,double dt){
        require(dt>0&&dt<=.25);
        if(phase==mapping::Done)return state(t,Finished);
        if(last<0||now-last>.32){
            if(t.launched&&blind<0)blind=now;
            good=0;return state(t,Wait);
        }
        if(blind>=0)return state(t,Confirm);
        if(check)return state(t,Check);
        if(recover){
            if(now-since>14)hold=true;
            if(hold)return state(t,Park);
            if(t.s.speed>.045||rolling.len()>.008){settled=0;t.resetSweep();}
            else settled+=dt;
            if(settled<.18)return state(t,Brake);
            return state(t,t.candidate?Verify:Scan,180);
        }
        if(!t.launched){
            sweep+=214*dt;
            if(sweep>=360)pending=localization::Commit;
            return state(t,pending?Commit:Launch,214);
        }
        auto &m=t.out;
        if(m.phase==mapping::Explore&&(m.known==90||p.FrontierExhausted)&&m.pads&&m.visited==m.pads)
            m.phase=mapping::Collect;
        canPlan=true;return state(t,Plan);
    }
    State event(Tracker &t,const Planner &p,int op,int hi,int lo,double stamp,double dt,
                double displacement,double angle,double ir){
        require(active&&!pending&&stamp>=now&&displacement>=0&&angle>=0&&ir>=0&&lo<=hi);
        now=stamp;observe=canPlan=false;
        // Check the estimator and separately the integrity of its display mirror.
        // Only magnitudes of the mirror residuals are transmitted.
        if(op==Manual)request(t,p,Operator);
        else if(t.launched&&!recover&&((t.s.pos-anchor).len()>=.055||
            std::abs(std::remainder(t.s.yaw-yaw,360.))>=8||displacement>=.055||angle>=8))
            request(t,p,Jump);
        if(op==Tick)return drive(t,p,dt);
        if(op==Image){peak=ir;image(t,p,hi,lo);}
        else require(op==Manual);
        return state(t);
    }
    State result(Tracker &t,const Planner *p,int op){
        using namespace localization;
        pending=0;
        auto &s=t.s;
        if(op==localization::Commit&&t.launched){save(t);observe=true;}
        if(op==Motion&&t.launched){
            if(s.status==Encoder)request(t,*p,Counter);
            if(recover)rolling=rolling*.88+s.delta*(.12/t.motionDt);
            else{
                save(t);
                if(!check&&p->pushing){
                    double pos=s.pos.dot(p->pushAxis);
                    bool side=std::abs(p->pushAxis.x)>.5;
                    double edge=side?t.width():t.height();
                    if(t.out.phase==mapping::Push&&pos>edge)t.out.phase=mapping::Exit;
                    // Lateral pushes can accumulate >75 mm encoder overrun under load.
                    // Keep driving until the estimated trailing edge clears that uncertainty.
                    else if(t.out.phase==mapping::Exit&&pos>edge+(side?.084+.13:.099+.05))
                        t.out.phase=mapping::Done;
                }
            }
        }
        if(op==Frame){
            check=s.status==localization::Check;
            if(s.status==localization::Boundary)request(t,*p,mission::Boundary);
            else if(s.status==RangeConflict)request(t,*p,Range);
            else if(s.status==localization::Lost)request(t,*p,mission::Lost);
            if(!recover&&!check){save(t);observe=true;infrared(t);}
        }
        if(op==Sweep){
            if(s.status==Hold)hold=true;
            if(s.status==Fixed){
                recover=false;save(t);
                std::printf("MISSION_FIXED slot=%u t=%.3f epoch=%d phase=%d dark=%d\n",
                            slot,now,t.epoch,t.out.phase,p->DarkUsed);
            }
        }
        return state(t);
    }
};
struct Service {
    Lane lanes[2];
    unsigned events=0,ticks=0,images=0,manual=0,plans=0;
    State call(localization::Input in,localization::Service &tracker,navigation::Service &planner){
        require(in.read<uint32_t>()==magic);
        unsigned k=in.read<uint8_t>(),op=in.read<uint8_t>(),hi=in.read<uint8_t>(),lo=in.read<uint8_t>();
        double stamp=in.number(),dt=in.number(),offset=in.number(),angle=in.number(),ir=in.number();
        require(k<2&&op>=Tick&&op<=Manual&&in.p==in.end&&planner.routes[k]);
        auto &t=tracker.slots[k];auto &l=lanes[k];
        auto reply=l.event(t,*planner.routes[k],op,hi,lo,stamp,dt,offset,angle,ir);
        if(planner.epoch[k]!=t.epoch){
            t.begin(t.out.phase);
            planner.update(k,t,false,l.recover);
        }
        events++;ticks+=op==Tick;images+=op==Image;manual+=op==Manual;plans+=reply.action==Plan;
        return reply;
    }
    State pose(localization::Input in,localization::Service &tracker,navigation::Service &planner,bool prepared=false){
        require(in.end-in.p>=12&&in.p[4]<2);
        unsigned k=in.p[4],op=in.p[5];bool fresh=in.p[6]&localization::Fresh;
        Lane &l=lanes[k];
        if(fresh){require(op==localization::Init||op==localization::Motion);l=Lane{};l.active=true;l.slot=k;}
        require(l.active&&(l.pending?op==unsigned(l.pending):op==localization::Motion||op==localization::Init));
        Planner *p=fresh?nullptr:planner.routes[k].get();
        tracker.call(in,l.recover,p&&p->pushing,prepared);
        auto &t=tracker.slots[k];
        auto state=l.result(t,p,op);
        planner.update(k,t,fresh,l.recover);
        return state;
    }
    void authorize(unsigned k){
        require(k<2&&lanes[k].canPlan);lanes[k].canPlan=false;
    }
    void report()const{
        std::printf("MISSION_EXIT events=%u ticks=%u images=%u manual=%u plans=%u\n",events,ticks,images,manual,plans);
    }
};
inline void tests(){
    Tracker t;Planner p(t);Lane l;l.active=true;
    auto tick=[&](double stamp){return l.event(t,p,Tick,0,0,stamp,.01,0,0,0);};
    require(tick(0).action==Wait);
    l.event(t,p,Image,12,6,.01,0,0,0,0);
    require(tick(.02).action==Launch);
    t.launched=true;t.s.pos=t.point(13);l.save(t);
    t.out.pads=t.out.visited=1;p.FrontierExhausted=true;
    require(tick(.03).phase==mapping::Collect&&l.canPlan);
    p.DarkUsed=true;
    require(tick(.5).action==Wait&&!l.canPlan);
    for(double a:{1.5,1.54,1.58})l.event(t,p,Image,55,1,a,0,0,0,0);
    require(l.recover&&l.cause==Camera&&tick(1.59).action==Brake);
    for(int n=1;n<=18;n++)tick(1.59+n*.01);
    require(tick(1.79).action==Scan);
    t.s.speed=.06;require(tick(1.8).action==Brake);
    l.last=16;require(tick(16).action==Park);
    require(l.request(t,p,Operator)&&!l.hold&&t.epoch==2);
    t.s.status=localization::Fixed;l.result(t,&p,localization::Sweep);
    require(!l.recover&&p.DarkUsed&&t.out.phase==mapping::Collect);
    t.out.phase=mapping::Push;l.sync(t);p.pushing=true;p.pushAxis={1,0};
    require(!l.request(t,p,Operator));
    t.s.pos={t.width()+.002,0};require(l.result(t,&p,localization::Motion).phase==mapping::Exit);
    t.s.pos.x=t.width()+.146;require(l.result(t,&p,localization::Motion).phase==mapping::Exit);
    t.s.pos.x=t.width()+.22;require(l.result(t,&p,localization::Motion).phase==mapping::Done);
    require(tick(16.05).action==Finished&&!l.canPlan);
    Tracker a;Planner b(a);Lane f;f.active=true;a.launched=true;
    f.event(a,b,Image,200,1,0,0,0,0,.066);
    require(f.result(a,&b,localization::Frame).phase==mapping::Collect);
    a.s.status=localization::Encoder;f.result(a,&b,localization::Motion);
    require(f.recover&&f.cause==Counter);
    bool rejected=false;
    try{Service{}.authorize(0);}catch(const std::exception&){rejected=true;}
    require(rejected);
    puts("MISSION_UNIT_PASS launch timeout infrared frontier debounce brake scan hold retry encoder push exit done gate");
}
} // namespace mission
