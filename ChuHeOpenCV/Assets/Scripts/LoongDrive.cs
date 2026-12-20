using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using static System.Math;
namespace ChuHe {
public sealed partial class LoongDrive : IDisposable {
  readonly UdpClient udp;
  IPEndPoint peer;
  readonly Sample sample = new Sample();
  readonly double[] speed = new double[4];
  readonly int[] pwm = new int[4];
  int seq;
  public bool details;
  internal Action<Trial,ChassisTrace.Frame> recordStep;
  internal RaceReplay replay;
  double rtt,peak;
  internal readonly ChassisTrace trace=new ChassisTrace();
  internal readonly ChassisTrace.Channel[] channels=new ChassisTrace.Channel[4];
  internal string fault="";
  internal bool linked=>peer!=null;
  bool reset = true;
  public bool failed, moving;
  public int Count => seq;
  public string Status => failed ? "FAULT / PWM 0"
                          : peer == null
                              ? "WAIT"
                              : "100 Hz sim   PWM " + string.Join("  ", pwm);
  public LoongDrive(Trial t,bool dedicated=false) {
    bool external=Environment.GetEnvironmentVariable("CHUHE_LOONG_EXTERNAL")=="1";
    var bind=external?IPAddress.Any:IPAddress.Loopback;
    udp=new UdpClient(new IPEndPoint(bind,dedicated?18624:18623));
    Bind(t);
    Debug.Log("FUSION_READY mode="+(external?"external":"loopback")+
              " port="+(dedicated?18624:18623));
  }
  public void Bind(Trial t) {
    Brake();
    trace.Clear();peak=0;
    t.wheelScale=.997;
    t.actuator = Step;
    t.stopMotor = Brake;
  }
  static uint Crc(byte[] b) {
    uint c = 0xffffffff;
    for (int i = 0; i < b.Length - 4; i++) {
      c ^= b[i];
      for (int j = 0; j < 8; j++)
        c = (c >> 1) ^ ((c & 1) == 1 ? 0xedb88320u : 0);
    }
    return ~c;
  }
  static int At(byte[] b, int i) => BitConverter.ToInt32(b, 4 * i);
  bool Valid(byte[] b) => b.Length == 36 && At(b, 0) == 0x31444d43 &&
                          BitConverter.ToUInt32(b, 32) == Crc(b);
  public bool Ready() {
    if (failed)
      return false;
    if (peer != null)
      return true;
    if (udp.Available == 0)
      return false;
    IPEndPoint ep = null;
    var b = udp.Receive(ref ep);
    if (!Valid(b) || At(b, 1) != 0)
      return false;
    peer = ep;
    Debug.Log("QEMU_LINKED");
    return true;
  }
  public void Brake() {
    reset = true;
    Array.Clear(speed, 0, 4);
    for(int i=0;i<4;i++)channels[i]=new ChassisTrace.Channel{ticks=channels[i].ticks};
    Array.Clear(pwm, 0, 4);
  }
  public void Fail(Trial t, string why) {
    fault=why;failed = true;
    replay?.Close("fault",why);
    Brake();
    t.Brake();
    t.paused = true;
    Debug.LogError("FUSION_STOP " + why + " PWM=0,0,0,0");
  }
  static int Milli(double v) => (int)Round(1000 * v);
  byte[] Request(Trial t, int flags) {
    sample.Read(t, seq);
    int[] f = { 0x32464843,
                ++seq,
                seq * 10,
                flags,
                Milli(t.command.z),
                Milli(t.command.x),
                Milli(t.yawCommand * V.Rad),
                (int)sample.ticks[0],
                (int)sample.ticks[1],
                (int)sample.ticks[2],
                (int)sample.ticks[3],
                Milli(sample.gyro * V.Rad),
                Milli(sample.range[0]),
                0 };
    byte[] b = new byte[56];
    Buffer.BlockCopy(f, 0, b, 0, 56);
    BitConverter.GetBytes(Crc(b)).CopyTo(b, 52);
    if(t==rig&&flags<=1){
      Array.Resize(ref b,88);
      for(int i=0;i<3;i++)
        BitConverter.GetBytes((int)Round(gains[i]*1e6)).CopyTo(b,56+4*i);
      for(int i=0;i<4;i++)
        BitConverter.GetBytes(Milli(demand[i])).CopyTo(b,68+4*i);
      BitConverter.GetBytes(Crc(b)).CopyTo(b,84);
    }
    return b;
  }
  float keep;
  public void Idle(Trial t) {
    if (Time.realtimeSinceStartup < keep)
      return;
    keep = Time.realtimeSinceStartup + .25f;
    last = t;
    var b = Request(t, 3);
    seq--;
    try {
      udp.Send(b, b.Length, peer);
    } catch (SocketException e) {
      Fail(t, e.Message);
    }
  }
  Trial last;
  void Step(Trial t) {
    if (failed) {
      t.Brake();
      return;
    }
    last = t;
    try {
      keep=Time.realtimeSinceStartup+.25f;
      bool initial=reset;
      var msg = Request(t, initial ? 1 : 0);
      var start=System.Diagnostics.Stopwatch.GetTimestamp();
      reset = false;
      udp.Send(msg, msg.Length, peer);
      if (!udp.Client.Poll(250000, SelectMode.SelectRead)) {
        Fail(t, "timeout");
        return;
      }
      IPEndPoint ep = null;
      var b = udp.Receive(ref ep);
      rtt=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
      peak=Max(peak,rtt);
      if (!peer.Equals(ep) || !Valid(b) || At(b, 1) != seq || At(b, 6) != 1 ||
          At(b, 7) != 0) {
        Fail(t, "packet");
        return;
      }
      for (int i = 0; i < 4; i++) {
        int v = At(b, i + 2);
        if (v > 1000 || v < -1000) {
          Fail(t, "range");
          return;
        }
        ref var w=ref channels[i];
        w.target=t==rig?Milli(demand[i])*.001:
            .001*(At(msg,4)+(i==0||i==3?-1:1)*At(msg,5)+(i%2==0?1:-1)*At(msg,6)*Trial.Lever);
        w.reference+=Trial.Clamp(w.target-w.reference,-.052,.052);
        w.feedback=initial?0:(sample.ticks[i]-w.ticks)*(2*PI*Trial.Wheel/1024/Trial.Step);
        w.ticks=sample.ticks[i];
        w.pwm=v;
        pwm[i] = v;
        speed[i] += (v * .0015 * (.94 - .005 * i - (t==rig?load*.01:0)) - speed[i]) *
                    (1 - Exp(-Trial.Step / .048));
        t.s.distance[i] += speed[i] * Trial.Step;
        w.motor=speed[i];
      }
      if(!t.batchRun&&trace.Count>0&&t.s.clock<trace.Back().time)trace.Clear();
      if(!t.batchRun)
        trace.Add(seq,t.s.clock,rtt,channels,t==rig?gains[0]:.55,t==rig?gains[1]:3,t==rig?gains[2]:.003,t==rig?load:0);
      if(!t.batchRun&&t!=rig)recordStep?.Invoke(t,trace.Back());
      double a = speed[0], r = speed[1], c = speed[2], d = speed[3],
             k = .25 * t.wheelScale;
      t.s.speed = new V((-a + r + c - d) * k, (a + r + c + d) * k);
      t.s.turn = (a - r + c - d) * k / Trial.Lever / V.Rad;
      if (t.s.speed.Length > .03)
        moving = true;
      if (seq % 100 == 0)
        Debug.Log("FUSION step=" + seq + " speed=" + t.s.speed.Length +
                  " enc=" + string.Join(",", sample.ticks) + " " + Status);
    } catch (SocketException e) {
      Fail(t, e.Message);
    }
  }
  public void Dispose() {
    CloseMonitor();
    if (last != null && !failed)
      try {
        var b = Request(last, 2);
        udp.Send(b, b.Length, peer);
      } catch (SocketException) {
      }
    Brake();
    udp.Close();
  }
}
}
