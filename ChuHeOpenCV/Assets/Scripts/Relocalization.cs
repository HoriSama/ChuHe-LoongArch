using System;
using System.Collections.Generic;
using static System.Math;

namespace ChuHe {
    // A stationary sweep collects evidence in body coordinates. No Trial or hidden map.
    public sealed partial class VisionPilot {
        public bool Recovering {get;private set;}
        public int recoveries,scanCount;
        public double scanMargin;
        public string recoveryReason="";
        bool armed,held,hasCandidate;
        V lastPose,candidate,rollingSpeed;
        double imuYaw,scanStart;
        double lastYaw,candidateYaw,settled,blindSince=-1,scanArc,lastPan;
        int badFrames,goodAfterLoss;
        readonly List<V> paint=new List<V>(),inside=new List<V>(),outside=new List<V>();
        readonly double[] beams=new double[8];
        int beamCount;
        readonly List<V> edges=new List<V>();
        void Anchor(){
            lastPose=pose;lastYaw=heading;armed=true;
        }
        void ResetSweep(){
            paint.Clear();inside.Clear();outside.Clear();edges.Clear();
            Array.Clear(beams,0,8);beamCount=0;scanArc=0;
        }
        public void RequestRecovery(string reason="手动重定位"){
            if(remote!=null&&poseStarted){MissionEvent(3);return;}
            if(!localized||stage==Phase.Exit||nav.InContact)return;
            poseEpoch++;Recovering=true;held=false;settled=0;rollingSpeed=new V();hasCandidate=false;
            scanStart=time;recoveryReason=reason;scanCount=badFrames=0;scanMargin=0;
            command=new V();panRate=0;nav.CancelRoute();planReference?.CancelRoute();nav.action="停车定位";
            ClearMapVotes();ResetSweep();Array.Clear(recentPiece,0,90);map.ResetVotes();zeroCount=0;
            map.changes.Add("lost="+reason);
        }
        void MonitorMotion(){
            if(remote!=null||!armed||Recovering||stage==Phase.Exit||nav.InContact)return;
            if(!((pose-lastPose).Length<.055&&Abs(IEEERemainder(heading-lastYaw,360))<8))
                RequestRecovery("位姿跳变");
        }
        // A short-lived TOF landmark is evidence for consistency, never a map write.
        readonly double[] recentPiece=new double[90];
        public bool CheckingPose=>badFrames>0&&!Recovering;
        int EdgeConflicts(){
            int miss=0;
            double w=Max(1,4*cell+.14),h=4.5*cell+.14;
            for(int k=-3;k<=3;k++){
                int count=0;
                V ray=front+right*(k*.17);
                for(int r=0;r<14;r++){
                    V point=eye+ray*(.17+r*.055);
                    double edge=Max(Abs(point.x)-w,Abs(point.z)-h);
                    if(Abs(edge)<.065)continue;
                    Ink ink=At(point);
                    if((edge>0&&ink==Ink.Blue)||(edge<0&&ink==Ink.Grey))count++;
                }
                if(count>=2)miss++;
            }
            return miss;
        }
        void RememberBeams(double[] ranges){
            if(ranges==null||ranges.Length!=8)return;
            for(int i=0;i<8;i++){
                double r=ranges[i];
                if(!(r>.01&&r<1.25))continue;
                V dir=new V(0,1).Rot(heading+45*i);
                V end=pose+dir*(r+Sample.SensorOffset(i));
                int index=map.Index(end);
                if(index<0||map.Open(index))continue;
                V gap=map.points[index]-end;
                if(Abs(gap.Length-.10)<.012&&V.Dot(dir,gap)>.06)recentPiece[index]=time+.35;
            }
        }
        void MonitorSensors(double[] ranges){
            if(!armed||Recovering||nav.InContact||stage==Phase.Exit)return;
            int conflict=0;
            if(ranges!=null&&ranges.Length==8){
                for(int i=0;i<8;i++){
                    if(!(ranges[i]>.01&&ranges[i]<=1.5))continue;
                    V ray=new V(0,1).Rot(heading+i*45);
                    bool inconsistent=false;
                    if(ranges[i]<1.4){
                        V end=pose+ray*(ranges[i]+Sample.SensorOffset(i));
                        int index=map.Index(end);
                        if(index<0||map.Open(index)||Abs((end-map.points[index]).Length-.10)>.038)
                            inconsistent=true;
                    }
                    for(int j=0;j<90;j++){
                        if(map.kind[j]!=Feature.White&&map.kind[j]!=Feature.Black&&recentPiece[j]<=time)continue;
                        V q=map.points[j]-pose;
                        double depth=V.Dot(q,ray);
                        // A known cylinder cuts the centre of a beam that instead sees far past it.
                        if(depth>.16&&depth<.9&&q.Length*q.Length-depth*depth<.0049&&
                           ranges[i]+Sample.SensorOffset(i)>depth+.04){inconsistent=true;break;}
                    }
                    if(inconsistent)conflict++;
                }
            }
            int edge=EdgeConflicts();
            bool suspect=conflict>=2||edge>=3||edge>=1&&conflict>=1;
            badFrames=suspect?badFrames+1:0;
            if(badFrames>=2)RequestRecovery(edge>=3?"边界冲突":"测距冲突");
            else if(badFrames>0){command=new V();panRate=0;nav.action="核对位置";}
            else if(fixAge>2&&SigmaMm>24)RequestRecovery("观测丢失");
        }
        bool RecoveryDrive(double dt){
            if(!Recovering)return false;
            if(time-scanStart>14)held=true;
            if(held){nav.action="证据不足 停车";return true;}
            // One encoder pulse in 10 ms is 18.4 mm/s. Use signed, filtered
            // velocity so a one-tick reversal cannot restart a stationary sweep.
            if(speed>.045||rollingSpeed.Length>.008){settled=0;resetArc=true;ResetSweep();}
            else settled+=dt;
            if(settled<.18){nav.action="停车定位";return true;}
            panRate=180;nav.action=hasCandidate?"复核位置":"全场重定位";
            return true;
        }
        // Sample ground lines directly in the calibrated camera plane. No assumed X/Z or yaw.
        void CaptureSector(double[] ranges){
            if(held||settled<.18)return;
            if(remote!=null){RemoteFrame(PoseOp.Sweep,ranges);return;}
            if(beamCount>0){
                double step=IEEERemainder(pan-lastPan,360);
                if(step<2)return;
                if(step>45){ResetSweep();return;}
                scanArc+=step;
            }
            lastPan=pan;
            front=new V(0,1).Rot(pan);right=new V(front.z,-front.x);eye=front*.073;
            for(int r=0;r<22;r++){
                double depth=.14+.024*r;
                int span=(int)(depth*.59/.004);
                int begin=0;Ink last=Ink.None;
                for(int k=-span;k<=span;k++){
                    Ink color=At(eye+front*depth+right*(.004*k),.00015);
                    if(color==Ink.White&&last==Ink.Blue)begin=k+1000;
                    if(color!=Ink.White){
                        int start=begin-1000;
                        if(color==Ink.Blue&&begin>0&&k-start>=3&&k-start<=15)
                            paint.Add(eye+front*depth+right*((start+k-1)*.002));
                        begin=0;
                    }
                    last=color;
                }
            }
            for(int k=-2;k<=2;k++){
                Ink prev=Ink.None;
                V ray=front+right*(k*.21);
                for(int r=0;r<20;r++){
                    V point=eye+ray*(.19+r*.067);
                    Ink color=At(point);
                    if(color==Ink.Blue)inside.Add(point);
                    if(color==Ink.Grey){
                        outside.Add(point);
                        if(prev==Ink.Blue)edges.Add(point-ray*.0335);
                    }
                    prev=color;
                }
            }
            if(ranges!=null&&ranges.Length==8)
                for(int i=0;i<8;i++)if(ranges[i]>=0&&ranges[i]<=1.5)beams[i]+=ranges[i];
            beamCount++;
            if(scanArc<350)return;
            scanCount++;
            bool found=Solve(out V p,out double yaw);
            map.changes.Add("scan="+scanCount+"/"+paint.Count+"/"+(int)scanMargin);
            ResetSweep();
            if(found&&hasCandidate&&(p-candidate).Length<.012&&Abs(IEEERemainder(yaw-candidateYaw,360))<1.5){
                pose=(candidate+p)*.5;heading=candidateYaw+.5*IEEERemainder(yaw-candidateYaw,360);
                pxx=pzz=16e-6;pxz=0;fixAge=0;badFrames=0;
                FinishRecovery();
            }else{
                candidate=p;candidateYaw=yaw;hasCandidate=found;
                if(scanCount>=4){held=true;panRate=0;nav.action="证据不足 停车";}
            }
        }
        void FinishRecovery(){
            trail.Add(pose);recoveries++;Recovering=false;panRate=0;
            Anchor();map.changes.Add("recovered="+recoveries);
            nav.action="定位恢复";nav.revision++;
        }
        const int bins=96;
        readonly int[] hx=new int[bins],hz=new int[bins];
        int Peak(int[] hist,out double offset){
            int best=0,idx=0;
            for(int i=0;i<bins;i++){
                int n=hist[(i+bins-1)%bins]+hist[i]+hist[(i+1)%bins];
                if(n>best){idx=i;best=n;}
            }
            offset=idx*cell/bins;return best;
        }
        int Bin(double x)=>((int)Round(x*bins/cell)%bins+bins)%bins;
        // Find orientation modulo 90 degrees and translation modulo one grid interval.
        bool Fit(out double angle,out double x,out double z){
            angle=x=z=0;
            if(paint.Count<55)return false;
            int best=0;
            for(int a=0;a<90;a++){
                Array.Clear(hx,0,bins);Array.Clear(hz,0,bins);
                double s=Sin(a*V.Rad),c=Cos(a*V.Rad);
                foreach(V p in paint){hx[Bin(p.x*c+p.z*s)]++;hz[Bin(p.z*c-p.x*s)]++;}
                int nx=Peak(hx,out double ox),nz=Peak(hz,out double oz);
                if(Min(nx,nz)<12||nx+nz<=best)continue;
                best=nx+nz;angle=a;x=ox;z=oz;
            }
            if(best<paint.Count*.32)return false;
            for(int iter=0;iter<4;iter++){
                double rx=0,rz=0,dx=0,dz=0,d2=0,dr=0;
                int nx=0,nz=0;
                foreach(V q in paint){
                    V p=q.Rot(angle);
                    double a=IEEERemainder(p.x-x,cell),b=IEEERemainder(p.z-z,cell);
                    if(Abs(a)<.006){nx++;rx+=a;dx+=p.z;dr+=a*p.z;d2+=p.z*p.z;}
                    if(Abs(b)<.006){nz++;rz+=b;dz-=p.x;dr-=b*p.x;d2+=p.x*p.x;}
                }
                if(nx<15||nz<15)return false;
                double den=d2-dx*dx/nx-dz*dz/nz;
                if(den<.3)return false;
                double step=-(dr-rx*dx/nx-rz*dz/nz)/den;
                angle+=step/V.Rad;x+=(rx+step*dx)/nx;z+=(rz+step*dz)/nz;
            }
            return true;
        }
        double Match(V p,double yaw,V[] blue,V[] grey,out int hits){
            hits=0;
            double w=Max(1,4*cell+.14),h=4.5*cell+.14;
            int misses=0;
            foreach(V q in blue)if(Abs(p.x+q.x)>w+.015||Abs(p.z+q.z)>h+.015)misses++;
            foreach(V q in grey)if(Abs(p.x+q.x)<w-.02&&Abs(p.z+q.z)<h-.02)misses++;
            double score=-240.0*misses/(blue.Length+grey.Length);
            for(int i=0;i<8;i++){
                double r=beams[i]/beamCount;
                if(!(r>.01&&r<=1.5))continue;
                V dir=new V(0,1).Rot(yaw+45*i);
                V origin=p+dir*Sample.SensorOffset(i);
                double expected=1.5;
                for(int j=0;j<90;j++){
                    if(map.kind[j]!=Feature.White&&map.kind[j]!=Feature.Black)continue;
                    V d=map.points[j]-origin;
                    double a=V.Dot(d,dir),b=.01-V.Dot(d,d)+a*a;
                    if(a>0&&b>=0)expected=Min(expected,a-Sqrt(b));
                }
                if(expected<1.45&&Abs(expected-r)<.024){hits++;score+=5;}
                else if(expected+.045<r)score-=5;
                else if(r<1.4){
                    V end=origin+dir*r;
                    int j=map.Index(end);
                    if(j<0||map.Open(j))score-=2;
                }
            }
            // The gyro integral is independent of the primary pose register. It only
            // resolves grid rotations, never the position or the fine visual angle.
            if(imuDrops==0&&Abs(IEEERemainder(yaw-imuYaw,360))<15)score+=5;
            return score;
        }
        bool Solve(out V result,out double yaw){
            result=new V();yaw=scanMargin=0;
            if(inside.Count<80||!Fit(out double angle,out double x,out double z))return false;
            double best=double.NegativeInfinity,second=best;
            int support=0;
            for(int k=0;k<4;k++){
                double a=angle+90*k;
                V phase=new V(x,z).Rot(90*k);
                V[] blue=inside.ConvertAll(v=>v.Rot(a)).ToArray(),grey=outside.ConvertAll(v=>v.Rot(a)).ToArray();
                for(int i=-5;i<=5;i++)for(int j=-5;j<=5;j++){
                    V p=new V(i*cell-phase.x,(j+.5)*cell-phase.z);
                    int index=map.Index(p);
                    if(index<0||map.kind[index]==Feature.White||map.kind[index]==Feature.Black)continue;
                    double score=Match(p,a,blue,grey,out int hits);
                    if(score>best){second=best;best=score;support=hits;result=p;yaw=a;}
                    else second=Max(second,score);
                }
            }
            scanMargin=best-second;
            if(!(best>=0&&scanMargin>=3)||double.IsInfinity(scanMargin))return false;
            if(support>=1)return true;
            if(imuDrops>0||Abs(IEEERemainder(yaw-imuYaw,360))>=15)return false;
            int vertical=0,horizontal=0;
            foreach(V q in edges){
                V e=result+q.Rot(yaw);
                double ex=Abs(e.x)-Max(1,4*cell+.14),ez=Abs(e.z)-(4.5*cell+.14);
                if(Abs(ex)<.05&&ez<-.07)vertical++;
                if(Abs(ez)<.05&&ex<-.07)horizontal++;
            }
            return vertical>=3&&horizontal>=3;
        }
    }
}
