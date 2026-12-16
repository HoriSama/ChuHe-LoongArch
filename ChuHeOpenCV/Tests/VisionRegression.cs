using System;
using System.IO;
using ChuHe;

namespace ChuHe {
    public sealed partial class VisionPilot {
        internal void StartMonitorTest(){
            localized=true;pose=map.points[40];trail.Add(pose);Anchor();
        }
    }
}

class VisionRegression {
    static void Require(bool ok, string detail){
        if(!ok)throw new Exception(detail);
    }
    static void FusionChecks(){
        var p=new VisionPilot(.25);
        long[] ticks=new long[4];
        for(int i=0;i<150;i++)p.Motion(ticks,1.5,.01);
        Require(Math.Abs(p.gyroBias-1.5)<.001&&p.heading==0,"static bias");
        p.localized=true;
        p.pose=p.map.points[31]+new V(0,.012);p.trail.Add(p.pose);
        p.map.Note(49,Feature.White,p.map.points[49],0);
        double[] ranges={.301,double.NaN,1.5,0,-1,double.PositiveInfinity,1.5,1.5};
        byte[] blank=new byte[320*240*3];
        p.Frame(blank,320,.14,22,62,1,0,.2,true,0,new double[8],ranges);
        Require(p.rangeUpdates==1&&p.gridUpdates==0&&p.rejected>=4&&
            (p.pose-p.map.points[31]).Length<.010,"TOF correction despite camera loss");
        p.Frame(blank,320,.14,22,62,1,0,.2,true,0,new double[8],ranges);
        Require(p.rangeUpdates==1,"do not double count the frame");
        p.Drive(.01,2.5);
        Require(p.command.Length==0,"blank RGB still stops control");
        ranges[0]=.75;
        p.Frame(blank,320,.14,22,62,1,0,.2,true,0,new double[8],ranges);
        Require(p.rangeUpdates==1,"outlier association");
        V start=p.pose;
        p.Motion(new long[]{9000,0,0,0},double.NaN,.01);
        Require((p.pose-start).Length==0&&p.imuDrops==1,"encoder jump and gyro missing");
        p.Motion(new long[]{9010,-10,10,-10},double.NaN,.01);
        Require(p.heading>0&&p.imuDrops==2,"wheel fallback");
        for(int i=0;i<160;i++)p.Motion(new long[]{9010,-10,10,-10},1.5,.01);
        Require(p.fixAge>1.5,"loss of absolute fixes");
        Console.WriteLine("PASS localization bias, missing gyro, encoder jump, TOF, stale/blank image and fallback");
    }
    static void RecoveryChecks(){
        var p=new VisionPilot(.25){localized=true,stage=Phase.Collect,accepted=2,visited=4};
        p.map.Note(23,Feature.Beacon,p.map.points[23],0);
        p.map.ids[23]=4;p.map.red=23;p.nav.Contact(false);
        p.RequestRecovery();
        var flat=new byte[320*240*3];
        for(int i=0;i<flat.Length;i++)flat[i]=110;
        double[] ir=new double[8],ranges=new double[8];
        var q=new VisionPilot(.25);
        q.StartMonitorTest();
        for(int i=0;i<flat.Length;i++)flat[i]=150;
        q.map.Note(49,Feature.White,q.map.points[49],0);
        // This one return both cuts through a known cylinder and ends off its surface.
        ranges[0]=.401;
        Action observe=()=>{
            q.Drive(.04,2.5);
            q.Frame(flat,320,.14,22,62,1,0,.2,true,0,ir,ranges);
        };
        observe();observe();
        Require(!q.CheckingPose&&!q.Recovering,"single beam cannot vote twice");
        ranges[2]=.166;observe();
        Require(q.CheckingPose&&q.command.Length==0&&q.panRate==0,"first suspect frame halts");
        ranges[2]=0;observe();
        Require(!q.CheckingPose&&!q.Recovering,"transient cleared");
        ranges[2]=.166;observe();observe();
        Require(q.Recovering&&q.command.Length==0&&q.map.kind[49]==Feature.White,"persistent conflict triggers recovery");
        Console.WriteLine("PASS isolated beam, transient conflict, immediate stop and confirmed displacement");
        Array.Clear(ranges,0,ranges.Length);
        double pan=0;
        for(int i=0;i<260;i++){
            p.Drive(.05,2.5);pan+=p.panRate*.05;
            p.Frame(flat,320,.14,22,62,1,0,.2,true,pan,ir,ranges);
            Require(p.command.Length==0&&p.nav.Path.Count==0,"never drive on ambiguous observations");
        }
        Require(p.Recovering&&p.recoveries==0&&p.scanCount==4&&p.panRate==0,"bounded search and hold");
        Require(p.map.known==1&&p.map.red==23&&p.map.ids[23]==4&&p.nav.DarkUsed&&
            p.stage==Phase.Collect&&p.accepted==2&&p.visited==4,"preserve mission and dark budget");
        p.RequestRecovery();
        Require(p.scanCount==0&&p.Recovering,"operator retry");
        for(int i=0;i<40;i++){
            p.Frame(null,320,.14,22,62,1,0,.2,true,pan,ir,ranges);
            p.Drive(.05,2.5);
            Require(p.panRate==0&&p.command.Length==0,"no visual input");
        }
        Console.WriteLine("PASS relocalization hold, no RGB, ambiguous scan, retry and mission preservation");
    }
    static void CheckPalette(){
        var codec=new PaletteCodec();
        var rnd=new Random(315);
        foreach(int width in new[]{160,640,1280}){
            int pixels=width*(width*3/4);
            var src=new byte[pixels*3];var dst=new byte[src.Length+48];
            rnd.NextBytes(src);
            Require(codec.Encode(src,dst,48)==0,"palette raw fallback");
            for(int pass=0;pass<3;pass++){
                for(int i=0;i<pixels;i++){
                    if(pass==2&&i%7==0)continue;
                    int v=pass==0?0:rnd.Next(36);
                    src[i*3]=(byte)(v+pass);src[i*3+1]=(byte)(v*3);src[i*3+2]=(byte)(v+200);
                }
                int end=codec.Encode(src,dst,48),tail=48+765+pixels;
                Require(end>=tail&&end<dst.Length,"palette size");
                for(int i=0;i<pixels;i++){
                    int code=dst[48+765+i],ptr=code==255?tail:48+3*code;
                    if(code==255)tail+=3;
                    for(int q=0;q<3;q++)Require(src[3*i+q]==dst[ptr+q],"palette loss");
                }
                Require(tail==end,"palette literals");
            }
        }
        Console.WriteLine("PALETTE_PASS 160 640 1280 lossless fallback");
    }
    static void Main(string[] args){
        CheckPalette();
        var lens=new Optics();var cfg=new Setup{width=160};
        var src=new byte[160*120*3];
        for(int j=0;j<src.Length;j++)src[j]=(byte)((j/3%2)*170+45);
        for(int i=0;i<Optics.Ids.Length;i++){
            cfg.imaging=i;
            var a=(byte[])src.Clone();var b=(byte[])src.Clone();
            lens.Capture(a,cfg,12,.6,90);lens.Capture(b,cfg,12,.6,90);
            int changes=0;
            for(int j=0;j<a.Length;j++){
                Require(a[j]==b[j],"sensor repeatability");
                if(a[j]!=src[j])changes++;
            }
            Require((changes>0)==(i>0),"sensor "+i);
        }
        Console.WriteLine("IMAGING_PASS 6");
        RecoveryChecks();
        FusionChecks();
        // Only one route to the unseen end of this corridor. All known pads visited.
        {
            var corridor=new Survey(.25);
            for(int j=0;j<90;j++){
                if(j==44)continue;
                bool pad=j==39||j==40;
                corridor.Note(j,pad?Feature.Beacon:j>=38&&j<=43?Feature.Empty:Feature.White,corridor.points[j],0);
                corridor.crossed[j]=pad;
            }
            var driver=new Navigator(corridor,true);
            driver.Drive(corridor.points[38],90,Phase.Explore,0,.4,new V());
            Require(driver.goal>=41&&driver.Path.Count>0,"explore through two crossed pads");
            corridor.Note(42,Feature.Beacon,corridor.points[42],0);
            corridor.red=42;
            driver.Drive(corridor.points[38],90,Phase.Collect,0,.4,new V());
            Require(driver.goal<41&&driver.transitPlans==0,"discard double-dark route on collection");
        }
        {
            // Observations from seed 317 at 4.08 s, with no hidden board information.
            var field317=new Survey(.25);
            string seen="...*B.???..W...????..*.????......???";
            for(int j=0;j<seen.Length;j++){
                char tile=seen[j];
                if(tile=='?')continue;
                field317.Note(j,tile=='*'?Feature.Beacon:tile=='B'?Feature.Black:
                    tile=='W'?Feature.White:Feature.Empty,field317.points[j],0);
                field317.crossed[j]=tile=='*';
            }
            var pilot317=new Navigator(field317,true);
            pilot317.Drive(field317.points[3],90,Phase.Explore,0,.4,new V());
            Require(pilot317.Clear(field317.points[3],field317.points[30],3,30,true),"straight route past beacon 4 is legal");
            Console.WriteLine("PASS straight exploration, repeated crossings and collection transition");
        }
        var game=new Trial(new Setup{count=6});
        var state=game.s;
        game.Pass(0);game.Pass(1);game.Pass(0);
        Require(state.darkTotal==0&&state.T4==0,"exploration unrestricted");
        state.phase=Phase.Collect;state.sequence=new[]{0,1,2,3};
        game.Pass(0);
        state.car=state.discs[4].pos;
        for(int i=0;i<20;i++)game.CheckPlates();
        Require(state.dark==1&&state.T4==0,"one continuous dark overlap");
        game.Pass(1);
        Require(state.dark==0&&state.LastDark==1,"light resets pending count");
        state.car=new V(4,4);game.CheckPlates();
        state.car=state.discs[4].pos;game.CheckPlates();
        state.car=new V(4,4);game.CheckPlates();
        state.car=state.discs[4].pos;game.CheckPlates();
        Require(state.dark==2&&state.T4==30,"re-entering a plate counts again");
        var snap=state.Copy();
        game.Pass(5);game.Pass(2);game.Pass(3);
        game.Pass(4);game.Pass(5);
        Require(state.T4==60&&state.darkTotal==4&&state.dark==0&&state.phase==Phase.Push,
            "penalty from second dark entry, unrestricted push");
        var row=new BatchResult(game,0);
        Require(row.darkBefore=="0|1|3|0"&&row.darkTotal==4&&row.darkPending==0&&snap.darkBefore.Count==2,
            "per-light history, exported counters and independent rollback");
        Console.WriteLine("PASS dark counts 0|1|3|0, edge detection, penalties, copy and stage limits");
        var trace=new ChassisTrace();
        var channels=new ChassisTrace.Channel[4];
        for(int i=0;i<1050;i++){
            channels[0].ticks=i;
            trace.Add(i,i*.01,.3,channels,.55,3,.003,0);
        }
        Require(trace.Count==1000&&trace.Back(999).wheel[0].ticks==50&&trace.Back().seq==1049,
                "telemetry rolling window");
        trace.Clear();
        Require(trace.Count==0,"telemetry reset");
        Console.WriteLine("PASS chassis ring buffer and reset");
        foreach(double dt in new[]{.007,.0167,.0333}){
            using(var live=new Session(new Setup{fps=25},Path.GetFullPath("Logs"),false,true)){
                live.sim.actuator=t=>{};
                live.Compete(false);
                int slots=0;
                for(int i=0;i<1000&&slots<100;i++){
                    if(!live.Update(dt))continue;
                    double expected=slots==0?.01:.04*slots;
                    Require(Math.Abs(live.sim.s.clock-expected)<1e-6,"camera cadence "+live.sim.s.clock);
                    slots++;
                }
                Require(slots==100,"camera frames missing");
            }
        }
        Console.WriteLine("PASS camera schedule at three render rates");
        var isolated=new Survey(.25);
        isolated.Note(39,Feature.Empty,isolated.points[39],0);
        isolated.Note(42,Feature.Beacon,isolated.points[42],0);
        var directed=new Navigator(isolated,true);
        directed.Drive(isolated.points[39],-90,Phase.Explore,0,.4,new V());
        Require(directed.goal==40&&directed.Path.Count==0&&directed.velocity.Length==0,
                "unreachable pad should guide observation only");
        var m=new Survey(.25);
        for(int j=0;j<90;j++)if(j!=60)m.Note(j,Feature.Empty,m.points[j],0);
        var n=new Navigator(m,true);
        bool moved=false;
        for(int i=0;i<65;i++){
            n.Drive(m.points[59],90,Phase.Explore,0,.4,new V());
            if(n.velocity.Length>0){moved=true;break;}
        }
        Require(moved&&m.kind[60]==Feature.Unknown,"stationary scan could not recover");
        foreach(bool blocked in new[]{false,true}){
            var field=new Survey(.25);
            for(int j=0;j<90;j++){
                if(blocked&&j==31)continue;
                field.Note(j,j==30||j==33?Feature.Beacon:Feature.Empty,field.points[j],0);
            }
            var nav=new Navigator(field,true);
            field.red=30;field.ids[33]=2;
            nav.Drive(field.points[29],90,Phase.Collect,0,.4,new V());
            field.red=-1;field.expected=2;
            nav.Drive(field.points[30]-new V(.055,0),90,Phase.Collect,1,.4,new V());
            Require(nav.goal==(blocked?30:32),"unsafe departure or missed clear inspection leg");
        }
        if(Navigator.Policy=="no_transit"){
            var line=new Survey(.25);
            for(int j=0;j<90;j++)line.Note(j,j==39||j==42?Feature.Beacon:Feature.Empty,line.points[j],0);
            line.red=42;
            var safe=new Navigator(line,true);
            safe.Drive(line.points[38],90,Phase.Collect,1,.4,new V());
            Require(safe.transitPlans==0&&safe.Path.Count>1,"ablation should go around the dark plate");
            Console.WriteLine("PASS no_transit route avoids unlit plate");
        }
        if(Navigator.Policy=="junction"){
            var edge=new Survey(.25);
            foreach(int k in new[]{1,9,10,19})edge.Note(k,k==19?Feature.Beacon:Feature.Empty,edge.points[k],0);
            edge.crossed[19]=true;
            var scout=new Navigator(edge,true);
            scout.Drive(edge.points[19],-90,Phase.Explore,0,.4,new V());
            Require(scout.goal==0&&scout.Path.Count==0&&edge.kind[0]==Feature.Unknown,"observe isolated corner without driving there");
            for(int i=0;i<30;i++)scout.Drive(edge.points[19],-153,Phase.Explore,0,.4,new V());
            Require(scout.action!="补看角落","one bounded scan per corner");
            var branch=new Survey(.25);
            foreach(int k in new[]{39,40,41})branch.Note(k,Feature.Empty,branch.points[k],0);
            var driver=new Navigator(branch,true);
            Require(driver.Junction(40,41),"both exits unknown");
            branch.Note(49,Feature.Empty,branch.points[49],0);
            Require(!driver.Junction(40,41),"one exit known");
            Console.WriteLine("PASS blind junctions and one-time corner look");
        }
        if(Navigator.Policy=="v36"||Navigator.Policy=="junction"){
            foreach(int missing in new[]{0,1,2}){
                var maze=new Survey(.25);
                foreach(int k in new[]{38,39,41,42})
                    maze.Note(k,k==38||k==42?Feature.Beacon:Feature.Empty,maze.points[k],0);
                maze.ids[38]=missing>=2?0:1;
                maze.ids[42]=missing>=1?0:3;
                maze.expected=3;
                var guide=new Navigator(maze,true);
                guide.Drive(maze.points[39],90,Phase.Collect,1,.4,new V());
                if(missing==2){
                    Require(guide.guidedViews==0,"two unresolved plates are ambiguous");
                    continue;
                }
                Require(guide.goal==40&&guide.Path.Count==0&&guide.velocity.Length==0&&guide.guidedViews==1,
                        "observe missing corridor before checking unrelated pad");
                maze.Note(40,Feature.Empty,maze.points[40],.04);
                guide.Drive(maze.points[39],90,Phase.Collect,1,.4,new V());
                Require(guide.goal==41&&guide.Path.Count>0&&maze.red<0,"ID only permits an adjacent inspection");
                maze.red=42;
                guide.Drive(maze.points[40],90,Phase.Collect,1,.4,new V());
                Require(guide.goal==42,"confirmed pulse should authorize approach");
            }
            foreach(var kind in new[]{Feature.Beacon,Feature.Unknown,Feature.White,Feature.Empty}){
                var lane=new Survey(.25);
                for(int k=0;k<90;k++)if(k!=41&&k!=42)
                    lane.Note(k,k==39||k==40?Feature.Empty:Feature.White,lane.points[k],0);
                var planner=new Navigator(lane,true);
                planner.Drive(lane.points[39],90,Phase.Explore,0,.4,new V());
                Require(planner.goal==40,"approach nearest observation position");
                if(kind!=Feature.Unknown)lane.Note(41,kind,lane.points[41],.04);
                planner.Drive(lane.points[39]+new V(.12,0),90,Phase.Explore,0,.4,new V());
                bool mayContinue=kind==Feature.Beacon||kind==Feature.Empty;
                Require(planner.goal==(mayContinue?41:40)&&planner.extensions==(mayContinue?1:0),
                        "only extend into a measured, traversable cell");
            }
            foreach(bool lit in new[]{false,true})
            foreach(int dark in new[]{0,1,2}){
                var corridor=new Survey(.25);
                for(int j=0;j<90;j++)
                    corridor.Note(j,j==38||j==42||j==39||dark==2&&j==40?Feature.Beacon:Feature.Empty,corridor.points[j],0);
                corridor.red=lit?42:-1;corridor.ids[42]=corridor.expected=3;
                var plan=new Navigator(corridor,true);
                plan.Contact(true);
                if(dark==1)plan.Contact(false);
                plan.Drive(corridor.points[38],90,Phase.Collect,1,.4,new V());
                Require(plan.transitPlans==(dark==0?1:0),"single dark shortcut only when unused");
                if(dark==0)Require(plan.goal==(lit?42:41),"target pulse required even with a shortcut");
                if(dark==1){
                    plan.Stop();plan.Drive(corridor.points[38],90,Phase.Collect,1,.4,new V());
                    Require(plan.DarkUsed&&plan.transitPlans==0,"stop/replan must not reset dark allowance");
                    plan.Contact(true);plan.Stop();plan.Drive(corridor.points[38],90,Phase.Collect,2,.4,new V());
                    Require(plan.transitPlans==1,"next light restores allowance");
                }
            }
            var track=new VisionPilot(.25){localized=true,stage=Phase.Collect};
            track.map.Note(38,Feature.Beacon,track.map.points[38],0);
            track.map.Note(40,Feature.Beacon,track.map.points[40],0);
            track.pose=track.map.points[38];track.trail.Add(track.pose);
            for(int k=0;k<3;k++)track.Motion(new long[4],0,.01);
            Require(track.nav.darkEntries==1&&track.nav.DarkUsed,"estimated dark entry edge");
            track.map.red=40;track.pose=track.map.points[40];track.Motion(new long[4],0,.01);
            Require(!track.nav.DarkUsed&&track.accepted==1,"confirmed crossing restores allowance");
            Console.WriteLine("PASS one dark transit, occupied interval, multiple obstacles and confirmed reset");
            // A diagonal clear at the trigger can clip a stone during deceleration.
            var turnMap=new Survey(.25);
            for(int k=0;k<90;k++)
                turnMap.Note(k,k==49?Feature.White:k==50||k==74?Feature.Beacon:Feature.Empty,turnMap.points[k],0);
            var turnPlan=new Navigator(turnMap,true);
            var trigger=new V(.314,.134);
            Require(turnPlan.Clear(trigger,turnMap.points[75],50,75,true)&&
                !turnPlan.Clear(turnMap.points[50],turnMap.points[75],50,75,true),"turn clearance fixture");
            turnMap.red=50;turnMap.ids[74]=1;
            turnPlan.Drive(turnMap.points[51],-90,Phase.Collect,0,.4,new V());
            turnMap.red=-1;turnMap.expected=1;
            turnPlan.Drive(trigger,-90,Phase.Collect,1,.4,new V());
            Require(turnPlan.goal!=75,"depart must allow for coasting before the turn");
            Console.WriteLine("PASS directed discovery, ambiguous ID, pulse gate and safe exploration extensions");
        }
        var odom=new VisionPilot(.25){wheelScale=.997};
        odom.Motion(new long[]{100,-100,100,-100},0,.01);
        Require(Math.Abs(odom.heading-100*360*.03*.997/(1024*.143))<1e-6,"wheel yaw");
        using(var camera=Array.IndexOf(args,"--loongcv")>=0?new LoongCamera{log=Console.WriteLine}:null){
            if(camera!=null){
                Console.WriteLine("CV_REPLAY_READY");
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!camera.Ready()){
                    Require(timer.Elapsed.TotalSeconds<30,"guest timeout");
                    System.Threading.Thread.Sleep(20);
                }
            }
            bool stress=Array.IndexOf(args,"--stress")>=0;
            foreach(string scene in stress?new[]{"dim","bright","blur"}:new[]{"offset"}){
                double gain=scene=="dim"?.50:scene=="bright"?1.55:1;
                int ok=0,wrong=0,miss=0;
                foreach(string name in new[]{"red","last"}){
                    bool red=name=="red";
                    int j=red?56:34;
                    var prefix="Logs/"+name;
                    var pixels=File.ReadAllBytes(prefix+(stress?"-"+scene+"0":"")+".rgb");
                    var next=stress?File.ReadAllBytes(prefix+"-"+scene+"1.rgb"):pixels;
                    var pilot=new VisionPilot(.25){localized=true,remote=camera};
                    pilot.map.Note(j,Feature.Beacon,pilot.map.points[j],0);
                    var center=red?new V(-.4999795848,.5745198057):new V(.4838236537,-.1501020389);
                    var ir=new double[8];
                    ir[2]=1;
                    double pan=red?540.0338:849.6609;
                    Action<byte[]> frame=img=>pilot.Frame(img,640,.14,22,62,gain,0,.2,true,pan,ir);
                    for(int x=-5;x<=5;x++)for(int z=-5;z<=5;z++){
                        pilot.pose=center+new V(x*.0005,z*.0005);
                        frame(null);
                        double before=pilot.readAt;
                        pilot.Drive(.04,2.5);frame(pixels);
                        Require(pilot.readAt==before,"single frame should not confirm");
                        pilot.Drive(.04,2.5);frame(next);
                        if(pilot.readAt==before)miss++;
                        else if(pilot.readNode!=j||pilot.readDigit!=(red?6:0))wrong++;
                        else ok++;
                    }
                }
                Console.WriteLine((camera==null?"C#":"LA464")+" "+scene+" cases correct="+ok+" rejected="+miss+" wrong="+wrong);
                Require(wrong==0&&ok>=230,scene+" recognition");
            }
            Console.WriteLine("PASS wheel heading, observation retry, two frame confirmation and digit offsets");
        }
    }
}
