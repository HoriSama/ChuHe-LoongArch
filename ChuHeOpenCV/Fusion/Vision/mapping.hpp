#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <stdexcept>

// Persistent semantic survey. Coordinates come from the estimator, not the simulator.
namespace mapping {
constexpr int cells=90;
enum Kind:uint8_t {Unknown,Floor,White,Black,Beacon};
enum Phase:uint8_t {Explore,Collect,Push,Exit,Done};
enum Contact:uint8_t {None,Dark,Lit};
constexpr uint8_t missing=255;
struct Snapshot {
    uint8_t known=0,pads=0,king=missing,red=missing,next=missing,expected=missing;
    uint8_t visited=0,accepted=0,phase=Explore,contact=None,entry=missing;
    uint8_t readNode=missing,readDigit=missing,end=missing,inferred=missing,version=1;
    std::array<uint8_t,cells> flags{},ids{};
};
static_assert(sizeof(Snapshot)==196);
inline void check(bool ok){if(!ok)throw std::runtime_error("invalid map observation");}
struct Survey {
    Snapshot out;
    std::array<uint8_t,cells> kind{},candidate{},prior{};
    std::array<int,cells> votes{};
    std::array<double,cells> observed{},lastSeen{};
    int zeroNode=-1,zeroCount=0,under=-1;
    // This is an estimate at mission end. Unseen intersections remain '?'.
    void report(unsigned slot)const{
        if(!out.known)return;
        char grid[cells+1]{},crossed[cells+1]{};
        for(int i=0;i<cells;i++){
            grid[i]=out.ids[i]?char('0'+out.ids[i]):"?.WB*"[kind[i]];
            crossed[i]=(out.flags[i]&8)?'1':'0';
        }
        std::printf("MAP_BOARD slot=%u known=%u pads=%u king=%d visited=%u accepted=%u grid=%s crossed=%s\n",
            slot,out.known,out.pads,out.king==missing?-1:int(out.king),out.visited,out.accepted,grid,crossed);
    }
    void begin(unsigned phase){
        check(phase<=Done);
        out.phase=phase;
        out.contact=None;
        out.entry=out.readNode=out.readDigit=out.end=out.inferred=missing;
    }
    void clearVotes(){
        votes.fill(0);observed.fill(0);zeroCount=0;
    }
    void advance(){
        out.expected=out.next;out.next=out.red=missing;votes.fill(0);
    }
    void note(int j,uint8_t what,double time,bool lit=false){
        check(j>=0&&j<cells&&what>=Floor&&what<=Beacon);
        if(kind[j]!=what){
            if(kind[j]==Unknown)out.known++;
            if(kind[j]==Beacon)out.pads--;
            if(j==out.king)out.king=missing;
            kind[j]=what;
            if(what==Beacon)out.pads++;
            if(what==Black)out.king=j;
        }
        // Bits 0..2 semantic class, 3 crossed, 4 observed in this packet, 5 flash.
        out.flags[j]=(out.flags[j]&8)|what|16|(lit?32:0);
        lastSeen[j]=time;
        if(lit)out.red=j;
    }
    void clearImage(){
        for(auto &f:out.flags)f&=15;
    }
    int owner(int d)const{
        for(int i=0;i<cells;i++)if(out.ids[i]==d)return i;
        return -1;
    }
    void vote(int j,int d,bool nextMode){
        if(d<0||(out.phase!=Explore&&out.red!=j))return;
        if(candidate[j]!=d){candidate[j]=d;votes[j]=0;}
        if(++votes[j]<2)return;
        if(out.phase==Explore||!nextMode){
            if(d==0||out.ids[j]==d)return;
            int other=owner(d);
            if(other>=0){
                if(votes[j]<=votes[other])return;
                out.ids[other]=0;
            }
            out.ids[j]=d;
        }else out.next=d;
    }
    void observe(int j,int what,bool lit,int d,double time,bool replay,bool nextMode,double ir){
        check(j>=0&&j<cells&&what>=Unknown&&what<=Beacon&&d>=-1&&d<=9);
        if(what==Unknown)return;
        if(what!=Beacon||replay){note(j,what,time);return;}
        if(lit&&out.red!=j){
            if(out.red!=missing)advance();
            votes[j]=0;observed[j]=0;
            if(nextMode&&out.expected>0&&out.expected!=missing&&!out.ids[j]&&owner(out.expected)<0){
                out.ids[j]=out.expected;out.inferred=j;
            }
        }
        note(j,Beacon,time,lit);
        if(lit&&out.phase==Explore)out.phase=Collect;
        if(d>=0){
            bool fresh=observed[j]>0&&time>observed[j]&&time-observed[j]<=.18;
            if(!fresh)votes[j]=0;
            if(fresh&&prior[j]==d&&(out.red==missing||out.red==j)){
                out.readNode=j;out.readDigit=d;
            }
            observed[j]=time;prior[j]=d;
        }
        if(out.phase==Explore||(out.phase==Collect&&out.red==j))vote(j,d,nextMode);
        if(out.phase==Collect&&out.red==missing&&out.accepted>0&&ir<.055&&d==0){
            if(zeroNode!=j){zeroNode=j;zeroCount=0;}
            if(++zeroCount>=3){out.phase=Push;out.end=j;}
        }else if(zeroNode==j)zeroCount=0;
    }
    // Called once per valid odometry tick, including ticks outside any plate.
    void track(int j,double x,double z){
        int previous=under;under=-1;
        if(j<0||j>=cells||kind[j]!=Beacon)return;
        if(std::sqrt(x*x+z*z)<.052&&!(out.flags[j]&8)){
            out.flags[j]|=8;out.visited++;
        }
        if(std::abs(x)>=.070+.023||std::abs(z)>=.087+.023)return;
        under=j;
        if(previous==j||out.phase!=Collect)return;
        out.entry=j;
        if(out.red!=j){out.contact=Dark;return;}
        out.contact=Lit;
        bool last=out.next==0;
        advance();out.accepted++;
        if(last)out.phase=Push;
    }
};

inline void tests(){
    Survey s;
    auto see=[&](int j,double t,int d,bool lit=false){
        s.clearImage();s.begin(s.out.phase);s.observe(j,Beacon,lit,d,t,false,true,0);
    };
    s.note(10,Floor,0);s.note(11,White,0);s.note(12,Black,0);
    check(s.out.known==3&&s.out.king==12&&s.kind[13]==Unknown);
    s.observe(13,Beacon,true,7,0,true,true,0);
    check(s.out.red==missing&&!s.out.ids[13]);
    see(13,1,4);see(13,1.3,4);check(!s.out.ids[13]);
    see(13,1.31,4);check(s.out.ids[13]==4);
    see(15,1.4,4);see(15,1.41,4);check(!s.out.ids[15]);
    see(15,1.42,4);check(s.out.ids[15]==4&&!s.out.ids[13]);
    see(15,1.5,5,true);check(s.out.next==missing);
    see(15,1.51,5,true);check(s.out.next==5);
    s.track(13,0,0);check(s.out.contact==Dark&&s.out.visited==1);
    s.begin(Collect);s.track(13,0,0);check(s.out.contact==None);
    s.track(15,0,0);check(s.out.contact==Lit&&s.out.expected==5&&s.out.accepted==1);
    see(13,1.6,0,true);check(s.out.ids[13]==5&&s.out.inferred==13);
    s.clearVotes();see(13,1.61,0,true);check(s.out.next==missing);
    see(13,1.62,0,true);s.track(13,0,0);
    check(s.out.phase==Push&&s.out.visited==2&&s.out.accepted==2&&s.out.pads==2);
    Survey b;check(b.out.known==0&&b.out.king==missing);
    puts("MAP_UNIT_PASS unknown king opening votes duplicates flashes crossings last-marker reset");
}
} // namespace mapping
