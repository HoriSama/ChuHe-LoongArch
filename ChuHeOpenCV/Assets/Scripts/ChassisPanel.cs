#if UNITY_5_3_OR_NEWER
using System;
using System.IO;
using UnityEngine;
using static System.Math;

namespace ChuHe {
public sealed partial class LoongDrive {
    Trial rig;
    readonly double[] gains={.55,3,.003}, demand=new double[4];
    readonly int[,] signs={{1,1,1,1},{-1,-1,-1,-1},{-1,1,1,-1},{1,-1,-1,1},{0,1,1,0},{1,-1,1,-1},{-1,1,-1,1},{0,0,0,0}};
    readonly string[] directions={"前进","后退","右移","左移","右前","顺转","逆转","单轮"};
    readonly string[] wheels={"FL   左前","FR   右前","RL   左后","RR   右后"};
    double amplitude=.6,load,debt;
    int direction,pattern,chosen,graph,steps,window=500;
    bool running;
    string note="";
    const int Total=400;
    public bool OnRig=>rig!=null;
    public void OpenRig(Trial live){
        if(failed||OnRig)return;
        rig=new Trial(live.cfg.Copy());
        details=true;steps=0;note="原比赛已挂起，调参仅在台架生效";
        Bind(rig);
    }
    void LeaveRig(Trial live){
        if(!OnRig)return;
        Halt();rig=null;Bind(live);note="";
    }
    public void Toggle(Trial t){
        if(details)LeaveRig(t);
        details=!details;
    }
    void Defaults(){
        gains[0]=.55;gains[1]=3;gains[2]=.003;amplitude=.6;load=0;
    }
    void StartRun(){
        if(!OnRig||failed||!linked||running)return;
        Brake();trace.Clear();peak=0;
        Array.Clear(rig.s.distance,0,4);
        Array.Clear(channels,0,4);
        rig.s.clock=debt=0;steps=0;running=true;note="采样中，可实时调整增益和负载";
    }
    public void Halt(){
        if(!OnRig)return;
        running=false;Brake();Array.Clear(demand,0,4);
        rig.s.speed=new V();rig.s.turn=0;
        note="已制动，保留最近一次曲线";
    }
    void AdvanceBench(double elapsed){
        if(!running||failed)return;
        debt+=Min(.1,elapsed);
        while(debt+1e-9>=Trial.Step&&running){
            debt-=Trial.Step;
            // 0.25 s baseline, 3 s drive, 0.75 s settling time.
            double a=steps<25||steps>=325?0:amplitude;
            if(pattern==1&&((steps-25)/75)%2==1)a=-a;
            if(pattern==2)a*=Sin(2*PI*(steps-25)/150);
            for(int i=0;i<4;i++)
                demand[i]=a*(direction==7?(i==chosen?1:0):signs[direction,i]);
            rig.s.clock=(++steps)*Trial.Step;
            Step(rig);
            if(failed){Halt();return;}
            if(steps>=Total){Halt();note="测试完成，曲线已保留";}
        }
    }
    void Save(){
        try{
            string path=trace.Export(Path.GetFullPath(Path.Combine(Application.dataPath,"../Captures/Chassis")),OnRig);
            note="已保存  Captures/Chassis/"+Path.GetFileName(path);
            Debug.Log("CHASSIS_CSV "+path);
        }catch(Exception e){note="导出失败  "+e.Message;Debug.LogWarning(note);}
    }
    public bool Handle(Display d,bool test){
        if(d.batchPage)return false;
        if(Input.GetKeyDown(KeyCode.F7))Toggle(d.t);
        else if(Input.GetKeyDown(KeyCode.F5)){
            if(details)Toggle(d.t);else ToggleMonitor();
        }
        if(!details)return false;
        if(Input.GetKeyDown(KeyCode.Escape)){Toggle(d.t);return false;}
        if(Input.GetKeyDown(KeyCode.Space)){
            if(OnRig)Halt();else d.Key("Space");
        }
        if(Input.GetKeyDown(KeyCode.P)&&!OnRig)d.Key("P");
        if(Input.GetKeyDown(KeyCode.Return)&&OnRig)StartRun();
        if(Input.GetKeyDown(KeyCode.F6))Save();
        if(test){SelfTest(d);return true;}
        if(OnRig){AdvanceBench(Time.unscaledDeltaTime);return true;}
        return false;
    }

    int checkStage,checkStart;
    long heldClock;
    double testPWM;
    string Capture(string name)=>Path.Combine(Path.GetDirectoryName(checkImage),
        Path.GetFileNameWithoutExtension(checkImage)+"-"+name+".png");
    public string checkImage;
    void Verify(bool ok,string label){
        if(!ok)throw new InvalidOperationException(label);
    }
    // Exercise the actual guest, including a tuned repeat and a single wheel.
    void SelfTest(Display d){
        try{
            if(checkStage==0){
                heldClock=BitConverter.DoubleToInt64Bits(d.t.s.clock);
                OpenRig(d.t);StartRun();checkStage=1;
            }
            if(!OnRig){
                if(seq-checkStart>=205){
                    Debug.Log("CHASSIS_PASS restored steps="+(seq-checkStart));
                    Application.Quit();
                }else{
                    for(int j=0;j<5;j++){
                        d.t.SetDrive(.16,.4,0);d.t.Tick();
                        Verify(!failed&&channels[0].pwm>0,"restore race protocol");
                    }
                    if(seq-checkStart==200)ScreenCapture.CaptureScreenshot(Capture("monitor"));
                }
                return;
            }
            if(checkStage==4){Defaults();gains[0]=1.2;direction=7;chosen=0;checkStage=2;StartRun();}
            AdvanceBench(.04);
            if(checkStage==1&&steps==200){
                load=20;gains[1]=4;
            }
            if(checkStage==3&&steps==304)ScreenCapture.CaptureScreenshot(Capture("active"));
            if(running)return;
            Verify(steps==Total&&trace.Count==Total&&!failed,"sample count");
            Verify(heldClock==BitConverter.DoubleToInt64Bits(d.t.s.clock),"race advanced");
            Verify(pwm[0]==0&&pwm[1]==0&&pwm[2]==0&&pwm[3]==0,"brake");
            var start=trace.Back(Total-26).wheel[0];
            var hold=trace.Back(Total-180).wheel;
            if(checkStage==1){
                Verify(Abs(hold[0].feedback-.6)<.06&&hold[3].ticks>0,"tracking");
                testPWM=start.pwm;Save();
                ScreenCapture.CaptureScreenshot(checkImage);
                checkStage=4;return;
            }else if(checkStage==2){
                Verify(start.pwm>testPWM&&hold[1].pwm==0&&hold[2].ticks==0&&hold[3].pwm==0,"tune and single wheel");
                Defaults();direction=2;pattern=1;checkStage=3;
            }else{
                // Allow the commanded reversal to ramp through zero first.
                var right=trace.Back(Total-230).wheel;
                var left=trace.Back(Total-150).wheel;
                Verify(right[0].feedback<-.4&&right[1].feedback>.4&&left[0].feedback>.4&&
                    left[1].feedback<-.4,"strafe and reversal");
                pattern=2;direction=0;StartRun();
                for(int k=0;k<35;k++)AdvanceBench(.04);
                Verify(trace.Back().wheel[0].feedback<0,"sine response");
                Halt();Verify(!running&&pwm[0]==0&&pwm[3]==0,"emergency stop");
                LeaveRig(d.t);checkStart=seq;return;
            }
            StartRun();
        }catch(Exception e){Debug.LogError("CHASSIS_FAIL "+e);Application.Quit(7);}
    }
    const int ink=0x0b1420,panel=0x132233,bay=0x0e1b2a,edge=0x283d50,muted=0x94afc7,
              paper=0xeff6fa,green=0x51e6bf,gold=0xffb659,sky=0x76b5ff,red=0xff8586;
    Panel ui;
    void Box(double x,double y,double w,double h,int color){ui.Rect(x,y,w,h,color);}
    void Label(string s,double x,double y,int size=16,int color=paper,bool bold=false,bool mid=false){
        ui.Text(s,x,y,size,color,bold,mid);
    }
    bool Hit(double x,double y,double w,double h)=>ui.mx>=x&&ui.mx<x+w&&ui.my>=y&&ui.my<y+h;
    bool Btn(string s,int x,int y,int w,int h,bool on=false,bool enabled=true,int size=15,int accent=green){
        bool hover=enabled&&Hit(x,y,w,h);
        Box(x,y,w,h,on?accent:hover?0x35536d:enabled?edge:bay);
        Label(s,x+w*.5,y+h*.5,size,on?ink:enabled?paper:0x59748a,true,true);
        return hover&&ui.click;
    }
    public void Paint(Panel p,Display d){
        ui=p;
        if(!details){
            if(d.settings||d.focus)return;
            if(replay!=null){
                Box(1021,847,145,44,ink);
                if(Btn(replay.Label,1026,849,138,38,replay.Active,true,15))replay.Open();
            }
            Box(1164,847,260,44,ink);
            if(Btn(failed?"故障   PWM 0":External?"关闭副窗  F5":"随车副窗  F5",1170,849,130,38,true,true,15,failed?red:green))
                ToggleMonitor();
            if(Btn("调试  F7",1307,849,105,38))Toggle(d.t);
            return;
        }
        Box(0,0,1440,900,ink);
        for(int i=0;i<4;i++)Box(31+(i%2)*23,27+(i/2)*21,8,15,green);
        Box(42,30,9,29,green);
        Label("底盘调试",80,44,27,paper,true);
        Label("LA464",209,45,16,sky,true);
        if(Btn("随车监测",314,22,132,44,!OnRig))LeaveRig(d.t);
        if(Btn("独立台架",452,22,132,44,OnRig,linked&&!failed))OpenRig(d.t);
        string state=failed?"通信故障":!linked?"等待启动":OnRig?(running?"台架运行":"台架待机"):d.t.paused?"比赛暂停":"随车采样";
        Box(640,40,9,9,failed?red:linked?green:gold);
        Label(state,658,44,16,failed?red:green,true);
        Label("100 Hz   /   RTT  "+rtt.ToString("F2")+" ms    峰值  "+peak.ToString("F2")+" ms",764,45,15,muted);
        if(Btn("导出 CSV   F6",1102,23,161,42,false,trace.Count>0))Save();
        if(Btn("返回   F7",1273,23,139,42))Toggle(d.t);
        Body();Table();Plot();
        if(OnRig)Controls();else Monitor(d);
        if(failed)Label("通信中断  ·  "+fault+"    四路 PWM 已归零，请重启联合仿真",30,871,16,red,true);
        else Label(note!=""?note:OnRig?"仅驱动独立电机模型":"只读监测    P 暂停 / 继续    空格退出自动驾驶并制动",30,871,15,muted);
        Label("采样  "+trace.Count+" / 1000      ·      10 ms / 步      ·      "+seq+" 步",1410-183,871,15,muted,false,true);
    }
    void Body(){
        Box(28,88,380,350,panel);
        Label("麦克纳姆底盘",50,119,20,paper,true);
        Label("车头向上",319,119,14,muted);
        Box(52,148,332,216,bay);
        for(int x=68;x<380;x+=25)Box(x,148,1,216,0x16293a);
        for(int y=159;y<360;y+=25)Box(52,y,332,1,0x16293a);
        Box(157,184,122,146,0x2e495f);Box(160,187,116,140,0x1a3043);
        Box(178,192,80,5,green);
        double xVel=0,zVel=0,turn=0;
        for(int i=0;i<4;i++){
            int x=i%2==0?131:276,y=i<2?193:273;
            var w=channels[i];
            xVel+=w.feedback*(i==0||i==3?-1:1);
            zVel+=w.feedback;turn+=w.feedback*(i%2==0?1:-1);
            int color=Abs(w.feedback)<.01?muted:w.feedback>0?green:gold;
            Box(x-3,y-4,29,56,ink);
            int tilt=(i==0||i==3)?1:-1;
            for(int j=0;j<5;j++)ui.Line(x+2,y+5+j*10-tilt*4,x+21,y+5+j*10+tilt*4,color,5);
            int cx=i%2==0?88:348;
            Label(wheels[i].Substring(0,2),cx,y+14,16,paper,true,true);
            Label(w.feedback.ToString("F2"),cx,y+36,15,color,true,true);
        }
        xVel*=.25;zVel*=.25;turn/=(4*Trial.Lever*V.Rad);
        double velocity=Sqrt(xVel*xVel+zVel*zVel);
        if(Abs(turn)>3){
            int sign=turn>0?1:-1;
            for(int i=0;i<18;i++){
                double a=sign*(-2.25+i*.25),b=a+sign*.25;
                ui.Line(218+45*Sin(a),256-45*Cos(a),218+45*Sin(b),256-45*Cos(b),gold,2);
            }
            ui.Line(218+35*sign,284,218+36*sign,274,gold,3);
            ui.Line(218+35*sign,284,218+46*sign,283,gold,3);
        }
        if(velocity>.015){
            double dx=xVel/velocity,dz=-zVel/velocity,r=Min(49,19+velocity*40);
            double x=218+dx*r,y=256+dz*r;
            ui.Line(218,256,x,y,green,4);
            for(int i=-1;i<=1;i+=2)ui.Line(x,y,x-dx*11+dz*i*7,y-dz*11-dx*i*7,green,4);
        }
        Box(214,252,9,9,green);
        string[] axes={"前向 m/s","右向 m/s","旋转 °/s"};
        double[] values={zVel,xVel,turn};
        for(int i=0;i<3;i++){
            Label(axes[i],98+i*120,384,14,muted,false,true);
            Label(values[i].ToString(i==2?"F1":"F3"),98+i*120,411,19,paper,true,true);
        }
    }
    void Table(){
        Box(424,88,988,350,panel);
        Label("四轮反馈",448,119,20,paper,true);
        Label("点击一行查看曲线    /    轮速 m/s    ·    编码器 脉冲",1025,120,15,muted);
        int[] xx={510,631,730,829,928,1027,1182,1328};
        string[] titles={"轮位","目标","限幅给定","编码器","模型","跟踪误差","PWM  ±1000","累计脉冲"};
        for(int i=0;i<8;i++)Label(titles[i],xx[i],163,15,muted,false,true);
        for(int i=0;i<4;i++){
            int y=185+i*59;
            bool hover=Hit(442,y,952,54);
            if(hover&&ui.click&&!(running&&direction==7))chosen=i;
            Box(442,y,952,54,i==chosen?0x193c43:hover?edge:bay);
            if(i==chosen)Box(442,y,4,54,green);
            var w=channels[i];
            Label(wheels[i],xx[0],y+27,17,i==chosen?green:paper,true,true);
            double[] v={w.target,w.reference,w.feedback,w.motor,w.Error};
            for(int j=0;j<5;j++)Label(v[j].ToString("F3"),xx[j+1],y+27,17,j==2?green:j==4&&Abs(v[j])>.12?gold:paper,j==2,true);
            int c=w.pwm<0?gold:green;
            Label(w.pwm.ToString("+0;-0;0"),1182,y+19,16,c,true,true);
            Box(1111,y+37,142,5,edge);
            Box(1182+Min(0,w.pwm*.071),y+37,Abs(w.pwm*.071),5,c);
            Box(1181,y+34,2,11,muted);
            Label(w.ticks.ToString(),xx[7],y+27,16,paper,false,true);
        }
    }
    void Plot(){
        Box(28,454,894,390,panel);
        Label("响应曲线",50,486,20,paper,true);
        Label(wheels[chosen],156,486,16,green,true);
        string[] tabs={"轮速","PWM","误差","四轮"};
        for(int i=0;i<4;i++)if(Btn(tabs[i],320+i*80,469,74,34,graph==i))graph=i;
        for(int i=0;i<3;i++){
            int value=i==0?200:i==1?500:1000;
            if(Btn(value/100+" s",698+i*68,469,61,34,window==value))window=value;
        }
        int[] colors={green,gold,sky,0xdfa3ff};
        string[] legend=graph==0?new[]{"编码器","限幅给定","目标"}:graph==1?new[]{"有符号 PWM"}:
            graph==2?new[]{"给定 − 反馈"}:new[]{"左前","右前","左后","右后"};
        int n=Min(trace.Count,window);
        double range=graph==1?1000:graph==2?.5:1.5;
        double Value(int k,int s){
            var w=trace.Back(k).wheel[graph==3?s:chosen];
            if(graph==1)return w.pwm;
            if(graph==2)return w.Error;
            return s==0||graph==3?w.feedback:s==1?w.reference:w.target;
        }
        for(int k=0;k<n;k++)for(int s=0;s<legend.Length;s++)
            range=Max(range,Ceiling(Abs(Value(k,s))*2)*.5);
        const int x0=112,x1=895,y0=567,y1=785,mid=676;
        double dx=(x1-x0)/(double)(window-1);
        Box(x0,y0,x1-x0,y1-y0,bay);
        for(int i=0;i<5;i++){
            double y=y0+i*(y1-y0)*.25;
            Box(x0,y,x1-x0,1,i==2?0x4d687f:edge);
            Label((range*(1-i*.5)).ToString(graph==1?"F0":"F2"),72,y,14,muted,false,true);
        }
        for(int i=0;i<=5;i++){
            double x=x0+(x1-x0)*.2*i;
            Box(x,y0,1,y1-y0,edge);
            Label(i==5?"最近":(-window*.01*(1-i*.2)).ToString("F1")+" s",x-6,811,14,muted,false,true);
        }
        int cursor=Hit(x0,y0,x1-x0,y1-y0)?(int)Round((x1-ui.mx)/dx):0;
        cursor=Max(0,Min(cursor,n-1));
        for(int j=legend.Length-1;j>=0;j--){
            int x=55+j*197;
            Box(x,530,17,4,colors[j]);
            Label(legend[j]+"   "+(n>0?Value(cursor,j).ToString(graph==1?"F0":"F3"):"—"),x+25,532,15,colors[j],true);
            int stride=Max(1,window/360);
            for(int k=0;k<n-1;k+=stride){
                int m=Min(k+stride,n-1);
                double a=mid-108*Value(k,j)/range,b=mid-108*Value(m,j)/range;
                ui.Line(x1-k*dx,a,x1-m*dx,b,colors[j],j==0?2.5:1.8);
            }
        }
        if(n==0)Label(OnRig?"设置右侧参数，点击开始测试":"等待底盘数据",504,645,18,muted,true,true);
        else if(cursor>0){
            Box(x1-cursor*dx,y0,1,y1-y0,muted);
            Label("−"+(cursor*.01).ToString("F2")+" s",857,532,14,paper,true,true);
        }
    }
    double Adjust(string title,int x,int y,double value,double step,double max,string fmt,double min=0){
        Label(title,x,y+16,15,muted,true);
        if(Btn("−",x+55,y,34,32))value-=step;
        if(Btn("+",x+174,y,34,32))value+=step;
        value=Round(Trial.Clamp(value,min,max),5);
        Label(value.ToString(fmt),x+132,y+16,16,paper,true,true);
        return value;
    }
    void Controls(){
        Box(938,454,474,390,panel);
        Label("台架控制",959,486,20,paper,true);
        Label(running?(steps*.01).ToString("F2")+" / 4.00 s":"独立轮速闭环",1090,486,15,muted);
        if(Btn("恢复默认",1286,469,106,34,false,!running))Defaults();
        for(int i=0;i<8;i++)if(Btn(directions[i],958+i%4*110,518+i/4*39,104,33,direction==i,!running))direction=i;
        string[] modes={"阶跃","正反切换","正弦"};
        for(int i=0;i<3;i++)if(Btn(modes[i],958+i*147,600,140,33,pattern==i,!running))pattern=i;
        amplitude=Adjust("m/s",959,646,amplitude,.05,1,"F2",.05);
        load=Adjust("负载%",1183,646,load,5,35,"F0");
        gains[0]=Adjust("Kp",959,688,gains[0],.05,2,"F2");
        gains[1]=Adjust("Ki",1183,688,gains[1],.25,10,"F2");
        gains[2]=Adjust("Kd",959,730,gains[2],.0005,.02,"F4");
        Label(direction==7?"测试轮   "+wheels[chosen]:"共用增益  /  四路独立 PID",1184,746,14,muted);
        if(Btn(running?"测试中…":"开始测试   Enter",958,780,212,46,!running&&linked&&!failed,!running&&linked&&!failed,17))StartRun();
        if(Btn("立即制动   空格",1180,780,212,46,true,true,17,red))Halt();
    }
    void Monitor(Display d){
        Box(938,454,474,390,panel);
        Label("随车诊断",959,486,20,paper,true);
        Label("最近 1 s  ·  "+wheels[chosen],1198,486,15,muted);
        double sum=0,max=0,avg=0;int sat=0,n=Min(trace.Count,100);
        for(int i=0;i<n;i++){
            var f=trace.Back(i);var w=f.wheel[chosen];
            sum+=w.Error*w.Error;max=Max(max,Abs(w.Error));
            if(Abs(w.pwm)==1000)sat++;
            avg+=f.rtt;
        }
        string[] title={"均方根误差","最大绝对误差","PWM 饱和占比","平均往返时延"};
        string[] val={Sqrt(sum/Max(n,1)).ToString("F3")+" m/s",max.ToString("F3")+" m/s",
            (100.0*sat/Max(1,n)).ToString("F1")+" %",(avg/Max(1,n)).ToString("F2")+" ms"};
        for(int i=0;i<4;i++){
            int x=958+i%2*221,y=520+i/2*91;
            Box(x,y,212,83,bay);Label(title[i],x+15,y+21,15,muted);
            Label(n>0?val[i]:"—",x+15,y+55,23,paper,true);
        }
        Label("比赛 PID     Kp  0.55      Ki  3.00      Kd  0.003",962,729,16,sky);
        Label("切到独立台架后，当前比赛将暂停。",962,756,15,muted);
        if(Btn(d.t.paused?"继续比赛   P":"暂停比赛   P",958,780,212,46,false,!failed))d.Key("P");
        if(Btn("进入台架",1180,780,212,46,true,linked&&!failed,17))OpenRig(d.t);
    }
}
}
#endif
