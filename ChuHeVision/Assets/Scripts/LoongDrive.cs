using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using static System.Math;
namespace ChuHe {
public sealed class LoongDrive : IDisposable {
  readonly UdpClient udp =
      new UdpClient(new IPEndPoint(IPAddress.Loopback, 18623));
  IPEndPoint peer;
  readonly Sample sample = new Sample();
  readonly double[] speed = new double[4];
  readonly int[] pwm = new int[4];
  int seq;
  bool reset = true;
  public bool failed, moving;
  public int Count => seq;
  public string Status => failed ? "FAULT / PWM 0"
                          : peer == null
                              ? "WAIT"
                              : "100 Hz sim   PWM " + string.Join("  ", pwm);
  public LoongDrive(Trial t) {
    t.actuator = Step;
    t.stopMotor = Brake;
    Debug.Log("FUSION_READY");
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
    Array.Clear(pwm, 0, 4);
  }
  void Fail(Trial t, string why) {
    failed = true;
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
      var msg = Request(t, reset ? 1 : 0);
      reset = false;
      udp.Send(msg, msg.Length, peer);
      if (!udp.Client.Poll(250000, SelectMode.SelectRead)) {
        Fail(t, "timeout");
        return;
      }
      IPEndPoint ep = null;
      var b = udp.Receive(ref ep);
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
        pwm[i] = v;
        speed[i] += (v * .0015 * (.94 - .005 * i) - speed[i]) *
                    (1 - Exp(-Trial.Step / .048));
        t.s.distance[i] += speed[i] * Trial.Step;
      }
      double a = speed[0], r = speed[1], c = speed[2], d = speed[3],
             k = .25 * .997;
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
