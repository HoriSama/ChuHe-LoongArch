using UnityEngine;
using System;
using System.Net;
using System.Net.Sockets;

public sealed class River : MonoBehaviour {
  UdpClient udp;
  IPEndPoint peer;
  Transform car, gem;
  Transform[] wheel = new Transform[4];
  float[] speed = new float[4], ticks = new float[4];
  int[] pwm = new int[4];
  public float slip = .025f, load = .08f, tau = .14f;
  float yaw, last, sendTime;
  int frame, state, fault;
  bool online, autoTest;
  byte[] packet;
  GameObject Box(string n, Vector3 pos, Vector3 size, Color c,
                 Transform parent = null) {
    var o = GameObject.CreatePrimitive(PrimitiveType.Cube);
    o.name = n;
    o.transform.SetParent(parent, false);
    o.transform.localPosition = pos;
    o.transform.localScale = size;
    o.GetComponent<Renderer>().material.color = c;
    return o;
  }
  void Start() {
    Application.runInBackground = true;
    Application.targetFrameRate = 50;
    QualitySettings.vSyncCount = 0;
    autoTest = Array.IndexOf(Environment.GetCommandLineArgs(), "-check") >= 0;
    udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 18622));
    var camera = new GameObject("Overhead").AddComponent<Camera>();
    camera.transform.position = new Vector3(0, 7, 0);
    camera.transform.rotation = Quaternion.Euler(90, 0, 0);
    camera.orthographic = true;
    camera.orthographicSize = 3.6f;
    camera.backgroundColor = new Color(.02f, .06f, .1f);
    camera.clearFlags = CameraClearFlags.SolidColor;
    var light = new GameObject("Sun").AddComponent<Light>();
    light.type = LightType.Directional;
    light.transform.rotation = Quaternion.Euler(60, -30, 0);
    Box("Floor", new Vector3(0, -.06f, 0), new Vector3(8, .1f, 6),
        new Color(.12f, .23f, .29f));
    Color grid = new Color(.48f, .65f, .65f);
    void Line(Vector3 p, Vector3 q) {
      var v = q - p;
      Box("Board", (p + q) * .5f + Vector3.down * .008f,
          new Vector3(.016f, .002f, v.magnitude), grid)
          .transform.rotation = Quaternion.LookRotation(v);
    }
    const float cell = .56f;
    for (int i = 0; i < 10; i++) {
      float z = (i - 4.5f) * cell;
      Line(new Vector3(-4 * cell, 0, z), new Vector3(4 * cell, 0, z));
    }
    Box("River", Vector3.down * .009f, new Vector3(8 * cell, .001f, cell),
        new Color(.06f, .4f, .52f));
    for (int side = -1; side <= 1; side += 2) {
      for (int i = -4; i <= 4; i++)
        Line(new Vector3(i * cell, 0, side * 4.5f * cell),
             new Vector3(i * cell, 0,
                         Mathf.Abs(i) == 4 ? 0 : side * .5f * cell));
      for (int j = -1; j <= 1; j += 2)
        Line(new Vector3(j * cell, 0, side * 4.5f * cell),
             new Vector3(-j * cell, 0, side * 2.5f * cell));
    }
    for (int s = -1; s <= 1; s += 2) {
      Box("Wall", new Vector3(4 * s, .15f, 0), new Vector3(.1f, .3f, 6),
          Color.white);
      Box("Wall", new Vector3(0, .15f, 3 * s), new Vector3(8, .3f, .1f),
          Color.white);
    }
    Box("Barrier", new Vector3(-1, .15f, 0), new Vector3(1.4f, .3f, .3f),
        Color.grey);
    gem = Box("Treasure", new Vector3(1, .12f, 1.7f), Vector3.one * .22f,
              Color.yellow)
              .transform;
    car = new GameObject("Chassis").transform;
    car.position = new Vector3(0, .12f, -1.8f);
    Box("Body", Vector3.zero, new Vector3(.24f, .12f, .32f), Color.cyan, car);
    Box("Front", new Vector3(0, .08f, .12f), new Vector3(.15f, .04f, .06f),
        Color.red, car);
    for (int i = 0; i < 4; i++)
      wheel[i] = Box("Wheel" + i,
                     new Vector3(i % 2 == 0 ? -.14f : .14f, -.055f,
                                 i < 2 ? .13f : -.13f),
                     new Vector3(.055f, .1f, .12f), Color.black, car)
                     .transform;
    Physics.SyncTransforms();
    Debug.Log("RIVER_READY");
    if (Array.IndexOf(Environment.GetCommandLineArgs(), "-motion") >= 0)
      MotionTests();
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
  static int I(byte[] b, int i) => BitConverter.ToInt32(b, 4 * i);
  void MotionTests() {
    int[,] modes = { { 400, 400, 400, 400 },
                     { -400, -400, -400, -400 },
                     { 400, -400, -400, 400 },
                     { 800, 0, 0, 800 },
                     { 400, -400, 400, -400 } };
    int failed = 0;
    for (int m = 0; m < 5; m++) {
      car.position = new Vector3(0, .12f, -1.8f);
      yaw = 0;
      Array.Clear(speed, 0, 4);
      Array.Clear(ticks, 0, 4);
      for (int i = 0; i < 4; i++)
        pwm[i] = modes[m, i];
      for (int j = 0; j < 40; j++)
        Integrate();
      float x = car.position.x, z = car.position.z + 1.8f;
      bool ok = m == 0   ? z > .3f && Mathf.Abs(x) < .03f
                : m == 1 ? z < -.3f && Mathf.Abs(x) < .03f
                : m == 2 ? x > .3f && Mathf.Abs(z) < .03f
                : m == 3 ? x > .3f && z > .3f && Mathf.Abs(x - z) < .04f
                         : yaw > 1 && Mathf.Abs(x) + Mathf.Abs(z) < .04f;
      if (!ok)
        failed++;
      Debug.Log("MOTION " + m + " right=" + x + " forward=" + z +
                " yaw=" + yaw + " pass=" + ok);
    }
    Application.Quit(failed);
  }
  void Integrate() {
    const float dt = .02f;
    for (int i = 0; i < 4; i++) {
      speed[i] += (pwm[i] * .0015f * (1 - load - .01f * i) - speed[i]) *
                  (1 - Mathf.Exp(-dt / tau));
      ticks[i] += speed[i] * dt * 4000;
      wheel[i].Rotate(1145.916f * speed[i] * dt, 0, 0);
    }
    float a = speed[0], b = speed[1], c = speed[2], d = speed[3],
          k = .25f * (1 - slip);
    yaw += (a - b + c - d) * k / .27f * dt;
    car.rotation = Quaternion.Euler(0, yaw * Mathf.Rad2Deg, 0);
    var next =
        car.position +
        car.TransformDirection(new Vector3(a - b - c + d, 0, a + b + c + d)) *
            k * dt;
    if (Mathf.Abs(next.x) < 3.7f && Mathf.Abs(next.z) < 2.7f &&
        !(Mathf.Abs(next.x + 1) < .94f && Mathf.Abs(next.z) < .39f))
      car.position = next;
    Physics.SyncTransforms();
  }
  void Step() {
    Integrate();
    var delta = gem.position - car.position;
    float angle = Vector3.SignedAngle(car.forward, delta, Vector3.up);
    bool seen = Mathf.Abs(angle) < 55 &&
                !Physics.Raycast(car.position + Vector3.up * .14f,
                                 delta.normalized, delta.magnitude);
    float range = Physics.Raycast(car.position + Vector3.up * .14f, car.forward,
                                  out var hit, 8)
                      ? hit.distance
                      : 8;
    int[] f = { 0x31534e53,
                ++frame,
                frame * 20,
                0,
                0,
                0,
                0,
                Mathf.RoundToInt(yaw * 1000),
                Mathf.RoundToInt(range * 1000),
                seen ? Mathf.RoundToInt(angle * Mathf.Deg2Rad * 1000) : 0,
                seen ? Mathf.RoundToInt(delta.magnitude * 1000) : -1,
                0 };
    for (int i = 0; i < 4; i++)
      f[3 + i] = Mathf.RoundToInt(ticks[i]);
    packet = new byte[48];
    Buffer.BlockCopy(f, 0, packet, 0, 48);
    BitConverter.GetBytes(Crc(packet)).CopyTo(packet, 44);
    Send();
  }
  void Send() {
    udp.Send(packet, packet.Length, peer);
    sendTime = Time.realtimeSinceStartup;
  }
  void Stop(int code) {
    Array.Clear(pwm, 0, 4);
    Array.Clear(speed, 0, 4);
    online = false;
    fault = code;
    Debug.Log("STOP fault=" + code + " frame=" + frame +
              " pwm=" + string.Join(",", pwm));
    if (autoTest && code != 0)
      Application.Quit(code);
  }
  void Update() {
    float now = Time.realtimeSinceStartup;
    if (online && now - last > .25f)
      Stop(4);
    if (online && now - sendTime > .06f)
      Send();
    if (udp.Available == 0)
      return;
    IPEndPoint ep = null;
    var b = udp.Receive(ref ep);
    if (b.Length != 36 || I(b, 0) != 0x31444d43 ||
        BitConverter.ToUInt32(b, 32) != Crc(b)) {
      if (online)
        Stop(1);
      return;
    }
    if (I(b, 1) == 0 && !online && frame == 0) {
      peer = ep;
      online = true;
      last = now;
      Step();
      return;
    }
    if (!online || !ep.Equals(peer) || I(b, 1) != frame)
      return;
    state = I(b, 6);
    fault = I(b, 7);
    if (state != 1 && state != 2 && fault == 0) {
      Stop(1);
      return;
    }
    for (int i = 0; i < 4; i++) {
      int v = I(b, i + 2);
      if (v > 1000 || v < -1000) {
        Stop(2);
        return;
      }
      pwm[i] = v;
    }
    if (fault != 0 || state == 2) {
      Debug.Log("RESULT state=" + state + " fault=" + fault +
                " frames=" + frame +
                " distance=" + Vector3.Distance(car.position, gem.position));
      Stop(fault);
      if (autoTest)
        Application.Quit(fault);
      return;
    }
    last = now;
    Step();
  }
  void OnGUI() {
    GUI.Box(new Rect(10, 10, 450, 65), "");
    GUI.Label(new Rect(20, 20, 700, 30),
              "CHUHE   /   " + (online ? "LIVE" : "STOP") + "    t " +
                  (frame * .02f).ToString("F2") + " s     state " + state +
                  "   fault " + fault);
    GUI.Label(new Rect(20, 48, 700, 30), "PWM    " + string.Join("    ", pwm));
  }
  void OnDestroy() { udp?.Close(); }
}
