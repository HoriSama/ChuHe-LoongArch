using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using ChuHe;
namespace Preview
{
    sealed class BatchCamera:IBatchCamera
    {
        readonly Raster raster;
        public BatchCamera(int w,int h){raster=new Raster(w,h);}
        public void Capture(World world,byte[] rgb){
            var t=world.sim;var c=t.cfg;
            raster.rgb=rgb;
            raster.Draw(world,t.s.car+new V(0,c.height,.073).Rot(t.s.cameraHeading),
                        t.s.cameraHeading,c.pitch,c.fov,c.exposure,false,true,false);
        }
        public void Dispose(){raster.bmp.Dispose();}
    }
    class Canvas:ChuHe.Panel
    {
        public Graphics g;
        public Raster camera,other,processed,board=new Raster(630,558);
        Dictionary<int,SolidBrush> colors=new Dictionary<int,SolidBrush>();
        Dictionary<int,Font> fonts=new Dictionary<int,Font>();
        Brush Ink(int c){
            if(!colors.ContainsKey(c))colors[c]=new SolidBrush(Color.FromArgb(c|unchecked((int)0xff000000)));
            return colors[c];
        }
        public override void Rect(double x,double y,double w,double h,int color)=>g.FillRectangle(Ink(color),(float)x,(float)y,(float)w,(float)h);
        public override void Line(double x,double y,double a,double b,int color,double width){
            using(var pen=new Pen(Ink(color),(float)width))g.DrawLine(pen,(float)x,(float)y,(float)a,(float)b);
        }
        public override void Image(int id,double x,double y,double w,double h){
            if(id==2&&d.t.fog&&d.refresh){Rect(x,y,w,h,0xdce2e8);return;}
            var bmp=(id==0?camera:id==1?processed:id==3?board:other).bmp;
            g.DrawImage(bmp,(float)x,(float)y,(float)w,(float)h);
        }
        public override void Text(string str,double x,double y,int size,int color,bool bold,bool center){
            int key=bold?-size:size;
            if(!fonts.TryGetValue(key,out Font font))fonts.Add(key,font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel));
            var area=g.MeasureString(str,font);
            g.DrawString(str,font,Ink(color),(float)x-(center?area.Width*.5f:0),(float)y-area.Height*.5f);
        }
        public Canvas(Setup cfg,string root,bool stream){
            d=new Display(new Session(cfg,root,stream,true));
            d.batch.createCamera=(w,h)=>new BatchCamera(w,h);
            var json=new JavaScriptSerializer();
            d.sess.FieldStorage(data=>json.Deserialize<FieldRules>(data),rules=>json.Serialize(rules));
            camera=new Raster(cfg.width,cfg.HeightPx);processed=new Raster(cfg.width,cfg.HeightPx);other=new Raster(630,558);
        }
        public void Render(bool map=true){
            var t=d.t;var cfg=t.cfg;
            d.world.Sync();camera.Draw(d.world,d.Eye,t.s.cameraHeading,cfg.pitch,cfg.fov,cfg.exposure,false,true);
            if(cfg.optics){d.optics.Apply(camera.rgb,cfg,d.sess.frame);camera.Show(camera.rgb);}
            d.sess.Send(camera.rgb,d.snap);d.snap=false;d.refresh=false;
            if(map&&d.side!=2&&!d.focus&&!d.settings){
                var driver=d.sess.Driver;
                if(driver!=null){
                    other.Show(driver.map.surface.RenderVision(driver,cfg.discDiameter));
                    board.Draw(d.world,new V(0,3,0),0,90,60,1,true);
                }else if(t.fog)other.Show(t.survey.surface.Render(t));
                else if(d.side==0)other.Draw(d.world,new V(0,3,0),0,90,60,1,true);
                else other.Draw(d.world,d.Chase,t.s.heading,34,60);
            }
            if(d.view!=0||d.side==2){d.Process(camera.rgb,processed.rgb,d.view==0?2:d.view);processed.Show(processed.rgb);}
        }
        public void Advance(int steps,Func<bool> finished=null){
            Render(false);
            for(int i=0;i<steps;i++){
                if(d.sess.Update(Trial.Step))Render(false);
                if(finished!=null&&finished())break;
            }
        }
        public void Paint(Graphics gr,int width,int height,int mx,int my,bool click){
            g=gr;g.Clear(Color.FromArgb(10,18,28));
            float k=Math.Min(width/1440f,height/900f);if(k<=0)return;
            float x=(width-1440*k)/2,y=(height-900*k)/2;
            g.TranslateTransform(x,y);g.ScaleTransform(k,k);
            this.mx=(mx-x)/k;this.my=(my-y)/k;this.click=click;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            Draw();g.ResetTransform();
        }
        public void Save(string stem){
            Render();
            camera.bmp.Save(stem+"_rgb.png",ImageFormat.Png);
            File.WriteAllText(stem+".json",d.sess.sample.Json(d.t.cfg));
            using(var img=new Bitmap(1440,900,PixelFormat.Format32bppRgb)){
                using(var gr=Graphics.FromImage(img))Paint(gr,1440,900,-1,-1,false);
                img.Save(stem+".png",ImageFormat.Png);
            }
        }
    }
    class Desktop:Form
    {
        Canvas canvas;
        HashSet<Keys> held=new HashSet<Keys>();
        readonly Timer timer=new Timer(){Interval=10};
        Stopwatch clock=Stopwatch.StartNew();double last;
        int mouseX,mouseY;bool pressed;
        public Desktop(Canvas c){
            canvas=c;DoubleBuffered=true;KeyPreview=true;
            Text="楚河寻宝    /    CHUHE    ·    Windows 预览";
            var area=Screen.PrimaryScreen.WorkingArea;int w=Math.Min(1440,Math.Min(area.Width-54,(area.Height-86)*8/5));
            ClientSize=new Size(w,w*5/8);MinimumSize=new Size(720,480);StartPosition=FormStartPosition.CenterScreen;
            SetStyle(ControlStyles.ResizeRedraw,true);
            KeyDown+=(s,e)=>{if(!held.Add(e.KeyCode))return;
                string key=e.KeyCode.ToString();
                if(canvas.d.batchPage){
                    int k=(int)e.KeyCode;
                    if(k>=48&&k<=57)key=(k-48).ToString();
                    else if(k>=96&&k<=105)key=(k-96).ToString();
                    else if(e.KeyCode==Keys.Back)key="Backspace";
                    else if(e.KeyCode==Keys.Enter)key="Enter";
                    else if(e.KeyCode==Keys.Escape)key="Esc";
                    canvas.d.Key(key);Invalidate();return;
                }
                switch(e.KeyCode){
                    case Keys.D1:key="1";break;case Keys.D2:key="2";break;case Keys.D3:key="3";break;case Keys.D4:key="4";break;case Keys.D5:key="5";break;case Keys.D6:key="6";break;
                    case Keys.OemOpenBrackets:key="[";break;case Keys.OemCloseBrackets:key="]";break;
                    case Keys.OemPeriod:key="Step";break;case Keys.Escape:key="Esc";break;
                }
                canvas.d.Key(key);Invalidate();
            };
            KeyUp+=(s,e)=>held.Remove(e.KeyCode);Deactivate+=(s,e)=>held.Clear();
            MouseMove+=(s,e)=>{mouseX=e.X;mouseY=e.Y;if(canvas.d.t.paused)Invalidate();};
            MouseDown+=(s,e)=>{mouseX=e.X;mouseY=e.Y;pressed=e.Button==MouseButtons.Left;Invalidate();};
            timer.Tick+=(s,e)=>{
                double now=clock.Elapsed.TotalSeconds,dt=now-last;last=now;
                var d=canvas.d;
                if(d.batchPage){d.batch.Pump();last=clock.Elapsed.TotalSeconds;Invalidate();return;}
                d.Keys(held.Contains(Keys.W),held.Contains(Keys.S),held.Contains(Keys.A),held.Contains(Keys.D),held.Contains(Keys.Q),held.Contains(Keys.E),held.Contains(Keys.ShiftKey));
                if(d.sess.Update(dt)||d.refresh||d.snap){canvas.Render();Invalidate();}
            };
            FormClosed+=(s,e)=>{timer.Stop();canvas.d.batch.Dispose();};
            canvas.Render();timer.Start();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Tab){canvas.d.Key("Tab");Invalidate();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnPaint(PaintEventArgs e){
            canvas.Paint(e.Graphics,ClientSize.Width,ClientSize.Height,mouseX,mouseY,pressed);pressed=false;
        }
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread]public static void Main(string[] args){
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            string root=AppDomain.CurrentDomain.BaseDirectory,settings=Path.Combine(root,"settings.json");
            var cfg=File.Exists(settings)?new JavaScriptSerializer().Deserialize<Setup>(File.ReadAllText(settings)):new Setup();
            bool render=args.Length>=2&&args[0]=="--render",remote=args.Length>=1&&args[0]=="--remote-test";
            var a=new Canvas(cfg,Path.Combine(root,"Captures"),!render);
            using(a.d.sess){
                if(render){
                    string dir=args[1];Directory.CreateDirectory(dir);a.Save(Path.Combine(dir,"start"));
                    a.other.bmp.Save(Path.Combine(dir,"overhead.png"),ImageFormat.Png);
                    a.d.Key("Lab");a.Save(Path.Combine(dir,"light"));
                    for(int i=0;i<24;i++)a.d.t.Tick();a.Save(Path.Combine(dir,"dark"));
                    a.d.Key("R");a.d.t.s.car=a.d.t.s.discs[0].pos-new V(0,.252);
                    a.d.t.cfg.pitch=39;a.Save(Path.Combine(dir,"near"));
                    a.d.Key("F2");a.Save(Path.Combine(dir,"optics"));
                    a.d.Key("F2");a.d.t.cfg.pitch=22;
                    a.d.Key("2");a.Advance(841);a.Save(Path.Combine(dir,"demo"));
                    a.d.side=1;a.d.view=2;a.Save(Path.Combine(dir,"follow"));
                    a.d.Key("F1");a.Save(Path.Combine(dir,"menu"));
                    a.d.Key("F1");a.d.Key("1");a.d.view=0;
                    a.d.Key("R");a.d.t.s.car=new V(0,-a.d.t.EdgeZ-.19);a.d.world.Sync();
                    a.other.Draw(a.d.world,new V(.24,.219,-.27)+a.d.t.s.car,-41,23,43);
                    a.other.bmp.Save(Path.Combine(dir,"detail.png"),ImageFormat.Png);
                    a.d.Key("R");a.d.Key("F3");
                    cfg.field.randomPieces=cfg.field.randomBeacons=true;
                    a.Save(Path.Combine(dir,"field-options"));
                    cfg.field.activationCount=12;cfg.field.lightAtStart=true;
                    a.Save(Path.Combine(dir,"lamp-count"));
                    cfg.field.activationCount=0;cfg.field.lightAtStart=false;
                    a.d.Key("M");a.Save(Path.Combine(dir,"shuffle"));
                    a.other.bmp.Save(Path.Combine(dir,"shuffle-map.png"),ImageFormat.Png);
                    a.d.Key("N");a.Save(Path.Combine(dir,"same-pads"));
                    a.d.Key("M");a.Save(Path.Combine(dir,"shuffle-again"));
                    a.d.Key("Preset");a.d.Key("4");a.Save(Path.Combine(dir,"fog-start"));
                    a.Advance(450);
                    a.Save(Path.Combine(dir,"fog"));
                    a.Advance(6600,()=>a.d.t.survey.nextDigit>=0);
                    a.Save(Path.Combine(dir,"fog-red"));
                    a.d.Key("5");a.Advance(1450);
                    a.Save(Path.Combine(dir,"vision"));
                    a.Advance(11000,()=>a.d.t.survey.nextDigit>=0);
                    a.Save(Path.Combine(dir,"vision-red"));
                    return;
                }
                if(remote){
                    a.d.Key("Lab");a.d.Key("3");
                    var sw=Stopwatch.StartNew();double last=0;
                    while(sw.Elapsed.TotalSeconds<15){
                        double now=sw.Elapsed.TotalSeconds;
                        if(a.d.sess.Update(now-last))a.Render(false);
                        last=now;System.Threading.Thread.Sleep(2);
                    }
                    return;
                }
                SetProcessDPIAware();Application.EnableVisualStyles();Application.Run(new Desktop(a));
            }
        }
    }
}
