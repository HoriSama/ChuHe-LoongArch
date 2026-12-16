using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    public struct Point3
    {
        public V pos;
        public double u,v;
        public int color;
        public Point3(V p,int c,double u,double v){pos=p;color=c;this.u=u;this.v=v;}
    }
    public class Part
    {
        public string group,name,texture;
        public V at;
        public double yaw,roll;
        public V pivot;
        public V Local(V pos){
            if(kind!=7)return pos;
            V v=pos-pivot;double a=roll*V.Rad;
            return pivot+new V(v.x,v.y*Cos(a)-v.z*Sin(a),v.z*Cos(a)+v.y*Sin(a));
        }
        public int kind,index;
        public List<Point3> verts=new List<Point3>();
        public List<int> tris=new List<int>();
        public static readonly V X=new V(1,0),Y=new V(0,1,0),Z=new V(0,1);
        public const int White=0xffffff;
        public static int Tint(int c,double f)=>(Min(255,(int)((c>>16)*f))<<16)|(Min(255,(int)(((c>>8)&255)*f))<<8)|Min(255,(int)((c&255)*f));
        void Quad(V a,V b,V c,V d,int color){
            int n=verts.Count;
            verts.Add(new Point3(a,color,0,0));verts.Add(new Point3(b,color,0,1));verts.Add(new Point3(c,color,1,1));verts.Add(new Point3(d,color,1,0));
            tris.Add(n);tris.Add(n+1);tris.Add(n+2);tris.Add(n);tris.Add(n+2);tris.Add(n+3);
        }
        public void Panel(V center,V right,V up,int color){
            V h=right*.5,v=up*.5;
            Quad(center-h-v,center-h+v,center+h+v,center+h-v,color);
        }
        public void Rect(V p,double w,double l,int color)=>Panel(p,X*w,Z*l,color);
        public void Box(V p,double w,double h,double l,int color){
            Panel(p+Y*(h/2),X*w,Z*l,color);Panel(p-Y*(h/2),X*w,Z*l,Tint(color,.62));
            Panel(p+X*(w/2),Z*l,Y*h,Tint(color,.78));Panel(p-X*(w/2),Z*l,Y*h,Tint(color,.93));
            Panel(p+Z*(l/2),X*w,Y*h,Tint(color,.84));Panel(p-Z*(l/2),X*w,Y*h,Tint(color,.91));
        }
        public void Circle(V center,double r,int color,int n=48){
            int k=verts.Count;verts.Add(new Point3(center,color,.5,.5));
            for(int i=0;i<=n;i++){
                V dir=Z.Rot(i*360.0/n);
                verts.Add(new Point3(center+dir*r,color,.5+dir.x*.5,.5+dir.z*.5));
                if(i>0){tris.Add(k);tris.Add(k+i);tris.Add(k+i+1);}
            }
        }
        public void Tube(V a,V b,double r1,double r2,int color,int n=32,bool cap=true){
            V axis=(b-a).Unit, side=V.Cross(axis,Abs(axis.y)>.92?Z:Y).Unit,up=V.Cross(axis,side);
            V prev=side;
            for(int i=1;i<=n;i++){
                V v=side*Cos(2*PI*i/n)+up*Sin(2*PI*i/n);
                double f=.835+.12*v.y-.105*v.x-.045*v.z+.035*Cos(4*PI*i/n);
                Quad(a+prev*r1,b+prev*r2,b+v*r2,a+v*r1,Tint(color,f));
                if(cap){Quad(a,a,a+prev*r1,a+v*r1,Tint(color,.85));Quad(b,b,b+prev*r2,b+v*r2,color);}
                prev=v;
            }
        }
        public void Rod(V a,V b,double r,int color,int n=12)=>Tube(a,b,r,r,color,n,true);
        public void Profile(double y0,double y1,double r0,double r1,int color)=>Tube(Y*y0,Y*y1,r0,r1,color,56,false);
    }
    public class World
    {
        public List<Part> parts=new List<Part>();
        public Trial sim;
        public int seed;
        const int white=0xffffff;
        static V X=Part.X,Y=Part.Y,Z=Part.Z;
        Part Add(string group,string name,string texture="",int kind=0,int index=0){
            Part p=new Part{group=group,name=name,texture=texture,kind=kind,index=index};parts.Add(p);return p;
        }
        public World(Trial t){
            sim=t;seed=t.cfg.seed;Board();
            for(int i=0;i<t.s.stones.Length;i++)Stone(i);
            for(int i=0;i<t.s.discs.Length;i++)Beacon(i);
            Car();Sync();
        }
        public void Sync(){
            State s=sim.s;
            foreach(Part p in parts){
                if(p.kind==1)p.at=s.stones[p.index].pos;
                if(p.kind>=2&&p.kind<=4){
                    p.at=s.discs[p.index].pos;
                    if(p.name=="Spill"&&!sim.Red(p.index))p.at-=Y*.05;
                    if(p.kind==3)p.texture=sim.Red(p.index)?"dome1":"dome0";
                    if(p.kind==4)p.texture="led"+sim.Display(p.index);
                }
                if(p.kind>=5){
                    p.at=s.car;p.yaw=s.heading;
                    if(p.kind==6){p.at+=Y*sim.cfg.height;p.yaw=s.cameraHeading;}
                    if(p.kind==8)p.yaw=s.cameraHeading;
                    if(p.kind==7)p.roll=s.distance[p.index]/Trial.Wheel/V.Rad%360;
                }
            }
        }
        void Board(){
            double e=sim.cfg.cell,w=sim.EdgeX,d=sim.EdgeZ;
            const int mat=0x1d405b,ink=0xebf1eb;
            var room=Add("01 Arena","Studio floor");
            room.Rect(Y*(-.002),14,14,0x666e73);
            for(int i=-5;i<=5;i++){
                room.Rect(new V(i,-.001,0),.003,12,0x545b61);room.Rect(new V(0,-.001,i),12,.003,0x545b61);
            }
            room.Box(new V(0,1,4),12,2,.05,0x979fa3);
            room.Box(new V(0,1,-4),12,2,.05,0x979fa3);
            room.Box(new V(4,1,0),.05,2,8,0x92989c);room.Box(new V(-4,1,0),.05,2,8,0xa8afb0);
            var p=Add("01 Arena","Mat and 20 mm grid");
            p.Rect(new V(),w*2,d*2,mat);
            for(int i=0;i<10;i++)p.Rect(sim.Node(i*9+4)+Y*.00013,8*e+.02,.02,ink);
            for(int i=0;i<9;i++){
                if(i==0||i==8)p.Rect(new V((i-4)*e,.00017,0),.02,9*e+.02,ink);
                else for(int j=-1;j<2;j+=2)p.Rect(new V((i-4)*e,.00017,j*2.5*e),.02,4*e,ink);
            }
            for(int j=-1;j<=1;j+=2){
                V mid=new V(0,.00021,j*3.5*e);
                foreach(int k in new[]{-1,1})p.Panel(mid,new V(1,k).Unit*(2*Sqrt(2)*e),new V(-k,1).Unit*.02,ink);
            }
            Add("01 Arena","Chu river","river").Rect(Y*.0001,8*e-.022,e-.021,white);
        }
        void Stone(int i){
            bool royal=sim.s.stones[i].royal;
            string g="02 Stones/"+(royal?(sim.TargetNorth?"Jiang":"Shuai"):"Piece "+i);
            int paint=royal?0x101010:white;
            var p=Add(g,"Plain cylinder 200 x 200 mm","",1,i);
            p.Profile(.0004,.004,.097,.1,Part.Tint(paint,.72));
            p.Profile(.004,.011,.1,.1,Part.Tint(paint,.93));
            p.Profile(.011,.193,.1,.1,paint);
            p.Profile(.193,.198,.1,.099,paint);
            p.Profile(.198,.2,.099,.096,paint);
            p.Circle(Y*.2,.0961,paint,56);
            Add(g,"Contact","shade",1,i).Rect(new V(.012,.00032,.008),.298,.30,white);
        }
        void Beacon(int i){
            string g="03 Beacons/Station "+(i+1);
            double r=sim.cfg.discDiameter/2;
            Add(g,"Spill","spill",2,i).Rect(Y*.00028,r*4.2,r*4.2,white);
            var p=Add(g,"Diffuser","dome0",3,i);
            int n=64;
            // Piecewise spherical cap. Edge 0.7 mm, central plateau 9 mm.
            for(int k=0;k<=6;k++){
                double f=k/6.0,h=.009-.0083*Pow(Max(0,(f-.53)/.47),1.6);
                for(int j=0;j<=n;j++){
                    V q=Z.Rot(360.0*j/n)*f;
                    int a=p.verts.Count;
                    p.verts.Add(new Point3(q*r+Y*h,white,.5+.5*q.x,.5+.5*q.z));
                    if(j>0&&k>0)p.tris.AddRange(new[]{a-n-2,a-1,a,a-n-2,a,a-n-1});
                }
            }
            p=Add(g,"Four optical triggers","",2,i);
            foreach(V v in Trial.Eyes){
                p.Circle(v+Y*.0091,.0075,0x666e70,24);
                p.Circle(v+Y*.0092,.0063,0x202532,24);
                p.Circle(v+Y*.0093,.003,0x484451,16);
            }
            Add(g,"Seven segment 26 x 40 mm","led0",4,i).Rect(Y*.0095,.026,.040,white);
        }
        void Car(){
            const string g="04 Mecanum";
            const int dark=0x182636,brass=0xe2ac54,cyan=0x12c5af,steel=0x9eaeba,black=0x12171c;
            var p=Add(g,"Chassis","",5);
            p.Box(Y*.035,.124,.006,.18,dark);p.Box(Y*.067,.121,.004,.175,0x116f68);
            p.Box(new V(0,.038,.094),.138,.018,.01,brass);
            p.Box(new V(0,.038,-.094),.138,.018,.01,dark);
            p.Box(new V(0,.052,-.029),.084,.024,.084,0x294157);
            for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2){
                double x=i*.054,z=j*.076;
                p.Rod(new V(x,.036,z),new V(x,.073,z),.0035,brass);
                p.Rod(new V(x,.073,z),new V(x,.074,z),.004,steel);
                p.Box(new V(i*.041,.043,j*.061),.032,.024,.026,steel);
                Wheel(i,j);
            }
            p.Box(new V(0,.072,-.021),.042,.007,.039,black);
            for(int i=-4;i<=4;i++)for(int j=-1;j<=1;j+=2){
                p.Box(new V(i*.004,.071,-.021+j*.022),.002,.003,.006,steel);
                p.Box(new V(j*.043,.071,i*.005-.022),.006,.005,.003,brass);
            }
            var body=p;
            p=Add(g,"Camera support","",8);
            for(int i=-1;i<=1;i+=2){
                p.Box(new V(.029*i,.106,.058),.006,.08,.008,dark);
                p.Box(new V(.029*i,.106,.053),.002,.079,.002,steel);
                p.Box(new V(.030*i,.075,.058),.011,.016,.014,brass);
                p.Box(new V(.025*i,.073,.03),.03,.004,.009,cyan);
            }
            p=body;
            for(int i=0;i<8;i++){
                V dir=Z.Rot(i*45);V a=dir*(i%2==1?.089:i%4==0?.086:.058)+Y*.078;
                V baseAt=a-dir*.008;
                p.Box(baseAt-Y*.005,.012,.011,.012,dark);
                p.Box(baseAt-Y*.01,.014,.002,.014,steel);
                p.Rod(a-dir*.009,a,.006,black);p.Rod(a,a+dir*.001,.004,0x5a669d);
            }
            p.Box(new V(0,.072,-.060),.067,.006,.017,dark);
            for(int j=-4;j<=4;j++)p.Box(new V(j*.006,.076,-.06),.002,.005,.003,brass);
            for(int j=0;j<3;j++)p.Box(new V(-.042+j*.007,.072,-.073),.004,.004,.003,j==0?0xff6444:cyan);
            p=Add(g,"RGB camera","",6);
            p.Box(new V(0,0,.051),.035,.019,.006,0x20776b);
            p.Box(new V(0,0,.047),.017,.014,.003,black);
            for(int j=-1;j<=1;j+=2) p.Rod(new V(j*.029,0,.053),new V(j*.029,0,.046),.003,brass);
            p.Box(new V(0,0,.058),.066,.026,.009,0x273443);
            p.Box(new V(0,0,.064),.025,.024,.006,dark);
            p.Rod(new V(0,0,.067),new V(0,0,.072),.010,black,24);
            p.Rod(new V(0,0,.072),new V(0,0,.0728),.007,0x355366,24);
            Add(g,"Contact","shade",5).Rect(Y*.0004,.255,.273,white);
        }
        void Wheel(int side,int end){
            var p=Add("04 Mecanum",(end==1?"Front":"Rear")+(side<0?" L":" R"),"",7,(end>0?0:2)+(side<0?0:1));
            V c=new V(side*.072,.030,end*.071);
            p.pivot=c;p.Rod(c-X*.009,c+X*.009,.022,0x29313e,24);
            p.Rod(c-X*.011,c+X*.011,.011,0xe6ac4b,18);
            for(int i=0;i<10;i++){
                V normal=new V(0,Cos(i*PI/5),Sin(i*PI/5));
                V tangent=V.Cross(X,normal);
                V at=c+normal*.024;
                V delta=(X+tangent*(end*side))*.0079;
                p.Rod(at-delta,at+delta,.0056,0x30363c,8);
            }
        }
    }
}
