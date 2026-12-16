#if UNITY_5_3_OR_NEWER
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

namespace ChuHe {
    // Observer only. No field, pose or referee reference is passed to a driver.
    public sealed class RaceReplay : IDisposable {
        [Serializable] sealed class Header {
            public int version=1,seed,fps,width,height,chunks,frames;
            public double cell;
            public string driver,started,status,fault,mapId;
            public int[] pads,ids;
        }
        [Serializable] sealed class Snapshot {
            public int frame,phase,goal,known,read=-1,digit=-1,pressed,visited,target,collision,violation,red,next,expected,dark,darkLast,darkTotal;
            public double t,x,z,yaw,pan,speed,cmd,gyro,px,pz,heading,score,visionMs;
            public string action,image;
            public bool localized;
            public double[] stones,path,ir,tof;
            public int[] seen,display,lit,observations;
            public long[] enc;
            public Tick[] ticks;
        }
        [Serializable] sealed class Tick {
            public int seq;
            public double t,rtt;
            public ChassisTrace.Channel[] w;
        }
        const long Budget=2048L*1024*1024;
        const long SessionLimit=240L*1024*1024;
        readonly string root;
        readonly Session session;
        readonly LoongDrive drive;
        readonly UTF8Encoding utf8=new UTF8Encoding(false);
        readonly List<string> pending=new List<string>();
        readonly List<Tick> ticks=new List<Tick>();
        Header h;
        State state;
        string dir;
        long total,bytes;
        bool enabled=true,openPending,blocked;
        double last=-1,readAt=-10;
        public string Label=>blocked?"录制受限":!enabled?"已停录 F9":h!=null?"● 回放 F8":"回放 F8";
        public bool Active=>h!=null;
        public RaceReplay(Session session,LoongDrive drive){
            this.session=session;this.drive=drive;
            root=Path.Combine(session.path,"Replays");
            try{
                Directory.CreateDirectory(root);
                foreach(var f in new DirectoryInfo(root).EnumerateFiles("*",SearchOption.AllDirectories))total+=f.Length;
                drive.recordStep=Step;
            }catch(Exception e){Error(e);}
        }
        void Error(Exception e){
            blocked=true;enabled=false;h=null;pending.Clear();ticks.Clear();
            Debug.LogWarning("REPLAY_DISABLED "+e.Message);
        }
        void Step(Trial t,ChassisTrace.Frame f){
            if(!enabled||t!=session.sim||ticks.Count>=500)return;
            if(state!=t.s){
                Close("reset");state=t.s;last=-1;readAt=-10;ticks.Clear();
            }
            ticks.Add(new Tick{seq=f.seq,t=f.time,rtt=f.rtt,w=(ChassisTrace.Channel[])f.wheel.Clone()});
        }
        void Begin(Trial t,DriverView v){
            if(total>=Budget||new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<1024L*1024*1024)
                throw new IOException("Replay capacity reached");
            var now=DateTime.Now;
            dir=Path.Combine(root,now.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+t.MapId.TrimEnd('*'));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"index.html"),Resources.Load<TextAsset>("RaceReplay").text,utf8);
            var s=t.s;
            h=new Header{mapId=t.MapId,seed=t.cfg.seed,fps=t.cfg.fps,width=t.cfg.width,height=t.cfg.HeightPx,cell=t.cfg.cell,
                driver=session.cv!=null?"Python OpenCV":v==null?Trial.Modes[(int)t.mode]:t.visionLink==null?"C#":"LA464 · C++ OpenCV",
                status="live",fault="",started=now.ToString("yyyy-MM-dd HH:mm:ss"),
                pads=Array.ConvertAll(s.discs,b=>t.survey.Index(b.pos)),ids=Array.ConvertAll(s.discs,b=>b.id)};
            bytes=0;
            File.WriteAllText(Path.Combine(dir,"setup.json"),JsonUtility.ToJson(t.cfg,true),utf8);
            Debug.Log("REPLAY_DIR "+dir);
        }
        void Flush(){
            if(h==null)return;
            if(pending.Count>0){
                var data="raceChunk("+h.chunks+",["+string.Join(",\n",pending)+"]);";
                File.WriteAllText(Path.Combine(dir,"part"+h.chunks+".js"),data,utf8);
                h.chunks++;pending.Clear();
                int size=utf8.GetByteCount(data);total+=size;bytes+=size;
            }
            // Publish the chunk count only after writing the complete data.
            string path=Path.Combine(dir,"state.js");
            File.WriteAllText(path+".new","raceState("+JsonUtility.ToJson(h)+");",utf8);
            if(File.Exists(path))File.Replace(path+".new",path,null);
            else File.Move(path+".new",path);
        }
        public void Close(string status,string why=""){
            try{
                if(h!=null){
                    h.status=status;h.fault=why;Flush();
                    Debug.Log("REPLAY_END "+status+" frames="+h.frames+" bytes="+bytes);
                }
            }catch(Exception e){Error(e);}
            h=null;ticks.Clear();
        }
        public void Toggle(){
            if(blocked)return;
            if(enabled)Close("stopped");
            enabled=!enabled;
        }
        static void Show(string file){
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file){UseShellExecute=true});}
            catch(Exception e){Debug.LogWarning("REPLAY_OPEN "+e.Message);}
        }
        public void Open(){
            if(dir==null){if(enabled)openPending=true;else Show(root);return;}
            try{Flush();Show(Path.Combine(dir,"index.html"));}
            catch(Exception e){Debug.LogWarning("REPLAY_OPEN "+e.Message);}
        }
        public void Capture(Texture2D raw){
            if(!enabled||drive.failed)return;
            try{
                var t=session.sim;var s=t.s;var v=session.Driver;var a=session.sample;
                if(state!=s||s.clock<last){
                    Close("reset");state=s;last=-1;readAt=-10;
                }
                if(s.clock<=last||s.clock<=0)return;
                if(h==null)Begin(t,v);
                var m=v?.map??t.survey;
                var f=new Snapshot{
                    frame=a.frame,t=s.clock,phase=(int)s.phase,x=s.car.x,z=s.car.z,yaw=s.heading,
                    pan=s.pan,speed=s.speed.Length,cmd=t.command.Length,gyro=a.gyro,score=s.Score,
                    px=v?.pose.x??0,pz=v?.pose.z??0,heading=v?.heading??0,localized=v?.localized??false,
                    goal=v?.Goal??t.nav.goal,known=m.known,red=m.red,next=m.nextDigit,expected=m.expected,
                    action=v?.Action??Trial.Modes[(int)t.mode],pressed=s.index,visited=s.visited,target=s.Target,
                    dark=s.dark,darkLast=s.LastDark,darkTotal=s.darkTotal,
                    collision=s.collisions,violation=s.violations,ir=a.ir,tof=a.range,enc=a.ticks,
                    display=new int[s.discs.Length],seen=new int[s.discs.Length],lit=new int[s.discs.Length],
                    stones=new double[2*s.stones.Length],ticks=ticks.ToArray(),
                    image=Convert.ToBase64String(raw.EncodeToJPG(87)),
                    observations=t.pilot?.observations.ToArray()??Array.Empty<int>(),
                    visionMs=t.pilot?.visionMs??0
                };
                if(v!=null&&v.readAt>readAt){f.read=v.readNode;f.digit=v.readDigit;readAt=v.readAt;}
                for(int i=0;i<s.discs.Length;i++){f.display[i]=t.Display(i);f.seen[i]=s.discs[i].seen?1:0;f.lit[i]=t.Red(i)?1:0;}
                for(int i=0;i<s.stones.Length;i++){f.stones[2*i]=s.stones[i].pos.x;f.stones[2*i+1]=s.stones[i].pos.z;}
                var path=v?.Route??t.nav.Path;
                f.path=new double[2*path.Count];
                for(int i=0;i<path.Count;i++){f.path[2*i]=path[i].x;f.path[2*i+1]=path[i].z;}
                pending.Add(JsonUtility.ToJson(f));h.frames++;ticks.Clear();last=s.clock;
                if(h.frames==1||pending.Count>=10)Flush();
                if(openPending){openPending=false;Open();}
                if(s.phase==Phase.Done)Close("done");
                else if(bytes>=SessionLimit||total>=Budget){
                    Close("limit");blocked=true;enabled=false;Debug.LogWarning("REPLAY_LIMIT "+dir);
                }
            }catch(Exception e){Error(e);}
        }
        public void Dispose(){Close("exit");drive.recordStep=null;}
    }
}
#endif
