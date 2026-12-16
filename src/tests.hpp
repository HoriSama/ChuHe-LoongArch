#pragma once
int tests() {
  int fail = 0;
  auto check = [&](bool b, const char *n) {
    printf("%s %s\n", b ? "PASS" : "FAIL", n);
    fail += !b;
  };
  Twist moves[] = {{1, 0, 0}, {-1, 0, 0}, {0, 1, 0}, {1, 1, 0}, {0, 0, 1}};
  double expected[][4] = {{1, 1, 1, 1},
                          {-1, -1, -1, -1},
                          {1, -1, -1, 1},
                          {2, 0, 0, 2},
                          {.27, -.27, .27, -.27}};
  const char *names[] = {"forward", "reverse", "strafe", "diagonal", "spin"};
  for (int j = 0; j < 5; j++) {
    auto t = moves[j];
    auto w = Mecanum::inverse(t);
    auto r = Mecanum::forward(w);
    bool ok = fabs(t.x - r.x) + fabs(t.y - r.y) + fabs(t.w - r.w) < 1e-8;
    for (int i = 0; i < 4; i++)
      ok &= fabs(w.v[i] - expected[j][i]) < 1e-8;
    check(ok, names[j]);
  }
  Motor motors[4];
  PID pid[4];
  Encoder enc[4];
  bool good = true;
  for (int i = 0; i < 4; i++) {
    auto &a = motors[i];
    a.load = .05 * i;
    double ref = .65 - i * .35, feedback = 0, travel = 0;
    for (int j = 0; j < 300; j++) {
      travel += a.step(pid[i].run(ref, feedback, .02), .02);
      feedback = enc[i].delta(a.ticks()) / .02;
    }
    good &= fabs(a.velocity - ref) < .015 &&
            fabs(travel - a.distance * (1 - a.slip)) < 1e-6;
    check(fabs(a.distance - a.ticks() / 4000.) < .00013, "encoder");
  }
  check(good, "four speed loops with load, inertia and slip");
  Mission m;
  Sensors s{0x31534e53, 1, 20, {}, 0, 800, 0, 1300, 0};
  check(m.run(s).fault == 1, "corrupt CRC");
  auto test = [&]() {
    s.crc = Communication::crc(s);
    return m.run(s);
  };
  s.tof = 0;
  check(test().fault == 2, "TOF");
  s.tof = 800;
  s.yaw = 800;
  check(test().fault == 2, "IMU");
  s.yaw = 0;
  s.tick[3] = 500;
  check(test().fault == 2, "encoder jump");
  s.tick[3] = 0;
  s.range = -2;
  check(test().fault == 2, "vision");
  s.range = 1000;
  check(test().state == 1 && m.target.v[0] == .03, "ramp");
  check(test().fault == 1, "replay");
  s.seq = 2;
  s.ms = 40;
  s.range = 200;
  auto stop = test();
  check(stop.state == 2 && !stop.pwm[0], "mission stop");
  printf("FAILURES=%d\n", fail);
  return fail;
}
