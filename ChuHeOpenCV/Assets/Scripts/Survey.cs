using System;
using System.Collections.Generic;
using static System.Math;

namespace ChuHe
{
    public enum Feature : byte { Unknown, Empty, White, Black, Beacon }

    // This is the complete map available to both the driver and the fog display.
    // A cell is an observation of a printed intersection, not a copy of a board entry.
    public sealed class Survey
    {
        public readonly double cell;
        public readonly V[] points=new V[90], objects=new V[90];
        public readonly Feature[] kind=new Feature[90];
        public readonly bool[] crossed=new bool[90], visible=new bool[90], pulse=new bool[90];
        public readonly double[] lastSeen=new double[90];
        public readonly List<string> changes=new List<string>();
        public int known, pads, king=-1, red=-1;
        public double distance;
        // Zero in ids means unread. Zero in nextDigit is a confirmed end marker.
        public readonly int[] ids=new int[90];
        readonly int[] candidate=new int[90],votes=new int[90];
        public int nextDigit=-1,expected=-1;
        public void AdvanceLamp(){
            expected=nextDigit;nextDigit=red=-1;
            ResetVotes();
        }
        public void ResetVotes(){Array.Clear(votes,0,90);}
        // A plate changes from its own ID to a next-ID prediction.
        // Do not carry a matching stroke vote across the first flash.
        public void BeginPulse(int j){votes[j]=0;}
        public void ReadDigit(int j,int digit,bool explore,bool nextMode){
            if(digit<0||(!explore&&red!=j))return;
            if(candidate[j]!=digit){candidate[j]=digit;votes[j]=0;}
            if(++votes[j]<2)return;
            if(explore||!nextMode){
                if(digit==0||ids[j]==digit)return;
                int other=Array.IndexOf(ids,digit);
                if(other>=0){
                    if(votes[j]<=votes[other])return;
                    ids[other]=0;
                }
                ids[j]=digit;changes.Add(j+"=id"+digit);
            }else if(nextDigit!=digit){
                nextDigit=digit;changes.Add(j+"=next"+digit);
            }
        }
        public FogSurface surface;
        public Survey(double cell){
            this.cell=cell;
            for(int i=0;i<90;i++)points[i]=objects[i]=new V((i%9-4)*cell,(i/9-4.5)*cell);
        }
        public int Index(V p){
            int x=(int)Round(p.x/cell+4),z=(int)Round(p.z/cell+4.5);
            return x<0||x>8||z<0||z>9?-1:z*9+x;
        }
        public bool Open(int i)=>i>=0&&(kind[i]==Feature.Empty||kind[i]==Feature.Beacon);
        public void Note(int j,Feature what,V p,double time,bool lit=false){
            if(j<0)return;
            if(kind[j]!=what){
                if(kind[j]==Feature.Unknown)known++;
                if(kind[j]==Feature.Beacon)pads--;
                if(j==king)king=-1;
                kind[j]=what;
                if(what==Feature.Beacon)pads++;
                if(what==Feature.Black)king=j;
                if(changes.Count<256)changes.Add(j+"="+what);
            }
            visible[j]=true;lastSeen[j]=time;objects[j]=p;pulse[j]=lit;
            if(lit&&red!=j){red=j;changes.Add(j+"=red");}
        }
    }

    // Ideal semantic camera. Only the sensor simulator has access to physical objects.
    // The camera is lower than every cylinder, so planar intersections occlude the
    // entire ground ray. A disc can never report a flash through a wall or behind us.
    public sealed class CameraSurvey
    {
        readonly int[] markers=new int[90];
        readonly int[] occupied=new int[90];
        V eye,front,right;
        double h,cp,sp,tan,aspect,margin;
        Stone[] obstacles;
        public bool Sees(V p,double height,int skip=-1){
            V v=p-eye;
            double f=V.Dot(front,v),u=V.Dot(right,v),dy=h-height;
            double depth=cp*f+sp*dy;
            if(depth<.012||depth>1.65||Abs(u)>depth*aspect||Abs(sp*f-cp*dy)>depth*tan)return false;
            double len2=V.Dot(v,v);
            for(int k=0;k<obstacles.Length;k++){
                if(k==skip)continue;
                V b=obstacles[k].pos-eye;
                double proj=V.Dot(b,v);
                if(proj<=0)continue;
                if(proj>=len2){V r=b-v;if(V.Dot(r,r)<.01)return false;}
                else if((V.Dot(b,b)-.01)*len2<proj*proj)return false;
            }
            return true;
        }
        byte[] rgb;
        Setup lens;
        // Project the visible surface into the same top-down RGB buffer sent over TCP.
        // Account for Optics' inverse warp before reading the intensity.
        int Pixel(V p,double height){
            V v=p-eye;double f=V.Dot(front,v),dy=h-height;
            double z=cp*f+sp*dy;
            if(z<.012)return -1;
            double x=V.Dot(right,v)/z,y=(cp*dy-sp*f)/z;
            double scale=lens.HeightPx*.5/Tan(lens.fov*V.Rad*.5);
            if(lens.optics){
                double k=lens.inverseK1*(x*x+y*y),a=1;
                for(int i=0;i<6;i++)a-= (a+k*a*a*a-1)/Max(.25,1+3*k*a*a);
                scale*=a;
            }
            int u=(int)Floor(lens.width*.5+scale*x),w=(int)Floor(lens.HeightPx*.5+scale*y);
            return u<0||w<0||u>=lens.width||w>=lens.HeightPx?-1:3*(w*lens.width+u);
        }
        bool Matches(V p,double height,int skip,bool black){
            if(!Sees(p,height,skip))return false;
            if(rgb==null)return true;
            int i=Pixel(p,height);if(i<0)return false;
            int r=rgb[i],g=rgb[i+1],b=rgb[i+2];
            if(black)return Max(r,Max(g,b))<53&&r+g+b>2;
            return Min(r,Min(g,b))>Max(31,Min(120,lens.exposure*100))&&Abs(r-b)<50;
        }
        // Sample the seven printed bars in board coordinates. Camera heading,
        // perspective and the optional lens warp are all handled by Pixel().
        static readonly int[] masks={63,6,91,79,102,109,125,7,127,111};
        static readonly double[] sx={65,102,102,65,28,28,65},sy={37,68.5,131.5,163,131.5,68.5,100};
        int Digit(V p){
            double range=(p-eye).Length;
            if(range>Min(.295,.205*Sqrt(lens.width/320.0)))return -1;
            int mask=0;
            for(int k=0;k<7;k++){
                bool horizontal=k==0||k==3||k==6;
                int hot=0;
                for(int n=-2;n<=2;n++){
                    V q=p+new V((sx[k]-65+(horizontal?n*9:0))*.0001,(100-sy[k]-(horizontal?0:n*8))*.0001);
                    if(!Sees(q,BeaconGeometry.DigitY))return -1;
                    int i=Pixel(q,BeaconGeometry.DigitY);if(i<0)return -1;
                    int r=rgb[i],b=Max(rgb[i+1],rgb[i+2]);
                    if(r>Min(160,105*lens.exposure)&&r-b>Min(90,60*lens.exposure))hot++;
                }
                if(hot>=3)mask|=1<<k;
            }
            return Array.IndexOf(masks,mask);
        }
        bool DiscImage(V p,out bool red){
            // The digit occupies only the centre. Sample four patches under the
            // diffuser, each far enough from the digit to reject a red number.
            red=false;int hits=0,pulses=0;
            for(int n=0;n<4;n++){
                V q=p+BeaconGeometry.Red[n];
                if(!Sees(q,.00945))continue;
                int i=Pixel(q,.00945);if(i<0)continue;
                int r=rgb[i],g=rgb[i+1],b=rgb[i+2];
                if(r>48&&r-Max(g,b)>Max(25,r*.35)){pulses++;hits++;}
                else if(Min(r,Min(g,b))>38&&Abs(r-b)<60)hits++;
            }
            red=pulses>=2;return hits>=2;
        }
        public void Capture(Trial t,Survey map,byte[] image=null){
            rgb=image;lens=t.cfg;
            var s=t.s;var c=t.cfg;
            front=new V(0,1).Rot(s.cameraHeading);right=new V(front.z,-front.x);
            eye=s.car+front*.073;h=c.height;cp=Cos(c.pitch*V.Rad);sp=Sin(c.pitch*V.Rad);
            margin=c.optics?Min(1,1+c.inverseK1):1;
            tan=Tan(c.fov*V.Rad*.5)*margin;aspect=tan*4/3;
            obstacles=s.stones;
            if(rgb!=null){
                bool exposed=false;
                for(int i=0;i<rgb.Length;i+=123)if(rgb[i]>2||rgb[i+1]>2||rgb[i+2]>2){exposed=true;break;}
                if(!exposed){
                    Array.Clear(map.pulse,0,90);Array.Clear(map.visible,0,90);
                    rgb=null;return;
                }
            }
            Array.Clear(markers,0,90);Array.Clear(occupied,0,90);
            Array.Clear(map.pulse,0,90);Array.Clear(map.visible,0,90);
            for(int k=0;k<s.discs.Length;k++)markers[map.Index(s.discs[k].pos)]=k+1;
            for(int k=0;k<obstacles.Length;k++){
                var stone=obstacles[k];int j=map.Index(stone.pos);
                if(j<0)continue;
                occupied[j]=k+1;
                V v=stone.pos-eye;
                if(V.Dot(front,v)<-.10||V.Dot(v,v)>3.15)continue;
                V face=v.Unit*.1;
                // Test actual near surface, never the centre of a hidden cylinder.
                if(Matches(stone.pos-face,.058,k,stone.royal)||Matches(stone.pos-face,.014,k,stone.royal)||
                   Matches(stone.pos-face,.13,k,stone.royal)||Matches(stone.pos-face.Rot(43),.064,k,stone.royal)||
                   Matches(stone.pos-face.Rot(-43),.064,k,stone.royal))
                    map.Note(j,stone.royal?Feature.Black:Feature.White,stone.pos,s.clock);
            }
            for(int j=0;j<90;j++){
                V p=map.points[j];int k=markers[j]-1;
                if(k>=0){
                    if(Sees(p,.009)){
                        // The always-on number is not an LED. At least one lobe must be visible.
                        bool lit=false;
                        if(rgb!=null){if(!DiscImage(p,out lit))continue;}
                        else if(t.Red(k))foreach(V source in BeaconGeometry.Red)
                            if(Sees(p+source,.00945)){lit=true;break;}
                        map.Note(j,Feature.Beacon,p,s.clock,lit);
                        if(rgb!=null&&(s.Guidance==Phase.Explore||s.Guidance==Phase.Collect&&map.red==j))
                            map.ReadDigit(j,Digit(p),s.Guidance==Phase.Explore,c.showNext);
                    }
                }else if(occupied[j]==0&&map.kind[j]!=Feature.Empty&&Sees(p,0))
                    map.Note(j,Feature.Empty,p,s.clock);
            }
            map.surface?.Expose(eye,front,right,h,sp,cp,tan,aspect,obstacles);
            rgb=null;
        }
    }
}
