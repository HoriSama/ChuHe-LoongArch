using System;
using System.IO;
using System.Text;
using System.Globalization;

namespace ChuHe
{
    // One UTF-8 log per trial. Receive only confirmed observations and driver output.
    public sealed class NavigationLog : IDisposable
    {
        static readonly CultureInfo ci=CultureInfo.InvariantCulture;
        StreamWriter file;
        Survey current;
        int revision=-1;
        double next;
        string lastAction="";
        public bool failed;
        public string filename;
        public bool Active=>file!=null;
        public void Dispose(){try{file?.Dispose();}catch(IOException){failed=true;}file=null;}
        public void Update(string root,Trial trial,Sample sensors){
            var s=trial.s;var nav=trial.nav;var map=trial.survey;
            if(trial.Pure&&!trial.pilot.localized)return;
            if(current!=map){
                Dispose();current=map;failed=false;next=0;revision=-1;
            }
            if(!trial.fog&&trial.mode!=Mode.Demo&&s.phase!=Phase.Done){Dispose();return;}
            if(failed||s.phase==Phase.Done&&file==null)return;
            string action=trial.mode==Mode.Demo?nav.action:Trial.Modes[(int)trial.mode];
            if(s.phase==Phase.Done)action="完成";
            if(file!=null&&lastAction==action&&revision==nav.revision&&map.changes.Count==0&&s.clock+1e-8<next)return;
            try{
                if(file==null){
                    var folder=Path.Combine(root,"Navigation");Directory.CreateDirectory(folder);
                    filename=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd_HHmmss_fffffff",ci)+".csv");
                    file=new StreamWriter(filename,false,new UTF8Encoding(true)){AutoFlush=true};
                    file.WriteLine("time_s,mode,stage,action,x_m,z_m,yaw_deg,camera_yaw_deg,speed_mps,distance_m,known_nodes,known_beacons,red_memory,goal_node,path_xz_m,observations,last_ir_age_s,ir_f,ir_fr,ir_r,ir_br,ir_b,ir_bl,ir_l,ir_fl,fusion_mode,gyro_bias_dps,sigma_mm,tof_updates,grid_updates,rejected,imu_drops");
                }
                var row=new StringBuilder();
                row.AppendFormat(ci,"{0:F3},{1},{2},{3},{4:F4},{5:F4},{6:F2},{7:F2},{8:F3},{9:F4},{10},{11},{12},{13},",
                    s.clock,trial.Pure?"Vision":trial.mode.ToString(),trial.DisplayStage,action,
                    trial.Pure?trial.pilot.pose.x:s.car.x,trial.Pure?trial.pilot.pose.z:s.car.z,
                    trial.Pure?trial.pilot.heading:s.heading,trial.Pure?trial.pilot.CameraYaw:s.cameraHeading,
                    trial.Pure?trial.pilot.speed:s.speed.Length,map.distance,map.known,map.pads,map.red,nav.goal);
                foreach(var p in nav.Path)row.AppendFormat(ci,"{0:F3}/{1:F3} ",p.x,p.z);
                row.Append(',').Append(string.Join(" ",map.changes)).Append(',');
                if(sensors.frame>0&&sensors.t<=s.clock){
                    row.Append((s.clock-sensors.t).ToString("F3",ci));
                    foreach(double ir in sensors.ir)row.Append(',').Append(ir.ToString("F5",ci));
                }else row.Append(",,,,,,,,");
                if(trial.Pure){
                    var p=trial.pilot;
                    row.AppendFormat(ci,",{0},{1:F4},{2:F2},{3},{4},{5},{6}",p.FixStatus,p.gyroBias,p.SigmaMm,p.rangeUpdates,p.gridUpdates,p.rejected,p.imuDrops);
                }else row.Append(",,,,,,,");
                file.WriteLine(row.ToString());revision=nav.revision;lastAction=action;
                map.changes.Clear();next=s.clock+.10;
                if(s.phase==Phase.Done)Dispose();
            }catch(Exception){Dispose();failed=true;}
        }
    }
}
