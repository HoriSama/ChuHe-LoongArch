using System;
using System.Collections.Generic;
using static System.Math;

namespace ChuHe
{
    // Section 5, figs. 5.1/5.3, SI units. Rotate the cover by 90 degrees so the
    // 20 mm side and cable slots follow the upright PCB photograph (+Z = up).
    public static class BeaconGeometry
    {
        public const double WindowX=.013,WindowZ=.020,DigitY=.00930;
        public const double TriggerXY=.023,TriggerRadius=.0075,TriggerY=.0080;
        public const double BoardRadius=.040,Package=.005;
        public const double RedX=.0125,RedZ=.0120;
        public static readonly V[] Triggers={
            new V(-TriggerXY,TriggerXY),new V(TriggerXY,TriggerXY),
            new V(TriggerXY,-TriggerXY),new V(-TriggerXY,-TriggerXY)
        };
        // 16 measured package positions (approximate). Spectra are NOT labelled
        // in the photo. We assign the inner four to red, the outer twelve to IR.
        public static readonly V[] Red=RotateSet(new V(RedX,RedZ));
        public static readonly V[] Infrared=RotateSet(new V(.0077,.024),new V(.0151,.01665),new V(.024,.0077));
        static V[] RotateSet(params V[] quadrant){
            var points=new List<V>();
            for(int i=0;i<4;i++)foreach(var q in quadrant)points.Add(q.Rot(i*90));
            return points.ToArray();
        }
        public static double Surface(double distance,double radius){
            // Flatten the central PCB region, blend to a 0.7 mm edge.
            double f=Max(0,(distance-.034)/(radius-.034));
            return .00945-.00875*Min(1,f*f*.58+f*.42);
        }
        // Independent emitter and receiver optics inside each 15 mm aperture.
        public static void Sensors(Part p){
            V up=Part.Y;
            foreach(V v in Triggers){
                V a=v.Unit.Rot(90)*.0033;
                p.Circle(v+up*.0069,TriggerRadius,0x262832,32);
                p.Panel(v+up*.0075,a.Unit*.0125,v.Unit*.0066,0x181922);
                p.Tube(v+up*.0069,v+up*.00905,TriggerRadius,TriggerRadius,0x76716d,32,false);
                p.Circle(v+a+up*TriggerY,.00265,0x565659,16);
                p.Circle(v-a+up*TriggerY,.00265,0x121921,16);
                p.Circle(v+a+up*.00808,.00135,0x858887,12);
                p.Circle(v-a+up*.00808,.00135,0x29322b,12);
            }
        }
        public static void Board(Part p){
            V up=Part.Y;
            p.Tube(up*.00035,up*.0016,BoardRadius,BoardRadius,0x24272b,64);
            p.Box(up*.0053,WindowX,.0074,WindowZ,0x262428);
            foreach(int sign in new[]{-1,1}){
                p.Box(new V(0,.004,sign*.034),.014,.004,.007,0xeeeae1);
            }
            p.Box(new V(.031,.0036,0),.004,.003,.006,0x49454a);
        }
        public static void Packages(Part p,V[] positions){
            foreach(var v in positions){
                double angle=Atan2(v.x,v.z)/V.Rad;
                V x=Part.X.Rot(angle),z=Part.Z.Rot(angle);
                V top=v+Part.Y*.0033,side=v+Part.Y*.00245;
                p.Panel(top,x*Package,z*Package,0xf9f8e9);
                foreach(int sign in new[]{-1,1}){
                    p.Panel(side+x*(sign*Package*.5),z*Package,Part.Y*.0017,0xd3d4cc);
                    p.Panel(side+z*(sign*Package*.5),x*Package,Part.Y*.0017,0xe3e3dc);
                }
                p.Circle(v+Part.Y*.0034,.0018,0xe5e1d8,12);
            }
        }
        // Real apertures in the cap. Each quadrant is split at the same x
        // coordinates, so the edges of the circular holes meet without cracks.
        public static void Cap(Part p,double radius){
            double cable=radius-.015;
            var rows=new List<double>{0,.005,.010};
            for(int i=0;i<=16;i++)rows.Add(TriggerXY-TriggerRadius*Cos(i*PI/16));
            for(double z=.035;z<cable-.0001;z+=.006)rows.Add(z);
            rows.Add(cable);
            double end=Acos(WindowX*.5/radius),begin=Asin(cable/radius);
            for(int i=1;i<=10;i++)rows.Add(radius*Sin(begin+(end-begin)*i/10));
            foreach(int xs in new[]{-1,1})foreach(int zs in new[]{-1,1}){
                int stride=0;
                for(int row=0;row<rows.Count;row++){
                    double z=rows[row],edge=Sqrt(Max(0,radius*radius-z*z));
                    double dx=Sqrt(Max(0,TriggerRadius*TriggerRadius-(z-TriggerXY)*(z-TriggerXY)));
                    var cuts=new List<double>{0,WindowX*.5,TriggerXY-TriggerRadius,TriggerXY-dx,
                        TriggerXY,TriggerXY+dx,TriggerXY+TriggerRadius};
                    for(double x=.037;x<radius;x+=.008)cuts.Add(x);
                    cuts.Add(radius);
                    stride=cuts.Count;
                    int start=p.verts.Count;
                    for(int i=0;i<stride;i++){
                        double x=Min(edge,cuts[i]),d=Sqrt(x*x+z*z);
                        V pt=new V(xs*x,Surface(d,radius),zs*z);
                        // UVs stay in PCB millimetres even on a smaller practice cover.
                        p.verts.Add(new Point3(pt,0xffffff,.5+pt.x/.2,.5+pt.z/.2));
                        if(row==0||i==0)continue;
                        double mid=(z+rows[row-1])*.5;
                        if(i==1&&(mid<WindowZ*.5||mid>cable))continue;
                        if((i==4||i==5)&&Abs(mid-TriggerXY)<TriggerRadius)continue;
                        int a=start+i-1,b=a-stride;
                        if(xs==zs)p.tris.AddRange(new[]{b,a,a+1,b,a+1,b+1});
                        else p.tris.AddRange(new[]{b,a+1,a,b,b+1,a+1});
                    }
                }
            }
        }
    }
}
