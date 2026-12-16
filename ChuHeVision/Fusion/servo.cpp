#include "../../src/control.hpp"
#include <arpa/inet.h>
#include <poll.h>
#include <unistd.h>
struct Request {
  int32_t magic, seq, ms, flags, forward, right, turn, count[4], gyro, tof;
  uint32_t crc;
};
static_assert(sizeof(Request) == 56);
struct Servo {
  PID pid[4];
  double ref[4] = {};
  int prev[4] = {};
  Localization pose;
  int last = 0;
  Command step(Request s) {
    Command c;
    c.seq = s.seq;
    if (s.magic != 0x32464843 || s.crc != Communication::crc(s) ||
        s.seq != last + 1 || s.ms != s.seq * 10LL || s.flags < 0 ||
        s.flags > 2) {
      c.fault = 1;
      return c;
    }
    last = s.seq;
    if (s.flags == 2) {
      c.state = 2;
      return c;
    }
    if (fabs(double(s.forward)) > 1500 || fabs(double(s.right)) > 1500 ||
        fabs(double(s.turn)) > 5000 || fabs(double(s.gyro)) > 8000 ||
        s.tof < 0 || s.tof > 1500) {
      c.fault = 2;
      return c;
    }
    if (s.flags == 1) {
      pose = {};
      for (int i = 0; i < 4; i++) {
        prev[i] = s.count[i];
        pid[i] = {};
        ref[i] = 0;
      }
    }
    // ChuHe wheel convention mirrors the base project's lateral component.
    Wheels goal = Mecanum::inverse(
        {s.forward * .001, -s.right * .001, s.turn * .001 * .143 / .27});
    Wheels delta{};
    for (int i = 0; i < 4; i++) {
      double d = (double(s.count[i]) - prev[i]) *
                 (2 * 3.141592653589793 * .030 / 1024);
      if (fabs(d) > .020) {
        c.fault = 2;
        return c;
      }
      delta.v[i] = d;
      prev[i] = s.count[i];
    }
    auto vel = Mecanum::forward(delta);
    pose.update(Mecanum::inverse({vel.x, -vel.y, 0}),
                {pose.yaw + s.gyro * .00001});
    for (int i = 0; i < 4; i++) {
      ref[i] += limit(goal.v[i] - ref[i], .052);
      c.pwm[i] = int(round(1000 * pid[i].run(ref[i], delta.v[i] * 100, .01)));
    }
    c.state = 1;
    return c;
  }
};
int main() {
  int fd = socket(AF_INET, SOCK_DGRAM, 0);
  sockaddr_in a{};
  a.sin_family = AF_INET;
  a.sin_port = htons(18623);
  inet_pton(AF_INET, "10.0.2.2", &a.sin_addr);
  if (connect(fd, (sockaddr *)&a, sizeof a))
    return 5;
  Servo ctrl;
  auto tx = [&](Command c) {
    c.crc = Communication::crc(c);
    return send(fd, &c, sizeof c, 0) == sizeof c;
  };
  tx({});
  for (;;) {
    pollfd p{fd, POLLIN, 0};
    Request s{};
    if (poll(&p, 1, 1500) <= 0 ||
        recv(fd, &s, sizeof s, MSG_TRUNC) != sizeof s) {
      Command stop;
      stop.seq = ctrl.last + 1;
      stop.fault = 4;
      tx(stop);
      puts("FUSION_TIMEOUT PWM=0");
      return 4;
    }
    if (s.flags == 3 && s.magic == 0x32464843 && s.seq == ctrl.last + 1 &&
        s.crc == Communication::crc(s))
      continue;
    auto c = ctrl.step(s);
    if (c.seq % 100 == 0 || c.fault || c.state == 2)
      printf("LA464 step=%d pose=%.3f,%.3f target=%d,%d PWM=%d,%d,%d,%d "
             "state=%d fault=%d\n",
             c.seq, ctrl.pose.x, ctrl.pose.y, s.forward, s.right, c.pwm[0],
             c.pwm[1], c.pwm[2], c.pwm[3], c.state, c.fault);
    if (!tx(c))
      return 4;
    if (c.fault || c.state == 2)
      return c.fault;
  }
}
