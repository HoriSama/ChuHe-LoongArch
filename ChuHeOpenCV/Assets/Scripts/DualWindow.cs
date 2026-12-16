#if UNITY_5_3_OR_NEWER
using System;
using System.IO;
using System.Collections.Concurrent;
using System.Threading;
using System.Diagnostics;
using UnityEngine;
using Debug=UnityEngine.Debug;
using LinkStatus=ChuHe.MonitorWire.Status;

namespace ChuHe {
    public sealed partial class LoongDrive {
        // The secondary window owns no simulator, no TCP listener and no actuator.
        // A slow or minimized monitor must never stall a 10 ms control step.
        sealed class Feed {
            readonly BlockingCollection<byte[]> pending=new BlockingCollection<byte[]>(32);
            readonly Process child;
            readonly MemoryStream buffer=new MemoryStream(4096);
            readonly BinaryWriter writer;
            public volatile bool ended;
            int sent;
            float next;
            public Feed(){
                string exe=Path.GetFullPath(Path.Combine(Application.dataPath,
                    Application.isEditor?"../Windows/ChassisMonitor.exe":"../../Windows/ChassisMonitor.exe"));
                if(!File.Exists(exe))throw new FileNotFoundException(exe);
                writer=new BinaryWriter(buffer);
                child=Process.Start(new ProcessStartInfo(exe,Process.GetCurrentProcess().Id.ToString()){
                    WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,
                    RedirectStandardInput=true,CreateNoWindow=true
                });
                new Thread(WriteLoop){IsBackground=true,Name="ChuHe monitor pipe"}.Start();
            }
            void WriteLoop(){
                try{
                    using(var output=child.StandardInput.BaseStream){
                        foreach(var data in pending.GetConsumingEnumerable()){
                            if(child.HasExited)break;
                            output.Write(data,0,data.Length);
                            output.Flush();
                        }
                    }
                }catch(IOException){}catch(ObjectDisposedException){}
                catch(Exception ex){Debug.LogWarning("MONITOR_PIPE "+ex.Message);}
                finally{ended=true;child.Dispose();}
            }
            public void Close(){pending.CompleteAdding();}
            public void Pump(ChassisTrace trace,LinkStatus status,string mode){
                float now=Time.realtimeSinceStartup;
                if(now<next)return;
                next=now+.03f;
                bool hold=status==LinkStatus.Batch||status==LinkStatus.Rig;
                int n=0;
                if(!hold)while(n<trace.Count&&trace.Back(n).seq>sent)n++;
                bool clear=!hold&&trace.Count==0;
                buffer.SetLength(0);
                writer.Write(MonitorWire.Signature);writer.Write((byte)status);
                writer.Write(mode);writer.Write(clear);writer.Write(n);
                for(int i=n-1;i>=0;i--)MonitorWire.Write(writer,trace.Back(i));
                if(pending.TryAdd(buffer.ToArray())&&n!=0)sent=trace.Back().seq;
            }
        }
        Feed feed;
        bool External=>feed!=null&&!feed.ended;
        public void ToggleMonitor(){
            if(External){CloseMonitor();return;}
            if(OnRig)return;
            details=false;
            try{feed=new Feed();}
            catch(Exception ex){
                Debug.LogWarning("MONITOR_OPEN "+ex.Message);
                details=true;note="无法启动副窗，请运行 BuildMonitor.cmd";
            }
        }
        public void CloseMonitor(){feed?.Close();feed=null;}
        public void Publish(Display d){
            if(!External)return;
            var state=failed?LinkStatus.Fault:!linked?LinkStatus.Boot:d.batchPage?LinkStatus.Batch:
                OnRig?LinkStatus.Rig:d.t.paused?LinkStatus.Paused:d.t.s.phase==Phase.Done?
                LinkStatus.Finished:LinkStatus.Live;
            feed.Pump(trace,state,d.sess.cv!=null?"OpenCV":d.t.Pure?(d.t.visionLink!=null?"龙芯 C++":"C# 视觉"):
                d.t.mode==Mode.Manual?"手动":d.t.mode==Mode.Remote?"外接控制":"演示");
        }
    }
}
#endif
