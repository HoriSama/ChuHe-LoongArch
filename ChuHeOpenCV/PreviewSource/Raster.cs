using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static System.Math;
using ChuHe;
namespace Preview
{
    // Software rasterizer for the independent .NET preview. It reads the same triangles and UVs as Lab.cs.
    class Raster
    {
        struct P
        {
            public double x,y,z,u,v;
            public P(V p,double u,double v){x=p.x;y=p.y;z=p.z;this.u=u;this.v=v;}
            public static P Intersect(P a,P b){
                double t=(near-a.z)/(b.z-a.z);
                return new P{z=near,x=a.x+t*(b.x-a.x),y=a.y+t*(b.y-a.y),u=a.u+t*(b.u-a.u),v=a.v+t*(b.v-a.v)};
            }
        }
        class Tex
        {
            public int[] pixels;public int w,h;
            public Tex(string name){
                using(var stream=typeof(Raster).Assembly.GetManifestResourceStream(name+".png"))
                using(var m=new Bitmap(stream)){
                    w=m.Width;h=m.Height;pixels=new int[w*h];
                    var lockBits=m.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    Marshal.Copy(lockBits.Scan0,pixels,0,w*h);m.UnlockBits(lockBits);
                }
            }
        }
        static Dictionary<string,Tex> cache=new Dictionary<string,Tex>();
        int w,h;
        public Bitmap bmp;
        public byte[] rgb;
        int[] pix;double[] depth;
        const double near=.012;
        double focal,sy,cx,cy;bool ortho;
        P[] temp=new P[8192],clip=new P[4];
        public Raster(int width,int height){
            w=width;h=height;cx=w*.5;cy=h*.5;
            pix=new int[w*h];depth=new double[w*h];rgb=new byte[w*h*3];
            bmp=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        }
        public void Blit(){
            var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            Marshal.Copy(pix,0,data.Scan0,pix.Length);bmp.UnlockBits(data);
        }
        public void Show(byte[] input){
            for(int i=0,j=0;i<pix.Length;i++,j+=3)pix[i]=(input[j]<<16)|(input[j+1]<<8)|input[j+2];
            Blit();
        }
        public void Draw(World world,V eye,double yaw,double pitch,double vfov,double gain=1,bool overhead=false,bool sensor=false,bool blit=true){
            ortho=overhead;focal=ortho?h/Display.MapSize:cy/Tan(vfov*V.Rad*.5);sy=-focal;
            V forward=new V(0,-Sin(pitch*V.Rad),Cos(pitch*V.Rad)).Rot(yaw),right=new V(1,0).Rot(yaw),up=V.Cross(forward,right);
            Array.Clear(depth,0,pix.Length);
            for(int i=0;i<pix.Length;i++)pix[i]=0x939c9f;
            for(int phase=0;phase<=1;phase++)
            foreach(var part in world.parts){
                bool shade=part.texture=="shade";if(shade!=(phase==1))continue;
                Tex tex=null;
                if(part.texture!=""&&!cache.TryGetValue(part.texture,out tex))cache.Add(part.texture,tex=new Tex(part.texture));
                V center=(part.at-eye).Rot(-part.yaw),x=right.Rot(-part.yaw),y=up.Rot(-part.yaw),z=forward.Rot(-part.yaw);
                if(temp.Length<part.verts.Count)temp=new P[part.verts.Count];
                for(int j=0;j<part.verts.Count;j++){
                    var q=part.verts[j];V v=part.Local(q.pos)+center;
                    temp[j]=new P(new V(V.Dot(v,x),V.Dot(v,y),V.Dot(v,z)),q.u,1-q.v);
                }
                for(int i=0;i<part.tris.Count;i+=3){
                    int ix=part.tris[i],color=part.verts[ix].color;
                    P a=temp[ix],b=temp[part.tris[i+1]],c=temp[part.tris[i+2]];
                    if(a.z>=near&&b.z>=near&&c.z>=near)Tri(a,b,c,color,tex,shade);
                    else if(a.z>=near||b.z>=near||c.z>=near){
                        int n=0;
                        if(a.z>=near)clip[n++]=a;
                        if((a.z>=near)!=(b.z>=near))clip[n++]=P.Intersect(a,b);
                        if(b.z>=near)clip[n++]=b;
                        if((b.z>=near)!=(c.z>=near))clip[n++]=P.Intersect(b,c);
                        if(c.z>=near)clip[n++]=c;
                        if((c.z>=near)!=(a.z>=near))clip[n++]=P.Intersect(c,a);
                        for(int k=2;k<n;k++)Tri(clip[0],clip[k-1],clip[k],color,tex,shade);
                    }
                }
            }
            if(sensor)for(int i=0,j=0;i<pix.Length;i++,j+=3){
                int col=gain==1?pix[i]&0xffffff:Part.Tint(pix[i]&0xffffff,gain);
                pix[i]=col;rgb[j]=(byte)(col>>16);rgb[j+1]=(byte)(col>>8);rgb[j+2]=(byte)col;
            }
            if(blit)Blit();
        }
        void Project(ref P p){
            double f=ortho?1:1/p.z;
            p.x=cx+p.x*f*focal;p.y=cy+p.y*f*sy;
            p.u*=f;p.v*=f;p.z=ortho?15-p.z:f;
        }
        void Tri(P a,P b,P c,int color,Tex tex,bool shade){
            Project(ref a);Project(ref b);Project(ref c);
            int x0=Max(0,(int)Floor(Min(a.x,Min(b.x,c.x)))),x1=Min(w-1,(int)Ceiling(Max(a.x,Max(b.x,c.x))));
            int y0=Max(0,(int)Floor(Min(a.y,Min(b.y,c.y)))),y1=Min(h-1,(int)Ceiling(Max(a.y,Max(b.y,c.y))));
            if(x0>x1||y0>y1)return;
            double den=(b.x-a.x)*(c.y-a.y)-(c.x-a.x)*(b.y-a.y);if(Abs(den)<.000001)return;
            double bx=(c.y-a.y)/den,by=(a.x-c.x)/den,dx=(a.y-b.y)/den,dy=(b.x-a.x)/den;
            double bz=b.z-a.z,cz=c.z-a.z,bu=b.u-a.u,cu=c.u-a.u,bv=b.v-a.v,cv=c.v-a.v;
            for(int y=y0;y<=y1;y++){
                int j=y*w+x0;double u=(x0+.5-a.x)*bx+(y+.5-a.y)*by,v=(x0+.5-a.x)*dx+(y+.5-a.y)*dy;
                for(int x=x0;x<=x1;x++,j++,u+=bx,v+=dx){
                    if(u<-.00000001||v<-.00000001||u+v>1.00000001)continue;
                    double z=a.z+bz*u+cz*v;
                    if(z<=depth[j])continue;
                    depth[j]=z;
                    if(tex==null){pix[j]=color;continue;}
                    double f=ortho?1:1/z;
                    int tx=Max(0,Min(tex.w-1,(int)((a.u+bu*u+cu*v)*tex.w*f)));
                    int ty=Max(0,Min(tex.h-1,(int)((a.v+bv*u+cv*v)*tex.h*f)));
                    int col=tex.pixels[tx+ty*tex.w];
                    if(shade){
                        int alpha=(col>>24)&255,keep=255-alpha,old=pix[j];
                        int rb=(((col&0xff00ff)*alpha+(old&0xff00ff)*keep)>>8)&0xff00ff;
                        pix[j]=rb|((((col&0xff00)*alpha+(old&0xff00)*keep)>>8)&0xff00);
                    }else pix[j]=col&0xffffff;
                }
            }
        }
    }
}
