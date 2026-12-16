using System;
using ChuHe;

class PushChecks {
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Main(){
        Environment.SetEnvironmentVariable("CHUHE_KING","cycle");
        int runs=0;
        for(int seed=120;seed<360;seed++){
            var cfg=new Setup{seed=seed-1};
            if(seed>=240){cfg.field.pieces=32;cfg.field.beacons=9;}
            var t=new Trial(cfg){batchRun=true};
            t.FullDraw();
            int variant=seed%6,dir=seed%12<6?9:-9;
            int king=(dir>0?4:85)+(variant>=2?dir:0);
            Check((t.Node(king)-t.s.stones[0].pos).Length<.001,"king "+seed);
            int radius=variant==1||variant==5?1:0;
            for(int dx=-radius;dx<=radius;dx++){
                if(variant!=2)Check(t.blocked[king+dir+dx],"inner "+seed);
                if(variant>=4)Check(t.blocked[king-dir+dx],"outer "+seed);
            }
            Check(!t.blocked[t.survey.Index(t.s.car)],"start "+seed);
            // Isolate contact physics from perception with a completely observed fixture.
            t.s.phase=Phase.Push;t.mode=Mode.Demo;
            for(int j=0;j<90;j++)t.survey.Note(j,j==king?Feature.Black:t.blocked[j]?Feature.White:Feature.Empty,t.Node(j),0);
            for(int i=0;i<4000&&t.s.phase!=Phase.Done;i++)t.Tick();
            Check(t.s.phase==Phase.Done&&t.s.T3==0,"contact "+seed+" "+t.s.phase+" "+t.nav.action);
            runs++;
        }
        Console.WriteLine("PASS "+runs+" physical exits without stone penalties");
        var m=new Survey(.25);
        for(int j=0;j<90;j++)m.Note(j,j==13?Feature.Black:j==22||j==4||j==11?Feature.White:Feature.Empty,m.points[j],0);
        var n=new Navigator(m,true);
        n.Drive(m.points[12]+new V(0,.035),0,Phase.Push,6,.4,new V());
        Check(n.goal==12&&n.Path.Count==1,"align before contact");
        m.Note(16,Feature.Unknown,m.points[16],0);
        n=new Navigator(m,true);
        n.Drive(m.points[12],0,Phase.Push,6,.4,new V());
        Check(n.goal!=13&&n.action!="横推黑将出界","no unobserved push");
        m.Note(16,Feature.White,m.points[16],0);
        n=new Navigator(m,true);
        n.Drive(m.points[12],0,Phase.Push,6,.4,new V());
        Check(n.velocity.Length==0&&n.goal!=13,"no blocked push");
        Console.WriteLine("PASS misalignment, unknown exit and blocked exit");
    }
}
