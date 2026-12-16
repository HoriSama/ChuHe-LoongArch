using System;
namespace ChuHe
{
    public class Optics
    {
        public static readonly string[] Profiles={"标准","弱光噪声","过曝眩光","运动模糊","局部遮挡","综合干扰"};
        public static readonly string[] Ids={"clean","dim","glare","motion","cover","mixed"};
        byte[] original;
        readonly int[] lut=new int[256];
        // Sensor effects operate only on the rendered frame, before telemetry and replay.
        public void Capture(byte[] image,Setup c,int frame,double speed,double yaw){
            if(c.optics)Apply(image,c,frame);
            int mode=c.imaging;
            if(mode==0)return;
            int w=c.width,h=c.HeightPx;
            if(image.Length!=3*w*h||mode<0||mode>=Ids.Length)throw new ArgumentException("camera profile");
            double time=(double)frame/c.fps;
            bool mixed=mode==5;
            double gain=mode==1?.41+.045*Math.Sin(time*3):mode==2?1.28:mixed?.64+.14*Math.Sin(time*2):1;
            int veil=mode==2?94:mixed?9:0;
            int noise=mode==1?6:mixed?4:mode==2?2:0;
            for(int i=0;i<256;i++)lut[i]=(int)(gain*i+.5)+veil;
            int radius=0;
            if(mode==3||mixed){
                // Half a shutter interval projected to pixels at a nominal 35 cm range.
                double focal=h*.5/Math.Tan(c.fov*V.Rad*.5);
                radius=Math.Min(mixed?2:5,(int)Math.Round(focal*(Math.Abs(yaw)*V.Rad+speed/.35)*(mixed?.0015:.003)));
                if(radius>0){
                    if(original==null||original.Length!=image.Length)original=new byte[image.Length];
                    Buffer.BlockCopy(image,0,original,0,image.Length);
                }
            }
            uint seed=unchecked((uint)(c.seed*739391+frame*7919+17));
            int edge=(int)(w*(.18+.08*Math.Sin(2*time)));
            for(int y=0,j=0;y<h;y++){
                int cover=mode==4?edge-y/4:mixed?w/10-y/4:0;
                int light=mode==2?(int)(13*Math.Sin(3*time+2.0*y/h)):0;
                for(int x=0;x<w;x++,j+=3){
                    if(x<cover){image[j]=image[j+1]=image[j+2]=18;continue;}
                    int n=light;
                    if(noise>0){
                        seed=unchecked(seed*1664525+1013904223);
                        n+=(int)(seed>>16)*(noise*2+1)/65536-noise;
                    }
                    int r=Math.Min(radius,Math.Min(x,w-1-x));
                    for(int q=j;q<j+3;q++){
                        int a=image[q];
                        if(r>0)a=(original[q-3*r]+2*a+original[q+3*r]+2)/4;
                        int value=lut[a]+n;
                        image[q]=(byte)(value<0?0:value>255?255:value);
                    }
                }
            }
        }
        int[] from;
        float[] scale;
        byte[] copy;
        double k,v,fov;
        public void Apply(byte[] image,Setup c,int frame){
            if(!c.optics)return;
            if(copy==null||copy.Length!=image.Length||k!=c.inverseK1||v!=c.vignette||fov!=c.fov){
                k=c.inverseK1;v=c.vignette;fov=c.fov;
                int w=c.width,h=c.HeightPx;
                copy=new byte[image.Length];from=new int[w*h];scale=new float[w*h];
                double f=h*.5/Math.Tan(fov*V.Rad*.5);
                for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i++){
                    double dx=x+.5-w*.5,dy=y+.5-h*.5,r2=(dx*dx+dy*dy)/(f*f);
                    int sx=(int)Math.Round(x+dx*k*r2),sy=(int)Math.Round(y+dy*k*r2);
                    from[i]=sx<0||sy<0||sx>=w||sy>=h?-1:3*(sy*w+sx);
                    scale[i]=(float)Math.Max(0,1-v*r2);
                }
            }
            Buffer.BlockCopy(image,0,copy,0,image.Length);
            uint seed=unchecked((uint)(frame+c.seed*30019));
            for(int i=0,j=0;i<from.Length;i++,j+=3){
                int src=from[i];
                if(src==-1){image[j]=image[j+1]=image[j+2]=0;continue;}
                seed=unchecked(seed*1664525+1013904223);
                float noise=(float)(((seed>>16)/32768.0-1)*c.grain);
                for(int q=0;q<3;q++)image[j+q]=(byte)Trial.Clamp(copy[src+q]*scale[i]+noise+.5,0,255);
            }
        }
    }
}
