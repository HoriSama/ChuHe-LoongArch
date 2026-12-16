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
            if(tex=="spill")m.renderQueue=2440;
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
        bool checking;
        float started, resumeAt;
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
            Application.runInBackground=true;Application.targetFrameRate=60;QualitySettings.vSyncCount=0;
            var file=Path.Combine(Application.streamingAssetsPath,"settings.json");
            if(File.Exists(file))JsonUtility.FromJsonOverwrite(File.ReadAllText(file),setup);
            string dir=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Captures"));
            d=new Display(new Session(setup,dir,enableTcp,true));
            d.sess.FieldStorage(data=>JsonUtility.FromJson<FieldRules>(data),f=>JsonUtility.ToJson(f,true));
            var args=Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"-loong")>=0){
                d.Key("5");drive=new LoongDrive(d.t);
                checking=Array.IndexOf(args,"-verify")>=0;
                started=Time.realtimeSinceStartup;
            }else if(startDemo)d.Key("2");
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
            {KeyCode.Alpha5,"5"},{KeyCode.Alpha4,"4"},{KeyCode.F,"F"},{KeyCode.F3,"F3"},{KeyCode.M,"M"},
            {KeyCode.P,"P"},{KeyCode.N,"N"},{KeyCode.R,"R"},{KeyCode.V,"V"},{KeyCode.K,"K"},{KeyCode.J,"J"},{KeyCode.H,"H"},{KeyCode.B,"B"}
        };
        void Update(){
            if(drive!=null){
                if(checking && (drive.failed||Time.realtimeSinceStartup-started>55)){
                    Debug.LogError("FUSION_TEST_FAIL");Application.Quit(2);return;
                }
                if(!drive.Ready())return;
                if(checking && drive.Count>=450 && resumeAt==0){d.Key("P");resumeAt=Time.realtimeSinceStartup+2;}
                if(checking && d.t.paused && Time.realtimeSinceStartup>resumeAt){d.Key("P");Debug.Log("RESUME_OK");}
                if(d.t.paused||d.t.s.phase==Phase.Done)drive.Idle(d.t);
                if(checking&&drive.Count>=1200&&drive.moving&&d.t.Pure&&d.t.pilot.localized){
                    Debug.Log("FUSION_PASS steps="+drive.Count+" frames="+d.sess.frame+" known="+d.t.survey.known+" visited="+d.t.pilot.visited);
                    Application.Quit();return;
                }
            }
            foreach(var h in hotkeys)if(Input.GetKeyDown(h.Key))d.Key(h.Value);
            d.Keys(Input.GetKey(KeyCode.W),Input.GetKey(KeyCode.S),Input.GetKey(KeyCode.A),Input.GetKey(KeyCode.D),
                Input.GetKey(KeyCode.Q),Input.GetKey(KeyCode.E),Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift));
            if(d.sess.Update(Time.unscaledDeltaTime)||d.refresh||d.snap){
                Pose();d.refresh=false;
                foreach(var m in mats.Values)m.SetFloat("_Gain",(float)setup.exposure);
                eye.Render();
                var old=RenderTexture.active;
                try{RenderTexture.active=sensor;raw.ReadPixels(new Rect(0,0,sensor.width,sensor.height),0,0,false);raw.Apply(false);}
                finally{RenderTexture.active=old;}
                byte[] bottom=raw.GetRawTextureData();
                int stride=sensor.width*3;
                for(int i=0;i<sensor.height;i++)Buffer.BlockCopy(bottom,i*stride,rgb,(sensor.height-1-i)*stride,stride);
                if(setup.optics){
                    d.optics.Apply(rgb,setup,d.sess.frame);
                    for(int i=0;i<sensor.height;i++)Buffer.BlockCopy(rgb,i*stride,bottom,(sensor.height-1-i)*stride,stride);
                    raw.LoadRawTextureData(bottom);raw.Apply(false);
                }
                d.sess.Send(rgb,d.snap);d.snap=false;
                if(d.view>0||d.side==2){
                    d.Process(bottom,proc,d.view==0?2:d.view);filtered.LoadRawTextureData(proc);filtered.Apply(false);
                }
                if(d.side!=2&&!d.focus&&!d.settings){
                    if(d.t.fog){
                        var map=d.t.survey;
                        byte[] top=map.surface.Render(d.t);
                        int row=FogSurface.W*3;
                        for(int y=0;y<FogSurface.H;y++)Buffer.BlockCopy(top,y*row,fogPixels,(FogSurface.H-y-1)*row,row);
                        fogMap.LoadRawTextureData(fogPixels);fogMap.Apply(false);
                    }else{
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
            GUI.matrix=Matrix4x4.TRS(offset,Quaternion.identity,new Vector3(k,k,1));ui.Draw();GUI.matrix=prev;
            if(drive!=null)GUI.Box(new Rect(Screen.width-340,Screen.height-26,338,24),"LA464   "+drive.Status);
        }
        void OnDestroy(){
            drive?.Dispose();
            d?.sess.Dispose();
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
                var prev=GUI.matrix;GUIUtility.RotateAroundPivot((float)(Math.Atan2(b-y,a-x)/V.Rad),new Vector2((float)x,(float)y));
                Rect(x,y-width/2,Math.Sqrt((a-x)*(a-x)+(b-y)*(b-y)),width,c);GUI.matrix=prev;
            }
            public override void Image(int id,double x,double y,double w,double h){
                if(id==2&&d.t.fog&&d.refresh){Rect(x,y,w,h,0xdce2e8);return;}
                Texture tex=id==2?(d.t.fog?(Texture)host.fogMap:host.side):id==1?host.filtered:host.raw;
                GUI.DrawTexture(new Rect((float)x,(float)y,(float)w,(float)h),tex);
            }
        }
    }
}
