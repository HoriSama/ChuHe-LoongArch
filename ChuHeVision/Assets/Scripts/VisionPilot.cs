using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    // Sensor-only driver. The frame boundary accepts RGB8, eight IR amplitudes,
    // relative pan, signed wheel pulses and gyro. No scene or referee reference.
    public sealed class VisionPilot
    {
        public readonly Survey map;
        public readonly Navigator nav;
        public readonly List<V> trail=new List<V>();
        public V pose,command;
        public double heading,pan,speed,panRate;
        public int accepted,visited;
        public bool localized;
        public Phase stage;
        public double CameraYaw=>heading+pan;
        readonly double cell;
        readonly double[] scores=new double[3];
        readonly int[] stations={10,13,16};
        readonly long[] previous=new long[4];
        double time,lastFrame=-1,sweep,irPeak;
        V bearing;
        int goodFrames,values,zeroCount,zeroNode=-1,underCar=-1;
        public VisionPilot(double pitchMetres){
            cell=pitchMetres;map=new Survey(cell){surface=new FogSurface(cell)};
            nav=new Navigator(map);nav.action="扫描发车位";
        }
        public void Motion(long[] ticks,double gyro,double dt){
            heading+=gyro*dt;
            double a=ticks[0]-previous[0],b=ticks[1]-previous[1],c=ticks[2]-previous[2],d=ticks[3]-previous[3];
            Array.Copy(ticks,previous,4);
            V delta=new V(-a+b+c-d,a+b+c+d).Rot(heading-gyro*dt*.5)*(2*PI*.03/4096);
            speed=delta.Length/dt;
            if(!localized)return;
            pose+=delta;map.distance+=delta.Length;
            if((pose-trail[trail.Count-1]).Length>.024)trail.Add(pose);
            if(stage==Phase.Push&&map.king>=0&&Abs(pose.x)<.05&&
               pose.z*Sign(map.points[map.king].z)>4.5*cell+.05)stage=Phase.Exit;
            int j=map.Index(pose),lastUnder=underCar;underCar=-1;
            if(j<0||map.kind[j]!=Feature.Beacon)return;
            V offset=(map.points[j]-pose).Rot(-heading);
            if(offset.Length<.052&&!map.crossed[j]){
                map.crossed[j]=true;visited++;map.changes.Add(j+"=crossed");
            }
            // Estimate first overlap from the measured travel, chassis footprint
            // and calibrated aperture offsets. Do this before processing a new
            // frame, as the next light can already be visible in the same frame.
            bool overlap=Abs(offset.x)<.070+.023&&Abs(offset.z)<.087+.018;
            if(overlap)underCar=j;
            // A flash may be acquired along an existing exploration route.
            // Count that crossing too, even when it was not our original goal.
            if(overlap&&lastUnder!=j&&stage==Phase.Collect&&map.red==j){
                bool last=map.nextDigit==0;
                map.AdvanceLamp();accepted++;
                if(last)stage=Phase.Push;
            }
        }
        public void Drive(double dt,double flashHz){
            time+=dt;command=new V();panRate=0;
            if(lastFrame<0||time-lastFrame>.32){nav.action="等待图像";return;}
            if(!localized){
                nav.action="扫描发车位";
                panRate=125;sweep+=panRate*dt;
                if(sweep>=360&&goodFrames>=8&&values>100){
                    int best=0;
                    for(int i=1;i<3;i++)if(scores[i]>scores[best])best=i;
                    double gap=double.MaxValue;
                    for(int i=0;i<3;i++)if(i!=best)gap=Min(gap,scores[best]-scores[i]);
                    if(gap<5){nav.action="定位待确认";return;}
                    int start=stations[best];
                    pose=map.points[start];trail.Add(pose);localized=true;
                    Mark(start,Feature.Empty);
                    nav.action="定位完成";
                }
                return;
            }
            // A random first light may be completely hidden, including its IR.
            // With the entire grid classified and all detected plates visited,
            // move between viewpoints to look for a pulse rather than spinning.
            if(stage==Phase.Explore&&map.known==map.kind.Length&&map.pads>0&&visited==map.pads)
                stage=Phase.Collect;
            nav.Drive(pose,CameraYaw,stage,accepted,1/flashHz,bearing);
            command=nav.velocity.Rot(-heading);panRate=nav.turn;
        }
        void Mark(int j,Feature kind,bool pulse=false){
            if(map.kind[j]==Feature.Unknown)map.surface.RevealNode(map.points[j],cell);
            map.Note(j,kind,map.points[j],time,pulse);
        }
        byte[] rgb;
        V eye,front,right;
        double h,cp,sp,focal,warp,exposure,diameter;
        int width,height;
        int Pixel(V p,double y){
            V v=p-eye;double f=V.Dot(front,v),dy=h-y,z=cp*f+sp*dy;
            if(z<.012)return -1;
            double a=V.Dot(right,v)/z,b=(cp*dy-sp*f)/z,scale=focal;
            if(warp!=0){
                double k=warp*(a*a+b*b),u=1;
                for(int i=0;i<6;i++)u-=(u+k*u*u*u-1)/Max(.25,1+3*k*u*u);
                scale*=u;
            }
            int x=(int)Floor(width*.5+scale*a),r=(int)Floor(height*.5+scale*b);
            return x<1||x>=width-1||r<1||r>=height-1?-1:3*(r*width+x);
        }
        // Classify printed blue, white paint, dark plastic, studio floor and red.
        enum Ink { None,Blue,White,Dark,Grey,Red,Other }
        Ink At(V p,double y=0){
            int i=Pixel(p,y);if(i<0)return Ink.None;
            double r=rgb[i]/exposure,g=rgb[i+1]/exposure,b=rgb[i+2]/exposure;
            if(r>100&&r-Max(g,b)>45)return Ink.Red;
            if(b>r*1.65&&b>39&&g>r*1.25)return Ink.Blue;
            if(Max(r,Max(g,b))<75)return Ink.Dark;
            if(Min(r,Min(g,b))>Min(152,235/exposure)&&Abs(r-b)<40)return Ink.White;
            if(r>=83&&r<128&&Abs(b-r)<26)return Ink.Grey;
            return Ink.Other;
        }
        // Match samples of the actual printed floor against the three public
        // launch marks. Ignore white obstructions and do not infer object layout.
        void Locate(){
            for(int i=-16;i<=16;i++)for(int k=4;k<28;k++){
                V q=front*(.05*k)+right*(.041*i);
                Ink color=At(q);
                if(color!=Ink.Grey&&color!=Ink.Blue)continue;
                values++;
                for(int a=0;a<3;a++){
                    V p=map.points[stations[a]]+q;
                    bool inside=Abs(p.x)<Max(1,4*cell+.14)&&Abs(p.z)<4.5*cell+.14;
                    scores[a]+=inside==(color==Ink.Blue)?1:-1;
                }
            }
            for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2)
                for(double a=.13;a<cell-.025;a+=.012){
                    Ink color=At(new V(a*i,a*j));
                    if(color==Ink.White) scores[1]+=.45;
                    if(color==Ink.Blue)scores[1]-=.65;
                }
            goodFrames++;
        }
        static readonly int[] masks={63,6,91,79,102,109,125,7,127,111};
        static readonly int[] sx={65,106,106,65,24,24,65},sy={28,64,136,172,136,64,100};
        int Digit(V p){
            if((p-eye).Length>Min(.43,.31*Sqrt(width/320.0)))return -1;
            int mask=0;
            for(int k=0;k<7;k++){
                bool horiz=k==0||k==3||k==6;
                int hot=0;
                for(int n=-2;n<=2;n++){
                    V q=p+new V((sx[k]-65+(horiz?n*9:0))*.0002,(100-sy[k]-(horiz?0:n*8))*.0002);
                    int i=Pixel(q,.0095);if(i<0)return -1;
                    int r=rgb[i],b=Max(rgb[i+1],rgb[i+2]);
                    if(r>Min(170,125*exposure)&&r-b>Min(100,75*exposure))hot++;
                }
                if(hot>=3)mask|=1<<k;
            }
            return Array.IndexOf(masks,mask);
        }
        void Observe(int j){
            V p=map.points[j],delta=p-eye;
            double range=delta.Length;
            if(range<.10||range>.62||V.Dot(front,delta)<range*.78)return;
            bool known=map.kind[j]!=Feature.Unknown;
            if(known&&map.kind[j]!=Feature.Beacon)return;
            // Cabinet and holes distinguish a beacon from a white intersection.
            int dark=0,lit=0,white=0,blue=0;
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++){
                var k=At(p+new V(.008*a,.013*b),.0095);
                if(k==Ink.Dark||k==Ink.Red)dark++;
            }
            for(int k=0;k<12;k++){
                V dir=new V(0,1).Rot(k*30);
                Ink q=At(p+dir*(diameter*.305),.0085);
                if(q==Ink.Red)lit++;
                if(q==Ink.White)white++;
                if(At(p+dir*.060)==Ink.Blue)blue++;
            }
            // A king occluding a white piece can also make a dark centre.
            // Require emissive strokes inside the bezel, not a silhouette alone.
            int strokes=0;
            if(!known&&dark>=5&&lit+white>=6){
                for(int a=-5;a<=5;a++)for(int b=-9;b<=9;b++){
                    if(At(p+new V(.002*a,.002*b),.0095)==Ink.Red)strokes++;
                }
            }
            if(known||strokes>=3&&lit+white>=7){
                if(lit+white<3||dark<2)return;
                bool red=lit>=2;
                if(red&&map.red>=0&&map.red!=j)map.AdvanceLamp();
                Mark(j,Feature.Beacon,red);
                if(red&&stage==Phase.Explore)stage=Phase.Collect;
                int digit=Digit(p);
                if(stage==Phase.Explore||stage==Phase.Collect&&map.red==j)
                    map.ReadDigit(j,digit,stage==Phase.Explore,showNext);
                // If the approach missed the final digit, re-read the reset
                // display after leaving the plate. Darkness alone is insufficient.
                if(stage==Phase.Collect&&map.red<0&&accepted>0&&irPeak<.055&&digit==0){
                    if(zeroNode!=j){zeroNode=j;zeroCount=0;}
                    if(++zeroCount>=3){stage=Phase.Push;map.changes.Add(j+"=end");}
                }else if(zeroNode==j)zeroCount=0;
                return;
            }
            if(At(p)==Ink.White&&blue>=3&&dark<=1&&white<10){
                Mark(j,Feature.Empty);return;
            }
            // Only commit a cylinder at a directly adjacent intersection.
            // Its face must cover a broad horizontal band around camera height.
            int here=map.Index(pose);
            if(here<0||(pose-map.points[here]).Length>.025||(p-pose).Length>cell+.028||
               V.Dot(front,delta)<range*.952)return;
            int pale=0,black=0,total=0;
            V lateral=new V(delta.z,-delta.x).Unit;
            for(int a=-3;a<=3;a++)for(int b=0;b<3;b++){
                Ink sample=At(p+lateral*(a*.026),h-range*(.04+b*.11));
                if(sample==Ink.None)continue;
                total++;if(sample==Ink.White)pale++;if(sample==Ink.Dark)black++;
            }
            if(total>=10&&(black>=total*.90||pale>=total*.90))
                Mark(j,black>pale?Feature.Black:Feature.White);
        }
        bool showNext;
        public void Frame(byte[] image,int w,double cameraHeight,double pitch,double vfov,double gain,double k1,
                          double discSize,bool nextMode,double relativePan,double[] ir){
            width=w;height=w*3/4;h=cameraHeight;exposure=gain;warp=k1;diameter=discSize;showNext=nextMode;
            if(image==null||image.Length!=width*height*3)return;
            int lo=255,hi=0;
            for(int i=0;i<image.Length;i+=213){lo=Min(lo,image[i]);hi=Max(hi,image[i]);}
            if(hi<4){
                Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);
                lastFrame=-1;return;
            }
            lastFrame=time;pan=relativePan;
            front=new V(0,1).Rot(CameraYaw);right=new V(front.z,-front.x);eye=pose+front*.073;
            cp=Cos(pitch*V.Rad);sp=Sin(pitch*V.Rad);focal=height*.5/Tan(vfov*V.Rad*.5);
            rgb=image;
            Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);
            if(!localized){if(hi-lo>25)Locate();rgb=null;return;}
            bearing=new V();irPeak=0;
            for(int i=0;i<8;i++){bearing+=new V(0,ir[i]).Rot(heading+i*45);irPeak=Max(irPeak,ir[i]);}
            bearing=bearing/Max(.04,bearing.Length);
            if(stage==Phase.Explore&&irPeak>.065)stage=Phase.Collect;
            for(int j=0;j<90;j++)Observe(j);
            rgb=null;
        }
    }
}
