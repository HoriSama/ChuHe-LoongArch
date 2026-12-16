using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Linq;
using ChuHe;

// Offline test fixture. No connection to either camera driver or the guest.
class StressGeometry {
    static void Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        string root=args[0];
        using(var log=new StreamWriter(Path.Combine(root,"geometry.csv"),false,Encoding.UTF8){AutoFlush=true}){
            log.WriteLine("map,king,status,phase,elapsed,pressed,collisions,violations,score,dark");
            foreach(string id in File.ReadAllLines(Path.Combine(root,"maps.txt"))){
                string control=Environment.GetEnvironmentVariable("CHUHE_TEST_CONTROL");
                if(control!=null){
                    while(File.Exists(control+".pause")&&!File.Exists(control+".stop"))System.Threading.Thread.Sleep(100);
                    if(File.Exists(control+".stop"))break;
                }
                bool special=id.StartsWith("A");
                int seed=int.Parse(id.TrimStart('A'));
                Trial t=null;
                var path=new StringBuilder();
                string problem="";
                int king=-1;
                try{
                    var cfg=new Setup{seed=seed};
                    cfg.field.kingA=special;
                    t=new Trial(cfg){batchRun=true};
                    t.FullDraw(seed);
                    var s=t.s;
                    king=t.survey.Index(s.stones[0].pos);
                    if(t.MapId!=id||s.stones.Length!=18||s.discs.Length!=6||t.layoutError!=""||
                       s.stones.Select(x=>t.survey.Index(x.pos)).Concat(s.discs.Select(x=>t.survey.Index(x.pos)))
                        .Concat(new[]{t.survey.Index(s.car)}).Distinct().Count()!=25)
                        throw new Exception("invalid layout");
                    int pattern=seed%6,dir=seed%12<6?9:-9;
                    int expected=special?(dir>0?4:85)+(pattern>=2?dir:0):4;
                    if(king!=expected||!s.stones[0].royal)throw new Exception("unexpected king");
                    if(special&&pattern!=2){
                        int radius=pattern==1||pattern==5?1:0;
                        for(int dx=-radius;dx<=radius;dx++)
                            if(!t.blocked[king+dir+dx]||(pattern>=4&&!t.blocked[king-dir+dx]))
                                throw new Exception("missing guard");
                    }
                    t.mode=Mode.Demo;
                    path.AppendLine("time,phase,x,z,pan,goal,action,visited,pressed,dark,collisions,violations");
                    for(int i=0;i<9000&&s.phase!=Phase.Done;i++){
                        t.Tick();
                        if(control!=null&&(i%1500==0||s.phase==Phase.Done))TestPreview.Send(t);
                        if(i%25==0||s.phase==Phase.Done)
                            path.AppendLine($"{s.clock:F2},{s.phase},{s.car.x:F4},{s.car.z:F4},{s.pan:F1},{t.nav.goal},{t.nav.action},{s.visited},{s.index},{s.dark},{s.collisions},{s.violations}");
                    }
                    if(s.phase!=Phase.Done)problem="timeout";
                    else if(s.visited!=6||s.index!=6)problem="incomplete";
                    else if(s.T2+s.T3+s.T4>0||s.darkBefore.Any(x=>x>1))problem="penalty";
                    else if(s.darkBefore.Count!=6||s.darkBefore.Sum()+s.dark!=s.darkTotal)problem="dark-count";
                }catch(Exception ex){problem="exception";path.AppendLine(ex.ToString());}
                if(problem!=""){
                    string dir=Path.Combine(root,"failures","geometry",id);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir,"trace.csv"),path.ToString());
                    if(t?.s?.stones!=null&&t.survey!=null)File.WriteAllText(Path.Combine(dir,"layout.txt"),
                        "map="+id+"\nking="+king+"\nstones="+string.Join(" ",t.s.stones.Select(p=>t.survey.Index(p.home)))+
                        "\nbeacons="+string.Join(" ",t.s.discs.Select(p=>t.survey.Index(p.pos)+"="+p.id)));
                }
                var a=t?.s;
                log.WriteLine($"{id},{king},{(problem==""?"done":problem)},{a?.phase},{a?.clock:F2},{a?.index},{a?.collisions},{a?.violations},{a?.Score:F2},{a?.darkTotal}");
            }
        }
    }
}
