using System;
using static System.Math;
namespace ChuHe
{
    // The grey layer remembers pixels of ground seen along camera rays. It never
    // samples the live overhead image, so a hidden change cannot update the map.
    public sealed class FogSurface
    {
        public const int W=630,H=558;
        const double scale=H/Display.MapSize;
        const int grey=0xdce2e8;
        readonly byte[] ground=new byte[W*H*3],pixels=new byte[W*H*3];
        readonly bool[] revealed=new bool[W*H];
        readonly int[] paint=new int[W*H];
        public int Area{get;private set;}
        static int X(double p)=>(int)Round(W*.5+p*scale);
        static int Y(double p)=>(int)Round(H*.5-p*scale);
        static void Pixel(byte[] dst,int i,int color){
            int j=i*3;dst[j]=(byte)(color>>16);dst[j+1]=(byte)(color>>8);dst[j+2]=(byte)color;
        }
        public FogSurface(double e){
            for(int y=0;y<H;y++)for(int x=0;x<W;x++){
                double a=Abs((x-W*.5)/scale),b=Abs((y-H*.5)/scale);
                int i=y*W+x;
                bool horizontal=Abs(b-(Floor(b/e)+.5)*e)<.01;
                bool vertical=Abs(a-Round(a/e)*e)<.01&&(b>=.5*e||a>3.5*e);
                bool palace=Abs(Abs(b-3.5*e)-a)<.014&&a<e;
                int col=a>Max(1,4*e+.14)||b>4.5*e+.14?0x666e73:0x1d405b;
                if(a<=4*e+.01&&b<=4.5*e+.01&&(horizontal||vertical||palace))col=0xebf1eb;
                paint[i]=col;Pixel(ground,i,grey);
            }
        }
        public bool Seen(V p){
            int x=X(p.x),y=Y(p.z);return x>=0&&x<W&&y>=0&&y<H&&revealed[y*W+x];
        }
        public void Expose(V eye,V front,V right,double h,double sp,double cp,double tan,double aspect,Stone[] obstacles){
            // Cast closely spaced rays over the visible ground and terminate each at first contact.
            double near=Max(0,h*(cp-sp*tan)/(sp+cp*tan));
            double far=(1.65-h*sp)/cp;
            if(sp>cp*tan)far=Min(far,h*(cp+sp*tan)/(sp-cp*tan));
            double maxAngle=Atan(aspect*(cp+h*sp/Max(.001,near)));
            for(double a=-maxAngle;a<=maxAngle;a+=.005){
                double u=Sin(a),v=Cos(a);
                V ray=front*v+right*u;
                double end=Min(far/v,2.9);
                if(Abs(u)>aspect*cp*v)end=Min(end,aspect*h*sp/(Abs(u)-aspect*cp*v));
                for(int k=0;k<obstacles.Length;k++){
                    V b=obstacles[k].pos-eye;double t=V.Dot(b,ray);
                    double q=.01+t*t-V.Dot(b,b);
                    if(t>0&&q>=0)end=Min(end,t-Sqrt(q));
                }
                for(double t=near/v;t<end;t+=.008){
                    int x=X(eye.x+t*ray.x),y=Y(eye.z+t*ray.z);
                    if(x<1||x>=W-1||y<1||y>=H-1)continue;
                    int i=y*W+x;
                    for(int j=i-W;j<=i+W;j+=W)for(int k=j-1;k<=j+1;k++){
                        if(revealed[k])continue;
                        revealed[k]=true;Area++;Pixel(ground,k,paint[k]);
                    }
                }
            }
        }
        public void RevealNode(V p,double cell){
            int r=(int)Round(cell*scale*.5);
            for(int y=Max(0,Y(p.z)-r);y<=Min(H-1,Y(p.z)+r);y++)
            for(int x=Max(0,X(p.x)-r);x<=Min(W-1,X(p.x)+r);x++){
                int i=y*W+x;
                if(!revealed[i]){revealed[i]=true;Area++;Pixel(ground,i,paint[i]);}
            }
        }
        void Dot(V p,double r,int color){
            int cx=X(p.x),cy=Y(p.z),radius=(int)Round(r*scale);
            for(int y=Max(0,cy-radius);y<=Min(H-1,cy+radius);y++)for(int x=Max(0,cx-radius);x<=Min(W-1,cx+radius);x++){
                if((x-cx)*(x-cx)+(y-cy)*(y-cy)<=radius*radius)Pixel(pixels,y*W+x,color);
            }
        }
        // Operator display only. Never feed the referee's active lamp to Survey or Navigator.
        public byte[] Render(Trial t){
            if(t.Pure)return RenderVision(t.pilot,t.cfg.discDiameter);
            int target=t.s.Target;
            int active=target<0?-1:t.survey.Index(t.s.discs[target].pos);
            return Draw(t.survey,t.s.car,t.s.heading,t.cfg.discDiameter,active,t.Red(target));
        }
        public byte[] RenderVision(DriverView pilot,double diameter){
            if(!pilot.localized)return ground;
            int active=pilot.map.red;
            return Draw(pilot.map,pilot.pose,pilot.heading,diameter,active,active>=0&&pilot.map.pulse[active],pilot);
        }
        // Stroke in map pixels, using the same metric transform as the chassis.
        // Joined segments remain continuous at any GUI scale and letterbox offset.
        void Stroke(V from,V to,int color,int radius=2){
            int x=X(from.x),y=Y(from.z),dx=X(to.x)-x,dy=Y(to.z)-y;
            int steps=Max(1,Max(Abs(dx),Abs(dy)));
            for(int i=0;i<=steps;i++){
                int u=x+(int)Round(dx*(double)i/steps),v=y+(int)Round(dy*(double)i/steps);
                for(int a=-radius;a<=radius;a++)for(int b=-radius;b<=radius;b++)
                    if(a*a+b*b<=radius*radius&&(uint)(u+a)<W&&(uint)(v+b)<H)
                        Pixel(pixels,(v+b)*W+u+a,color);
            }
        }
        void Track(DriverView view){
            V last=view.trail.Count>0?view.trail[0]:view.pose;
            foreach(V point in view.trail){Stroke(last,point,0x2ad1ac);last=point;}
            Stroke(last,view.pose,0x2ad1ac);
            last=view.pose;
            foreach(V point in view.Route){Stroke(last,point,0xffb567);last=point;}
        }
        byte[] Draw(Survey map,V car,double heading,double diameter,int active,bool flash,DriverView view=null){
            Buffer.BlockCopy(ground,0,pixels,0,ground.Length);
            for(int j=0;j<90;j++){
                Feature k=map.kind[j];V p=map.objects[j];
                if(k==Feature.White||k==Feature.Black){
                    Dot(p,.10,k==Feature.Black?0x111216:0xb3bdc6);Dot(p,.094,k==Feature.Black?0x090a0c:0xffffff);
                }else if(k==Feature.Beacon){
                    double r=diameter*.5;
                    Dot(p,r,map.crossed[j]?0x2ad1ac:0x9b9786);Dot(p,r*.89,0xefeede);
                    if(active==j&&flash)foreach(V emitter in BeaconGeometry.Red)Dot(p+emitter,.014,0xff2318);
                    Dot(p,.006,0x343339);
                }
            }
            if(view!=null)Track(view);
            V front=new V(0,1).Rot(heading),right=new V(front.z,-front.x);
            for(int y=Max(0,Y(car.z)-26);y<=Min(H-1,Y(car.z)+26);y++)for(int x=Max(0,X(car.x)-26);x<=Min(W-1,X(car.x)+26);x++){
                V v=new V((x-X(car.x))/scale,(Y(car.z)-y)/scale);
                double a=Abs(V.Dot(right,v)),b=V.Dot(front,v);
                if(a<.084&&Abs(b)<.099)Pixel(pixels,y*W+x,a>.070?0x172435:b>.066?0x54ffdc:0x17576b);
            }
            Dot(car,.033,0x5feacf);Dot(car+front*.046,.015,0xfafcfb);
            if(view!=null){
                V tip=car+new V(0,.166).Rot(view.CameraYaw);
                for(int i=-1;i<=1;i+=2)Stroke(tip,car+new V(.043*i,.107).Rot(view.CameraYaw),0x56e8c3);
            }
            // Keep the status ring visible through the dark half-cycle and when
            // the chassis covers the plate. Never mark an undiscovered position.
            if(active>=0&&map.kind[active]==Feature.Beacon){
                V p=map.objects[active];int x=X(p.x),y=Y(p.z);
                int r=(int)Round(Max(.116,diameter*.5+.016)*scale);
                for(int dy=-r;dy<=r;dy++)for(int dx=-r;dx<=r;dx++){
                    int d=dx*dx+dy*dy;
                    if(d<=r*r&&d>=(r-3)*(r-3))Pixel(pixels,(y+dy)*W+x+dx,0xf33925);
                }
            }
            return pixels;
        }
    }
}
