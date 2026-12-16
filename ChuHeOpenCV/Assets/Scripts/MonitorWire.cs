using System.IO;

namespace ChuHe {
    // Only the current vehicle's chassis channels cross the child process pipe.
    public static class MonitorWire {
        public enum Status : byte { Boot, Live, Paused, Finished, Batch, Rig, Fault }
        public const int Signature=0x31574843;
        public static void Write(BinaryWriter w,ChassisTrace.Frame f){
            w.Write(f.seq);w.Write(f.time);w.Write(f.rtt);
            foreach(var c in f.wheel){
                w.Write(c.target);w.Write(c.reference);w.Write(c.feedback);w.Write(c.motor);
                w.Write(c.ticks);w.Write(c.pwm);
            }
        }
        public static void Read(BinaryReader r,ChassisTrace history,ChassisTrace.Channel[] channels){
            int seq=r.ReadInt32();double time=r.ReadDouble(),rtt=r.ReadDouble();
            for(int i=0;i<4;i++){
                channels[i].target=r.ReadDouble();channels[i].reference=r.ReadDouble();
                channels[i].feedback=r.ReadDouble();channels[i].motor=r.ReadDouble();
                channels[i].ticks=r.ReadInt64();channels[i].pwm=r.ReadInt32();
            }
            if(history.Count>0&&(seq!=history.Back().seq+1||time<history.Back().time))history.Clear();
            history.Add(seq,time,rtt,channels,.55,3,.003,0);
        }
    }
}
