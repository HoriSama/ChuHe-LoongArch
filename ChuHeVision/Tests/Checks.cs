using System;
using System.Collections.Generic;
using System.Linq;
using ChuHe;
public class Checks {
    static void Assert(bool ok,string test){if(!ok){Console.WriteLine(test);throw new Exception(test);}}
    static int Cell(Trial t,V p){
        int j=(int)Math.Round(p.x/t.cfg.cell+4)+9*(int)Math.Round(p.z/t.cfg.cell+4.5);
        Assert(j>=0&&j<90&&(p-t.Node(j)).Length<.00001,"cell within board");
        return j;
    }
    static int[] Pads(Trial t)=>t.s.discs.Select(x=>Cell(t,x.pos)).ToArray();
    static string Signature(Trial t){
        return string.Join(",",Pads(t))+"|"+string.Join(",",t.s.discs.Select(x=>x.id))+"|"+
               string.Join(",",t.s.stones.Select(x=>Cell(t,x.pos)))+"|"+Cell(t,t.s.car);
    }
    static void CheckField(Trial t){
        var a=t.s;
        int target=t.TargetNorth?85:4;
        Assert(a.stones.Count(x=>x.royal)==1&&a.stones[0].royal&&Cell(t,a.stones[0].pos)==target,"only one target");
        var busy=new HashSet<int>{Cell(t,a.car)};
        foreach(var p in a.stones)Assert(busy.Add(Cell(t,p.pos)),"overlapping stone or car");
        foreach(int j in Pads(t))Assert(busy.Add(j),"overlapping beacon");
        Assert(a.discs.Select(x=>x.id).OrderBy(x=>x).SequenceEqual(Enumerable.Range(1,a.discs.Length)),"beacon IDs");
        Assert(!t.blocked[t.TargetNorth?76:13]&&!Pads(t).Contains(t.TargetNorth?76:13),"clear push lane");
        Assert(t.layoutError=="","layout warning");
    }
    static void RandomFields(){
        var cfg=new Setup{seed=83};
        var f=cfg.field;
        var t=new Trial(cfg);
        var preset=Signature(t);
        int layouts=0;
        for(int n=1;n<=FieldRules.MaxPieces;n++)for(int m=1;m<=9;m++){
            f.pieces=n;f.beacons=m;
            var old=Pads(t);
            t.FullDraw();CheckField(t);
            Assert(Pads(t).Except(old).Any(),"M should change beacon cells");
            Assert(t.s.stones.Length==n&&t.s.discs.Length==m,"exact fixed counts");
            var pads=Pads(t);
            var signature=Signature(t);
            t.Reset(cfg.seed);Assert(signature==Signature(t),"R repeat");
            t.Reset(cfg.seed+1);CheckField(t);
            Assert(Pads(t).SequenceEqual(pads)&&t.s.stones.Length==n,"N keeps pads and counts");
            layouts+=2;
        }
        t.RestoreField();Assert(!t.RandomField&&Signature(t)==preset,"restore preset");
        f.minPieces=5;f.maxPieces=17;f.minBeacons=2;f.maxBeacons=6;
        f.pieces=22;f.beacons=8;
        var ps=new HashSet<int>();var bs=new HashSet<int>();
        for(int i=0;i<240;i++){
            f.randomPieces=i%3!=0;f.randomBeacons=i%3!=1;
            t.FullDraw();CheckField(t);layouts++;
            int p=t.s.stones.Length,b=t.s.discs.Length;
            Assert(f.randomPieces?p>=5&&p<=17:p==22,"piece range or fixed");
            Assert(f.randomBeacons?b>=2&&b<=6:b==8,"beacon range or fixed");
            if(f.randomPieces)ps.Add(p);if(f.randomBeacons)bs.Add(b);
        }
        Assert(ps.Count==13&&bs.Count==5,"all range endpoints reached");
        for(int i=0;i<120;i++){
            f.randomPieces=f.randomBeacons=i%2==0;
            f.pieces=32;f.beacons=9;
            cfg.cell=i%3==0?.20:i%3==1?.236:.25;
            cfg.repeat=i%4==0;
            t.FullDraw();CheckField(t);layouts++;
            string before=Signature(t);
            t.ShowDemo();Assert(before==Signature(t),"2 must replay the same draw");
            for(int k=0;k<36000&&t.s.phase!=Phase.Done;k++)t.Tick();
            Assert(t.s.phase==Phase.Done&&t.s.T3+t.s.T4==0,"random demo seed "+cfg.seed+" "+t.s.phase+" T3 "+t.s.T3+" T4 "+t.s.T4);
        }
        Console.WriteLine("Random fields: "+layouts+" layouts, all fixed counts, mixed/inclusive ranges, 120 demos OK.");
        using(var sess=new Session(new Setup(),"Captures",false)){
            var ui=new Display(sess);
            var original=Signature(ui.t);
            ui.Key("F3");Assert(ui.fieldPage&&ui.settings,"F3");
            ui.t.cfg.field.pieces=1;ui.t.cfg.field.beacons=9;ui.Key("M");
            Assert(!ui.settings&&ui.t.s.discs.Length==9&&ui.t.s.stones.Length==1,"M count change");
            ui.world.Sync();var after=Signature(ui.t);
            ui.t.cfg.field.pieces=32;ui.t.cfg.field.beacons=1;ui.Key("R");
            Assert(after==Signature(ui.t),"pending options should not affect R");
            ui.Key("M");ui.world.Sync();Assert(ui.t.s.discs.Length==1&&ui.t.s.stones.Length==32,"new mesh counts");
            ui.Key("Preset");ui.world.Sync();Assert(Signature(ui.t)==original,"restore from panel");
        }
    }
    static void SurveyChecks(){
        var t=new Trial(new Setup{count=1});
        t.s.car=t.Node(31);t.s.discs[0].pos=t.Node(49);t.Pass(0);
        t.s.stones=new[]{new Stone{pos=t.Node(40),home=t.Node(40)}};
        t.fog=true;t.NewSurvey();
        Assert(t.survey.kind[40]==Feature.White&&t.survey.kind[49]==Feature.Unknown,"occluded beacon");
        Assert(!t.survey.surface.Seen(t.Node(49))&&t.survey.red<0,"occluded floor and light");
        t.s.stones=new Stone[0];t.Observe();
        Assert(t.survey.kind[49]==Feature.Beacon&&t.survey.red==49&&t.survey.surface.Seen(t.Node(49)),"open sight");
        t.s.heading=180;t.Observe();
        Assert(t.survey.surface.Seen(t.Node(49))&&!t.survey.visible[49]&&!t.survey.pulse[49],"remember terrain only");
        t.NewSurvey();Assert(t.survey.pads==0&&t.survey.red<0&&!t.survey.surface.Seen(t.Node(49)),"reset fog");
        t.s.heading=0;t.cameraFrames=true;t.NewSurvey();
        byte[] rgb=new byte[t.cfg.width*t.cfg.HeightPx*3];
        t.Observe(rgb);
        Assert(t.survey.known==1&&t.survey.surface.Area==0,"no image, no map");
        for(int i=0;i<rgb.Length;i++)rgb[i]=225;
        t.Observe(rgb);Assert(t.survey.red==-1,"white image cannot reveal a lit target");
        for(int i=0;i<rgb.Length;i+=3){rgb[i]=255;rgb[i+1]=30;rgb[i+2]=15;}
        t.Observe(rgb);Assert(t.survey.red==49,"visible red");
        t.s.clock=.26;t.NewSurvey();t.Observe(rgb);
        Assert(!t.Red(0)&&t.survey.red==49,"runtime uses camera colour, not logical blink");
        var p=new Trial(new Setup{seed=42});
        p.ShowDemo();for(int k=0;k<24000&&p.s.phase!=Phase.Done;k++){
            p.Tick();
            if(p.nav.action=="接近亮灯"&&p.s.phase==Phase.Collect&&p.survey.red>=0)
                Assert(p.survey.red==p.nav.goal,"driver must lock a visible pulse");
        }
        Assert(p.nav.curves>0&&p.nav.shortcuts>0&&p.s.phase==Phase.Done,"curved and diagonal routes");
        var q=new Trial(new Setup());
        q.s.stones=new[]{new Stone{pos=q.Node(54)+new V(.099,0),home=q.Node(54)}};
        q.Resolve();Assert(q.s.T3==0,"99 mm white displacement");
        q.s.stones[0].pos+=new V(.002,0);q.Resolve();q.Resolve();Assert(q.s.T3==30,"101 mm, once");
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ChuHeTest-"+Guid.NewGuid());
        string log;
        using(var sess=new Session(new Setup(),root,false)){
            var d=new Display(sess);d.Key("4");
            Assert(d.t.fog&&d.t.mode==Mode.Demo&&d.side==0,"start fog");
            d.Key("Tab");Assert(d.side==2,"no chase view in fog");d.Key("Tab");Assert(d.side==0,"return to fog");
            for(int i=0;i<40;i++)sess.Update(.04);
            log=sess.navigation.filename;
            var old=d.t.survey;
            d.Key("B");Assert(d.t.survey!=old&&d.t.paused,"no observations from the future");
            d.Key("R");Assert(d.t.fog&&d.t.survey.distance==0,"reset stays in fog");
            d.Key("3");Assert(d.t.mode==Mode.Remote&&d.t.fog,"fog remote");d.Key("F");
            Assert(!d.t.fog&&d.t.mode==Mode.Remote,"toggle keeps controller");
        }
        var rows=System.IO.File.ReadAllLines(log);
        Assert(rows.Length>10&&rows.All(line=>line.Split(',').Length==25),"navigation CSV");
        Assert(!rows[0].Contains("sequence")&&!rows[0].Contains("seed"),"no scenario details");
        System.IO.File.Delete(log);
        System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(log));System.IO.Directory.Delete(root);
        Console.WriteLine("Visibility, occlusion, RGB blink, map memory, diagonal and curve, graze, fog controls and CSV OK.");
    }
    static void LampTiming(){
        foreach(double hz in new[]{2.5,5.0}){
            var t=new Trial(new Setup{count=2,flashHz=hz,order="121"});
            t.SetFog(true);
            t.s.clock=.75/hz;t.Pass(0);t.Pass(1);
            var m=t.survey;
            int first=t.s.Target;V p=t.s.discs[first].pos;int node=m.Index(p);
            int Color(int dx){
                double k=FogSurface.H/Display.MapSize;
                int i=3*((int)Math.Round(FogSurface.H*.5-p.z*k)*FogSurface.W+(int)Math.Round(FogSurface.W*.5+p.x*k)+dx);
                var frame=m.surface.Render(t);
                return (frame[i]<<16)|(frame[i+1]<<8)|frame[i+2];
            }
            Assert(t.Red(first),"start lit even during global dark interval");
            m.kind[node]=Feature.Unknown;Assert(Color(21)!=0xf33925,"no hidden lamp");
            m.Note(node,Feature.Beacon,p,t.s.clock);m.visible[node]=false;
            int memory=m.red;
            Assert(Color(11)==0xff2318&&Color(21)==0xf33925&&m.red==memory,"operator signal independent from recognition");
            t.s.clock+=.51/hz;
            Assert(!t.Red(first)&&Color(11)!=0xff2318&&Color(21)==0xf33925,"dark phase retains active ring");
            t.s.car=p;Assert(Color(21)==0xf33925,"car covering plate");
            t.Pass(first);Assert(t.Red(t.s.Target)&&!t.Red(first)&&Color(21)!=0xf33925,"immediate handover");
            t.s.clock+=.65/hz;t.Pass(t.s.Target);Assert(t.Red(first),"repeat starts lit");
            t.Pass(first);Assert(t.s.phase==Phase.Push&&!t.Red(-1)&&Color(21)!=0xf33925,"last extinguished");
        }
        Console.WriteLine("Lamp timing, hidden/known, offscreen, overlap, handover, repeat and last lamp OK.");
    }
    static void VisionChecks(){
        var a=new VisionPilot(.25);
        var pulses=new long[4];
        byte[] blank=new byte[320*240*3];
        var ir=new double[8];
        for(int k=0;k<400;k++){
            a.Motion(pulses,0,.01);
            if(k%4==0)a.Frame(blank,320,.14,22,62,1,0,.2,true,k,ir);
            a.Drive(.01,2.5);
        }
        Assert(!a.localized&&a.map.known==0&&a.command.Length==0,"blank RGB cannot create a map or drive");
        a.localized=true;a.trail.Add(new V());
        a.Motion(new long[]{1024,1024,1024,1024},0,.01);
        Assert(Math.Abs(a.pose.z-2*Math.PI*.03)<1e-8&&a.pose.x==0,"four-wheel odometry");
        a.Motion(new long[]{1024,1024,1024,1024},90,.01);
        Assert(Math.Abs(a.heading-.9)<1e-8,"rate integration");
        // Identical sensor history, deliberately different hidden fields and phases.
        var left=new Trial(new Setup{seed=10});var right=new Trial(new Setup{seed=42});
        left.StartVision();right.StartVision();right.s.car=right.Node(67);
        right.s.phase=Phase.Collect;right.s.sequence=new[]{1};
        left.pilot.Frame(blank,320,.14,22,62,1,0,.2,true,0,ir);
        right.pilot.Frame(blank,320,.14,22,62,1,0,.2,true,0,ir);
        Assert(left.survey.known==0&&right.survey.known==0,"no start coordinate or candidate from scene");
        left.pilot.localized=right.pilot.localized=true;
        left.pilot.pose=right.pilot.pose=left.Node(13);
        foreach(var t in new[]{left,right}){
            t.pilot.trail.Add(t.pilot.pose);
            t.survey.Note(13,Feature.Empty,t.pilot.pose,0);
            t.survey.Note(22,Feature.Beacon,t.survey.points[22],0);
            t.survey.Note(31,Feature.Beacon,t.survey.points[31],0);
        }
        right.s.discs[1].pos=right.Node(31);
        Assert(left.survey.surface.Render(left).SequenceEqual(right.survey.surface.Render(right)),"hidden lamp or position leaked into visual map");
        Assert(left.pilot.stage==right.pilot.stage&&right.survey.red<0,"no referee feedback");
        // The first randomly lit lamp may be hidden from both camera and IR.
        var scout=left.pilot;
        for(int j=0;j<90;j++)if(scout.map.kind[j]==Feature.Unknown)
            scout.map.Note(j,Feature.Empty,scout.map.points[j],0);
        scout.visited=2;scout.map.crossed[22]=scout.map.crossed[31]=true;
        for(int i=0;i<blank.Length;i+=3){blank[i]=29;blank[i+1]=64;blank[i+2]=91;}
        scout.Frame(blank,320,.14,22,62,1,0,.2,true,0,ir);
        scout.Drive(.01,2.5);
        Assert(scout.stage==Phase.Collect&&scout.map.red<0&&scout.nav.goal>=0,"inspect known plates without a direct signal");
        Console.WriteLine("Sensor boundary, lost frames, encoders, gyro and estimated-only overlay OK.");
    }
    sealed class ClickPanel:Panel {
        public override void Rect(double x,double y,double w,double h,int color){}
        public override void Text(string str,double x,double y,int size,int color,bool bold,bool center){}
        public override void Image(int id,double x,double y,double w,double h){}
        public override void Line(double x,double y,double a,double b,int color,double width){}
        public void Click(int x,int y){mx=x;my=y;click=true;Draw();}
    }
    static void ActivationChecks(){
        int cases=0;
        for(int n=1;n<=9;n++){
            var cfg=new Setup{count=n,order="111",repeat=true,lastFirst=true};
            var t=new Trial(cfg);
            foreach(bool early in new[]{false,true})
            for(int limit=1;limit<=FieldRules.MaxActivations;limit++){
                cfg.field.activationCount=limit;cfg.field.lightAtStart=early;t.Reset(917+n*limit);
                Assert(t.s.phase==Phase.Explore&&(t.s.Target>=0)==early,"first lamp timing");
                if(!early)for(int k=0;k<n;k++)t.Pass(k);
                else if(n>1){
                    int dark=(t.s.Target+1)%n;
                    t.Pass(dark);t.Pass(dark);
                    Assert(t.s.violations==0&&t.s.index==0,"dark visits during exploration");
                }
                Assert(t.s.phase==(early?Phase.Explore:Phase.Collect)&&t.Red(t.s.Target),"first pulse");
                var sequence=t.s.sequence;
                Assert(sequence.Length==limit&&t.s.activationLimit==limit,"total activation count");
                for(int offset=0;offset<limit;offset+=n){
                    int length=Math.Min(n,limit-offset);
                    Assert(sequence.Skip(offset).Take(length).Distinct().Count()==length,"all lamps before repeats");
                }
                for(int k=0;k<limit;k++){
                    int target=t.s.Target;
                    if(k>0&&n>1)Assert(sequence[k-1]!=target,"no repeats across rounds");
                    Assert(t.Display(target)==(k+1==limit?0:t.s.discs[sequence[k+1]].id),"next digit wraps rounds");
                    t.Pass(target);
                }
                Assert(t.s.phase==Phase.Push&&t.s.index==limit,"last lamp advances stage");
                cases++;
            }
        }
        using(var sess=new Session(new Setup(),"Captures",false)){
            var ui=new Display(sess);var t=ui.t;
            var panel=new ClickPanel{d=ui};var f=t.cfg.field;
            ui.Key("F3");panel.Click(1160,510);Assert(f.activationCount==6,"custom count");
            panel.Click(1140,568);panel.Click(976,568);Assert(f.activationCount==15,"adjust +10 and -1");
            var initial=Signature(t);
            int[] Start(){
                for(int i=0;i<t.s.discs.Length;i++)t.Pass(i);
                return t.s.sequence;
            }
            var first=Start();
            panel.Click(1080,568);
            Assert(f.activationCount==16&&t.s.sequence.Length==15,"freeze active round");
            panel.Click(976,568);ui.Key("R");
            Assert(Start().SequenceEqual(first),"replay sequence");
            panel.Click(1290,510);ui.Key("R");
            Assert(Signature(t)==initial&&Start()[0]!=first[0],"reshuffle only lights");
            for(int k=0;k<12;k++)panel.Click(1140,568);
            Assert(f.activationCount==99,"upper bound");
            for(int k=0;k<12;k++)panel.Click(910,568);
            panel.Click(976,568);Assert(f.activationCount==1,"lower bound");
            panel.Click(1222,568);ui.Key("R");
            Assert(f.lightAtStart&&t.s.Target>=0&&t.s.visited==0&&t.s.activationLimit==1,"early control");
            var initialTarget=t.s.Target;
            panel.Click(1320,568);Assert(t.s.Target==initialTarget&&t.s.earlyLamps,"no mid-game change");
            ui.Key("R");Assert(!f.lightAtStart&&t.s.Target<0&&Start().Length==1,"late control");
            panel.Click(1060,510);Assert(f.activationCount==0,"restore automatic");
            ui.Key("R");Assert(Start().Length==6,"legacy total");
        }
        foreach(bool early in new[]{true,false})
        foreach(int limit in new[]{3,12}){
            var cfg=new Setup{seed=42};cfg.field.lightAtStart=early;cfg.field.activationCount=limit;
            var t=new Trial(cfg);t.ShowDemo();
            for(int k=0;k<24000&&t.s.phase!=Phase.Done;k++)t.Tick();
            Assert(t.s.index==limit&&t.s.phase==Phase.Done&&t.s.T3+t.s.T4==0,"autonomous lamp timing "+early+" "+limit);
        }
        Console.WriteLine("Activation limits, random coverage, repeat boundaries, digits, replay and panel clicks: "+cases+" combinations OK.");
    }
    public static void Main(){
        ActivationChecks();
        VisionChecks();
        LampTiming();
        SurveyChecks();
        var field=new World(new Trial(new Setup()));
        int plain=0;
        foreach(var piece in field.parts){
            if(piece.kind!=1||piece.texture=="shade")continue;
            Assert(piece.texture=="" && piece.name!="Print","unexpected stone marking");
            foreach(var v in piece.verts){
                int c=v.color&255;
                Assert(v.color==c*0x010101,"stone must be neutral");
                Assert(piece.index==0?c<=20:c>=120,"stone body tone");
                if(v.pos.y>=.19999 && Math.Abs(v.pos.x)+Math.Abs(v.pos.z)<.001)Assert(piece.index==0?c<=20:c==255,"stone top tone");
            }
            plain++;
        }
        Assert(plain==field.sim.s.stones.Length,"one plain mesh per stone");
        Console.WriteLine("Plain stones verified: 1 black, {0} white.",plain-1);
        int ok=0;
        for(int i=0;i<100;i++){
            var t=new Trial(new Setup{seed=i,count=(i<50?6:i%9+1),extraPieces=i%17,repeat=i%2==0,lastFirst=i%3!=0,cell=i>=70?.20:.25});
            Assert(Array.FindAll(t.s.stones,stone=>stone.royal).Length==1&&t.blocked[4]&&!t.blocked[85],"one target on default board");
            t.ShowDemo();
            for(int k=0;k<24000&&t.s.phase!=Phase.Done;k++)t.Tick();
            var s=t.s;
            if(s.phase==Phase.Done&&s.T3+s.T4==0)ok++;
            else Console.WriteLine("Fail {0} {1} {2:F3}/{3:F3} {4} {5} {6} {7}",i,s.phase,s.car.x,s.car.z,s.visited,s.index,s.T3,s.T4);
        }
        Console.WriteLine("Demo complete with zero penalties: {0}/100",ok);
        var a=new Trial(new Setup{order="321",count=3});
        var b=new Sample();b.Read(a,1);Console.WriteLine(b.Json(a.cfg));
        foreach(var ir in b.ir)Assert(ir==0,"no IR");
        for(int i=0;i<3;i++)a.Pass(i);
        Assert(a.s.phase==Phase.Collect&&a.s.discs[a.s.Target].id==3&&a.Display(a.s.Target)==2,"order");
        a.Pass((a.s.Target+1)%3);a.Pass((a.s.Target+2)%3);Assert(a.s.T4==30,"T4");
        a.Pass(a.s.Target);a.Pass(a.s.Target);Assert(a.Display(a.s.Target)==0,"end id");
        a.Pass(a.s.Target);Assert(a.s.phase==Phase.Push&&a.s.T2==30,"T2");
        a.s.stones[1].pos+=new V(.12,0);a.Resolve();a.Resolve();Assert(a.s.T3==30,"T3");
        var u=new Trial(new Setup{map="........./..o...o../.#..#..#./........./..o...o../...#...../.#.....#./....o..../....S..../....K...."});
        Assert(u.custom&&u.layoutError==""&&u.s.discs.Length==5,"user map");
        u.ShowDemo();for(int j=0;j<24000&&u.s.phase!=Phase.Done;j++)u.Tick();
        Assert(u.s.phase==Phase.Done&&u.s.T3+u.s.T4==0,"map finish");
        var north=new Trial(new Setup{map="....K..../..o...o../.#..#..#./........./..o...o../...#...../.#.....#./....o..../....S..../........."});
        Assert(north.custom&&north.TargetNorth&&!north.blocked[4]&&north.blocked[85],"single north K");
        north.ShowDemo();for(int j=0;j<24000&&north.s.phase!=Phase.Done;j++)north.Tick();
        Assert(north.s.phase==Phase.Done&&north.s.T3+north.s.T4==0,"north finish");
        var legacy=new Trial(new Setup{map="....K..../..o...o../.#..#..#./........./..o...o../...#...../.#.....#./....o..../....S..../....K...."});
        Assert(legacy.custom&&!legacy.TargetNorth&&legacy.blocked[4]&&!legacy.blocked[85]&&legacy.s.stones.Length==u.s.stones.Length,"legacy map");
        var check=new Trial(new Setup());
        check.s.phase=Phase.Push;
        check.s.car=new V(check.EdgeX+.04,0);
        check.s.stones[1].pos=check.s.car+new V(.195,0);check.Resolve();
        Assert(check.s.phase==Phase.Push&&check.s.T2==30&&check.s.T3==30,"white stone cannot finish");
        Console.WriteLine("Single south, single north, legacy maps and scoring passed.");
        var p=new Trial(new Setup{count=1,extraPieces=0});p.s.car=new V(0,-.75);
        p.s.stones=new Stone[0];p.s.discs[0].pos=new V(0,.15);
        p.Pass(0);b.Read(p,0);Assert(b.ir[0]>0,"visible");
        double on=b.ir[0];p.s.clock=.25;b.Read(p,1);Assert(!p.Red(0)&&Math.Abs(b.ir[0]-on)<1e-6,"IR independent");
        p.s.stones=new[]{new Stone{pos=new V(0,-.4)}};b.Read(p,0);Assert(b.ir[0]==0&&b.range[0]<.16,"IR shadow");
        p.s.car=p.s.discs[0].pos;p.s.discs[0].inside=true;p.CheckPlates();Assert(p.s.phase==Phase.Collect,"rearm");
        p.s.car=new V(0,-.2);p.CheckPlates();p.s.car=p.s.discs[0].pos;p.CheckPlates();Assert(p.s.phase==Phase.Push,"new crossing");
        var w=new Trial(new Setup());w.Wheels(-.2,.2,.2,-.2);Assert(w.command.x>.19&&w.command.z==0,"strafe");w.Wheels(.1,-.1,.1,-.1);Assert(w.yawCommand>0&&w.command.Length==0,"spin");
        w.ShowDemo();for(int k=0;k<245;k++)w.Tick();w.Rewind();Assert(w.paused&&Math.Abs(w.s.clock-1.45)<.0001,"rewind");
        Console.WriteLine("IR response, occlusion, plate rearm, Mecanum and rewind passed.");
        Assert(ok==100,"Demo");
        RandomFields();
    }
}
