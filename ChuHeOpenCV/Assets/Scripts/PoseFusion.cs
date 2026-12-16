using System;
using static System.Math;

namespace ChuHe {
    // Sensor-side corrections only. Coordinates are metres, yaw in degrees clockwise from +Z.
    public sealed partial class VisionPilot {
        public int rangeUpdates,gridUpdates,rejected,imuDrops;
        public double gyroBias,fixAge=double.PositiveInfinity;
        public double SigmaMm=>1000*Sqrt(Max(0,pxx+pzz));
        public string FixStatus=>CheckingPose?"核对位置":Recovering?"重定位":!localized?"定位中":fixAge<.5?"融合":fixAge<1.5?"短时推算":"航位推算";
        // Translation error covariance, square metres. Launch is a known station.
        double pxx=9e-6,pzz=9e-6,pxz;
        double previousFrameTime=-1;
        int biasSamples,stillTicks;
        double FuseTurn(double wheelDeg,double gyro,double dt,bool stopped){
            if(!(Abs(gyro)<=460)){stillTicks=0;imuDrops++;return wheelDeg;}
            stillTicks=stopped&&Abs(gyro)<4?Min(50,stillTicks+1):0;
            // Learn zero rate only when all wheels are still, including the initial camera sweep.
            if(stillTicks>0&&(!localized||stillTicks>=12)){
                gyroBias+=(gyro-gyroBias)/Min(100,++biasSamples);
                return 0;
            }
            double measured=(gyro-gyroBias)*dt;
            if(Abs(measured-wheelDeg)>.2){
                // A strong gyro pulse on locked wheels can be external rotation.
                if(stopped)return measured;
                imuDrops++;return wheelDeg;
            }
            return .65*wheelDeg+.35*measured;
        }
        void PredictError(double distance,double dt){
            fixAge+=dt;
            double q=distance*.00012+dt*1e-7;
            pxx=Min(.0025,pxx+q);pzz=Min(.0025,pzz+q);
        }
        // Scalar Kalman update projected along the observation normal.
        void Correct(V n,double innovation,double sigma,bool grid){
            double u=pxx*n.x+pxz*n.z,v=pxz*n.x+pzz*n.z;
            double s=n.x*u+n.z*v+sigma*sigma;
            if(!(Abs(innovation)<=Min(.035,4*Sqrt(s)))){rejected++;return;}
            // Suppress millimetre-scale pixel quantisation and encoder roundoff.
            double e=Abs(innovation)<(grid?.0016:.0006)?0:innovation;
            V delta=new V(u,v)*(e/s);
            pose+=delta/Max(1,delta.Length/.009);
            pxx-=u*u/s;pxz-=u*v/s;pzz-=v*v/s;
            fixAge=0;
            if(grid)gridUpdates++;else rangeUpdates++;
        }
        // Match the first cylinder on each measured beam to a static mapped piece.
        // Moving kings, grazing hits, very short contacts and no-return values are excluded.
        void MatchRanges(double[] ranges){
            if(ranges==null||ranges.Length!=8)return;
            for(int i=0;i<8;i++){
                double r=ranges[i];
                if(!(r>.012&&r<1.2)){if(r!=Sample.MaxRange)rejected++;continue;}
                V dir=new V(0,1).Rot(heading+i*45);
                V origin=pose+dir*Sample.SensorOffset(i);
                double first=double.PositiveInfinity;
                int hit=-1;
                for(int j=0;j<90;j++){
                    if(map.kind[j]!=Feature.White&&map.kind[j]!=Feature.Black)continue;
                    V q=map.points[j]-origin;
                    double depth=V.Dot(q,dir),disc=.01-V.Dot(q,q)+depth*depth;
                    if(depth<=0||disc<0)continue;
                    double t=depth-Sqrt(disc);
                    if(t<first){first=t;hit=j;}
                }
                if(hit<0||Abs(first-r)>.044||
                   (stage>=Phase.Push&&map.kind[hit]==Feature.Black)){rejected++;continue;}
                V gap=map.points[hit]-(origin+dir*r);
                if(V.Dot(gap.Unit,dir)<.60){rejected++;continue;}
                Correct(gap.Unit,gap.Length-.10,.0045+.002*r,false);
            }
        }
        readonly double[] offsets=new double[192];
        // Probe a normal across a known 20 mm white line. Require blue paint on
        // both sides to reject stones, text, intersections and occluding beacons.
        bool Stripe(V mid,V axis,out double shift){
            shift=0;
            double distance=(mid-eye).Length;
            if(distance<.13||distance>.52||V.Dot(front,mid-eye)<distance*.78)return false;
            int start=0,end=0;
            for(int i=-21;i<=21;i++){
                Ink ink=At(mid+axis*(i*.002),.00015);
                if(ink==Ink.White){
                    if(i<=-20||i>=20||end!=0)return false;
                    if(start==0)start=i+22;
                }else if(ink==Ink.Blue){
                    if(start!=0&&end==0)end=i+21;
                }else return false;
            }
            if(start==0||end-start<6||end-start>12)return false;
            shift=-(start+end-44)*.001;
            return true;
        }
        void GridAxis(bool alongX){
            V axis=alongX?new V(1,0):new V(0,1);
            V tangent=new V(axis.z,axis.x);
            int count=0;
            for(int i=0;i<90;i++){
                if(alongX?(i>=81||(i/9==4&&i%9!=0&&i%9!=8)):i%9==8)continue;
                V mid=map.points[i]+tangent*(cell*.5);
                if((mid-eye).Length>.57)continue;
                for(int k=-1;k<=1;k++){
                    if(Stripe(mid+tangent*(k*cell*.12),axis,out double shift))
                        offsets[count++]=shift;
                }
            }
            if(count<3)return;
            Array.Sort(offsets,0,count);
            double center=offsets[count/2];
            int support=0;
            for(int j=0;j<count;j++)if(Abs(offsets[j]-center)<.0035)support++;
            if(support*3<count*2){rejected++;return;}
            Correct(axis,center,.003,true);
        }
        void FuseGrid(){
            eye=pose+front*.073;
            GridAxis(true);GridAxis(false);
            eye=pose+front*.073;
        }
    }
}
