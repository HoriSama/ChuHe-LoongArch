using System;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe
{
    // Only observations and estimates belong here. Both pilots present the
    // same view to the operator. The overhead camera has no reference here.
    public abstract class DriverView
    {
        public readonly Survey map;
        public readonly List<V> trail=new List<V>();
        public V pose;
        public double heading,pan;
        public int accepted,visited;
        public bool localized;
        public Phase stage;
        public double CameraYaw=>heading+pan;
        public abstract IReadOnlyList<V> Route {get;}
        public abstract string Action {get;}
        public abstract int Goal {get;}
        public int readNode=-1,readDigit=-1;
        public double readAt=-10;
        protected DriverView(double cell){map=new Survey(cell){surface=new FogSurface(cell)};}
        protected void Reading(int node,int digit,double time){
            if(digit<0||map.red>=0&&map.red!=node)return;
            readNode=node;readDigit=digit;readAt=time;
        }
    }

    // Sensor-only driver. No scene or referee reference.
    public sealed partial class VisionPilot : DriverView
    {
        public readonly Navigator nav;
        public override IReadOnlyList<V> Route=>nav.Path;
        public override string Action=>nav.action;
        public override int Goal=>nav.goal;
        public V command;
        public double speed,panRate;
        readonly double cell;
        readonly double[] scores=new double[3];
        readonly int[] stations={10,13,16};
        readonly long[] previous=new long[4];
        double time,lastFrame=-1,sweep,irPeak;
        V bearing;
        int goodFrames,values,zeroCount,zeroNode=-1,underCar=-1;
        public VisionPilot(double pitchMetres):base(pitchMetres){
            cell=pitchMetres;
            nav=new Navigator(map,true);nav.action="扫描发车位";
        }
        // Keep only the best static evidence from each octant during launch.
        // Replay it at the estimated launch node, without importing old flashes.
        readonly byte[][] opening=new byte[8][];
        readonly double[] openingPan=new double[8];
        bool replaying;
        void SaveView(byte[] pixels){
            int sector=(int)Round(pan/45);
            int k=(sector%8+8)%8;
            if(opening[k]!=null&&opening[k].Length==pixels.Length)return;
            if(Abs(pan-sector*45)>6)return;
            opening[k]=(byte[])pixels.Clone();openingPan[k]=pan;
        }
        void UseViews(){
            double current=pan;replaying=true;
            for(int k=0;k<opening.Length;k++){
                if(remote!=null&&remote.full){
                    if((openingMask&(1<<k))==0)continue;
                    if(remote.compareRgb){
                        rgb=opening[k];opening[k]=null;pan=openingPan[k];
                        front=new V(0,1).Rot(CameraYaw);right=new V(front.z,-front.x);eye=pose+front*.073;
                    }
                    ObserveRGB(k);continue;
                }
                rgb=opening[k];opening[k]=null;
                if(rgb==null||rgb.Length!=3*width*height)continue;
                pan=openingPan[k];
                front=new V(0,1).Rot(CameraYaw);right=new V(front.z,-front.x);eye=pose+front*.073;
                ObserveFrame();
            }
            replaying=false;pan=current;rgb=null;
            Array.Clear(map.visible,0,90);
        }
        public double wheelScale=1;
        V LocalMotion(long[] ticks,double gyro,double dt){
            double oldHeading=heading;
            double a=ticks[0]-previous[0],b=ticks[1]-previous[1],c=ticks[2]-previous[2],d=ticks[3]-previous[3];
            Array.Copy(ticks,previous,4);
            // Four wheel increments satisfy FL+FR = RL+RR. Reject a large
            // isolated counter discontinuity and rebase for the next sample.
            if(Abs(a+b-c-d)>64||Max(Max(Abs(a),Abs(b)),Max(Abs(c),Abs(d)))>2048){
                rejected++;a=b=c=d=0;if(armed)RequestRecovery("编码器跳变");
            }
            double scale=wheelScale*2*PI*Trial.Wheel/4096;
            double wheelDeg=(a-b+c-d)*scale/Trial.Lever/V.Rad;
            if(Abs(gyro)<=460)imuYaw+=(gyro-gyroBias)*dt;
            heading+=FuseTurn(wheelDeg,gyro,dt,a==0&&b==0&&c==0&&d==0);
            V delta=new V(-a+b+c-d,a+b+c+d).Rot((heading+oldHeading)*.5)*scale;
            speed=delta.Length/dt;
            return delta;
        }
        public void Motion(long[] ticks,double gyro,double dt){
            if(ticks==null||ticks.Length!=4||!(dt>0&&dt<=.25)){rejected++;return;}
            MonitorMotion();
            V delta=remote==null?LocalMotion(ticks,gyro,dt):RemoteMotion(ticks,gyro,dt);
            if(!localized)return;
            if(Recovering){
                rollingSpeed=rollingSpeed*.88+delta*(.12/dt);
                return;
            }
            if(remote==null){PredictError(delta.Length,dt);pose+=delta;}
            map.distance+=delta.Length;
            if(armed)Anchor();
            if(CheckingPose)return;
            if((pose-trail[trail.Count-1]).Length>.024)trail.Add(pose);
            if(remote==null)LocalContact();
            else ReceiveMap(remote.reply,152,-1);
            if(remote==null&&stage==Phase.Push&&nav.ReachedExit(pose))stage=Phase.Exit;
        }
        void LocalContact(){
            int j=map.Index(pose),lastUnder=underCar;underCar=-1;
            if(j<0||map.kind[j]!=Feature.Beacon)return;
            V offset=(map.points[j]-pose).Rot(-heading);
            if(offset.Length<.052&&!map.crossed[j]){
                map.crossed[j]=true;visited++;map.changes.Add(j+"=crossed");
            }
            // Estimate first overlap from the measured travel, chassis footprint
            // and calibrated aperture offsets. Do this before processing a new
            // frame, as the next light can already be visible in the same frame.
            bool overlap=Abs(offset.x)<.070+BeaconGeometry.TriggerXY&&Abs(offset.z)<.087+BeaconGeometry.TriggerXY;
            if(overlap)underCar=j;
            // A flash may be acquired along an existing exploration route.
            // Count that crossing too, even when it was not our original goal.
            if(overlap&&lastUnder!=j&&stage==Phase.Collect){
                nav.Contact(map.red==j);
                if(map.red!=j){map.changes.Add(j+"=dark");return;}
                bool last=map.nextDigit==0;
                map.AdvanceLamp();accepted++;
                if(last)stage=Phase.Push;
            }
        }
        public void Drive(double dt,double flashHz){
            time+=dt;command=new V();panRate=0;
            MonitorMotion();
            if(UseMission){MissionDrive(dt,flashHz);return;}
            if(lastFrame<0||time-lastFrame>.32){
                if(armed&&blindSince<0)blindSince=time;
                goodAfterLoss=0;nav.action="等待图像";return;
            }
            if(blindSince>=0){nav.action="确认图像";return;}
            if(CheckingPose){nav.action="核对位置";return;}
            if(RecoveryDrive(dt))return;
            if(!localized){
                nav.action="扫描发车位";
                panRate=214;sweep+=panRate*dt;
                if(sweep>=360){
                    int start;
                    {
                        if(goodFrames<8||values<=100)return;
                        int best=0;
                        for(int i=1;i<3;i++)if(scores[i]>scores[best])best=i;
                        double gap=double.MaxValue;
                        for(int i=0;i<3;i++)if(i!=best)gap=Min(gap,scores[best]-scores[i]);
                        if(gap<5){nav.action="定位待确认";return;}
                        start=stations[best];pose=map.points[start];
                    }
                    trail.Add(pose);localized=true;
                    Mark(start,Feature.Empty);
                    UseViews();Anchor();
                    nav.action="定位完成";
                }
                return;
            }
            // A random first light may be completely hidden, including its IR.
            // When all reachable views are exhausted and known plates visited,
            // move between viewpoints to look for a pulse rather than spinning.
            if(stage==Phase.Explore&&(map.known==map.kind.Length||nav.FrontierExhausted)&&map.pads>0&&visited==map.pads)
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
            // Same pixel boundary convention as the C++ camera projection.
            int x=(int)Floor(width*.5+scale*a+1e-8),r=(int)Floor(height*.5+scale*b+1e-8);
            return x<1||x>=width-1||r<1||r>=height-1?-1:3*(r*width+x);
        }
        // Classify printed blue, white paint, dark plastic, studio floor and red.
        enum Ink { None,Blue,White,Dark,Grey,Red,Other }
        Ink At(V p,double y=0){
            int i=Pixel(p,y);if(i<0)return Ink.None;
            return Classify(i);
        }
        Ink Classify(int i){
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
        static readonly double[] sx={65,102,102,65,28,28,65},sy={37,68.5,131.5,163,131.5,68.5,100};
        static readonly V[] ring=Ring();
        static V[] Ring(){
            var rays=new V[12];
            for(int k=0;k<12;k++)rays[k]=new V(0,1).Rot(k*30);
            return rays;
        }
        readonly double[] loss=new double[10], intensity=new double[7], observed=new double[90];
        readonly int[] priorDigit=new int[90];
        static V[] Window(){
            var points=new List<V>();
            foreach(int sign in new[]{-1,1})for(int j=-1;j<=1;j++){
                points.Add(new V(.0053*sign,.008*j));
                points.Add(new V(.003*j,.0087*sign));
            }
            return points.ToArray();
        }
        static readonly V[] border=Window();
        // Score the black bezel and seven segments together over a +/-3 mm neighbourhood.
        int Digit(V p){
            if((p-eye).Length>Min(.32,.216*Sqrt(width/320.0)))return -1;
            for(int i=0;i<10;i++)loss[i]=99;
            for(int x=-5;x<=5;x++)for(int z=-5;z<=5;z++){
                V mid=p+new V(x*.0006,z*.0006);
                int dark=0;
                foreach(var offset in border){
                    int i=Pixel(mid+offset,BeaconGeometry.DigitY);
                    if(i<0){dark=-1;break;}
                    if(Max(rgb[i],Max(rgb[i+1],rgb[i+2]))<Min(140,85*exposure))dark++;
                }
                if(dark<6)continue;
                double penalty=(12-dark)*.125+.012*Sqrt(x*x+z*z);
                for(int k=0;k<7;k++){
                    bool horiz=k==0||k==3||k==6;
                    int hot=0;
                    for(int n=-2;n<=2;n++){
                        V q=mid+new V((sx[k]-65+(horiz?n*9:0))*.0001,(100-sy[k]-(horiz?0:n*8))*.0001);
                        int i=Pixel(q,BeaconGeometry.DigitY);if(i<0){penalty=99;break;}
                        int r=rgb[i],b=Max(rgb[i+1],rgb[i+2]);
                        if(r>Min(160,105*exposure)&&r-b>Min(90,60*exposure))hot++;
                    }
                    intensity[k]=hot*.2;
                }
                for(int n=0;n<10;n++){
                    double err=penalty;
                    for(int k=0;k<7;k++){
                        double e=intensity[k]-((masks[n]>>k)&1);
                        err+=e*e;
                    }
                    loss[n]=Min(loss[n],err);
                }
            }
            double first=99,second=99;int best=-1;
            for(int k=0;k<10;k++){
                if(loss[k]<first){second=first;first=loss[k];best=k;}
                else second=Min(second,loss[k]);
            }
            return first<=.82&&second-first>=.19?best:-1;
        }
        void AcceptBeacon(int j,bool red,int digit){
            if(replaying){Mark(j,Feature.Beacon);return;}
            if(red&&map.red!=j){
                if(map.red>=0)map.AdvanceLamp();
                map.BeginPulse(j);observed[j]=0;
            }
            // An announced ID belongs to this plate only after a pulse.
            if(red&&showNext&&map.red!=j&&map.expected>0&&map.ids[j]==0&&
               Array.IndexOf(map.ids,map.expected)<0){
                map.ids[j]=map.expected;map.changes.Add(j+"=inferred"+map.expected);
            }
            Mark(j,Feature.Beacon,red);
            if(red&&stage==Phase.Explore)stage=Phase.Collect;
            if(digit>=0){
                bool fresh=observed[j]>0&&time>observed[j]&&time-observed[j]<=.18;
                if(!fresh)map.BeginPulse(j);
                if(fresh&&priorDigit[j]==digit)Reading(j,digit,time);
                observed[j]=time;priorDigit[j]=digit;
            }
            if(stage==Phase.Explore||stage==Phase.Collect&&map.red==j)
                map.ReadDigit(j,digit,stage==Phase.Explore,showNext);
            // If the approach missed the final digit, re-read the reset
            // display after leaving the plate. Darkness alone is insufficient.
            if(stage==Phase.Collect&&map.red<0&&accepted>0&&irPeak<.055&&digit==0){
                if(zeroNode!=j){zeroNode=j;zeroCount=0;}
                if(++zeroCount>=3){stage=Phase.Push;map.changes.Add(j+"=end");}
            }else if(zeroNode==j)zeroCount=0;
        }
        void Observe(int j){
            bool known=map.kind[j]!=Feature.Unknown;
            if(known&&map.kind[j]!=Feature.Beacon)return;
            V p=map.points[j],delta=p-eye;
            double range=delta.Length;
            if(range<.10||range>.62||V.Dot(front,delta)<range*.78)return;
            // Cabinet and holes distinguish a beacon from a white intersection.
            int dark=0,lit=0,white=0,blue=0,rim=0;
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++){
                var k=At(p+new V(.004*a,.0065*b),BeaconGeometry.DigitY);
                if(k==Ink.Dark||k==Ink.Red)dark++;
            }
            for(int k=0;k<12;k++){
                V dir=ring[k];
                Ink q=At(p+dir*.0175,.00945);
                if(q==Ink.Red)lit++;
                if(q==Ink.White)white++;
                if(known)continue;
                if(At(p+dir*.060)==Ink.Blue)blue++;
                if(At(p+dir*Min(.061,diameter*.4),.008)==Ink.White)rim++;
            }
            // A king occluding a white piece can also make a dark centre.
            // Require emissive strokes inside the bezel, not a silhouette alone.
            int strokes=0;
            if(!known&&dark>=5&&lit+white>=7){
                for(int a=-5;a<=5&&strokes<3;a++)for(int b=-9;b<=9&&strokes<3;b++){
                    if(At(p+new V(.001*a,.001*b),BeaconGeometry.DigitY)==Ink.Red)strokes++;
                }
            }
            if(known||strokes>=3&&lit+white>=7){
                if(lit+white<3||dark<2)return;
                AcceptBeacon(j,lit>=2,replaying?-1:Digit(p));
                return;
            }
            if(At(p)==Ink.White&&blue>=3&&dark<=1&&rim<10){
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
                          double discSize,bool nextMode,double relativePan,double[] ir,double[] ranges=null){
            observations.Clear();visionMs=0;
            MonitorMotion();
            bool freshFix=localized&&time>previousFrameTime;
            if(freshFix){
                previousFrameTime=time;
                if(remote==null&&!armed&&!Recovering)MatchRanges(ranges);
            }
            width=w;height=w*3/4;h=cameraHeight;exposure=gain;warp=k1;diameter=discSize;showNext=nextMode;
            int lo=255,hi=0;
            if((!UseMission||!remote.full||remote.compareRgb)&&image!=null&&image.Length==width*height*3){
                for(int i=0;i<image.Length;i+=213){
                    lo=Min(lo,image[i]);hi=Max(hi,image[i]);
                    if(hi>=4&&(localized||hi-lo>25))break;
                }
            }
            if(UseMission){
                MissionImage(image,hi,lo,pitch,vfov,relativePan,ir,ranges);
                return;
            }
            if(hi<4){
                if(armed&&freshFix&&!Recovering&&!CheckingPose){
                    MatchRanges(ranges);
                }
                Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);
                if(armed&&blindSince<0)blindSince=time;
                goodAfterLoss=0;
                ClearMapVotes();Array.Clear(observed,0,90);map.ResetVotes();zeroCount=0;lastFrame=-1;return;
            }
            if(armed&&lastFrame>=0&&time-lastFrame>.32&&blindSince<0)blindSince=lastFrame;
            lastFrame=time;pan=relativePan;
            if(blindSince>=0){
                if(!freshFix)return;
                if(++goodAfterLoss<3)return;
                if(time-blindSince>.85||Recovering)RequestRecovery("图像中断");
                blindSince=-1;goodAfterLoss=0;
            }
            front=new V(0,1).Rot(CameraYaw);right=new V(front.z,-front.x);eye=pose+front*.073;
            cp=Cos(pitch*V.Rad);sp=Sin(pitch*V.Rad);focal=height*.5/Tan(vfov*V.Rad*.5);
            rgb=image;
            Array.Clear(map.visible,0,90);Array.Clear(map.pulse,0,90);
            if(!localized){
                if(hi-lo>25){
                    Locate();
                    SaveView(image);
                }
                rgb=null;return;
            }
            if(freshFix&&armed&&!Recovering){
                MonitorSensors(ranges);
            }
            if(CheckingPose){rgb=null;return;}
            if(Recovering){
                if(freshFix)CaptureSector(ranges);
                rgb=null;return;
            }
            if(freshFix&&remote==null){
                if(armed){
                    MatchRanges(ranges);
                    eye=pose+front*.073;
                    RememberBeams(ranges);
                }
                FuseGrid();
            }
            if(armed)Anchor();
            bearing=new V();irPeak=0;
            for(int i=0;i<8;i++){bearing+=new V(0,ir[i]).Rot(heading+i*45);irPeak=Max(irPeak,ir[i]);}
            bearing=bearing/Max(.04,bearing.Length);
            if(stage==Phase.Explore&&irPeak>.065)stage=Phase.Collect;
            ObserveFrame();
            rgb=null;
        }
    }
}
