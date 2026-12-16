using System;
using System.Diagnostics;
using System.IO;
using static System.Math;
namespace ChuHe {
    public sealed partial class LoongCamera {
        internal readonly bool full=Environment.GetEnvironmentVariable("CHUHE_CAMERA")!="tiles";
        internal readonly bool compareRgb=Environment.GetEnvironmentVariable("CHUHE_COMPARE_RGB")=="1";
        readonly bool raw=Environment.GetEnvironmentVariable("CHUHE_CAMERA")=="raw";
        readonly bool legacy=Environment.GetEnvironmentVariable("CHUHE_CAMERA")=="legacy";
        readonly PaletteCodec codec=new PaletteCodec();
        int rgbIndexed;
        double encodeMs;
        readonly System.Collections.Generic.List<double> frameTimes=new System.Collections.Generic.List<double>();
        int rgbFrames,rgbRaw,rgbRuns,rgbMissing,rgbViews,rgbQueries,rgbObjects;
        internal int rgbChecks,rgbDiff;
        long rgbBytes,rgbOriginal;
        double rgbTotal,rgbMax,decodeMs;
        internal void FrameData(byte[] image,int width,double h,double pitch,double vfov,double gain,double warp,double diameter,double pan,bool next){
            long started=Stopwatch.GetTimestamp();
            if(width<160||width>1280||width%8!=0)throw new IOException("camera size");
            bool missing=image==null||image.Length!=width*(width*3/4)*3;
            writer.Write(width);writer.Write((byte)0);writer.Write(next);writer.Write((ushort)0);
            writer.Write(h);writer.Write(pitch);writer.Write(vfov);writer.Write(gain);
            writer.Write(warp);writer.Write(diameter);writer.Write(pan);
            int start=(int)stream.Position;
            if(missing){stream.GetBuffer()[start-60]=2;rgbMissing++;return;}
            int len=image.Length;
            rgbOriginal+=len;
            if(stream.Capacity<start+len+4)stream.Capacity=start+len+4;
            stream.SetLength(start+len);
            var b=stream.GetBuffer();
            int end=start,offset=0;
            // Stop RLE early on noisy images. Never send more data than raw RGB.
            int limit=legacy?len:len/3;
            // Probe uniformly across the frame instead of encoding a long prefix
            // before discovering that runs are too short.
            int changes=0;
            if(!legacy&&!raw){
                int step=3*(len/3/128);
                for(int i=0;i+5<len;i+=step)
                    if(image[i]!=image[i+3]||image[i+1]!=image[i+4]||image[i+2]!=image[i+5])changes++;
            }
            if(!raw&&changes<65)while(offset<len&&end+4<start+limit){
                byte r=image[offset],g=image[offset+1],blue=image[offset+2];
                int first=offset;offset+=3;
                while(offset<len&&offset-first<768&&image[offset]==r&&image[offset+1]==g&&image[offset+2]==blue)offset+=3;
                b[end++]=r;b[end++]=g;b[end++]=blue;b[end++]=(byte)((offset-first)/3-1);
            }
            if(offset==len){rgbRuns++;b[start-60]=1;}
            else if(!raw&&!legacy&&(end=codec.Encode(image,b,start))>start){
                rgbIndexed++;b[start-60]=3;
            }
            else{rgbRaw++;Buffer.BlockCopy(image,0,b,start,len);end=start+len;}
            rgbBytes+=end-start;stream.SetLength(end);stream.Position=end;
            encodeMs+=(Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency;
        }
        internal int ExchangeRGB(int type){
            long start=Stopwatch.GetTimestamp();
            int len=(int)stream.Position;stream.Position=0;
            writer.Write(Magic);writer.Write(++seq);writer.Write(len-16);writer.Write(type);
            stream.Position=len;writer.Write(Crc(stream.GetBuffer(),len));
            net.Write(stream.GetBuffer(),0,len+4);
            Read(16);
            int size=BitConverter.ToInt32(reply,8);
            if(BitConverter.ToUInt32(reply,0)!=Magic||BitConverter.ToInt32(reply,4)!=seq||
               BitConverter.ToInt32(reply,12)!=type||(type==96?size!=48:size<204||size>924||(size-204)%8!=0))
                throw new IOException("vision sequence or CRC");
            Read(20+size,16);
            if(BitConverter.ToUInt32(reply,16+size)!=Crc(reply,16+size))throw new IOException("vision sequence or CRC");
            double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            if(type==96){
                if(++missionEvents==1)log?.Invoke("MISSION_LINK LA464 MIS1");
                missionMs+=ms;missionMax=Max(missionMax,ms);
                if(frameTimes.Count<120000)frameTimes.Add(ms);
                rgbTotal+=ms;rgbMax=Max(rgbMax,ms);decodeMs+=BitConverter.ToUInt32(reply,60)*.001;
                if(++rgbFrames==1)log?.Invoke("RGB_LINK LA464 RGB24");
                return 0;
            }
            int count=BitConverter.ToInt32(reply,16);
            if(count!=(size-204)/8)throw new IOException("RGB result length");
            rgbQueries++;rgbObjects+=count;
            lastMs=ms;
            if(count>0){
                costs.Add(ms);process+=BitConverter.ToUInt32(reply,20)*.001;candidates+=count;
            }
            return count;
        }
        internal int Detect(int slot,int sector,int[] nodes,byte[] mirror){
            Begin();writer.Write((byte)slot);writer.Write((byte)sector);writer.Write((ushort)0);
            int count=ExchangeRGB(97);
            if(sector<8)rgbViews++;
            for(int k=0;k<count;k++){
                int offset=24+k*8,j=BitConverter.ToInt32(reply,offset+4);
                if(j<0||j>=90||(k>0&&nodes[k-1]>=j)||reply[offset]>4||reply[offset+1]>1||
                   (reply[offset+2]>9&&reply[offset+2]!=255))throw new IOException("RGB observation");
                if(reply[offset+2]!=255)reads++;
                nodes[k]=j;Buffer.BlockCopy(reply,offset,mirror,16+4*k,4);
            }
            Buffer.BlockCopy(reply,24+8*count,mirror,16+4*count,MapBytes);
            return count;
        }
        void RGBStats(){
            if(rgbFrames==0)return;
            frameTimes.Sort();
            double p95=frameTimes[(int)(.95*frameTimes.Count)];
            log?.Invoke(FormattableString.Invariant($"RGB_STATS frames={rgbFrames} raw={rgbRaw} rle={rgbRuns} indexed={rgbIndexed} missing={rgbMissing} bytes={rgbBytes} original={rgbOriginal} views={rgbViews} observations={rgbQueries-rgbViews} candidates={rgbObjects} checks={rgbChecks} mismatches={rgbDiff} mean_ms={rgbTotal/rgbFrames:F3} max_ms={rgbMax:F3} decode_ms={decodeMs/rgbFrames:F3} encode_ms={encodeMs/rgbFrames:F3} p95_ms={p95:F3}"));
        }
    }
    // Mode 3: 255 RGB entries, a byte per pixel, then RGB literals in escape order.
    // Sampled collisions can affect size but a full 24-bit comparison prevents colour loss.
    internal sealed class PaletteCodec {
        const int Buckets=8192;
        readonly int[] keys=new int[Buckets],votes=new int[Buckets];
        readonly byte[] slots=new byte[Buckets];
        static int Hash(int v)=>(int)(unchecked((uint)v*2654435769u)>>19);
        public int Encode(byte[] src,byte[] dst,int start){
            int limit=start+src.Length;
            int plane=start+765,tail=plane+src.Length/3;
            if(tail>=limit)return 0;
            Array.Clear(votes,0,Buckets);
            // Weighted cancellation keeps common colours even when two keys hash alike.
            for(int i=0;i<src.Length;i+=3*19){
                int key=src[i]|src[i+1]<<8|src[i+2]<<16;
                int h=Hash(key);
                if(votes[h]==0)keys[h]=key;
                votes[h]+=keys[h]==key?1:-1;
            }
            Array.Clear(dst,start,765);
            int count=0;
            for(int cutoff=64;cutoff>=1&&count<255;cutoff/=4){
                for(int h=0;h<Buckets&&count<255;h++){
                    if(votes[h]<cutoff)continue;
                    votes[h]=-1;slots[h]=(byte)count;
                    int k=keys[h],j=start+3*count++;
                    dst[j]=(byte)k;dst[j+1]=(byte)(k>>8);dst[j+2]=(byte)(k>>16);
                }
            }
            for(int i=0;i<src.Length;i+=3){
                int key=src[i]|src[i+1]<<8|src[i+2]<<16;
                int h=Hash(key);
                if(keys[h]==key&&votes[h]<0)dst[plane++]=slots[h];
                else{
                    if(tail+3>=limit)return 0;
                    dst[plane++]=255;
                    dst[tail++]=(byte)key;dst[tail++]=(byte)(key>>8);dst[tail++]=(byte)(key>>16);
                }
            }
            return tail;
        }
    }
    public sealed partial class VisionPilot {
        readonly byte[] fullMirror=new byte[16+4*90+LoongCamera.MapBytes];
        readonly int[] fullNodes=new int[90];
        int openingMask;
        void ObserveRGB(int sector=8){
            try{
                int count=remote.Detect(batchPose?1:0,sector,fullNodes,fullMirror);
                if(!replaying)visionMs=remote.lastMs;
                if(remote.compareRgb){
                    int n=BuildTiles(false);
                    var b=n>0?remote.Analyze(n):null;
                    bool ok=n==count;
                    for(int i=0;ok&&i<n;i++){
                        ok=nodeIds[i]==fullNodes[i]&&BitConverter.ToUInt32(b,16+4*i)==BitConverter.ToUInt32(fullMirror,16+4*i);
                    }
                    remote.rgbChecks++;
                    if(!ok&&remote.rgbDiff++==0)remote.log?.Invoke($"RGB_DIFF t={time:F3} sector={sector} count={count}/{n}");
                }
                if(count==0)return;
                Array.Copy(fullNodes,nodeIds,count);
                if(!replaying)for(int i=0;i<count;i++){
                    int o=16+4*i;
                    if(fullMirror[o]!=(int)Feature.Beacon)continue;
                    observations.Add(nodeIds[i]);observations.Add((sbyte)fullMirror[o+2]);
                    observations.Add(fullMirror[o+3]);observations.Add(fullMirror[o+1]);
                }
                ReceiveMap(fullMirror,16+4*count,count);
            }catch(Exception e){command=new V();panRate=0;remote.fault=e.Message;throw;}
        }
    }
}
