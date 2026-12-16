using System;
using static System.Math;
namespace ChuHe {
    public sealed partial class Navigator {
        internal bool ClearedExit(V position){
            if(!pushing)return false;
            bool side=Abs(pushAxis.x)>.5;
            double limit=side?Max(1,4*map.cell+.14)+Trial.HalfW:4.5*map.cell+.14+Trial.HalfL;
            return V.Dot(position,pushAxis)>limit+(side?.13:.05);
        }
    }
    public sealed partial class VisionPilot {
        // Opt-in C# reference for the old gate. Uses the state before publication.
        // No permission, control command or timestamp goes back to the guest.
        VisionPilot gate;
        int shadowEpoch;
        void CompareMission(int kind,double dt,int hi,int lo,double peak){
            var q=gate??(gate=new VisionPilot(cell));
            q.time=time;q.localized=localized;q.armed=armed;q.stage=stage;
            q.speed=speed;q.rollingSpeed=rollingSpeed;q.hasCandidate=hasCandidate;
            q.held=held;q.badFrames=badFrames;q.Recovering=Recovering;
            if(shadowEpoch!=poseEpoch){
                q.scanStart=time;q.settled=0;shadowEpoch=poseEpoch;
            }
            int action=0,op=0;double rate=0;
            int cause=0;
            bool can=localized&&!nav.InContact&&stage<Phase.Exit;
            if(kind==3&&can)cause=1;
            else if(can&&!Recovering&&((pose-lastPose).Length>=.055||Abs(IEEERemainder(heading-lastYaw,360))>=8))cause=2;
            if(kind==2){
                bool fresh=localized&&time>q.previousFrameTime;
                if(fresh)q.previousFrameTime=time;
                if(hi<4){
                    if(armed&&fresh&&!Recovering&&!CheckingPose&&cause==0)op=(int)PoseOp.Blind;
                    if(armed&&q.blindSince<0)q.blindSince=time;
                    q.goodAfterLoss=0;q.lastFrame=-1;
                }else{
                    if(armed&&q.lastFrame>=0&&time-q.lastFrame>.32&&q.blindSince<0)q.blindSince=q.lastFrame;
                    q.lastFrame=time;
                    if(q.blindSince>=0&&fresh&&++q.goodAfterLoss>=3){
                        if(can&&(time-q.blindSince>.85||Recovering))cause=3;
                        q.blindSince=-1;q.goodAfterLoss=0;
                    }
                    if(q.blindSince<0&&cause==0){
                        if(!localized){if(hi-lo>25)op=(int)PoseOp.Opening;}
                        else if(fresh&&!Recovering)op=(int)PoseOp.Frame;
                        else if(fresh&&!held&&settled>=.18)op=(int)PoseOp.Sweep;
                        else if(!fresh&&!Recovering&&!CheckingPose&&peak>.065&&q.stage==Phase.Explore)q.stage=Phase.Collect;
                    }
                }
            }
            if(cause!=0){
                q.scanStart=time;q.settled=0;q.held=false;q.Recovering=true;shadowEpoch=poseEpoch+1;
            }
            if(kind==1){
                if(stage==Phase.Done)action=11;
                else if(q.lastFrame<0||time-q.lastFrame>.32){
                    if(armed&&q.blindSince<0)q.blindSince=time;
                    q.goodAfterLoss=0;action=1;
                }else if(q.blindSince>=0)action=2;
                else if(q.CheckingPose)action=3;
                else if(q.Recovering){
                    q.panRate=0;q.RecoveryDrive(dt);rate=q.panRate;
                    action=q.held?7:rate==0?4:q.hasCandidate?6:5;
                }else if(!localized){
                    rate=214;q.sweep+=dt*rate;action=q.sweep>=360?9:8;
                    if(action==9)op=(int)PoseOp.Commit;
                }else{
                    action=10;
                    if(q.stage==Phase.Explore&&(map.known==90||nav.FrontierExhausted)&&map.pads>0&&visited==map.pads)
                        q.stage=Phase.Collect;
                }
            }
            byte[] b=remote.reply;
            int Get(int n)=>BitConverter.ToInt32(b,32+4*n);
            remote.missionChecks++;
            if(Get(0)==(int)q.stage&&Get(1)==action&&Get(5)==op&&Get(3)==shadowEpoch&&
                (cause==0||Get(4)==cause)&&BitConverter.ToDouble(b,16)==rate)return;
            if(remote.missionDiffs++==0)remote.log?.Invoke($"MISSION_DIFF t={time:F3} kind={kind} phase={Get(0)}/{q.stage} action={Get(1)}/{action} op={Get(5)}/{op} epoch={Get(3)}/{shadowEpoch} cause={Get(4)}/{cause}");
        }
    }
}
