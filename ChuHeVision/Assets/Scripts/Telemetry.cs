using System;
using System.Globalization;
using System.Text;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using static System.Math;
namespace ChuHe
{
    public class Sample
    {
        static readonly CultureInfo CI=CultureInfo.InvariantCulture;
        public double[] ir=new double[8], range=new double[8];
        public long[] ticks=new long[4];
        public double yaw,gyro,t,pan;
        public int frame;
        public const double MaxRange=1.5;
        static double FirstHit(State s,V src,V dir,double max){
            foreach(var stone in s.stones){
                V v=stone.pos-src;double a=V.Dot(v,dir),b=.01-V.Dot(v,v)+a*a;
                if(b>=0&&a>0)max=Min(max,Max(0,a-Sqrt(b)));
            }
            return max;
        }
        public void Read(Trial sim,int frameNumber){
            State s=sim.s;Setup cfg=sim.cfg;
            frame=frameNumber;t=s.clock;pan=s.pan;
            Random r=new Random(frame^cfg.seed);double noise=cfg.noise;
            yaw=s.heading+noise*(r.NextDouble()-.5)*4;gyro=s.turn+noise*(r.NextDouble()-.5)*20;
            for(int i=0;i<4;i++)ticks[i]=(long)Round(s.distance[i]*1024/(2*PI*Trial.Wheel));
            for(int j=0;j<8;j++){
                V dir=new V(0,1).Rot(s.heading+45*j);
                V src=s.car+dir*(j%4==0?.099:j%2==0?.084:.113);
                range[j]=Trial.Clamp(FirstHit(s,src,dir,MaxRange)+noise*(r.NextDouble()-.5)*.15,0,MaxRange);
                double val=0;
                if(s.Target>=0){
                    // Twelve sample points under a wide diffuser, demodulated envelope.
                    for(int k=0;k<12;k++){
                        V delta=s.discs[s.Target].pos+new V(0,.031).Rot(k*30)-src;
                        double h=.084, ground=delta.Length, d=Sqrt(ground*ground+h*h);
                        if(FirstHit(s,src,delta.Unit,ground)<ground-1e-6)continue;
                        double arrival=Max(0,(V.Dot(dir,delta)*.94+h*.342)/d);
                        val+=arrival*Pow(h/d,.7)*.20/(.042+d*d)/12;
                    }
                }
                ir[j]=Trial.Clamp(val*cfg.irGain+noise*(r.NextDouble()-.5),0,1);
            }
        }
        public string Json(Setup cfg){
            var b=new StringBuilder(500);
            b.AppendFormat(CI,"{{\"frame\":{0},\"time_s\":{1:F5},\"width\":{2},\"height\":{3},\"format\":\"RGB8\",\"vfov_deg\":{4:F3},\"pitch_deg\":{5:F3},\"camera_m\":[{10:F5},{6:F4},{11:F5}],\"yaw_deg\":{7:F4},\"gyro_dps\":{8:F4},\"enc\":[{9}],\"ir\":[",frame,t,cfg.width,cfg.HeightPx,cfg.fov,cfg.pitch,cfg.height,yaw,gyro,string.Join(",",ticks),.073*Sin(pan*V.Rad),.073*Cos(pan*V.Rad));
            for(int i=0;i<8;i++){if(i>0)b.Append(',');b.Append(ir[i].ToString("F5",CI));}
            b.Append("],\"tof_m\":[");for(int i=0;i<8;i++){if(i>0)b.Append(',');b.Append(range[i].ToString("F4",CI));}
            b.AppendFormat(CI,"],\"optics\":{0},\"inverse_k1\":{1:F5},\"vignette\":{2:F4},\"grain\":{3:F2}",cfg.optics?"true":"false",cfg.optics?cfg.inverseK1:0,cfg.optics?cfg.vignette:0,cfg.optics?cfg.grain:0);
            b.AppendFormat(CI,",\"camera_pan_deg\":{0:F4}",pan);
            return b.Append('}').ToString();
        }
    }
    public class Bridge : IDisposable
    {
        TcpListener listener;
        volatile TcpClient client;
        volatile bool closed;
        public volatile string status="OFFLINE";
        public bool Linked=>client!=null;
        string latest;
        readonly object gate=new object();
        byte[] rgb;string meta;int serial;
        public Bridge(int port){
            try{
                listener=new TcpListener(IPAddress.Loopback,port);listener.Start(1);status="READY";
                new Thread(Loop){IsBackground=true}.Start();
            }catch(SocketException){status="PORT BUSY";}
        }
        public void Publish(byte[] image,string json){
            if(!Linked)return;
            lock(gate){rgb=(byte[])image.Clone();meta=json;serial++;Monitor.Pulse(gate);}
        }
        public string Take()=>Interlocked.Exchange(ref latest,null);
        void Receive(TcpClient c){
            try{
                var stream=c.GetStream();var b=new StringBuilder(80);
                while(!closed&&c==client){
                    int k=stream.ReadByte();if(k<0)break;
                    if(k==10){if(b.Length>0&&c==client)Interlocked.Exchange(ref latest,b.ToString().Trim());b.Clear();}
                    else if(b.Length<100)b.Append((char)k);else break;
                }
            }catch(Exception){}
            finally{c.Close();}
        }
        void Loop(){
            while(!closed){
                try{
                    using(var c=listener.AcceptTcpClient()){
                        if(closed)break;
                        c.NoDelay=true;c.SendTimeout=1000;
                        int last;lock(gate){last=serial;}
                        client=c;status="LINK";
                        var st=c.GetStream();
                        new Thread(()=>Receive(c)){IsBackground=true}.Start();
                        while(!closed&&c.Connected){
                            byte[] frame,header;
                            lock(gate){
                                if(last==serial){Monitor.Wait(gate,80);continue;}
                                last=serial;frame=rgb;header=Encoding.UTF8.GetBytes(meta);
                            }
                            byte[] prefix=BitConverter.GetBytes(header.Length);
                            if(!BitConverter.IsLittleEndian)Array.Reverse(prefix);
                            st.Write(prefix,0,4);st.Write(header,0,header.Length);st.Write(frame,0,frame.Length);
                        }
                    }
                }catch(Exception){if(!closed)Thread.Sleep(30);}
                finally{client=null;latest=null;status="READY";}
            }
        }
        public void Dispose(){closed=true;listener?.Stop();client?.Close();lock(gate)Monitor.PulseAll(gate);}
    }
    public class Session : IDisposable
    {
        public Trial sim;
        public Sample sample=new Sample();
        public NavigationLog navigation=new NavigationLog();
        public Bridge link;
        public int frame;
        public bool recording;
        public string folder;
        public string notice="";
        public string path;
        public string status=>link==null?"OFFLINE":link.status;
        public string fieldNotice="";
        string fieldFile;
        Func<FieldRules,string> encodeField;
        public void FieldStorage(Func<string,FieldRules> read,Func<FieldRules,string> write){
            fieldFile=Path.Combine(Path.GetDirectoryName(path),"field-options.json");
            encodeField=write;
            if(!File.Exists(fieldFile))return;
            try{
                var rules=read(File.ReadAllText(fieldFile));
                rules.Validate();
                sim.cfg.field=rules;
                sim.Reset(sim.cfg.seed);
            }catch(Exception){fieldNotice="保存的设置无法读取，已使用工程设置。";}
        }
        public void SaveField(){
            if(encodeField==null)return;
            try{
                sim.cfg.field.Validate();
                File.WriteAllText(fieldFile,encodeField(sim.cfg.field),new UTF8Encoding(false));
                fieldNotice="已保存。按 R 或 5 开新局，按 M 重新生成场地。";
            }catch(Exception){fieldNotice="未能写入设置文件，本次运行仍可使用。";}
        }
        double debt,next,age;
        public Session(Setup setup,string path,bool connect=true,bool cameraFrames=false){
            sim=new Trial(setup);
            if(cameraFrames){sim.cameraFrames=true;sim.NewSurvey();}
            this.path=path;if(connect)link=new Bridge(setup.port);
        }
        public void Reset(bool draw=false,bool guide=false,bool full=false,bool restore=false){
            sim.stopMotor?.Invoke();
            if(full)sim.FullDraw();
            else if(restore)sim.RestoreField();
            else if(guide)sim.ShowDemo();
            else sim.Reset(unchecked(sim.cfg.seed+(draw?1:0)));
            debt=next=0;age=10;link?.Take();sample.frame=0;navigation.Dispose();
        }
        public void Remote(){
            sim.Brake();sim.mode=Mode.Remote;link?.Take();age=10;
        }
        static double Parse(string x){
            double a=double.Parse(x,CultureInfo.InvariantCulture);
            if(double.IsNaN(a)||double.IsInfinity(a)||Abs(a)>10000)throw new FormatException();
            return a;
        }
        public bool Update(double dt){
            age+=dt;
            string msg=link?.Take();
            if(sim.mode==Mode.Remote){
                if(!sim.paused&&msg!=null)try{
                    var v=msg.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    if(v.Length==4&&v[0]=="drive"){sim.SetDrive(Parse(v[1]),Parse(v[2]),Parse(v[3]));age=0;}
                    if(v.Length==5&&v[0]=="wheel"){sim.Wheels(Parse(v[1]),Parse(v[2]),Parse(v[3]),Parse(v[4]));age=0;}
                    if(v[0]=="stop")age=10;
                }catch(FormatException){}catch(OverflowException){}
                if(age>.35||link==null||!link.Linked||sim.paused){sim.ClearDrive();sim.s.speed=new V();sim.s.turn=0;}
            }
            var stage=sim.s.phase;int previous=sim.s.index;
            if(!sim.paused){
                debt+=Min(.1,dt)*sim.scale;
                while(debt>=Trial.Step){sim.Tick();navigation.Update(path,sim,sample);debt-=Trial.Step;}
            }
            if(sim.s.clock<next-.15||!sim.Pure&&(stage!=sim.s.phase||previous!=sim.s.index))next=sim.s.clock;
            if(sim.s.clock+1e-7<next)return false;
            next=Max(next+1.0/sim.cfg.fps,sim.s.clock+.0001);
            return true;
        }
        public void ToggleRecording(){
            recording=!recording;
            if(recording)folder=Path.Combine(path,DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            notice=recording?"REC":"";
        }
        public void Send(byte[] image,bool once=false){
            sample.Read(sim,++frame);
            if(sim.Pure){
                var c=sim.cfg;sim.measuredGyro=sample.gyro;
                sim.pilot.Frame(image,c.width,c.height,c.pitch,c.fov,c.exposure,c.optics?c.inverseK1:0,
                    c.discDiameter,c.showNext,sample.pan,sample.ir);
            }else if(sim.cameraFrames)sim.Observe(image);
            navigation.Update(path,sim,sample);string json=sample.Json(sim.cfg);
            link?.Publish(image,json);
            if(!recording&&!once)return;
            try{
                string dir=recording?folder:Path.Combine(path,"Snapshots");
                Directory.CreateDirectory(dir);
                string stem=Path.Combine(dir,DateTime.Now.ToString("HHmmss_fff")+"_"+frame.ToString("D7"));
                byte[] head=Encoding.ASCII.GetBytes("P6\n"+sim.cfg.width+" "+sim.cfg.HeightPx+"\n255\n");
                using(var f=File.Create(stem+".ppm")){f.Write(head,0,head.Length);f.Write(image,0,image.Length);}
                File.WriteAllText(stem+".json",json,new UTF8Encoding(false));if(!recording)notice="SAVED";
            }catch(Exception e){recording=false;notice=e.GetType().Name;}
        }
        public void Dispose(){navigation.Dispose();link?.Dispose();}
    }
}
