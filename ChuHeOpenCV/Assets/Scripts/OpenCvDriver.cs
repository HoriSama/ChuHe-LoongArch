using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace ChuHe
{
    // Private per-race connection. The external drive socket is never used to
    // accept competition commands. The worker receives the normal sensor packet.
    public sealed class OpenCvDriver : DriverView, IDisposable
    {
        [Serializable]
        public class Reply
        {
            public int frame,goal,accepted,red,nextDigit,expected,readNode,digit;
            public string stage,action;
            public bool localized,pulse;
            public double x,z,yaw,camera,distance;
            public int[] cells,ids,visited;
            public double[] drive,route;
        }
        static readonly Dictionary<string,string> labels=new Dictionary<string,string>{
            {"palace","观察将位"},{"locate","扫描发车位"},{"visit","探访信标"},{"scan","转向观察"},{"recheck","复查灯位"},
            {"check","等待红光"},{"acquire","接近亮灯"},{"align","对准黑将"},{"push","推将出界"},
            {"frontier","拓展视野"},{"exit","驶离棋盘"},{"sweep","环视找灯"},{"lost","定位待确认"},
            {"unresolved","复查图像"},{"no_image","无图像，停车"}
        };
        readonly List<V> route=new List<V>();
        public override IReadOnlyList<V> Route=>route;
        string action="启动 Python";
        int goal=-1,last;
        public override string Action=>action;
        public override int Goal=>goal;
        public string error="";
        public Bridge channel {get;private set;}
        Process worker;
        readonly Stopwatch startup=new Stopwatch();
        public string errorLog {get;private set;}
        public OpenCvDriver(double cell):base(cell){}
        public void Start(string captures,bool batch=false,bool board=false){
            try{
                var root=Directory.GetParent(Path.GetFullPath(captures));
                if(root.Name=="Build"||root.Name=="Windows")root=root.Parent;
                string dir=Path.Combine(root.FullName,"Clients");
                string entry=batch?"batch_driver.py":"autopilot.py";
                if(!File.Exists(Path.Combine(dir,entry))){error="缺少工程目录下的 Clients/"+entry;return;}
                string exe=Environment.GetEnvironmentVariable("CHUHE_PYTHON");
                if(string.IsNullOrWhiteSpace(exe)){
                    exe=Path.Combine(root.FullName,".venv","Scripts","python.exe");
                    if(!File.Exists(exe))exe="python.exe";
                }
                channel=new Bridge(0,32768);
                if(channel.Port==0){error="无法启动本机通信";return;}
                string args=batch?"batch_driver.py ":"autopilot.py --integrated --port ";
                var info=new ProcessStartInfo(exe,"-B -u "+args+channel.Port){
                    UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir,
                    RedirectStandardOutput=true,RedirectStandardError=true
                };
                var logs=Path.Combine(dir,"Runs");
                Directory.CreateDirectory(logs);
                errorLog=Path.Combine(logs,DateTime.Now.ToString("yyyyMMdd_HHmmss_fffffff")+"_python.log");
                if(batch)info.EnvironmentVariables["CHUHE_WHEEL_SCALE"]=board?"0.997":"1";
                worker=Process.Start(info);
                startup.Restart();
                worker.ErrorDataReceived+=(sender,e)=>{
                    if(!string.IsNullOrEmpty(e.Data))try{File.AppendAllText(errorLog,e.Data+Environment.NewLine);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                };
                worker.BeginOutputReadLine();worker.BeginErrorReadLine();
            }catch(Exception e){error="启动失败，检查 Python 和 Clients 目录 · "+e.GetType().Name;Dispose();}
        }
        internal bool Exited=>worker==null||worker.HasExited;
        public Reply Poll(double now,int frame){
            if(worker==null)return null;
            if(last==0&&startup.Elapsed.TotalSeconds>20&&!channel.Linked){
                error="Python 连接超时，请检查解释器后按 6 重试";Dispose();return null;
            }
            if(worker.HasExited){
                error=worker.ExitCode==3?"识别停滞，已停车。按 6 重试":"Python 已退出，请检查依赖和 Clients / Runs 日志";
                Dispose();return null;
            }
            var line=channel.Take();
            if(line==null||line=="stop")return null;
            try{
#if UNITY_5_3_OR_NEWER
                var r=UnityEngine.JsonUtility.FromJson<Reply>(line);
#else
                var r=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Reply>(line);
#endif
                if(r.frame<=last||r.frame>frame)return null;
                Apply(r,now);
                return r;
            }catch(Exception){error="Python 返回的数据格式有误，已停车";Dispose();return null;}
        }
        static bool Valid(double a,double bound)=>Math.Abs(a)<=bound;
        public void Apply(Reply r,double now){
            if(r.cells.Length!=90||r.ids.Length!=90||r.drive.Length!=4||r.route.Length%2!=0||
               !Valid(r.x,10)||!Valid(r.z,10)||!Valid(r.camera,1e7)||!Valid(r.yaw,1e7)||
               !Valid(r.distance,1e6)||r.red< -1||r.red>=90||r.readNode< -1||r.readNode>=90||
               r.goal< -1||r.goal>=90||!Enum.TryParse(r.stage,out Phase phase)||(uint)phase>3||
               Array.Exists(r.drive,x=>!Valid(x,10000))||Array.Exists(r.route,x=>!Valid(x,10))||
               Array.Exists(r.cells,x=>(uint)x>4)||Array.Exists(r.ids,x=>(uint)x>9)||
               Array.Exists(r.visited,x=>(uint)x>=90))throw new FormatException();
            last=r.frame;stage=phase;localized=r.localized;goal=r.goal;
            action=labels.TryGetValue(r.action,out string name)?name:"自动驾驶";
            heading=r.yaw;pan=r.camera-heading;pose=new V(r.x,r.z);
            if(localized&&(trail.Count==0||(pose-trail[trail.Count-1]).Length>.012))trail.Add(pose);
            route.Clear();
            for(int i=0;i<r.route.Length;i+=2)route.Add(new V(r.route[i],r.route[i+1]));
            accepted=r.accepted;visited=r.visited.Length;
            map.red=r.red;map.distance=r.distance;map.expected=r.expected;map.nextDigit=r.nextDigit;
            map.known=map.pads=0;
            for(int i=0;i<90;i++){
                Feature kind=(Feature)r.cells[i];
                if(kind!=Feature.Unknown){
                    if(map.kind[i]==Feature.Unknown)map.surface.RevealNode(map.points[i],map.cell);
                    map.known++;
                    if(kind==Feature.Beacon)map.pads++;
                }
                map.kind[i]=kind;map.ids[i]=r.ids[i];
                map.crossed[i]=false;map.pulse[i]=i==r.red&&r.pulse;
            }
            foreach(int j in r.visited)map.crossed[j]=true;
            Reading(r.readNode,r.digit,now);
        }
        public static bool closing;
        public void Dispose(){
            channel?.Dispose();channel=null;
            var child=worker;worker=null;
            if(child==null)return;
            // A disconnected worker flushes its CSV and exits. Never block a frame on Python.
            void Reap(){
                try{if(!child.WaitForExit(1800))child.Kill();}
                catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                finally{child.Dispose();}
            }
            if(closing)Reap();else ThreadPool.QueueUserWorkItem(_=>Reap());
        }
    }
}
