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
        using(var picker=new Session(new Setup(),"Captures",false)){
            var ui=new Display(picker);
            var panel=new ClickPanel{d=ui};
            panel.Click(1040,42);panel.Click(550,240);panel.Click(665,425);
            foreach(char key in "45")ui.NumberKey(key);
            panel.Click(1040,42);
            Assert(!ui.settings&&!ui.t.RandomField,"closing settings should not generate");
            panel.Click(1150,42);
            Assert(ui.t.MapId=="A45"&&!ui.settings,"toolbar uses pending A45");
            panel.Click(1040,42);
            Assert(ui.digits=="45","inspecting F3 retains the number");
            panel.Click(410,423);panel.Click(1040,42);panel.Click(1150,42);
            Assert(ui.t.MapId=="A46"&&!ui.settings,"toolbar next");
            panel.Click(1040,42);panel.Click(150,426);panel.Click(1040,42);panel.Click(1150,42);
            Assert(ui.t.KingA&&ui.t.MapNumber!=46&&!ui.settings,"toolbar random");
            Console.WriteLine("PASS toolbar generate from F3 manual, next and random");
        }
        using(var picker=new Session(new Setup(),"Captures",false)){
            var ui=new Display(picker);
            var panel=new ClickPanel{d=ui};
            ui.Key("F3");panel.Click(550,240);panel.Click(665,425);
            Assert(ui.EditingNumber&&ui.t.cfg.field.kingA,"A picker");
            ui.NumberKey('0');ui.NumberKey('\r');
            Assert(ui.EditingNumber&&!ui.t.RandomField,"invalid number keeps field");
            foreach(char key in "A44\b5\r")ui.NumberKey(key);
            Assert(ui.t.MapId=="A45"&&!ui.settings&&ui.t.TargetNorth,"A45");
            var saved=Signature(ui.t);
            ui.Key("F3");panel.Click(410,423);panel.Click(969,675);
            Assert(ui.t.MapId=="A46"&&ui.t.MapNumber==46,"A next");
            ui.Key("N");Assert(ui.t.MapId=="A46*","rearrange marker");
            ui.Key("F3");panel.Click(170,240);panel.Click(665,425);
            foreach(char key in "45\r")ui.NumberKey(key);
            Assert(ui.t.MapId=="45"&&!ui.t.KingA&&!ui.t.TargetNorth,"classic after north");
            var baseline=new Trial(new Setup{seed=44});baseline.FullDraw();
            Assert(Signature(ui.t)==Signature(baseline),"classic id matches fresh launch");
            ui.Key("F3");panel.Click(665,425);
            foreach(char key in "A45\r")ui.NumberKey(key);
            Assert(saved==Signature(ui.t),"return to A45");
            ui.Key("F3");panel.Click(150,426);ui.Key("M");
            Assert(ui.t.MapNumber!=45&&ui.t.KingA,"random keeps A");
            int last=ui.t.MapNumber;
            bool changed=false;
            for(int i=0;i<20;i++){
                ui.Key("M");Assert(ui.t.MapNumber!=last,"no random repeat");
                changed|=ui.t.MapNumber!=last+1;last=ui.t.MapNumber;
            }
            Assert(changed,"not sequential");
            ui.Key("F3");panel.Click(665,425);
            foreach(char key in "999999999\r")ui.NumberKey(key);
            Assert(ui.NextNumber==1,"wrap");
            for(int i=1;i<=46;i++){
                ui.t.FullDraw(i);
                var fresh=new Trial(new Setup{seed=i-1});fresh.cfg.field.kingA=true;fresh.FullDraw();
                Assert(ui.t.MapId=="A"+i&&Signature(ui.t)==Signature(fresh),"A reproducibility "+i);
            }
            Console.WriteLine("PASS F3 map picker, random, next, classic, A1-A46 and reproducibility");
        }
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
        Assert(rows.Length>10&&rows.All(line=>line.Split(',').Length==32),"navigation CSV");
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
            Assert(Color(3)==0xff2318&&Color(21)==0xf33925&&m.red==memory,"operator signal independent from recognition");
            t.s.clock+=.51/hz;
            Assert(!t.Red(first)&&Color(3)!=0xff2318&&Color(21)==0xf33925,"dark phase retains active ring");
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
        // An occluded node with no reachable neighbour must not cause
        // an endless launch of new scans from the exact same spot.
        var blind=new VisionPilot(.25){localized=true};
        var memory=blind.map;
        for(int j=1;j<90;j++)
            memory.Note(j,j==1||j==9?Feature.White:j==22?Feature.Beacon:Feature.Empty,memory.points[j],0);
        blind.pose=memory.points[13];blind.trail.Add(blind.pose);
        memory.crossed[22]=true;blind.visited=1;
        blind.Frame(blank,320,.14,22,62,1,0,.2,true,0,ir);
        blind.Drive(.01,2.5);blind.Drive(.01,2.5);
        Assert(blind.stage==Phase.Collect&&blind.Goal==22&&memory.known==89&&memory.red<0,"search for a hidden lamp without filling unseen cells");
        var protect=new Navigator(memory);
        protect.Drive(blind.pose,0,Phase.Explore,0,.4,new V());
        Assert(protect.Clear(memory.points[13],memory.points[31],13,31),"allow visited plates during exploration");
        protect.Drive(blind.pose,0,blind.stage,0,.4,new V());
        Assert(!protect.Clear(memory.points[13],memory.points[31],13,31),"bypass visited plates while first lamp is occluded");
        memory.red=22;memory.ReadDigit(22,6,true,true);memory.BeginPulse(22);
        memory.ReadDigit(22,6,false,true);
        Assert(memory.nextDigit<0,"own ID is not a vote for next ID");
        blind.Frame(null,320,.14,22,62,1,0,.2,true,0,ir);
        blind.Drive(.01,2.5);memory.ReadDigit(22,6,false,true);
        Assert(blind.command.Length==0&&memory.nextDigit<0,"interrupted digit confirmation");
        memory.ReadDigit(22,6,false,true);
        Assert(memory.nextDigit==6,"fresh digit confirmation");
        Console.WriteLine("Sensor boundary, unreachable nodes, visited plates, digit votes, lost frames and odometry OK.");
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
    static void BeaconChecks(){
        var emitters=BeaconGeometry.Red.Concat(BeaconGeometry.Infrared).ToArray();
        Assert(BeaconGeometry.Red.Length==4&&BeaconGeometry.Infrared.Length==12,"signal LED count");
        foreach(V v in emitters){
            Assert(v.Length+.00354<=BeaconGeometry.BoardRadius,"5050 lies on PCB");
            Assert(emitters.Count(w=>(v-w).Length<.005)==1,"distinct LED positions");
            Assert(Trial.Eyes.All(e=>(v-e).Length>BeaconGeometry.TriggerRadius+.0025),"separate from trigger apertures");
        }
        Assert(Trial.Eyes.Length==4&&Trial.Eyes.All(v=>Math.Abs(v.x)==.023&&Math.Abs(v.z)==.023),"trigger square");
        var cfg=new Setup{count=2,order="12"};
        var t=new Trial(cfg);var w=new World(t);
        var window=w.parts.First(x=>x.kind==4).verts;
        Assert(window.Max(q=>q.pos.x)-window.Min(q=>q.pos.x)==.013&&
               window.Max(q=>q.pos.z)-window.Min(q=>q.pos.z)==.020,"13 by 20 mm window");
        var cap=w.parts.First(x=>x.kind==3);
        Assert(cap.verts.Max(q=>q.pos.y)<.010&&cap.verts.Min(q=>q.pos.y)<.001,"dome profile");
        for(int k=0;k<cap.tris.Count;k+=3){
            V v=(cap.verts[cap.tris[k]].pos+cap.verts[cap.tris[k+1]].pos+cap.verts[cap.tris[k+2]].pos)/3;
            Assert(Math.Abs(v.x)>=.0065-1e-9||(Math.Abs(v.z)>=.010-1e-9&&Math.Abs(v.z)<=.085+1e-9),"clear aperture and slots");
            Assert(Trial.Eyes.All(e=>(new V(v.x,v.z)-e).Length>.0074),"four open trigger holes");
        }
        cfg.showNext=false;cfg.broadcastActiveId=true;
        Assert(t.Display(0)!=t.Display(1),"before collect each own number");
        t.Pass(0);t.Pass(1);
        Assert(t.Display(0)==1&&t.Display(1)==1,"broadcast first");
        t.Pass(t.s.Target);Assert(t.Display(0)==2&&t.Display(1)==2,"broadcast handover");
        t.Pass(t.s.Target);Assert(t.Display(0)==0&&t.Display(1)==0,"broadcast finished");
        Console.WriteLine("Beacon v1.1 geometry, triggers, LED clearance and ID modes OK.");
    }
    static void RouteChecks(){
        var map=new Survey(.25);
        var n=new Navigator(map);
        for(int i=0;i<90;i++)map.Note(i,Feature.Empty,map.points[i],0);
        bool Slot(V gap,double w,double l)=>Navigator.FitsSlot(gap,w,l,0);
        Assert(!Slot(new V(.25,0),.01,.01),"5 cm is forbidden even for a smaller car");
        Assert(!Slot(new V(.25,.25),Trial.HalfW,Trial.HalfL),"adjacent diagonal too narrow");
        Assert(Slot(new V(.25,.25),.04,.05),"a small enough model fits diagonal");
        Assert(Slot(new V(.5,.25),Trial.HalfW,Trial.HalfL),"wide oblique span");
        V a=map.points[30],b=map.points[40];
        Assert(n.Clear(a,b,30,40,true),"free diagonal");
        map.Note(31,Feature.White,map.points[31],0);map.Note(39,Feature.White,map.points[39],0);
        Assert(!n.Clear(a,b,30,40,true),"cannot pass between diagonal pair");
        Assert(!n.Clear(b,a,40,30,true),"same clearance in reverse");
        Assert(Math.Abs(Navigator.SweepGap(new V(-.6,0),new V(.6,0),new V(0,.25))-.151)<1e-9,"swept side");
        Assert(Navigator.SweepGap(a,b,(a+b)*.5)==0,"centre intersection");
        Assert(Navigator.SweepGap(a,a,a)==0,"stationary overlap");
        map.Note(31,Feature.Empty,map.points[31],0);
        map.Note(39,Feature.Empty,map.points[39],0);
        map.Note(48,Feature.White,map.points[48],0);
        map.Note(32,Feature.White,map.points[32],0);
        Assert(n.Clear(map.points[30],map.points[50],30,50,true),"wide diagonal between pieces");
        map.kind[4]=map.kind[85]=Feature.Unknown;
        n.Drive(map.points[13],0,Phase.Push,6,.4,new V());
        Assert(n.goal==4&&map.king==-1&&n.velocity.Length==0,"inspect near palace before pushing");
        Console.WriteLine("Slot rule, swept corners, diagonal clearance and palace observation OK.");
    }
    static void CompetitionChecks(){
        using(var session=new Session(new Setup(),"Captures",false,true)){
            var display=new Display(session);
            var panel=new ClickPanel{d=display};
            panel.Click(806,40);
            Assert(session.Driver==display.t.pilot&&display.t.Pure,"C# selection");
            var driver=session.Driver;
            display.Key("F3");
            display.t.cfg.field.pieces=8;display.t.cfg.field.beacons=3;
            display.Key("F3");
            panel.Click(1150,42);
            Assert(display.t.Pure&&driver!=session.Driver&&session.Driver.map.known==0,"new trial clears map");
            Assert(display.t.s.discs.Length==3&&display.t.s.stones.Length==8,"field counts while racing");
            string field=Signature(display.t);
            display.Key("R");
            Assert(display.t.Pure&&field==Signature(display.t),"same layout replay");
            display.Key("Space");Assert(session.Driver==null,"leave competition");
        }
        using(var view=new OpenCvDriver(.25)){
            var packet=new OpenCvDriver.Reply{
                frame=1,localized=true,x=-.6,z=-.6,action="visit",goal=31,red=31,stage="Collect",
                drive=new double[4],cells=new int[90],ids=new int[90],visited=new[]{31},
                readNode=31,digit=6,nextDigit=6,route=new double[0]
            };
            packet.cells[31]=4;packet.ids[31]=3;
            view.Apply(packet,0);
            Assert(view.map.known==1&&view.map.pads==1&&view.map.ids[31]==3&&
                   view.map.nextDigit==6&&view.readDigit==6&&view.map.crossed[31],"observed beacon and next");
            packet.frame++;packet.x=packet.z=.6;
            view.Apply(packet,1);
            var image=view.map.surface.RenderVision(view,.2);
            int u=FogSurface.W/2,v=FogSurface.H/2;
            for(int step=-100;step<=85;step++){
                int i=3*((v-step)*FogSurface.W+u+step);
                Assert(image[i]==0x2a&&image[i+1]==0xd1&&image[i+2]==0xac,"connected diagonal in map pixels");
            }
            Assert(!view.map.surface.Seen(new V(0,0)),"trajectory never reveals unknown ground");
        }
        Console.WriteLine("Competition selection, replay, estimates and continuous map pixels OK.");
    }
    sealed class EmptyBatchCamera:IBatchCamera {
        public void Capture(World world,byte[] rgb){}
        public void Dispose(){}
    }
    static void BatchChecks(){
        var t=new Trial(new Setup());
        var results=new List<BatchResult>{new BatchResult(t,0)};
        t.s.phase=Phase.Done;
        foreach(int seconds in new[]{30,10,20,10}){
            t.s.t1=seconds;t.s.collisions=results.Count==4?1:0;
            results.Add(new BatchResult(t,0));
        }
        var stats=new BatchStats(results);
        Assert(stats.count==4&&stats.penalized==1&&stats.mean==25&&stats.median==25&&stats.p90==40,"batch scoring");
        Assert(stats.bins.Sum()==4&&stats.bins[stats.Bin(40)]==1,"batch histogram");
        var root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ChuHeChecks-"+Guid.NewGuid().ToString("N"));
        using(var session=new Session(new Setup(),root,false,true)){
            var d=new Display(session);
            var panel=new ClickPanel{d=d};
            var b=d.batch;
            b.createCamera=(w,h)=>new EmptyBatchCamera();
            panel.Click(390,40);
            Assert(d.batchPage,"batch button");
            panel.Click(250,276);d.Key("2");d.Key("Enter");b.limit=1;
            panel.Click(80,530);panel.Click(152,800);
            Assert(b.total==2&&b.running&&b.fast,"batch parameters");
            for(int i=0;i<100&&b.running;i++)b.Pump();
            Assert(!b.running&&b.error==""&&b.stats.count==0&&b.rows.Count==2&&b.rows[1].seed==b.seed+1,"timeout");
            var lines=System.IO.File.ReadAllLines(System.IO.Path.Combine(b.folder,"results.csv"));
            Assert(lines.Length==3&&lines[1].Split(',')[12]==""&&System.IO.File.Exists(System.IO.Path.Combine(b.folder,"report.html")),"batch export");
            b.Start(session);d.Key("Space");
            Assert(!b.running&&b.rows.Count==0&&d.batchPage,"batch stop");
            d.Key("F4");
            Assert(!d.batchPage&&session.sim.s.clock==0&&session.sim.cfg.width==new Setup().width,"batch isolation");
        }
        foreach(var dir in System.IO.Directory.GetDirectories(System.IO.Path.Combine(root,"Batch"))){
            foreach(string name in new[]{"settings.json","results.csv","report.html","navigation.txt","decisions.csv","localization.csv"})System.IO.File.Delete(System.IO.Path.Combine(dir,name));
            System.IO.Directory.Delete(dir);
        }
        System.IO.Directory.Delete(System.IO.Path.Combine(root,"Batch"));System.IO.Directory.Delete(root);
        Console.WriteLine("Batch checks passed.");
    }
    public static void Main(){
        BatchChecks();
        RouteChecks();
        CompetitionChecks();
        BeaconChecks();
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
