using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
namespace ChuHe
{
    public class Lab : MonoBehaviour
    {
        public Setup setup=new Setup();
        [Tooltip("Only listens on 127.0.0.1")] public bool enableTcp=true;
        public bool startDemo;
        [HideInInspector] public string bakedSettings="";
        public static Vector3 Vec(V v)=>new Vector3((float)v.x,(float)v.y,(float)v.z);
        public static Color32 Col(int c)=>new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,255);
        public static Mesh MakeMesh(Part p){
            var m=new Mesh{name=p.name};int n=p.verts.Count;
            Vector3[] pts=new Vector3[n];Vector2[] uv=new Vector2[n];Color32[] colors=new Color32[n];
            for(int i=0;i<n;i++){
                var q=p.verts[i];pts[i]=Vec(q.pos);uv[i]=new Vector2((float)q.u,(float)q.v);colors[i]=Col(q.color);
            }
            m.vertices=pts;m.uv=uv;m.colors32=colors;m.triangles=p.tris.ToArray();m.RecalculateBounds();return m;
        }
        public static Material MakeMat(string tex){
            var m=new Material(Resources.Load<Shader>("ChuSurface")){name=tex.Length>0?tex:"Paint"};
            if(tex.Length>0)m.mainTexture=Resources.Load<Texture2D>(tex);
            if(tex=="shade")m.renderQueue=2450;
            return m;
        }
        public static Transform Item(Transform root,string path){
            foreach(string seg in path.Split('/')){
                var ch=root.Find(seg);
                if(!ch){ch=new GameObject(seg).transform;ch.SetParent(root,false);}
                root=ch;
            }
            return root;
        }
        public static MeshRenderer AddPart(Transform root,Part p,Mesh mesh,Material mat){
            Transform tr=Item(root,p.group+"/"+p.name);
            tr.localPosition=Vec(p.at);tr.localRotation=Quaternion.Euler(0,(float)p.yaw,0);
            tr.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mr=tr.gameObject.AddComponent<MeshRenderer>();mr.sharedMaterial=mat;
            mr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;mr.receiveShadows=false;return mr;
        }
        Display d;
        LoongDrive drive;
        LoongCamera cameraLink;
        bool checking;
        float started, resumeAt;
        int batchCheck, resumedStep;
        bool audit,bench,chassisTest,moveDemo;
        string dualTest;int dualStage;float dualResume;
        int benchPhase;
        void Benchmark(){
            var b=d.batch;
            if(b.running){b.Pump(75);return;}
            if(benchPhase>0){
                Debug.Log("BENCH "+b.driver+" "+b.folder+" "+b.error);
                if(b.error!=""||b.rows.Count!=b.planned){Application.Quit(3);return;}
            }
            bool onlyCs=Environment.GetEnvironmentVariable("CHUHE_ONLY")=="cs";
            if(benchPhase==(cameraLink==null&&!onlyCs?2:1)){bench=false;Application.Quit();return;}
            b.python=benchPhase++==1;
            b.seed=int.Parse(Environment.GetEnvironmentVariable("CHUHE_SEED")??"43");
            b.total=int.Parse(Environment.GetEnvironmentVariable("CHUHE_N")??"6");
            b.limit=90;b.Start(d.sess);
        }
        double loggedRead=-10;
        string truth="";
        // Referee logging for offline scoring only. No driver receives this data.
        void Audit(){
            var t=d.t;var s=t.s;var v=d.sess.Driver;
            string line="";
            for(int i=0;i<s.discs.Length;i++)
                line+=" "+t.survey.Index(s.discs[i].pos)+"="+t.Display(i);
            if(line!=truth){truth=line;Debug.Log("REF "+d.sess.frame+line);}
            if(v!=null&&v.readAt>loggedRead){
                loggedRead=v.readAt;Debug.Log("READ "+d.sess.frame+" "+v.readNode+"="+v.readDigit);
            }
            if(s.phase==Phase.Done||s.clock>=105||Time.realtimeSinceStartup-started>145||drive.failed){
                Debug.Log("AUDIT_END "+s.phase+" seconds="+s.clock+" visited="+s.visited+" pressed="+s.index+" collisions="+s.collisions+" violations="+s.violations);
                Application.Quit();
            }
        }
        World built;
        Transform dynamicRoot;
        Camera eye,observer,screen;
        RenderTexture sensor,side;
        Texture2D raw,filtered,fogMap;
        byte[] fogPixels=new byte[FogSurface.W*FogSurface.H*3];
        byte[] rgb,proc;
        HUD ui;
        List<MeshRenderer> parts=new List<MeshRenderer>();
        List<Mesh> meshes=new List<Mesh>();
        Dictionary<string,Material> mats=new Dictionary<string,Material>();
        Material Mat(string name){
            if(!mats.TryGetValue(name,out Material m))mats[name]=m=MakeMat(name);
            return m;
        }
        void Start(){
            OpenCvDriver.closing=false;
            Application.runInBackground=true;Application.targetFrameRate=60;QualitySettings.vSyncCount=0;
            var file=Path.Combine(Application.streamingAssetsPath,"settings.json");
            if(File.Exists(file))JsonUtility.FromJsonOverwrite(File.ReadAllText(file),setup);
            var args=Environment.GetCommandLineArgs();
            bench=Array.IndexOf(args,"-benchVision")>=0;
            Debug.Log("NAV_POLICY "+Navigator.Policy);
            chassisTest=Array.IndexOf(args,"-chassisTest")>=0;
            bool rig=chassisTest||Array.IndexOf(args,"-chassis")>=0;
            int portArg=Array.IndexOf(args,"-pilotPort");
            if(portArg>=0&&portArg+1<args.Length&&int.TryParse(args[portArg+1],out int port)&&port>=1024&&port<=65535)setup.port=port;
            string dir=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Captures"));
            var profile=Environment.GetEnvironmentVariable("CHUHE_IMAGING");
            if(!string.IsNullOrEmpty(profile)){
                setup.imaging=Array.IndexOf(Optics.Ids,profile);
                if(setup.imaging<0)throw new ArgumentException("CHUHE_IMAGING");
            }
            Debug.Log("IMAGING "+Optics.Ids[setup.imaging]);
            d=new Display(new Session(setup,dir,enableTcp&&!rig,true));
            d.batch.createCamera=(w,h)=>new BatchEye(w,h);
            d.sess.FieldStorage(data=>JsonUtility.FromJson<FieldRules>(data),f=>JsonUtility.ToJson(f,true));
            if(bench){
                d.batch.audit=msg=>Debug.Log(msg);
                if(Environment.GetEnvironmentVariable("CHUHE_KING")=="cycle")setup.field.kingA=true;
            }
            if(Array.IndexOf(args,"-loongCV")>=0){
                try{cameraLink=new LoongCamera{log=msg=>Debug.Log(msg)};}
                catch(System.Net.Sockets.SocketException e){
                    Debug.LogError("CV_PORT_BUSY "+e.Message);enabled=false;Application.Quit(8);return;
                }
                d.t.visionLink=cameraLink;

            }
            int seedArg=Array.IndexOf(args,"-raceSeed");
            if(seedArg>=0&&seedArg+1<args.Length&&int.TryParse(args[seedArg+1],out int seed)){
                setup.seed=seed-1;d.t.FullDraw();setup.field.kingA=d.t.KingA;d.world=new World(d.t);
                // A launch shortcut selects the initial map only. Subsequent F3/F4 choices win.
                Environment.SetEnvironmentVariable("CHUHE_KING",null);
            }
            if(Array.IndexOf(args,"-opencvPilot")>=0)d.Key("6");
            else if(Array.IndexOf(args,"-externalPilot")>=0)d.Key("3");
            else if(Array.IndexOf(args,"-loong")>=0&&!bench&&!rig)d.Key("5");
            else if(startDemo&&!rig)d.Key("2");
            if(Array.IndexOf(args,"-loong")>=0){
                try{drive=new LoongDrive(d.t,rig);}
                catch(System.Net.Sockets.SocketException e){
                    Debug.LogError("FUSION_PORT_BUSY "+e.Message);enabled=false;Application.Quit(8);return;
                }
                dualTest=Environment.GetEnvironmentVariable("CHUHE_DUAL_TEST");
                if(Array.IndexOf(args,"-dualMonitor")>=0&&!rig)drive.ToggleMonitor();
                if(rig){
                    drive.OpenRig(d.t);
                    if(chassisTest)drive.checkImage=Environment.GetEnvironmentVariable("CHUHE_CAPTURE");
                }
                d.batch.bindBoard=t=>{drive.Bind(t);t.visionLink=cameraLink;};
                d.batch.boardFailed=()=>drive.failed;
                d.batch.useBoard=Array.IndexOf(args,"-boardBatch")>=0;
                audit=Array.IndexOf(args,"-raceAudit")>=0;
                moveDemo=audit&&System.Environment.GetEnvironmentVariable("CHUHE_DISPLACEMENT_DEMO")=="1";
                checking=Array.IndexOf(args,"-verify")>=0;
                if(!rig&&!bench&&Array.IndexOf(args,"-noReplay")<0)
                    drive.replay=new RaceReplay(d.sess,drive);
                if(Array.IndexOf(args,"-liveReplay")>=0)drive.replay?.Open();
                started=Time.realtimeSinceStartup;
            }
            ui=new HUD{d=d,host=this};
            screen=Cam("Operator",null);screen.enabled=true;screen.cullingMask=0;screen.tag="MainCamera";
            sensor=Target(setup.width,setup.HeightPx);side=Target(896,794);
            eye=Cam("RGB Sensor",sensor);observer=Cam("Observer",side);
            fogMap=new Texture2D(FogSurface.W,FogSurface.H,TextureFormat.RGB24,false);
            raw=new Texture2D(sensor.width,sensor.height,TextureFormat.RGB24,false);
            filtered=new Texture2D(sensor.width,sensor.height,TextureFormat.RGB24,false);
            proc=new byte[sensor.width*sensor.height*3];rgb=new byte[proc.Length];
            Rebuild();
        }
        RenderTexture Target(int w,int h){
            var r=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32){antiAliasing=2};r.Create();return r;
        }
        Camera Cam(string label,RenderTexture rt){
            var cam=new GameObject(label).AddComponent<Camera>();cam.transform.SetParent(transform,false);
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Col(0x0a121c);
            cam.targetTexture=rt;cam.enabled=false;cam.nearClipPlane=.012f;cam.farClipPlane=14;cam.allowHDR=false;
            return cam;
        }
        void Rebuild(){
            if(dynamicRoot){dynamicRoot.gameObject.SetActive(false);Destroy(dynamicRoot.gameObject);}
            foreach(var m in meshes)Destroy(m);meshes.Clear();parts.Clear();
            built=d.world;
            var preview=transform.Find("Model");
            bool reuse=preview&&!d.t.RandomField&&bakedSettings==JsonUtility.ToJson(setup);
            if(reuse)foreach(var p in built.parts){
                var tr=preview.Find(p.group+"/"+p.name);
                if(!tr||!tr.GetComponent<MeshRenderer>()){reuse=false;break;}
            }
            if(preview)preview.gameObject.SetActive(reuse);
            if(!reuse){dynamicRoot=new GameObject("Live model").transform;dynamicRoot.SetParent(transform,false);}
            foreach(var p in built.parts){
                if(reuse){parts.Add(preview.Find(p.group+"/"+p.name).GetComponent<MeshRenderer>());}
                else{Mesh m=MakeMesh(p);meshes.Add(m);parts.Add(AddPart(dynamicRoot,p,m,Mat(p.texture)));}
            }
        }
        void Pose(){
            if(built!=d.world)Rebuild();
            built.Sync();
            for(int i=0;i<parts.Count;i++){
                var p=built.parts[i];var mr=parts[i];
                if(p.kind!=0)mr.transform.localPosition=Vec(p.at);
                if(p.kind>=5)mr.transform.localRotation=Quaternion.Euler(0,(float)p.yaw,0);
                if(p.kind==7){
                    var heading=Quaternion.Euler(0,(float)p.yaw,0);var spin=Quaternion.Euler((float)p.roll,0,0);
                    var center=Vec(p.pivot);
                    mr.transform.localPosition=Vec(p.at)+heading*(center-spin*center);
                    mr.transform.localRotation=heading*spin;
                }
                var mat=Mat(p.texture);if(mr.sharedMaterial!=mat)mr.sharedMaterial=mat;
            }
            eye.transform.SetPositionAndRotation(Vec(d.Eye),Quaternion.Euler((float)setup.pitch,(float)d.t.s.cameraHeading,0));
            eye.fieldOfView=(float)setup.fov;
            if(d.side==0){
                observer.orthographic=true;observer.orthographicSize=(float)Display.MapSize*.5f;
                observer.transform.SetPositionAndRotation(Vector3.up*3,Quaternion.Euler(90,0,0));
            }else{
                observer.orthographic=false;observer.fieldOfView=60;
                observer.transform.SetPositionAndRotation(Vec(d.Chase),Quaternion.Euler(34,(float)d.t.s.heading,0));
            }
        }
        static readonly Dictionary<KeyCode,string> hotkeys=new Dictionary<KeyCode,string>{
            {KeyCode.Alpha1,"1"},{KeyCode.Alpha2,"2"},{KeyCode.Alpha3,"3"},{KeyCode.Space,"Space"},{KeyCode.Escape,"Esc"},
            {KeyCode.LeftBracket,"["},{KeyCode.RightBracket,"]"},{KeyCode.Tab,"Tab"},{KeyCode.F1,"F1"},{KeyCode.F2,"F2"},{KeyCode.Period,"Step"},
            {KeyCode.Alpha6,"6"},{KeyCode.Alpha5,"5"},{KeyCode.Alpha4,"4"},{KeyCode.F,"F"},{KeyCode.F3,"F3"},{KeyCode.M,"M"},
            {KeyCode.P,"P"},{KeyCode.N,"N"},{KeyCode.R,"R"},{KeyCode.V,"V"},{KeyCode.K,"K"},{KeyCode.J,"J"},{KeyCode.H,"H"},{KeyCode.B,"B"}
        };
        void LateUpdate(){
            if(drive!=null&&!bench)drive.Publish(d);
        }
        void CheckDual(){
            if(drive.failed||Time.realtimeSinceStartup-started>60){Application.Quit(9);return;}
            if(dualStage==0&&drive.Count>=400){
                d.Key("P");dualStage=1;dualResume=Time.realtimeSinceStartup+.65f;
                ScreenCapture.CaptureScreenshot(dualTest+".race.png");
            }else if(dualStage==1&&Time.realtimeSinceStartup>dualResume&&File.Exists(dualTest+".side")){
                d.Key("P");dualStage=2;
            }else if(dualStage==2&&drive.Count>=590&&File.Exists(dualTest+".side")){
                var file=drive.trace.Export(Path.Combine(d.sess.path,"Chassis"),false);
                File.WriteAllText(dualTest+".main",file);
                drive.CloseMonitor();drive.moving=false;dualStage=3;
            }else if(dualStage==3&&drive.Count>=750&&drive.moving&&File.Exists(dualTest+".closed")){
                Debug.Log("DUAL_PASS steps="+drive.Count);
                Application.Quit();
            }
        }
        void Update(){
            if(!d.batchPage&&d.t.Pure&&Input.GetKeyDown(KeyCode.F10))d.t.pilot.RequestRecovery();
            if(Input.GetKeyDown(KeyCode.F8))drive?.replay?.Open();
            if(Input.GetKeyDown(KeyCode.F9))drive?.replay?.Toggle();
            if(cameraLink==null){RunFrame();return;}
            if(cameraLink.fault!="")return;
            try{
                if(!cameraLink.Ready()){
                    if(drive.Ready())drive.Idle(d.t);
                    if(Time.realtimeSinceStartup-started>30)throw new IOException("vision startup timeout");
                    return;
                }
                RunFrame();
                if(cameraLink.fault!="")throw new IOException(cameraLink.fault);
            }catch(Exception e){
                cameraLink.fault=e.Message;Debug.LogError("CV_STOP "+e);
                drive.Fail(d.t,"vision link");cameraLink.Dispose();
                if(checking||audit||bench)Application.Quit(9);
            }
        }
        void RunFrame(){
            if(bench){
                if(drive!=null){
                    bool ready=drive.Ready();
                    if(drive.failed||(!ready&&Time.realtimeSinceStartup-started>40)){
                        Debug.LogError("BENCH_LINK_FAILED");Application.Quit(4);return;
                    }
                    if(!ready)return;
                    drive.Idle(d.t);
                }
                Benchmark();return;
            }
            if(drive!=null){
                if(checking && (drive.failed||Time.realtimeSinceStartup-started>(d.batch.useBoard?190:55))){
                    Debug.LogError("FUSION_TEST_FAIL");Application.Quit(2);return;
                }
                if(audit)Audit();
                if(!string.IsNullOrEmpty(dualTest))CheckDual();
                if(chassisTest&&(drive.failed||Time.realtimeSinceStartup-started>50)){Application.Quit(7);return;}
                if(!drive.Ready())return;
                drive.Idle(d.t);
                if(drive.Handle(d,chassisTest))return;
                if(checking && drive.Count>=450 && resumeAt==0){d.Key("P");resumeAt=Time.realtimeSinceStartup+2;}
                if(checking && d.t.paused && Time.realtimeSinceStartup>resumeAt){d.Key("P");Debug.Log("RESUME_OK");}
                if(checking && drive.Count>=700 && batchCheck==0){d.Key("F4");batchCheck=1;resumeAt=Time.realtimeSinceStartup+2;
                    d.batch.total=1;d.batch.limit=d.batch.useBoard?90:4;d.batch.Start(d.sess);}
                if(checking && d.batchPage && batchCheck==1 && !d.batch.running && Time.realtimeSinceStartup>resumeAt){
                    if(d.batch.error!=""||d.batch.rows.Count!=1||!File.Exists(Path.Combine(d.batch.folder,"report.html"))){
                        Debug.LogError("BATCH_FAIL "+d.batch.error);Application.Quit(3);return;
                    }
                    if(d.batch.useBoard && !d.batch.rows[0].done){Debug.LogError("BOARD_TIMEOUT");Application.Quit(4);return;}
                    Debug.Log("F4_OK "+d.batch.driver+" "+d.batch.folder);
                    d.Key("Esc");batchCheck=2;resumedStep=drive.Count;drive.moving=false;
                }
                var driverView=d.sess.Driver;
                if(checking&&batchCheck==2&&drive.Count>=resumedStep+500&&drive.moving&&driverView!=null&&driverView.localized){
                    Debug.Log("FUSION_PASS mode="+driverView.GetType().Name+" steps="+drive.Count+" frames="+d.sess.frame+" known="+driverView.map.known+" visited="+driverView.visited);
                    Application.Quit();return;
                }
            }
            if(drive!=null&&drive.details){ /* input belongs to chassis panel */ }
            else if(Input.GetKeyDown(KeyCode.F4))d.Key("F4");
            else if(d.batchPage){
                if(Input.GetKeyDown(KeyCode.Escape))d.Key("Esc");
                else if(Input.GetKeyDown(KeyCode.Space))d.Key("Space");
                else if(Input.GetKeyDown(KeyCode.F3))d.Key("F3");
                else foreach(char ch in Input.inputString)
                    d.batch.Input(ch=='\b'?"Backspace":ch=='\n'||ch=='\r'?"Enter":ch.ToString());
            }else if(d.EditingNumber){
                if(Input.GetKeyDown(KeyCode.Escape))d.Key("Esc");
                else if(Input.GetKeyDown(KeyCode.F3))d.Key("F3");
                else if(Input.GetKeyDown(KeyCode.M))d.Key("M");
                else if(Input.GetKeyDown(KeyCode.Space))d.Key("Space");
                else foreach(char ch in Input.inputString)d.NumberKey(ch);
            }else foreach(var h in hotkeys)if(Input.GetKeyDown(h.Key))d.Key(h.Value);
            if(d.batchPage){d.batch.Pump();return;}
            d.Keys(Input.GetKey(KeyCode.W),Input.GetKey(KeyCode.S),Input.GetKey(KeyCode.A),Input.GetKey(KeyCode.D),
                Input.GetKey(KeyCode.Q),Input.GetKey(KeyCode.E),Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift));
            bool external=d.t.mode==Mode.Remote;
            if(d.sess.Update(Time.unscaledDeltaTime)||d.refresh||d.snap){
                if(external&&d.t.s.phase==Phase.Done)Debug.Log("External finish, t="+d.t.s.clock+" lamps="+d.t.s.index+" T3="+d.t.s.T3+" T4="+d.t.s.T4);
                if(moveDemo&&d.t.Pure&&d.t.s.clock>=9.999){
                    moveDemo=false;
                    d.t.s.car=d.t.Node(d.t.s.car.x<0?16:10);
                    Debug.Log("DEMO displacement at "+d.t.s.clock);
                }
                Pose();d.refresh=false;
                foreach(var m in mats.Values)m.SetFloat("_Gain",(float)setup.exposure);
                eye.Render();
                var old=RenderTexture.active;
                try{RenderTexture.active=sensor;raw.ReadPixels(new Rect(0,0,sensor.width,sensor.height),0,0,false);raw.Apply(false);}
                finally{RenderTexture.active=old;}
                byte[] bottom=raw.GetRawTextureData();
                int stride=sensor.width*3;
                for(int i=0;i<sensor.height;i++)Buffer.BlockCopy(bottom,i*stride,rgb,(sensor.height-1-i)*stride,stride);
                if(setup.optics||setup.imaging!=0){
                    d.optics.Capture(rgb,setup,d.sess.frame,d.t.s.speed.Length,d.t.s.turn);
                    for(int i=0;i<sensor.height;i++)Buffer.BlockCopy(rgb,i*stride,bottom,(sensor.height-1-i)*stride,stride);
                    raw.LoadRawTextureData(bottom);raw.Apply(false);
                }
                d.sess.Send(rgb,d.snap);d.snap=false;
                drive?.replay?.Capture(raw);
                if(d.view>0||d.side==2){
                    d.Process(bottom,proc,d.view==0?2:d.view);filtered.LoadRawTextureData(proc);filtered.Apply(false);
                }
                if(d.side!=2&&!d.focus&&!d.settings){
                    if(d.t.fog){
                        var driver=d.sess.Driver;
                        byte[] top=driver==null?d.t.survey.surface.Render(d.t):
                            driver.map.surface.RenderVision(driver,setup.discDiameter);
                        int row=FogSurface.W*3;
                        for(int y=0;y<FogSurface.H;y++)Buffer.BlockCopy(top,y*row,fogPixels,(FogSurface.H-y-1)*row,row);
                        fogMap.LoadRawTextureData(fogPixels);fogMap.Apply(false);
                    }
                    if(!d.t.fog||d.sess.Driver!=null){
                        foreach(var m in mats.Values)m.SetFloat("_Gain",1);
                        observer.Render();
                    }
                }
            }
        }
        void OnGUI(){
            if(ui==null)return;
            var e=Event.current;
            if(e.type!=EventType.Repaint&&e.type!=EventType.MouseDown)return;
            float k=Math.Min(Screen.width/1440f,Screen.height/900f);
            Vector2 offset=new Vector2((Screen.width-1440*k)/2,(Screen.height-900*k)/2);
            var prev=GUI.matrix;
            ui.mx=(e.mousePosition.x-offset.x)/k;ui.my=(e.mousePosition.y-offset.y)/k;
            ui.click=e.type==EventType.MouseDown&&e.button==0;
            GUI.matrix=Matrix4x4.TRS(offset,Quaternion.identity,new Vector3(k,k,1));
            if(drive==null||!drive.details)ui.Draw();
            if(drive!=null&&!d.batchPage&&!bench){
                ui.click=e.type==EventType.MouseDown&&e.button==0;
                drive.Paint(ui,d);
            }
            GUI.matrix=prev;
            if(DV20Preview.Active)DV20Preview.Active.DrawPreview();
        }
        void OnApplicationFocus(bool active){
            if(!active&&!chassisTest)drive?.Halt();
        }
        void OnApplicationQuit(){
            drive?.replay?.Dispose();
            cameraLink?.Dispose();
            OpenCvDriver.closing=true;
            drive?.Dispose();drive=null;
            d?.batch.Dispose();
            d?.sess.EndCv();
        }
        void OnDestroy(){
            drive?.replay?.Dispose();
            cameraLink?.Dispose();
            drive?.Dispose();
            d?.batch.Dispose();d?.sess.Dispose();
            if(sensor)sensor.Release();if(side)side.Release();if(raw)Destroy(raw);if(filtered)Destroy(filtered);if(fogMap)Destroy(fogMap);
            foreach(var m in meshes)Destroy(m);foreach(var m in mats.Values)Destroy(m);
        }
        class HUD:Panel
        {
            public Lab host;
            readonly Font font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","PingFang SC","Arial"},18);
            GUIStyle style;
            public override void Rect(double x,double y,double w,double h,int c){
                GUI.color=Col(c);GUI.DrawTexture(new Rect((float)x,(float)y,(float)w,(float)h),Texture2D.whiteTexture);GUI.color=Color.white;
            }
            public override void Text(string s,double x,double y,int size,int c,bool bold,bool center){
                if(style==null)style=new GUIStyle(GUI.skin.label){font=font,wordWrap=false,padding=new RectOffset()};
                style.normal.textColor=Col(c);style.fontSize=size;style.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
                style.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
                GUI.Label(new Rect((float)x-(center?480:0),(float)y-22,960,44),s,style);
            }
            public override void Line(double x,double y,double a,double b,int c,double width){
                var prev=GUI.matrix;
                var pivot=new Vector3((float)x,(float)y,0);
                var rotation=Quaternion.Euler(0,0,(float)(Math.Atan2(b-y,a-x)/V.Rad));
                GUI.matrix=prev*Matrix4x4.TRS(pivot,rotation,Vector3.one);
                Rect(0,-width/2,Math.Sqrt((a-x)*(a-x)+(b-y)*(b-y)),width,c);GUI.matrix=prev;
            }
            public override void Image(int id,double x,double y,double w,double h){
                if(id==2&&d.t.fog&&d.refresh){Rect(x,y,w,h,0xdce2e8);return;}
                Texture tex=id==3?host.side:id==2?(d.t.fog?(Texture)host.fogMap:host.side):id==1?host.filtered:host.raw;
                GUI.DrawTexture(new Rect((float)x,(float)y,(float)w,(float)h),tex);
            }
        }
    }
}
