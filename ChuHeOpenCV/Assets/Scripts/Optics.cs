using System;
namespace ChuHe
{
    public class Optics
    {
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
