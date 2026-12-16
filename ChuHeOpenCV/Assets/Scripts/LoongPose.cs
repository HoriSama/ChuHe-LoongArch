using System;
using System.Diagnostics;
using System.IO;
using static System.Math;

namespace ChuHe {
    // POS2 uses the vision connection's sequence, timeout and CRC. One request
    // in flight. Type 92 is outside the 1..90 OpenCV candidate count range.
    public sealed partial class LoongCamera {
        const int PoseType=92, PoseBytes=136+MapBytes+MissionBytes;
        int poseCalls;
        long poseTraffic;
        double poseCost,poseWorst;
        internal byte[] QueryPose(){
            int len=(int)stream.Position;
            stream.Position=0;
            writer.Write(Magic);writer.Write(++seq);writer.Write(len-16);writer.Write(PoseType);
            stream.Position=len;writer.Write(Crc(stream.GetBuffer(),len));
            long start=Stopwatch.GetTimestamp();
            net.Write(stream.GetBuffer(),0,len+4);
            Read(20+PoseBytes);
            if(BitConverter.ToUInt32(reply,0)!=Magic||BitConverter.ToInt32(reply,4)!=seq||
                BitConverter.ToInt32(reply,8)!=len-16||BitConverter.ToInt32(reply,12)!=PoseType||
                BitConverter.ToUInt32(reply,16+PoseBytes)!=Crc(reply,16+PoseBytes))
                throw new IOException("localization sequence or CRC");
            double cost=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            poseCalls++;poseCost+=cost;poseWorst=Max(poseWorst,cost);poseTraffic+=len+4;
            if(poseCalls==1)log?.Invoke("POSE_LINK LA464 POS2");
            return reply;
        }
        void PoseStats(){
            if(poseCalls!=0)log?.Invoke(FormattableString.Invariant(
                $"POSE_STATS requests={poseCalls} bytes={poseTraffic} mean_rtt_ms={poseCost/poseCalls:F3} max_rtt_ms={poseWorst:F3}"));
        }
    }

    public sealed partial class VisionPilot {
        internal bool batchPose;
        bool poseStarted,resetArc;
        int poseEpoch,remoteStation=-1;
        V remoteDelta;
        enum PoseOp:byte { Motion=1,Opening,Commit,Frame,Sweep,Blind,Init }
        enum PoseStatus { Ok,Check,Boundary,RangeConflict,Lost,Encoder,Candidate,Fixed,Hold,NoMatch }
        PoseOp poseRequest;
        BinaryWriter BeginPose(PoseOp op){
            if(remote.checkPose)PrepareComparison();
            remote.Begin();
            var w=remote.writer;
            w.Write(0x32534f50);w.Write((byte)(batchPose?1:0));w.Write((byte)op);
            poseRequest=op;
            w.Write((byte)(poseStarted?0:1));w.Write((byte)0);w.Write(0);
            if(!poseStarted)w.Write(cell);
            if(op==PoseOp.Commit)w.Write(time);
            return w;
        }
        // Run-length encode the camera's colour classes. No projection, world
        // coordinate, seed, lamp ID or reference pose is included.
        void WriteImage(BinaryWriter w){
            w.Write(width);w.Write(h);w.Write(cp);w.Write(sp);w.Write(focal);w.Write(warp);w.Write(pan);
            int last=-1,n=0,prior=-1,c=0;
            for(int i=0;i<rgb.Length;i+=3){
                int packed=rgb[i]|rgb[i+1]<<8|rgb[i+2]<<16;
                if(packed!=prior){prior=packed;c=(int)Classify(i);}
                if(n!=0&&(last!=c||n==8192)){w.Write((ushort)(((n-1)<<3)|last));n=0;}
                n++;last=c;
            }
            w.Write((ushort)(((n-1)<<3)|last));
        }
        PoseStatus ReplyPose(){
            try{
                byte[] b=remote.QueryPose();
                double Value(int k){
                    double v=BitConverter.ToDouble(b,16+k*8);
                    if(double.IsNaN(v)||double.IsInfinity(v))throw new IOException("localization nonfinite");
                    return v;
                }
                int Count(int k)=>BitConverter.ToInt32(b,120+k*4);
                int state=Count(4),station=Count(7);
                if(localized&&(CheckingPose||Recovering))VerifyFrozenMap(b);
                if(state<0||state>9||!(station==-1||station==10||station==13||station==16)||
                    Abs(Value(0))>100||Abs(Value(1))>100||Value(6)<0||Value(7)<0)
                    throw new IOException("invalid localization response");
                pose=new V(Value(0),Value(1));heading=Value(2);speed=Value(3);
                gyroBias=Value(4);fixAge=Value(5);pxx=Value(6);pzz=Value(7);pxz=Value(8);
                remoteDelta=new V(Value(9),Value(10));scanMargin=Value(11);imuYaw=Value(12);
                rangeUpdates=Count(0);gridUpdates=Count(1);rejected=Count(2);imuDrops=Count(3);
                remoteStation=station;
                poseStarted=true;resetArc=false;
                if(Recovering&&Count(5)>scanCount){
                    scanCount=Count(5);
                    map.changes.Add("scan="+scanCount+"/"+Count(6)+"/"+(int)scanMargin);
                }
                ReadMission(b,152+LoongCamera.MapBytes,poseRequest==PoseOp.Motion);
                return (PoseStatus)state;
            }catch(Exception e){
                command=new V();panRate=0;remote.fault=e.Message;throw;
            }
        }
        V RemoteMotion(long[] ticks,double gyro,double dt){
            var w=BeginPose(PoseOp.Motion);
            for(int i=0;i<4;i++)w.Write(ticks[i]);
            w.Write(gyro);w.Write(dt);w.Write(wheelScale);
            ReplyPose();
            if(remote.checkPose)CompareMotion(ticks,gyro,dt);
            return remoteDelta;
        }
        void RemoteFrame(PoseOp op,double[] ranges){
            var w=BeginPose(op);
            if(op!=PoseOp.Opening){
                w.Write(time);
                for(int i=0;i<8;i++)w.Write(ranges!=null&&ranges.Length==8?ranges[i]:double.NaN);
                // The tracker reads its own survey in the guest.
            }
            if(op!=PoseOp.Blind&&!remote.full)WriteImage(w);
            ReplyPose();
            if(remote.checkPose)CompareFrame(op,ranges);
        }
    }
}
