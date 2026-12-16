using System;
using System.IO;
using System.Diagnostics;
using static System.Math;
namespace ChuHe {
    public sealed partial class LoongCamera {
        internal const int MissionBytes=40;
        internal readonly bool checkMission=Environment.GetEnvironmentVariable("CHUHE_COMPARE_MISSION")=="1";
        internal int missionEvents,missionChecks,missionDiffs,missionTicks,missionPlans;
        double missionMs,missionMax;
        internal void QueryMission(){
            int len=(int)stream.Position;
            stream.Position=0;
            writer.Write(Magic);writer.Write(++seq);writer.Write(len-16);writer.Write(95);
            stream.Position=len;writer.Write(Crc(stream.GetBuffer(),len));
            long start=Stopwatch.GetTimestamp();
            net.Write(stream.GetBuffer(),0,len+4);Read(20+MissionBytes);
            if(BitConverter.ToUInt32(reply,0)!=Magic||BitConverter.ToInt32(reply,4)!=seq||
               BitConverter.ToInt32(reply,8)!=MissionBytes||BitConverter.ToInt32(reply,12)!=95||
               BitConverter.ToUInt32(reply,16+MissionBytes)!=Crc(reply,16+MissionBytes))
                throw new IOException("mission sequence or CRC");
            double cost=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            missionMs+=cost;missionMax=Max(missionMax,cost);
            if(++missionEvents==1)log?.Invoke("MISSION_LINK LA464 MIS1");
        }
        void MissionStats(){
            if(missionEvents>0)log?.Invoke(FormattableString.Invariant(
                $"MISSION_STATS events={missionEvents} ticks={missionTicks} plans={missionPlans} checks={missionChecks} mismatches={missionDiffs} mean_ms={missionMs/missionEvents:F3} max_ms={missionMax:F3}"));
        }
    }

    public sealed partial class VisionPilot {
        // The standalone tile recognizer test supplies a prelocalized pilot without POS2.
        bool UseMission=>remote!=null&&(poseStarted||!localized);
        static readonly string[] reasons={"","手动重定位","位姿跳变","图像中断","编码器跳变","边界冲突","测距冲突","观测丢失"};
        static readonly string[] labels={"","等待图像","确认图像","核对位置","停车定位","全场重定位","复核位置","证据不足 停车","扫描发车位","扫描发车位","","任务完成"};
        int missionAction;
        double missionPan;
        PoseOp requested;
        bool allowObserve;
        void ReadMission(byte[] b,int pos,bool motion){
            int Get(int n)=>BitConverter.ToInt32(b,pos+16+4*n);
            int phase=Get(0),action=Get(1),flags=Get(2),epoch=Get(3),cause=Get(4),op=Get(5);
            double rate=BitConverter.ToDouble(b,pos),rest=BitConverter.ToDouble(b,pos+8);
            if(phase<(int)stage||phase>4||action<0||action>=labels.Length||flags<0||flags>31||
               epoch<poseEpoch||epoch>poseEpoch+1||cause<0||cause>=reasons.Length||op<0||op==1||op>6||
               !(Abs(rate)<=214&&rest>=0&&rest<16)||((flags&1)!=0&&cause==0)||
               (action==10&&((flags&7)!=0||phase==4||!localized)))throw new IOException("mission state");
            if(!motion)stage=(Phase)phase; // Motion publishes the same phase with the contact snapshot.
            missionPan=rate;missionAction=action;requested=(PoseOp)op;allowObserve=(flags&16)!=0;
            if(epoch>poseEpoch){
                poseEpoch=epoch;Recovering=true;rollingSpeed=new V();recoveryReason=reasons[cause];
                scanCount=0;scanMargin=0;command=new V();panRate=0;
                nav.CancelRoute();planReference?.CancelRoute();nav.action="停车定位";
                ClearMapVotes();map.ResetVotes();map.changes.Add("lost="+recoveryReason);
            }
            if(Recovering&&(flags&1)==0)FinishRecovery();
            if(Recovering!=((flags&1)!=0))throw new IOException("mission recovery sequence");
            badFrames=(flags&2)!=0?1:0;held=(flags&4)!=0;hasCandidate=(flags&8)!=0;settled=rest;
            if(CheckingPose||held){command=new V();panRate=0;nav.action=held?labels[7]:labels[3];}
        }
        void MissionEvent(int kind,double dt=0,int hi=0,int lo=0,double peak=0,byte[] image=null,double pitch=0,double vfov=0,double relativePan=0){
            try{
                if(!poseStarted){BeginPose(PoseOp.Init);ReplyPose();}
                remote.Begin();var w=remote.writer;
                w.Write(0x3153494d);w.Write((byte)(batchPose?1:0));w.Write((byte)kind);
                bool capture=kind==2&&remote.full;
                w.Write((byte)(capture?0:hi));w.Write((byte)(capture?0:Min(lo,hi)));w.Write(time);w.Write(dt);
                w.Write(armed?(pose-lastPose).Length:0);w.Write(armed?Abs(IEEERemainder(heading-lastYaw,360)):0);w.Write(peak);
                if(capture){
                    remote.FrameData(image,width,h,pitch,vfov,exposure,warp,diameter,relativePan,showNext);
                    remote.ExchangeRGB(96);
                    if(remote.compareRgb&&(hi!=remote.reply[56]||Min(lo,hi)!=remote.reply[57]))throw new IOException("RGB brightness mismatch");
                    hi=remote.reply[56];lo=remote.reply[57];openingMask=remote.reply[58];
                }else remote.QueryMission();
                if(remote.checkMission)CompareMission(kind,dt,hi,lo,peak);
                ReadMission(remote.reply,16,false);
                if(kind==1){
                    if(missionAction==0||missionAction==9&&requested!=PoseOp.Commit)throw new IOException("mission drive");
                    remote.missionTicks++;
                    if(missionAction==10)remote.missionPlans++;
                }
            }catch(Exception e){
                command=new V();panRate=0;nav.Stop();remote.fault=e.Message;throw;
            }
        }
        void MissionDrive(double dt,double flashHz){
            MissionEvent(1,dt);
            if(missionAction==10){DriveGuest(1/flashHz);return;}
            nav.action=labels[missionAction];panRate=missionPan;
            if(missionAction!=9)return;
            BeginPose(PoseOp.Commit);ReplyPose();
            if(remote.checkPose)CompareFrame(PoseOp.Commit,null);
            if(remoteStation<0){nav.action="定位待确认";return;}
            trail.Add(pose);localized=true;ReceiveMap(remote.reply,152,0);
            UseViews();Anchor();nav.action="定位完成";
        }
        void MissionImage(byte[] image,int hi,int lo,double pitch,double vfov,double relativePan,double[] ir,double[] ranges){
            double peak=0;
            if(ir!=null&&(remote.full||hi>=4))for(int i=0;i<8;i++)peak=Max(peak,ir[i]);
            MissionEvent(2,0,hi,lo,peak,image,pitch,vfov,relativePan);
            if(remote.full)hi=remote.reply[56];
            if(hi<4){
                if(requested==PoseOp.Blind)RemoteFrame(requested,ranges);
                Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);ClearMapVotes();map.ResetVotes();
                return;
            }
            pan=relativePan;
            if(requested==0&&!allowObserve)return;
            front=new V(0,1).Rot(CameraYaw);right=new V(front.z,-front.x);eye=pose+front*.073;
            cp=Cos(pitch*V.Rad);sp=Sin(pitch*V.Rad);focal=height*.5/Tan(vfov*V.Rad*.5);
            rgb=image;
            Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);
            PoseOp task=requested;
            if(task!=0)RemoteFrame(task,ranges);
            if(task==PoseOp.Opening&&(!remote.full||remote.compareRgb))SaveView(image);
            if(allowObserve){
                eye=pose+front*.073;Anchor();irPeak=peak;bearing=new V();
                for(int i=0;i<8;i++)bearing+=new V(0,ir[i]).Rot(heading+i*45);
                bearing=bearing/Max(.04,bearing.Length);
                ObserveFrame();
            }
            rgb=null;
        }
    }
}
