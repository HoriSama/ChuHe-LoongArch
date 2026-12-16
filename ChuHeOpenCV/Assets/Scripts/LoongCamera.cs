using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;
using static System.Math;
namespace ChuHe {
    public sealed partial class LoongCamera : IDisposable {
        const uint Magic=0x3156434c;
        readonly TcpListener listener=new TcpListener(IPAddress.Loopback,18625);
        TcpClient peer;
        NetworkStream net;
        readonly MemoryStream stream=new MemoryStream(65536);
        internal readonly BinaryWriter writer;
        internal readonly byte[] reply=new byte[20+PlanBytes+MaxPoints*16];
        readonly List<double> costs=new List<double>();
        int seq,candidates,reads;
        double process;
        public double lastMs;
        public string fault="";
        public Action<string> log;
        public LoongCamera(){
            writer=new BinaryWriter(stream);
            listener.Start(1);
        }
        void Read(int bytes,int offset=0){
            while(offset<bytes){
                int n=net.Read(reply,offset,bytes-offset);
                if(n==0)throw new EndOfStreamException("vision disconnected");
                offset+=n;
            }
        }
        public bool Ready(){
            if(fault!="")return false;
            if(net!=null)return true;
            if(!listener.Pending())return false;
            peer=listener.AcceptTcpClient();
            peer.NoDelay=true;peer.ReceiveTimeout=450;peer.SendTimeout=450;
            net=peer.GetStream();
            Read(4);
            if(BitConverter.ToUInt32(reply,0)!=Magic)throw new IOException("vision handshake");
            listener.Stop();log?.Invoke("CV_LINK LA464");
            return true;
        }
        static uint[] Table(){
            var a=new uint[256];
            for(uint i=0;i<256;i++){
                uint c=i;
                for(int k=0;k<8;k++)c=(c>>1)^((c&1)==0?0:0xedb88320u);
                a[i]=c;
            }
            return a;
        }
        static readonly uint[] table=Table();
        static uint Crc(byte[] b,int n){
            uint c=0xffffffff;
            for(int i=0;i<n;i++)c=table[(c^b[i])&255]^(c>>8);
            return ~c;
        }
        internal void Begin(){stream.SetLength(0);stream.Position=16;}
        internal byte[] Analyze(int n,bool mapped=false){
            int len=(int)stream.Position;
            stream.Position=0;
            writer.Write(Magic);writer.Write(++seq);writer.Write(len-16);writer.Write(mapped?93:n);
            stream.Position=len;
            writer.Write(Crc(stream.GetBuffer(),len));
            long start=Stopwatch.GetTimestamp();
            net.Write(stream.GetBuffer(),0,len+4);
            if(n==0)return null;
            int total=20+4*n+(mapped?MapBytes:0);
            Read(total);
            if(BitConverter.ToUInt32(reply,0)!=Magic||BitConverter.ToInt32(reply,4)!=seq||
               BitConverter.ToInt32(reply,8)!=n||BitConverter.ToUInt32(reply,total-4)!=Crc(reply,total-4))
                throw new IOException("vision sequence or CRC");
            double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            lastMs=ms;
            if(costs.Count<120000)costs.Add(ms);
            process+=BitConverter.ToUInt32(reply,12)*.001;
            candidates+=n;
            for(int i=16;i<16+4*n;i+=4){
                if(reply[i]>4||reply[i+1]>1||(reply[i+2]>9&&reply[i+2]!=255))
                    throw new IOException("vision class");
                if(reply[i+2]!=255)reads++;
            }
            if(costs.Count%100==0)log?.Invoke("CV_FRAME "+seq+" candidates="+candidates+" reads="+reads+" last_ms="+ms.ToString("F2"));
            return reply;
        }
        bool closed;
        public void Dispose(){
            if(closed)return;
            closed=true;
            if(net!=null&&fault=="")try{Begin();Analyze(0);}catch(IOException){}
            peer?.Close();listener.Stop();writer.Dispose();
            PoseStats();ComparisonStats();MapStats();PlanStats();MissionStats();RGBStats();
            if(costs.Count>0){
                costs.Sort();
                log?.Invoke(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                   "CV_STATS batches={0} candidates={1} raw_digits={2} mean_guest_ms={3:F3} median_rtt_ms={4:F3} p95_rtt_ms={5:F3} max_rtt_ms={6:F3}",
                   costs.Count,candidates,reads,process/costs.Count,costs[costs.Count/2],costs[(int)(.95*costs.Count)],costs[costs.Count-1]));
            }
        }
    }

    public sealed partial class VisionPilot {
        public LoongCamera remote;
        // Node, digit (-1 = rejected), quantized best-to-runner-up margin, lit.
        public readonly List<int> observations=new List<int>();
        public double visionMs;
        readonly int[] nodeIds=new int[90];
        void ObserveFrame(){
            if(remote==null){for(int j=0;j<90;j++)Observe(j);return;}
            bool mapped=poseStarted&&remoteStation>=0;
            if(mapped&&remote.full){ObserveRGB();return;}
            int count=BuildTiles(mapped);
            if(count>0)PublishTiles(count,mapped);
        }
        int BuildTiles(bool mapped){
            var w=remote.writer;
            remote.Begin();
            if(mapped){
                w.Write(0);w.Write((byte)(batchPose?1:0));w.Write((byte)0);
                w.Write(replaying);w.Write(showNext);w.Write(time);w.Write(irPeak);
            }
            int count=0;
            // Select candidate patches with the same odometry and public grid
            // used by the native C# mode. No reference to the simulator scene.
            for(int j=0;j<90;j++){
                bool known=map.kind[j]==Feature.Beacon;
                if(!known&&map.kind[j]!=Feature.Unknown)continue;
                V p=map.points[j],delta=p-eye;
                double range=delta.Length;
                if(range<.10||range>.62||V.Dot(front,delta)<range*.78)continue;
                int here=map.Index(pose);
                bool adjacent=here>=0&&(pose-map.points[here]).Length<=.025&&
                    (p-pose).Length<=cell+.028&&V.Dot(front,delta)>=range*.952;
                nodeIds[count++]=j;
                int left=width,top=height,endX=0,endY=0;
                if(!replaying&&range<=Min(.32,.216*Sqrt(width/320.0))){
                    // Bound the physical display plus the localization tolerance.
                    for(int a=-2;a<=2;a++)for(int b=-2;b<=2;b++){
                        int i=Pixel(p+new V(a*.005,b*.007),BeaconGeometry.DigitY);
                        if(i<0)continue;
                        int x=i/3%width,y=i/3/width;
                        left=Min(left,x);top=Min(top,y);endX=Max(endX,x);endY=Max(endY,y);
                    }
                }
                if(endX==0)left=top=0;
                else{
                    left=Max(1,left-5);top=Max(1,top-5);
                    endX=Min(width-1,endX+6);endY=Min(height-1,endY+6);
                }
                w.Write(mapped?0:(known?1:0)|(adjacent?2:0));w.Write(width);w.Write(height);
                w.Write(left);w.Write(top);w.Write(endX-left);w.Write(endY-top);w.Write(0);
                w.Write(exposure);w.Write(delta.x);w.Write(delta.z);w.Write(front.x);w.Write(front.z);
                w.Write(cp);w.Write(sp);w.Write(h-BeaconGeometry.DigitY);w.Write(focal);w.Write(warp);
                void Sample(V q,double y=0){
                    int i=Pixel(q,y);
                    if(i<0)w.Write(0);
                    else w.Write((uint)(rgb[i]|rgb[i+1]<<8|rgb[i+2]<<16)|0xff000000u);
                }
                for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
                    Sample(p+new V(.004*a,.0065*b),BeaconGeometry.DigitY);
                foreach(V dir in ring)Sample(p+dir*.0175,.00945);
                foreach(V dir in ring)Sample(p+dir*.060);
                foreach(V dir in ring)Sample(p+dir*Min(.061,diameter*.4),.008);
                for(int a=-5;a<=5;a++)for(int b=-9;b<=9;b++)
                    Sample(p+new V(.001*a,.001*b),BeaconGeometry.DigitY);
                Sample(p);
                V lateral=new V(delta.z,-delta.x).Unit;
                for(int a=-3;a<=3;a++)for(int b=0;b<3;b++)
                    Sample(p+lateral*(a*.026),h-range*(.04+b*.11));
                for(int row=top;row<endY;row++)w.Write(rgb,(row*width+left)*3,(endX-left)*3);
            }
            if(count==0)return 0;
            if(mapped){
                long end=w.BaseStream.Position;w.BaseStream.Position=16;w.Write(count);w.BaseStream.Position=end;
            }
            return count;
        }
        void PublishTiles(int count,bool mapped){
            byte[] res;
            try{res=remote.Analyze(count,mapped);}
            catch(Exception e){remote.fault=e.Message;throw;}
            if(!replaying)visionMs=remote.lastMs;
            for(int k=0;k<count;k++){
                int j=nodeIds[k],offset=16+4*k;
                var kind=(Feature)res[offset];
                if(kind==Feature.Beacon){
                    if(!replaying){
                        observations.Add(j);observations.Add((sbyte)res[offset+2]);
                        observations.Add(res[offset+3]);observations.Add(res[offset+1]);
                    }
                    if(!mapped)AcceptBeacon(j,res[offset+1]==1,(sbyte)res[offset+2]);
                }
                else if(!mapped&&kind!=Feature.Unknown)Mark(j,kind);
            }
            if(mapped)ReceiveMap(res,16+4*count,count);
        }
    }
}
