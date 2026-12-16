using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ChuHe;
using State=ChuHe.MonitorWire.Status;

sealed class RaceMonitor: Form {
    const float W=548,H=814;
    const int Bg=0x09131f,Card=0x122335,Inset=0x0c1a28,Grid=0x263c50,White=0xeaf4ff,
        Dim=0x9eb7ce,Mint=0x55e4c2,Blue=0x80b8ff,Gold=0xffb668,Red=0xff858c;
    static readonly string[] Wheels={"FL 左前","FR 右前","RL 左后","RR 右后"};
    static readonly string[] States={"等待龙芯","实时","已暂停","已完赛","批测挂起","台架挂起","通信故障"};
    static readonly string[] Tabs={"轮速","PWM","误差","四轮"};
    static readonly int[] Tones={Mint,Gold,Blue,0xdca6ff};
    static readonly int[] Windows={200,500,1000};
    readonly ChassisTrace trace=new ChassisTrace();
    readonly ChassisTrace.Channel[] scratch=new ChassisTrace.Channel[4];
    readonly string auto=Environment.GetEnvironmentVariable("CHUHE_DUAL_TEST");
    readonly string folder=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\Build\Captures\Chassis"));
    readonly object gate=new object();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Process game;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    volatile bool disconnected;
    State state;
    long last,noticeUntil;
    string mode="",notice="";
    int selected,chart,span=1;
    bool shot,placed,moved,wasMax;
    IntPtr hwnd;
    Rectangle before,docked;
    PointF mouse=new PointF(-1,-1);
    float scale=1,ox,oy;
    Graphics g;
    [StructLayout(LayoutKind.Sequential)] struct R {public int l,t,r,b;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out R r);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int show);
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    static Rectangle RectOf(IntPtr h){R r;GetWindowRect(h,out r);return Rectangle.FromLTRB(r.l,r.t,r.r,r.b);}
    void MoveGame(Rectangle area){
        SetWindowPos(hwnd,IntPtr.Zero,area.X,area.Y,area.Width,area.Height,0x0014);
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    void ArrangePair(){
        game.Refresh();hwnd=game.MainWindowHandle;
        if(hwnd==IntPtr.Zero||IsIconic(hwnd))return;
        var screen=Screen.FromHandle(hwnd);
        var area=screen.WorkingArea;
        bool second=false;
        foreach(var other in Screen.AllScreens)if(other.DeviceName!=screen.DeviceName){
            area=other.WorkingArea;second=true;break;
        }
        int w=Math.Min((int)(area.Height*.68),Math.Max(414,(int)(area.Width*.35)));
        if(second)w=Math.Min(area.Width,(int)(area.Height*.68));
        int h=Math.Min(area.Height,(int)((w-16)*H/W)+40);
        if(!second){
            w=Math.Min(w,Math.Max(MinimumSize.Width,area.Width/2));
            h=Math.Min(area.Height,(int)((w-16)*H/W)+40);
            if(!moved){
                wasMax=IsZoomed(hwnd);
                if(wasMax){ShowWindowAsync(hwnd,9);Thread.Sleep(80);}
                before=RectOf(hwnd);moved=true;
            }
            int left=area.Width-w;
            int gh=Math.Min(area.Height,(int)((left-16)*.625)+40);
            docked=new Rectangle(area.Left,area.Top+(area.Height-gh)/2,left,gh);
            MoveGame(docked);
        }
        Bounds=new Rectangle(second?area.Left+(area.Width-w)/2:area.Right-w,area.Top+(area.Height-h)/2,w,h);
        placed=true;
    }
    protected override void OnFormClosed(FormClosedEventArgs e){
        timer.Stop();
        if(moved&&!game.HasExited&&!IsIconic(hwnd)){
            var now=RectOf(hwnd);
            if(Math.Abs(now.X-docked.X)+Math.Abs(now.Y-docked.Y)+Math.Abs(now.Width-docked.Width)+Math.Abs(now.Height-docked.Height)<24){
                MoveGame(before);if(wasMax)ShowWindowAsync(hwnd,3);
            }
        }
        if(!String.IsNullOrEmpty(auto)&&!game.HasExited){
            File.WriteAllText(auto+".closed",before+"\n"+RectOf(hwnd)+"\n"+moved);
        }
        game.Dispose();base.OnFormClosed(e);
    }
    void ReadLoop(){
        try{
            using(var r=new BinaryReader(Console.OpenStandardInput())){
                while(r.ReadInt32()==MonitorWire.Signature){
                    var s=(State)r.ReadByte();string m=r.ReadString();
                    bool clear=r.ReadBoolean();int n=r.ReadInt32();
                    if(n<0||n>ChassisTrace.Capacity)break;
                    lock(gate){
                        if(clear)trace.Clear();
                        for(int i=0;i<n;i++)MonitorWire.Read(r,trace,scratch);
                        state=s;mode=m;last=clock.ElapsedMilliseconds;
                    }
                }
            }
        }catch(IOException){}finally{disconnected=true;}
    }
    void Save(){
        lock(gate){
            try{notice="已保存   "+Path.GetFileName(trace.Export(folder,false));}
            catch(Exception e){notice="导出失败   "+e.Message;}
        }
        noticeUntil=clock.ElapsedMilliseconds+4500;
    }
    RaceMonitor(int pid){
        game=Process.GetProcessById(pid);
        Text="楚河寻宝    /    底盘随车监测";
        BackColor=C(Bg);DoubleBuffered=true;KeyPreview=true;ShowIcon=false;
        MinimumSize=new Size(360,536);ClientSize=new Size(540,800);
        StartPosition=FormStartPosition.Manual;
        ArrangePair();
        KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.F5||e.KeyCode==Keys.Escape)Close();
            if(e.KeyCode==Keys.F6)Save();
        };
        MouseMove+=delegate(object sender,MouseEventArgs e){
            mouse=new PointF((e.X-ox)/scale,(e.Y-oy)/scale);
            Cursor=IsButton()?Cursors.Hand:Cursors.Default;
        };
        MouseLeave+=delegate{mouse=new PointF(-1,-1);};
        MouseDown+=delegate(object sender,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            mouse=new PointF((e.X-ox)/scale,(e.Y-oy)/scale);
            if(Hit(277,18,68,32)){
                if(WindowState==FormWindowState.Maximized)WindowState=FormWindowState.Normal;
                ArrangePair();
            }
            if(Hit(352,18,66,32))TopMost=!TopMost;
            if(Hit(425,18,107,32))Save();
            for(int i=0;i<4;i++){
                if(Hit(20,274+i*41,508,39))selected=i;
                if(Hit(28+i*68,471,63,32))chart=i;
            }
            for(int i=0;i<3;i++)if(Hit(351+i*58,471,53,32))span=i;
            Invalidate();
        };
        Shown+=delegate{
            new Thread(ReadLoop){IsBackground=true}.Start();
            timer.Interval=40;
            timer.Tick+=delegate{
                if(disconnected||game.HasExited){Close();return;}
                if(!placed)ArrangePair();
                if(WindowState==FormWindowState.Minimized)return;
                Invalidate();
                if(!String.IsNullOrEmpty(auto)&&!shot&&placed){
                    lock(gate){
                        if(trace.Count<400||state!=State.Paused)return;
                        shot=true;
                        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height))
                        using(var graphics=Graphics.FromImage(b)){
                            graphics.Clear(C(Bg));
                            OnPaint(new PaintEventArgs(graphics,ClientRectangle));
                            b.Save(auto+".monitor.png",System.Drawing.Imaging.ImageFormat.Png);
                        }
                        string export=trace.Export(folder,false);
                        File.WriteAllText(auto+".side",export+"\n"+RectOf(hwnd)+"\n"+Bounds+"\n"+state+" "+mode);
                    }
                }
            };
            timer.Start();
        };
    }
    static Color C(int c){return Color.FromArgb(255,(c>>16)&255,(c>>8)&255,c&255);}
    void Box(float x,float y,float w,float h,int c){
        using(var b=new SolidBrush(C(c)))g.FillRectangle(b,x,y,w,h);
    }
    void Line(float x,float y,float u,float v,int c,float weight=1){
        using(var p=new Pen(C(c),weight))g.DrawLine(p,x,y,u,v);
    }
    void Txt(string s,float x,float y,int size,int c,bool bold=false,bool center=false){
        using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(C(c)))
        using(var fmt=new StringFormat()){
            fmt.LineAlignment=StringAlignment.Center;
            if(center)fmt.Alignment=StringAlignment.Center;
            g.DrawString(s,f,b,x,y,fmt);
        }
    }
    bool Hit(int x,int y,int w,int h){return mouse.X>=x&&mouse.X<x+w&&mouse.Y>=y&&mouse.Y<y+h;}
    bool IsButton(){return Hit(277,18,255,32)||Hit(20,274,508,162)||Hit(28,471,272,32)||Hit(351,471,174,32);}
    void Button(string s,int x,int y,int w,bool active=false){
        Box(x,y,w,32,active?Mint:Hit(x,y,w,32)?0x37556d:Grid);
        Txt(s,x+w*.5f,y+16,14,active?Bg:White,true,true);
    }
    [STAThread]static void Main(string[] args){
        if(args.Length!=1)return;
        SetProcessDPIAware();Application.EnableVisualStyles();
        Application.Run(new RaceMonitor(Int32.Parse(args[0])));
    }
    protected override void OnPaint(PaintEventArgs e){
        g=e.Graphics;g.Clear(C(Bg));
        scale=Math.Min(ClientSize.Width/W,ClientSize.Height/H);
        if(scale<.01f)return;
        ox=(ClientSize.Width-W*scale)/2;oy=(ClientSize.Height-H*scale)/2;
        g.TranslateTransform(ox,oy);g.ScaleTransform(scale,scale);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        lock(gate){
            bool stale=clock.ElapsedMilliseconds-last>1200;
            bool valid=trace.Count>0&&!stale&&state!=State.Fault&&state!=State.Rig&&state!=State.Batch;
            ChassisTrace.Frame f=valid?trace.Back():null;
            for(int i=0;i<4;i++)Box(18+i%2*17,23+i/2*14,6,11,Mint);
            Box(26,25,7,21,Mint);
            Txt("随车监测",51,34,22,White,true);Txt("LA464",157,35,14,Blue,true);
            Button("并排",277,18,68);Button("置顶",352,18,66,TopMost);Button("导出  F6",425,18,107);
            Box(16,65,516,157,Card);Box(16,65,4,157,valid?Mint:Gold);
            int color=state==State.Fault?Red:!valid||state!=State.Live?Gold:Mint;
            Box(36,85,8,8,color);
            Txt(stale?"数据中断":States[(int)state],52,89,15,color,true);
            Txt(mode,152,89,15,White,true);
            Txt(f==null?"等待采样":"仿真  "+f.time.ToString("F2")+" s",255,89,14,Dim);
            Txt(f==null?"—":"RTT  "+f.rtt.ToString("F2")+" ms",399,89,14,Dim);
            Line(32,110,515,110,Grid);
            double vx=0,vz=0,spin=0;
            Box(65,124,58,81,Grid);Box(68,127,52,75,Inset);Box(78,130,32,3,Mint);
            for(int i=0;i<4;i++){
                double v=valid?f.wheel[i].feedback:0;
                int a=i==0||i==3?-1:1;
                vx+=a*v/4;vz+=v/4;spin+=(i%2==0?1:-1)*v/(4*.143)*180/Math.PI;
                int x=i%2==0?50:126,y=i<2?130:177;
                for(int j=0;j<4;j++)Line(x,y+j*7,x+11,y+j*7-a*4,Math.Abs(v)<.01?Dim:v>0?Mint:Gold,3);
            }
            double len=Math.Sqrt(vx*vx+vz*vz);
            if(len>.01){
                float u=(float)(vx/len),v=(float)(-vz/len),x=94+u*23,y=165+v*23;
                Line(94,165,x,y,Mint,3);
                for(int a=-1;a<=1;a+=2)Line(x,y,x-u*8+v*a*5,y-v*8-u*a*5,Mint,3);
            }
            Box(91,162,6,6,Mint);
            string[] labels={"前向 m/s","右向 m/s","旋转 °/s"};
            double[] vs={vz,vx,spin};
            for(int i=0;i<3;i++){
                int x=210+i*121;
                Txt(labels[i],x,147,14,Dim,false,true);
                Txt(valid?vs[i].ToString(i==2?"0.0":"0.000"):"—",x,178,22,White,true,true);
            }
            Box(16,234,516,213,Card);
            string[] cols={"轮位","给定","反馈","误差","PWM","脉冲"};
            int[] colX={66,153,226,300,382,476};
            for(int i=0;i<6;i++)Txt(cols[i],colX[i],255,14,Dim,false,true);
            for(int i=0;i<4;i++){
                int y=274+i*41;
                Box(22,y,504,39,selected==i?0x194046:Hit(20,y,508,39)?Grid:Inset);
                if(selected==i)Box(22,y,3,39,Mint);
                Txt(Wheels[i],66,y+19,14,i==selected?Mint:White,true,true);
                if(!valid){
                    for(int j=1;j<6;j++)Txt("—",colX[j],y+19,14,Dim,false,true);
                    continue;
                }
                var w=f.wheel[i];
                Txt(w.reference.ToString("F3"),153,y+19,15,White,false,true);
                Txt(w.feedback.ToString("F3"),226,y+19,15,Mint,true,true);
                Txt(w.Error.ToString("F3"),300,y+19,15,Math.Abs(w.Error)>.12?Gold:White,false,true);
                Txt(w.pwm.ToString("+0;-0;0"),382,y+16,15,w.pwm<0?Gold:Mint,true,true);
                Box(346,y+30,72,3,Grid);
                Box(382+Math.Min(0,w.pwm*.036f),y+30,Math.Abs(w.pwm*.036f),3,w.pwm<0?Gold:Mint);
                Txt(w.ticks.ToString(),476,y+19,14,White,false,true);
            }
            Plot();
            if(clock.ElapsedMilliseconds<noticeUntil)Txt(notice,274,791,14,Mint,false,true);
            else if(!valid)Txt("点击轮位切换曲线    ·    F5 关闭副窗    ·    F7 主窗调试",274,791,14,Dim,false,true);
            else {
                int n=Math.Min(trace.Count,100),sat=0;
                double energy=0,peak=0;
                for(int i=0;i<n;i++){
                    var sample=trace.Back(i);
                    var w=sample.wheel[selected];
                    energy+=w.Error*w.Error;
                    peak=Math.Max(peak,sample.rtt);
                    if(Math.Abs(w.pwm)>=1000)sat++;
                }
                Txt("近 1 s",20,791,14,Blue,true);
                Txt("误差 RMS  "+Math.Sqrt(energy/n).ToString("F3"),83,791,14,Dim);
                Txt("饱和  "+(100.0*sat/n).ToString("0.#")+"%",251,791,14,Dim);
                Txt("峰值  "+peak.ToString("F2")+" ms",377,791,14,Dim);
            }
        }
    }
    float Val(int offset,int line){
        var w=trace.Back(offset).wheel[chart==3?line:selected];
        if(chart==1)return w.pwm;
        return (float)(chart==2?w.Error:chart==3||line==0?w.feedback:line==1?w.reference:w.target);
    }
    void Plot(){
        Box(16,459,516,310,Card);
        for(int i=0;i<4;i++)Button(Tabs[i],28+i*68,471,63,i==chart);
        int window=Windows[span],n=Math.Min(trace.Count,window);
        for(int i=0;i<3;i++)Button((Windows[i]/100)+" s",351+i*58,471,53,i==span);
        string[] names=chart==3?new[]{"FL","FR","RL","RR"}:chart==2?new[]{"给定 − 反馈"}:
            chart==1?new[]{"PWM"}:new[]{"反馈","给定","目标"};
        int cursor=Hit(79,548,432,146)&&n>0?Math.Min(n-1,(int)((511-mouse.X)*(window-1)/432)):0;
        Txt(chart==3?"四轮":Wheels[selected],31,525,13,White,true);
        float range=chart==1?1000:chart==2?.25f:1f;
        for(int s=0;s<names.Length;s++){
            int x=103+s*(chart==3?102:136);
            Box(x,523,10,3,Tones[s]);
            Txt(names[s]+" "+(n==0?"—":Val(cursor,s).ToString(chart==1?"F0":"F3")),x+15,525,13,Tones[s]);
            for(int j=0;j<n;j++)range=Math.Max(range,(float)Math.Ceiling(Math.Abs(Val(j,s))*4)/4);
        }
        Box(79,548,432,146,Inset);
        for(int j=-1;j<=1;j++){
            int y=621-73*j;Line(79,y,511,y,j==0?0x476078:Grid);
            Txt((range*j).ToString(chart==1?"F0":"F2"),50,y,13,Dim,false,true);
        }
        for(int j=0;j<=4;j++){
            Line(79+j*108,548,79+j*108,694,Grid);
            Txt(j==4?"最近":((j-4)*window*.0025).ToString("0.##")+" s",79+j*108,709,12,Dim,false,true);
        }
        float dx=432f/(window-1);
        if(n>1){
            var points=new PointF[n];
            for(int s=names.Length-1;s>=0;s--){
                for(int j=0;j<n;j++)points[j]=new PointF(511-j*dx,621-Val(j,s)*72/range);
                using(var pen=new Pen(C(Tones[s]),s==0?1.8f:1.4f))g.DrawLines(pen,points);
            }
            if(cursor>0)Line(511-cursor*dx,548,511-cursor*dx,694,White);
        }
        if(n==0)Txt("等待随车数据",294,595,16,Dim,false,true);
        if(n>0){
            var w=trace.Back(cursor).wheel[selected];
            Txt("模型  "+w.motor.ToString("F3")+" m/s",32,744,14,Dim);
            Txt("采样  "+trace.Back(cursor).time.ToString("F2")+" s",205,744,14,Dim);
            Txt("步号  "+trace.Back(cursor).seq,388,744,14,Dim);
        }
    }
}
