using System;
using static System.Math;
namespace ChuHe {
    // Opt-in differential test. Independent C# estimator, same observations.
    // No result from this estimator enters the control loop or the POS1 request.
    public sealed partial class LoongCamera {
        internal readonly bool checkPose=Environment.GetEnvironmentVariable("CHUHE_COMPARE_POSE")=="1";
        internal int compared,decisions;
        internal double maxPosition,maxHeading;
        void ComparisonStats(){
            if(compared>0)log?.Invoke(FormattableString.Invariant(
                $"POSE_COMPARE samples={compared} decisions={decisions} max_mm={maxPosition:F8} max_deg={maxHeading:F8}"));
        }
    }
    public sealed partial class VisionPilot {
        VisionPilot reference;
        bool reported;
        void PrepareComparison(){
            if(reference==null)reference=new VisionPilot(cell);
            var q=reference;
            q.time=time;q.stage=stage;q.wheelScale=wheelScale;
            if(q.poseEpoch!=poseEpoch){
                q.RequestRecovery();
                q.poseEpoch=poseEpoch;
            }
            if(resetArc)q.ResetSweep();
        }
        void CompareMotion(long[] ticks,double gyro,double dt){
            var q=reference;
            V change=q.LocalMotion(ticks,gyro,dt);
            if(q.localized&&!q.Recovering){q.PredictError(change.Length,dt);q.pose+=change;}
            CompareResult();
        }
        void CompareFrame(PoseOp op,double[] ranges){
            var q=reference;
            Array.Copy(map.kind,q.map.kind,90);
            q.width=width;q.height=height;q.h=h;q.cp=cp;q.sp=sp;
            q.warp=warp;q.focal=focal;q.exposure=exposure;q.rgb=rgb;q.pan=pan;
            q.front=new V(0,1).Rot(q.CameraYaw);q.right=new V(q.front.z,-q.front.x);q.eye=q.pose+q.front*.073;
            if(op==PoseOp.Opening)q.Locate();
            else if(op==PoseOp.Commit){
                int i=0;
                for(int j=1;j<3;j++)if(q.scores[j]>q.scores[i])i=j;
                bool valid=q.goodFrames>=8&&q.values>100;
                for(int j=0;j<3;j++)if(j!=i&&q.scores[i]-q.scores[j]<5)valid=false;
                if(valid){q.pose=q.map.points[q.stations[i]];q.localized=true;q.Anchor();}
                if(valid!=(remoteStation>=0))remote.decisions++;
            }else if(op==PoseOp.Sweep){
                q.settled=settled;q.CaptureSector(ranges);
            }else if(op==PoseOp.Blind)q.MatchRanges(ranges);
            else{
                if(!nav.InContact)q.MonitorSensors(ranges);
                if(!q.CheckingPose&&!q.Recovering){q.MatchRanges(ranges);q.RememberBeams(ranges);q.FuseGrid();}
            }
            q.rgb=null;CompareResult();
        }
        void CompareResult(){
            var q=reference;remote.compared++;
            if(!reported&&((pose-q.pose).Length>1e-8||q.rangeUpdates!=rangeUpdates||q.gridUpdates!=gridUpdates||q.Recovering!=Recovering)){
                reported=true;
                remote.log?.Invoke(FormattableString.Invariant($"POSE_DIFF t={time:F3} mm={(pose-q.pose).Length*1000:F8} yaw={heading-q.heading:F8} tof={rangeUpdates}/{q.rangeUpdates} grid={gridUpdates}/{q.gridUpdates} scans={scanCount}/{q.scanCount} recover={Recovering}/{q.Recovering}"));
            }
            remote.maxPosition=Max(remote.maxPosition,(pose-q.pose).Length*1000);
            remote.maxHeading=Max(remote.maxHeading,Abs(IEEERemainder(heading-q.heading,360)));
            if(q.Recovering!=Recovering||q.CheckingPose!=CheckingPose||q.scanCount!=scanCount||
               q.recoveries!=recoveries||q.rangeUpdates!=rangeUpdates||q.gridUpdates!=gridUpdates||
               q.imuDrops!=imuDrops||Abs(q.gyroBias-gyroBias)>1e-7)remote.decisions++;
        }
    }
}
