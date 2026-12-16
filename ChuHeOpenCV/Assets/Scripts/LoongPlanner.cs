using System;
using System.Diagnostics;
using System.IO;
using static System.Math;

namespace ChuHe {
    public sealed partial class LoongCamera {
        internal const int PlanBytes=80,MaxPoints=720;
        internal readonly bool checkPlan=Environment.GetEnvironmentVariable("CHUHE_COMPARE_PLAN")=="1";
        internal int plans,planChecks,planDiffs;
        internal double planPointError,planSpeedError,planTurnError;
        double planMs,worstPlanMs;
        internal int QueryPlan(){
            int len=(int)stream.Position;
            stream.Position=0;
            writer.Write(Magic);writer.Write(++seq);writer.Write(len-16);writer.Write(94);
            stream.Position=len;writer.Write(Crc(stream.GetBuffer(),len));
            long start=Stopwatch.GetTimestamp();
            net.Write(stream.GetBuffer(),0,len+4);
            Read(16);
            int n=BitConverter.ToInt32(reply,8);
            if(n<PlanBytes||n>PlanBytes+MaxPoints*16||(n-PlanBytes)%16!=0||
               BitConverter.ToUInt32(reply,0)!=Magic||BitConverter.ToInt32(reply,4)!=seq||
               BitConverter.ToInt32(reply,12)!=94)throw new IOException("planner header or sequence");
            Read(n+20,16);
            if(BitConverter.ToUInt32(reply,16+n)!=Crc(reply,16+n))
                throw new IOException("planner CRC");
            double cost=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            planMs+=cost;worstPlanMs=Max(worstPlanMs,cost);
            if(++plans==1)log?.Invoke("PLAN_LINK LA464 PLN1");
            return (n-PlanBytes)/16;
        }
        void PlanStats(){
            if(plans>0)log?.Invoke(FormattableString.Invariant(
                $"PLAN_STATS steps={plans} checks={planChecks} mismatches={planDiffs} point_mm={planPointError:F8} speed_mps={planSpeedError:F9} pan_dps={planTurnError:F8} mean_ms={planMs/plans:F3} max_ms={worstPlanMs:F3}"));
        }
    }

    public sealed partial class Navigator {
        static readonly string[] actions={
            "观察","对准黑将","校准推将位置","横推黑将出界","推将出界","停车","探明灯路","等待红光","转向观察",
            "借道一盏暗灯","接近亮灯","探访信标","复查灯位","观察将位","前往视野边缘","变换视角","重新扫描",
            "补看角落","顺路探访","连续探路","连续复查","驶离棋盘"
        };
        internal V PublishPlan(byte[] b,int count,double heading){
            double Number(int off,double bound){
                double v=BitConverter.ToDouble(b,16+off);
                if(!(Abs(v)<=bound))throw new IOException("planner value");
                return v;
            }
            int Field(int k)=>BitConverter.ToInt32(b,56+4*k);
            V body=new V(Number(0,1.01),Number(8,1.01));
            double panRate=Number(16,220.001);
            V axis=new V(Number(24,1),Number(32,1));
            int label=Field(0),target=Field(1),flags=Field(9);
            if(label<0||label>=actions.Length||target< -1||target>=90||flags<0||flags>7||
                body.Length>1.01||((flags&2)!=0&&Abs(axis.Length-1)>.000001)||
                (count>0&&target<0))throw new IOException("planner result");
            for(int k=2;k<=8;k++)if(Field(k)<0)throw new IOException("planner counter");
            path.Clear();
            for(int i=0;i<count;i++)path.Add(new V(Number(80+16*i,2),Number(88+16*i,2)));
            turn=panRate;velocity=body.Rot(heading);pushAxis=axis;
            action=actions[label];goal=target;revision=Field(2);curves=Field(3);
            shortcuts=Field(4);guidedViews=Field(5);extensions=Field(6);transitPlans=Field(7);
            darkEntries=Field(8);DarkUsed=(flags&1)!=0;pushing=(flags&2)!=0;FrontierExhausted=(flags&4)!=0;
            return body;
        }
    }
    public sealed partial class VisionPilot {
        Navigator planReference;
        static byte NavPolicy(){
            switch(Navigator.Policy){
                case "classic":return 1;
                case "rolling":return 2;
                case "directed":return 3;
                case "no_transit":return 4;
                case "junction":return 5;
                default:return 0;
            }
        }
        void DriveGuest(double period){
            try{
                remote.Begin();
                var w=remote.writer;
                w.Write(0x314e4c50);w.Write((byte)(batchPose?1:0));w.Write((byte)0);
                w.Write(NavPolicy());w.Write((byte)0);
                w.Write(pan);w.Write(period);w.Write(bearing.x);w.Write(bearing.z);
                int count=remote.QueryPlan();
                command=nav.PublishPlan(remote.reply,count,heading);panRate=nav.turn;
                if(remote.checkPlan)ComparePlan(period);
            }catch(Exception e){
                command=new V();panRate=0;nav.Stop();remote.fault=e.Message;throw;
            }
        }
        // Optional offline comparison with the original C# policy. Isolated
        // state and route; only the guest can supply a command to the chassis.
        void ComparePlan(double period){
            var q=planReference??(planReference=new Navigator(map,true));
            q.Drive(pose,CameraYaw,stage,accepted,period,bearing);
            remote.planChecks++;
            double speedError=(q.velocity.Rot(-heading)-command).Length;
            double turnError=Abs(q.turn-panRate),pointError=0;
            for(int j=0;j<Min(q.Path.Count,nav.Path.Count);j++)
                pointError=Max(pointError,(q.Path[j]-nav.Path[j]).Length*1000);
            remote.planSpeedError=Max(remote.planSpeedError,speedError);
            remote.planTurnError=Max(remote.planTurnError,turnError);
            remote.planPointError=Max(remote.planPointError,pointError);
            if(q.goal==nav.goal&&q.action==nav.action&&q.Path.Count==nav.Path.Count&&
               q.InContact==nav.InContact&&q.FrontierExhausted==nav.FrontierExhausted&&
               q.DarkUsed==nav.DarkUsed&&q.darkEntries==nav.darkEntries&&q.transitPlans==nav.transitPlans&&
               q.extensions==nav.extensions&&q.curves==nav.curves&&q.guidedViews==nav.guidedViews&&
               q.shortcuts==nav.shortcuts&&speedError<1e-6&&turnError<1e-4&&pointError<.001)return;
            if(remote.planDiffs++==0)remote.log?.Invoke($"PLAN_DIFF t={time:F3} stage={stage} goal={nav.goal}/{q.goal} action={nav.action}/{q.action} length={nav.Path.Count}/{q.Path.Count} dark={nav.DarkUsed}/{q.DarkUsed} speed={speedError} pan={turnError} points={pointError}");
        }
    }
}
