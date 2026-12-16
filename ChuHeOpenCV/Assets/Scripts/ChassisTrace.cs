using System;
using System.IO;
using System.Globalization;


namespace ChuHe {
    // Four measured channels per 10 ms packet. Encoder values are sampled
    // before the new PWM is applied, just like the guest velocity loop.
    public sealed class ChassisTrace {
        public const int Capacity=1000;
        [Serializable] public struct Channel {
            public double target,reference,feedback,motor;
            public long ticks;
            public int pwm;
            public double Error {get{return reference-feedback;}}
        }
        public sealed class Frame {
            public int seq;
            public double time,rtt,kp,ki,kd,load;
            public readonly Channel[] wheel=new Channel[4];
        }
        readonly Frame[] frames=new Frame[Capacity];
        int head;
        public int Count {get;private set;}
        public ChassisTrace(){for(int i=0;i<Capacity;i++)frames[i]=new Frame();}
        public void Clear(){head=Count=0;}
        public Frame Back(int n=0){
            if(n<0||n>=Count)throw new ArgumentOutOfRangeException("n");
            return frames[(head+Capacity-1-n)%Capacity];
        }
        public void Add(int seq,double time,double rtt,Channel[] channels,double kp,double ki,double kd,double load){
            Frame f=frames[head];
            f.seq=seq;f.time=time;f.rtt=rtt;f.kp=kp;f.ki=ki;f.kd=kd;f.load=load;
            Array.Copy(channels,f.wheel,4);
            head=(head+1)%Capacity;
            Count=Math.Min(Capacity,Count+1);
        }
        public string Export(string directory,bool bench){
            if(Count==0)throw new InvalidOperationException("暂无采样");
            Directory.CreateDirectory(directory);
            var file=Path.Combine(directory,(bench?"bench-":"race-")+DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff")+".csv");
            var ci=CultureInfo.InvariantCulture;
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write))
            using(var csv=new StreamWriter(stream)){
                csv.WriteLine("seq,sim_s,rtt_ms,wheel,goal_mps,ramp_mps,encoder_mps,motor_mps,error_mps,pwm,ticks,kp,ki,kd,extra_load_pct");
                string[] names={"FL","FR","RL","RR"};
                for(int n=Count-1;n>=0;n--){
                    Frame f=Back(n);
                    for(int i=0;i<4;i++){
                        var w=f.wheel[i];
                        csv.WriteLine(string.Format(ci,"{0},{1:F3},{2:F4},{3},{4:F4},{5:F4},{6:F4},{7:F4},{8:F4},{9},{10},{11:F3},{12:F3},{13:F4},{14:F0}",
                            f.seq,f.time,f.rtt,names[i],w.target,w.reference,w.feedback,w.motor,w.Error,w.pwm,w.ticks,f.kp,f.ki,f.kd,f.load));
                    }
                }
            }
            return file;
        }
    }
}
