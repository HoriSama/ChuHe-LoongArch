using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Collections.Generic;
using static System.Math;

namespace ChuHe
{
    // Sparse one-way referee feed, enabled only by the desktop test runner.
    public static class TestPreview {
        static readonly string output=Environment.GetEnvironmentVariable("CHUHE_TEST_PREVIEW");
        public static void Send(Trial t){
            if(string.IsNullOrEmpty(output))return;
            var s=t.s;
            string Point(V v)=>FormattableString.Invariant($"{v.x:F3},{v.z:F3}");
            try{
                var line=FormattableString.Invariant($"{t.MapId}|{s.clock:F2}|{s.phase}|{s.index}|{Point(s.car)}|")+
                    string.Join(" ",Array.ConvertAll(s.stones,x=>Point(x.pos)))+"|"+
                    string.Join(" ",Array.ConvertAll(s.discs,x=>Point(x.pos)+","+x.id))+"|"+t.nav.action;
                File.WriteAllText(output,line);
            }catch(IOException){} // a reader may be sampling this frame
        }
    }
    public interface IBatchCamera:IDisposable
    {
        void Capture(World world,byte[] sensorRgb);
    }
    public sealed class BatchResult
    {
        public int seed,pieces,pads,presses,t2,t3,t4,darkTotal,darkPending;
        public string darkBefore;
        public double time,t1,score,metres,explore,collect;
        public bool done;
        public Phase stage;
        public BatchResult(Trial t,double path){
            var s=t.s;
            seed=t.cfg.seed;pieces=s.stones.Length;pads=s.discs.Length;presses=s.index;
            stage=s.phase;done=stage==Phase.Done;
            time=s.clock;t1=s.t1;t2=s.T2;t3=s.T3;t4=s.T4;
            score=Round(s.Score,2);metres=path;
            darkTotal=s.darkTotal;darkPending=s.dark;darkBefore=string.Join("|",s.darkBefore);
        }
        internal string Csv(string driver){
            return string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6},{7:F2},{8:F2},{9},{10},{11},{12},{13:F3},{14:F2},{15:F2},{16},{17},{18}",
                driver,seed,pieces,pads,done?"done":"timeout",stage,presses,time,t1,t2,t3,t4,
                done?score.ToString("F2",CultureInfo.InvariantCulture):"",metres,explore,collect,darkBefore,darkPending,darkTotal);
        }
    }
    public sealed class BatchStats
    {
        public int count,penalized;
        public double mean,median,p90,best,worst,low,step;
        public int[] bins=Array.Empty<int>();
        public int Bin(double score)=>bins.Length==0?-1:Max(0,Min(bins.Length-1,(int)Floor((score-low)/step+1e-9)));
        public BatchStats(List<BatchResult> rows){
            var values=new List<double>();
            foreach(var r in rows)if(r.done){
                values.Add(r.score);mean+=r.score;
                if(r.t2+r.t3+r.t4>0)penalized++;
            }
            count=values.Count;
            if(count==0)return;
            values.Sort();mean/=count;best=values[0];worst=values[count-1];
            median=(values[(count-1)/2]+values[count/2])*.5;
            p90=values[(int)Ceiling(.9*count)-1];
            // Integral bounds are shared by the UI and the offline report.
            step=1;
            while((worst-best)/step>9)step=step<5?step+1:step<10?10:step+10;
            low=Floor(best/step)*step;
            bins=new int[Max(1,(int)Floor((worst-low)/step+1e-9)+1)];
            foreach(double value in values)bins[Bin(value)]++;
        }
    }
    public sealed class BatchTest:IDisposable
    {
        public Func<int,int,IBatchCamera> createCamera;
        public bool python,fast,running,useBoard;
        public Action<Trial> bindBoard;
        public Func<bool> boardFailed;
        public Action<string> audit;
        Trial suspended;
        bool hardware;
        public int total=30,seed=43,limit=180,field;
        public string input="",status="待开始",folder="",error="";
        public Setup config;
        public readonly List<BatchResult> rows=new List<BatchResult>();
        public BatchStats stats=new BatchStats(new List<BatchResult>());
        public int page,metric,selected=-1;
        public string driver {get;private set;}
        public int planned {get;private set;}
        public int timeout {get;private set;}
        public int first {get;private set;}
        public double elapsed=>watch.Elapsed.TotalSeconds;
        public int active=>lanes.Count;
        public double progress{
            get{
                double amount=rows.Count;
                foreach(var lane in lanes)amount+=Min(.98,lane.t.s.clock/timeout);
                return amount;
            }
        }
        public void Input(string key){
            if(running)return;
            if(field==0){
                if(key=="5"||key=="6")python=key=="6";
                return;
            }
            if(key=="Backspace"){if(input.Length>0)input=input.Substring(0,input.Length-1);}
            else if(key=="Enter"){field=0;return;}
            else if(key.Length==1&&key[0]>='0'&&key[0]<='9'&&input.Length<9)input+=key;
            else return;
            if(input=="")return;
            int.TryParse(input,out int n);
            if(field==1)total=Min(10000,Max(1,n));
            if(field==2)seed=n;
            if(field==3)limit=Min(3600,Max(1,n));
            if(n>(field==1?10000:field==3?3600:999999999))
                input=(field==1?total:field==3?limit:seed).ToString();
        }
        readonly Stopwatch watch=new Stopwatch();
        IBatchCamera camera;
        StreamWriter csv,navTrace,poseReport;
        readonly string traceSeed=Environment.GetEnvironmentVariable("CHUHE_TRACE_SEED");
        readonly List<Lane> lanes=new List<Lane>();
        int launched,cursor;
        int[] stressSeeds;
        // Referee-only telemetry. Nothing here is available to the controller.
        sealed class StressCapture
        {
            readonly string dir,layout;
            readonly StringBuilder samples=new StringBuilder();
            string reason;
            static string Join(double[] values)=>string.Join(" ",Array.ConvertAll(values,x=>x.ToString("F5",CultureInfo.InvariantCulture)));
            public StressCapture(string folder,Trial t){
                dir=Path.Combine(folder,"failures",t.MapId);
                var s=t.s;
                layout="map="+t.MapId+"\nstart="+t.survey.Index(s.car)+"\nstones_king_first="+
                    string.Join(" ",Array.ConvertAll(s.stones,p=>t.survey.Index(p.home)))+"\nbeacons="+
                    string.Join(" ",Array.ConvertAll(s.discs,p=>t.survey.Index(p.pos)+"="+p.id));
                samples.AppendLine("frame,time,phase,x,z,heading,est_x,est_z,est_heading,pan,gyro,ticks,ir,tof,action,goal,node,digit,read_at,pressed,dark,collisions,violations,king_x,king_z");
            }
            public void Record(Lane lane){
                var t=lane.t;var s=t.s;var p=t.pilot;var v=lane.sample;
                samples.AppendLine(FormattableString.Invariant($"{lane.frame},{s.clock:F2},{s.phase},{s.car.x:F5},{s.car.z:F5},{s.heading:F3},{p.pose.x:F5},{p.pose.z:F5},{p.heading:F3},{v.pan:F3},{v.gyro:F4},{string.Join(" ",v.ticks)},{Join(v.ir)},{Join(v.range)},{t.nav.action},{t.nav.goal},{p.readNode},{p.readDigit},{p.readAt:F3},{s.index},{s.dark},{s.collisions},{s.violations},{s.stones[0].pos.x:F5},{s.stones[0].pos.z:F5}"));
                if(reason==null&&(lane.wrong>0||s.T3+s.T4>0))
                    Save(lane,lane.wrong>0?"misread":"penalty");
            }
            public void Save(Lane lane,string failure=null){
                var t=lane.t;var s=t.s;
                if(reason==null){
                    if(failure==null&&s.phase==Phase.Done&&s.index==s.discs.Length&&lane.matched>0&&lane.wrong+s.T3+s.T4==0)return;
                    reason=(failure??(s.phase!=Phase.Done?"timeout":"audit"))+" frame="+lane.frame;
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir,"layout.txt"),layout+"\nfirst="+reason);
                    if(lane.frame>0){
                        using(var f=File.Create(Path.Combine(dir,"camera.ppm"))){
                            var header=Encoding.ASCII.GetBytes($"P6\n{t.cfg.width} {t.cfg.HeightPx}\n255\n");
                            f.Write(header,0,header.Length);f.Write(lane.rgb,0,lane.rgb.Length);
                        }
                    }
                }
                File.WriteAllText(Path.Combine(dir,"trace.csv"),samples.ToString());
                File.WriteAllText(Path.Combine(dir,"end.txt"),FormattableString.Invariant($"time={s.clock:F2} phase={s.phase} sequence_indices={string.Join(" ",s.sequence??Array.Empty<int>())} matched={lane.matched} wrong={lane.wrong} T2={s.T2} T3={s.T3} T4={s.T4} {failure}"));
            }
        }
        // Each worker has at most one outstanding RGB frame. Physics advances
        // only when that frame's command has arrived. Other races can proceed.
        sealed class Lane
        {
            public Trial t;
            public StressCapture capture;
            // Evaluation only. Use wheel counts on the same trajectory for an open-loop baseline.
            public V baseline;
            public double rawYaw,sumSq,rawSq,worst,yawSq;
            public int samples,raceSamples;
            public double lostAt=-1;
            public int stoppedFaults;
            public string mapBeforeMove;
            public static string Snapshot(VisionPilot p){
                var m=p.map;
                return string.Join(",",m.kind)+"|"+string.Join(",",m.ids)+"|"+string.Join(",",m.crossed);
            }
            public double raceSq,raceRawSq,raceMax;
            readonly long[] previous=new long[4];
            public void Evaluate(){
                var p=t.pilot;
                if(p==null||!p.localized)return;
                if(samples==0){baseline=p.pose;rawYaw=p.heading;}
                double a=0,b=0,c=0,d=0;
                for(int i=0;i<4;i++){
                    long now=(long)Round(t.s.distance[i]*1024/(2*PI*Trial.Wheel));
                    double delta=samples==0?0:(now-previous[i])*t.wheelScale*PI*Trial.Wheel/2048;
                    previous[i]=now;
                    switch(i){case 0:a=delta;break;case 1:b=delta;break;case 2:c=delta;break;case 3:d=delta;break;}
                }
                double turn=(a-b+c-d)/Trial.Lever/V.Rad;
                baseline+=new V(-a+b+c-d,a+b+c+d).Rot(rawYaw+turn*.5);
                rawYaw+=turn;
                double error=(p.pose-t.s.car).Length*1000,raw=(baseline-t.s.car).Length*1000;
                double yaw=IEEERemainder(p.heading-t.s.heading,360);
                if(t.s.phase<Phase.Push){
                    raceSamples++;raceSq+=error*error;raceRawSq+=raw*raw;raceMax=Max(raceMax,error);
                }
                samples++;sumSq+=error*error;rawSq+=raw*raw;yawSq+=yaw*yaw;worst=Max(worst,error);
            }
            public void WritePose(StreamWriter output){
                var p=t.pilot;
                if(p==null)return;
                int n=Max(1,samples),m=Max(1,raceSamples);
                output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3:F3},{4:F3},{5:F3},{6:F4},{7:F3},{8},{9},{10},{11},{12},{13:F3},{14:F3},{15:F3}",
                    t.MapId,t.s.phase,samples,Sqrt(rawSq/n),Sqrt(sumSq/n),worst,Sqrt(yawSq/n),
                    p.gyroBias,p.rangeUpdates,p.gridUpdates,p.rejected,p.imuDrops,
                    raceSamples,Sqrt(raceRawSq/m),Sqrt(raceSq/m),raceMax));
            }
            public World world;
            public readonly Sample sample=new Sample();
            public readonly Optics optics=new Optics();
            public readonly byte[] rgb;
            public OpenCvDriver cv;
            public double since,metres;
            public int navRevision=-1;
            public int ticks,frame,matched,wrong;public double explore,collect;
            public bool waiting;
            public Lane(Setup cfg){rgb=new byte[cfg.width*cfg.HeightPx*3];}
        }
        void Reset(Lane lane){
            lane.lostAt=-1;lane.stoppedFaults=0;lane.mapBeforeMove=null;
            lane.samples=lane.raceSamples=0;lane.raceSq=lane.raceRawSq=lane.raceMax=lane.sumSq=lane.rawSq=lane.worst=lane.yawSq=0;
            var cfg=config.Copy();
            lane.capture=null;
            cfg.seed=(stressSeeds==null?first+launched:stressSeeds[launched])-1;
            launched++;
            var t=lane.t=new Trial(cfg){batchRun=true};
            t.cameraFrames=true;
            if(stressSeeds==null)t.FullDraw();
            else{
                t.FullDraw(cfg.seed+1);
                audit?.Invoke("STRESS_START map="+t.MapId);
                lane.capture=new StressCapture(folder,t);
            }
            if(hardware)bindBoard(t);
            lane.world=new World(t);
            lane.explore=lane.collect=lane.metres=0;lane.ticks=lane.frame=lane.matched=lane.wrong=0;lane.waiting=false;lane.since=elapsed;
            lane.navRevision=-1;
            if(lane.cv==null)t.StartVision();
            else{t.mode=Mode.Remote;t.cvActive=true;}
        }
        public void Start(Session live){
            if(running)return;
            field=page=metric=0;selected=-1;error="";folder="";
            rows.Clear();stats=new BatchStats(rows);
            config=live.sim.cfg.Copy();
            config.seed=seed;
            if(Environment.GetEnvironmentVariable("CHUHE_POSE_TEST")=="slip"){
                config.slip=.02;config.gyroDrift=1.5;config.noise=.02;
            }
            if(fast)config.width=Min(320,config.width);
            config.Validate();
            planned=Max(1,Min(total,10000));first=Max(0,Min(999999999,seed));
            timeout=Max(1,Min(3600,limit));driver=python?"OpenCV":"C#";
            hardware=useBoard&&bindBoard!=null;
            if(hardware){if(!python&&live.sim.visionLink!=null)driver="C++ OpenCV";driver+=" / LA464";suspended=live.sim;}
            cursor=launched=0;running=true;status="运行中";watch.Restart();
            try{
                stressSeeds=null;
                string list=Environment.GetEnvironmentVariable("CHUHE_STRESS_SEEDS");
                if(!string.IsNullOrEmpty(list)){
                    stressSeeds=Array.ConvertAll(list.Split(','),int.Parse);
                    if(stressSeeds.Length!=planned||new HashSet<int>(stressSeeds).Count!=planned||
                       Array.Exists(stressSeeds,x=>x<1||x>999999999)||driver!="C++ OpenCV / LA464")
                        throw new ArgumentException("Invalid stress settings");
                    if(Environment.GetEnvironmentVariable("CHUHE_STRESS_INJECT")=="timeout")timeout=1;
                }
                folder=Path.Combine(live.path,"Batch",DateTime.Now.ToString("yyyyMMdd_HHmmss_fffffff"));
                Directory.CreateDirectory(folder);
                if(stressSeeds!=null)audit?.Invoke("STRESS_FOLDER "+folder);
                File.WriteAllText(Path.Combine(folder,"navigation.txt"),Navigator.Policy);
#if UNITY_5_3_OR_NEWER
                string settings=UnityEngine.JsonUtility.ToJson(config,true);
#else
                string settings=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(config);
#endif
                File.WriteAllText(Path.Combine(folder,"settings.json"),settings,new UTF8Encoding(false));
                csv=new StreamWriter(Path.Combine(folder,"results.csv"),false,new UTF8Encoding(true)){AutoFlush=true};
                csv.WriteLine("driver,seed,pieces,beacons,status,phase,presses,elapsed_s,T1,T2,T3,T4,score_s,distance_m,explore_s,collect_s,dark_before,dark_pending,dark_total");
                if(!python){
                    poseReport=new StreamWriter(Path.Combine(folder,"localization.csv"),false,new UTF8Encoding(true)){AutoFlush=true};
                    poseReport.WriteLine("map,status,samples,wheel_rmse_mm,fused_rmse_mm,max_mm,yaw_rmse_deg,bias_dps,tof_updates,grid_updates,rejected,imu_drops,race_samples,race_wheel_rmse_mm,race_fused_rmse_mm,race_max_mm");
                }
                if(!python&&!string.IsNullOrEmpty(traceSeed)){
                    navTrace=new StreamWriter(Path.Combine(folder,"decisions.csv"),false,new UTF8Encoding(true));
                    navTrace.WriteLine("seed,time,stage,from,action,goal,expected,red,known,ids,grid");
                }
                camera=createCamera(config.width,config.HeightPx);
                int n=python&&!hardware?Min(planned,Min(4,Max(1,Environment.ProcessorCount/2))):1;
                for(int i=0;i<n;i++){
                    var lane=new Lane(config);lanes.Add(lane);
                    if(python){
                        lane.cv=new OpenCvDriver(config.cell);lane.cv.Start(live.path,true,hardware);
                        if(lane.cv.error!="")throw new InvalidOperationException(lane.cv.error);
                    }
                    Reset(lane);
                }
            }catch(Exception e){Fail(e);}
        }
        bool Ready(Lane lane){
            if(lane.cv==null)return true;
            if(lane.cv.Exited)throw new InvalidOperationException("Python 已退出，请检查 Clients / Runs 错误日志及依赖。");
            var bridge=lane.cv.channel;
            if(!bridge.Linked||lane.waiting){
                if(elapsed-lane.since>25)throw new TimeoutException("OpenCV 响应超时，检查 Python 环境和算法。");
                if(!bridge.Linked)return false;
            }
            if(!lane.waiting)return true;
            string line=bridge.Take();
            if(line==null)return false;
            var v=line.Split(' ');
            if(v.Length!=5||!int.TryParse(v[0],out int frame)||frame!=lane.frame)
                throw new InvalidDataException("OpenCV 帧号或指令错误");
            double Number(int i){
                double x=double.Parse(v[i],CultureInfo.InvariantCulture);
                if(!(Abs(x)<=10000))throw new InvalidDataException("无效速度");
                return x;
            }
            lane.t.SetDrive(Number(1),Number(2),Number(3));
            lane.t.externalPanRate=Trial.Clamp(Number(4),-220,220);
            lane.waiting=false;return true;
        }
        readonly string recoveryTest=Environment.GetEnvironmentVariable("CHUHE_RECOVERY_TEST");
        void Advance(Lane lane){
            var t=lane.t;var c=t.cfg;
            // Match Session's first picture at 10 ms, then use an integer
            // schedule to preserve sensor cadence at non-divisors of 100 Hz.
            do{
                if(t.s.phase==Phase.Explore)lane.explore+=Trial.Step;else if(t.s.phase==Phase.Collect)lane.collect+=Trial.Step;
                if(recoveryTest=="mission"&&t.pilot?.remote!=null){
                    t.testGuestFinish=true;
                    if(lane.ticks==1868)t.pilot.RequestRecovery();
                }
                V from=t.s.car;t.Tick();lane.ticks++;
                if(hardware&&boardFailed())throw new IOException("龙芯通信中断，已停车，请重启本局");
                lane.metres+=(t.s.car-from).Length;
                if(poseReport!=null){
                    lane.Evaluate();
                    if(t.pilot!=null&&(t.pilot.CheckingPose||t.pilot.Recovering)&&t.pilot.command.Length>.0001)lane.stoppedFaults++;
                }
                if(t.s.phase==Phase.Done||lane.ticks>=timeout*100){
                    if(t.testGuestFinish)audit?.Invoke($"MISSION_TERMINAL map={t.MapId} phase={t.pilot.stage} stopped={t.pilot.command.Length==0} recoveries={t.pilot.recoveries}");
                    var row=new BatchResult(t,lane.metres){explore=lane.explore,collect=lane.collect};
                    double oldLow=stats.low,oldStep=stats.step;
                    rows.Add(row);stats=new BatchStats(rows);
                    if(selected>=0&&(oldLow!=stats.low||oldStep!=stats.step||selected>=stats.bins.Length))selected=-1;
                    csv.WriteLine(row.Csv(driver));
                    if(poseReport!=null){
                        lane.WritePose(poseReport);
                        audit?.Invoke($"RECOVERY seed={c.seed} fixes={t.pilot.recoveries} scans={t.pilot.scanCount} gap={t.pilot.scanMargin:F2} reason={t.pilot.recoveryReason}");
                    }
                    if(lane.cv==null){
                        audit?.Invoke($"NAV_SUMMARY seed={c.seed} guided={t.nav.guidedViews} extensions={t.nav.extensions} curves={t.nav.curves} plans={t.nav.revision} transit={t.nav.transitPlans} dark={t.nav.darkEntries}");
                    }
                    if(lane.cv==null)audit?.Invoke($"CV_AUDIT seed={c.seed} matched={lane.matched} wrong={lane.wrong}");
                    lane.capture?.Save(lane);
                    if(launched<planned)Reset(lane);
                    else{lane.cv?.Dispose();lanes.Remove(lane);}
                    return;
                }
            }while(lane.ticks*c.fps<lane.frame*100);
            if(recoveryTest=="silent"&&lane.frame==c.fps*10){
                // Physical fixture only. Camera, IMU and encoders continue normally.
                if(t.pilot!=null)lane.mapBeforeMove=Lane.Snapshot(t.pilot);
                t.s.car=t.Node(t.s.car.x<0?16:10);
            }
            if(recoveryTest=="carry"&&lane.frame==(int)(c.fps*10.8)){
                // Test fixture moves only the simulated body during an optical outage.
                // No encoder increment or indication of its new location reaches the pilot.
                t.s.car=t.Node(t.s.car.x<0?16:10);
            }
            lane.world.Sync();camera.Capture(lane.world,lane.rgb);
            var v=lane.sample;
            v.Read(t,++lane.frame);
            lane.optics.Capture(lane.rgb,c,lane.frame,t.s.speed.Length,t.s.turn);
            if(lane.cv==null){
                if(navTrace!=null&&lane.navRevision!=t.nav.revision&&(traceSeed=="all"||traceSeed==c.seed.ToString())){
                    lane.navRevision=t.nav.revision;
                    var m=t.survey;
                    var ids=new List<string>();var grid=new StringBuilder(90);
                    for(int j=0;j<90;j++){
                        grid.Append("?.WB* "[(int)m.kind[j]]);
                        if(m.kind[j]==Feature.Beacon)ids.Add(j+"="+m.ids[j]);
                    }
                    navTrace.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0},{1:F2},{2},{3},{4},{5},{6},{7},{8},{9},{10}",c.seed,t.s.clock,t.pilot.stage,
                        m.Index(t.pilot.pose),t.nav.action,t.nav.goal,m.expected,m.red,m.known,string.Join(" ",ids),grid));
                }
                int injection=c.fps*(recoveryTest=="late"?22:10);
                if((recoveryTest=="jump"||recoveryTest=="late")&&lane.frame==injection){
                    t.pilot.pose+=new V(.49,-.38);t.pilot.heading+=28;
                }
                if((recoveryTest=="blind"||recoveryTest=="carry")&&lane.frame>=c.fps*10&&lane.frame<c.fps*11.2)
                    Array.Clear(lane.rgb,0,lane.rgb.Length);
                double previous=t.pilot.readAt;
                int before=t.pilot.recoveries;
                t.pilot.Frame(lane.rgb,c.width,c.height,c.pitch,c.fov,c.exposure,c.optics?c.inverseK1:0,
                              c.discDiameter,c.showNext,v.pan,v.ir,v.range);
                if(lane.mapBeforeMove!=null){
                    if(Lane.Snapshot(t.pilot)!=lane.mapBeforeMove)
                        throw new InvalidOperationException("Map changed before displacement recovery");
                    if(t.pilot.recoveries!=before)lane.mapBeforeMove=null;
                }
                if(t.pilot.Recovering&&lane.lostAt<0)lane.lostAt=t.s.clock;
                if(recoveryTest=="silent"&&lane.frame==c.fps*10+1)
                    audit?.Invoke($"SILENT map={t.MapId} time={t.s.clock:F2} held={t.pilot.CheckingPose&&t.pilot.command.Length==0} stable={lane.mapBeforeMove!=null}");
                if((recoveryTest=="silent"&&lane.frame==c.fps*10+1)||(recoveryTest=="carry"&&lane.frame==(int)(c.fps*10.8)+1))
                    audit?.Invoke($"DISPLACED map={t.MapId} mm={(t.pilot.pose-t.s.car).Length*1000:F1}");
                if(t.pilot.recoveries!=before){
                    double miss=(t.pilot.pose-t.s.car).Length*1000;
                    double angle=Abs(IEEERemainder(t.pilot.heading-t.s.heading,360));
                    audit?.Invoke(FormattableString.Invariant($"FIX map={t.MapId} time={t.s.clock:F2} wait={t.s.clock-lane.lostAt:F2} mm={miss:F2} deg={angle:F3} moving={lane.stoppedFaults}"));
                    lane.lostAt=-1;
                }
                // Post-frame referee only. Never write results back to the driver.
                if(audit!=null&&t.pilot.readAt>previous){
                    int actual=-1;
                    for(int i=0;i<t.s.discs.Length;i++)
                        if(t.survey.Index(t.s.discs[i].pos)==t.pilot.readNode)actual=t.Display(i);
                    if(actual==t.pilot.readDigit)lane.matched++;
                    else{
                        lane.wrong++;
                        audit($"CV_MISMATCH seed={c.seed} frame={lane.frame} node={t.pilot.readNode} read={t.pilot.readDigit} expected={actual}");
                    }
                }
                lane.capture?.Record(lane);
                if(lane.capture!=null&&lane.frame%5==1)TestPreview.Send(t);
            }else{
                lane.since=elapsed;lane.waiting=true;
                lane.cv.channel.Publish(lane.rgb,v.Json(c),true);
            }
        }
        public void Pump(int milliseconds=32){
            if(!running)return;
            try{
                double end=elapsed+milliseconds*.001;
                int idle=0;
                do{
                    if(lanes.Count==0){Finish("已完成");break;}
                    cursor%=lanes.Count;
                    var lane=lanes[cursor++];
                    if(Ready(lane)){idle=0;Advance(lane);}
                    else if(++idle>=lanes.Count){
                        // Yield CPU to Python without waiting a whole screen refresh.
                        if(lane.frame==0)break;
                        System.Threading.Thread.Sleep(1);idle=0;
                    }
                }while(elapsed<end);
            }catch(Exception e){Fail(e);}
        }
        void Fail(Exception e){
            error=e.Message;
            try{foreach(var lane in lanes)lane.capture?.Save(lane,e.ToString());}
            catch(Exception save){error+=" / "+save.Message;}
            Finish("已中断");
        }
        public void Stop(){if(running)Finish("已停止");}
        public void Dispose(){Stop();}
        void Finish(string message){
            running=false;watch.Stop();status=message;
            foreach(var lane in lanes)lane.cv?.Dispose();
            lanes.Clear();camera?.Dispose();camera=null;
            if(suspended!=null){bindBoard(suspended);suspended=null;}
            hardware=false;
            try{
                poseReport?.Dispose();poseReport=null;
                navTrace?.Dispose();navTrace=null;
                csv?.Dispose();csv=null;
                if(folder!=""&&Directory.Exists(folder))
                    BatchReport.Write(this);
            }catch(Exception e){error="报告写入失败  "+e.Message;}
        }
        public void Open(bool report){
            try{
                string path=report?Path.Combine(folder,"report.html"):folder;
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            }catch(Exception e){error="打开失败  "+e.Message;}
        }
    }
}
