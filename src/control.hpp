#pragma once
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
struct Twist {
  double x, y, w;
}; // forward, right, clockwise
struct Wheels {
  double v[4];
};
namespace Mecanum {
inline Wheels inverse(Twist t) {
  double a = t.x, b = t.y, c = .27 * t.w;
  return {{a + b + c, a - b - c, a - b + c, a + b - c}};
}
inline Twist forward(Wheels q) {
  auto v = q.v;
  double a = v[0], b = v[1], c = v[2], d = v[3];
  return {(a + b + c + d) / 4, (a - b - c + d) / 4, (a - b + c - d) / 1.08};
}
} // namespace Mecanum
inline double limit(double x, double r) { return fmax(-r, fmin(x, r)); }
struct PID {
  double integral = 0, prev = 0;
  double run(double ref, double v, double dt, double kp=.55, double ki=3, double kd=.003) {
    double e = ref - v;
    double trial = limit(integral + ki * e * dt, .5);
    double u = ref / 1.5 + kp * e + trial + kd * (e - prev) / dt;
    if (fabs(u) < 1 || u * e < 0)
      integral = trial;
    prev = e;
    return limit(u, 1);
  }
};
struct Motor {
  double velocity = 0, distance = 0, load = .08, tau = .14, slip = .025;
  double step(double pwm, double dt) {
    velocity +=
        (1.5 * limit(pwm, 1) * (1 - load) - velocity) * (1 - exp(-dt / tau));
    distance += velocity * dt;
    return velocity * (1 - slip) * dt;
  }
  int ticks() const { return int(round(distance * 4000)); }
};
struct Encoder {
  int previous = 0;
  double delta(int count) {
    double d = (double(count) - previous) / 4000;
    previous = count;
    return d;
  }
};
struct IMU {
  double yaw;
  bool valid() const { return fabs(yaw) < 1000; }
};
struct TOF {
  int mm;
  bool valid() const { return mm > 0 && mm <= 8000; }
};
struct Vision {
  int angle, range;
  bool valid() const {
    return fabs(double(angle)) <= 1000 &&
           (range == -1 || (range >= 0 && range <= 12000));
  }
};
struct Sensors {
  int32_t magic, seq, ms, tick[4], yaw, tof, angle, range;
  uint32_t crc;
};
struct Command {
  int32_t magic = 0x31444d43, seq = 0, pwm[4] = {}, state = 0, fault = 0;
  uint32_t crc = 0;
};
static_assert(sizeof(Sensors) == 48 && sizeof(Command) == 36);
namespace Communication {
template <class T> uint32_t crc(const T &f) {
  auto b = (const unsigned char *)&f;
  uint32_t c = ~0u;
  for (unsigned i = 0; i < sizeof(T) - 4; i++) {
    c ^= b[i];
    for (int j = 0; j < 8; j++)
      c = (c >> 1) ^ ((c & 1) ? 0xedb88320u : 0);
  }
  return ~c;
}
} // namespace Communication
struct HAL {
  virtual bool read(Sensors &) = 0;
  virtual bool write(Command) = 0;

protected:
  ~HAL() = default;
};
struct BoardHAL
    : HAL { // BSP supplies calibrated frames and signed duty commands
  bool (*sample)(Sensors &);
  bool (*apply)(const int32_t *);
  BoardHAL(bool (*s)(Sensors &), bool (*a)(const int32_t *))
      : sample(s), apply(a) {}
  bool read(Sensors &s) override {
    if (!sample(s))
      return false;
    s.magic = 0x31534e53;
    s.crc = Communication::crc(s);
    return true;
  }
  bool write(Command c) override { return apply(c.pwm); }
};
struct Localization {
  double x = 0, y = 0, yaw = 0;
  void update(Wheels d, IMU imu) {
    Twist t = Mecanum::forward(d);
    yaw = imu.yaw;
    x += cos(yaw) * t.x - sin(yaw) * t.y;
    y += sin(yaw) * t.x + cos(yaw) * t.y;
  }
};
struct Mapping {
  bool occupied[80][80] = {};
  void mark(Localization p, TOF t) {
    if (t.mm == 8000)
      return;
    int i = int(40 + 5 * (p.x + cos(p.yaw) * t.mm * .001)),
        j = int(40 + 5 * (p.y + sin(p.yaw) * t.mm * .001));
    if (i >= 0 && i < 80 && j >= 0 && j < 80)
      occupied[i][j] = true;
  }
};
struct Planning {
  Twist plan(Vision v, TOF t) {
    if (t.mm < 390)
      return {0, .22, -.5};
    if (v.range < 0)
      return {0, 0, .6};
    return {limit((v.range - 200) * .001, .65), 0, limit(.0025 * v.angle, 1)};
  }
};
struct Mission {
  Planning planner;
  Mapping map;
  Localization pose;
  Encoder enc[4];
  PID pid[4];
  Wheels target{};
  int last = 0, ms = 0;
  Command run(const Sensors &s) {
    Command out;
    out.seq = s.seq;
    if (s.magic != 0x31534e53 || s.crc != Communication::crc(s) || s.seq <= 0 ||
        s.seq > 100000000 || s.seq != last + 1 || s.ms != s.seq * 20) {
      out.fault = 1;
      return out;
    }
    IMU imu{s.yaw * .001};
    TOF tof{s.tof};
    Vision vision{s.angle, s.range};
    if (!imu.valid() || !tof.valid() || !vision.valid() ||
        fabs(imu.yaw - pose.yaw) > .2) {
      out.fault = 2;
      return out;
    }
    Wheels d{};
    Encoder tmp[4];
    memcpy(tmp, enc, sizeof enc);
    for (int i = 0; i < 4; i++) {
      d.v[i] = tmp[i].delta(s.tick[i]);
      if (fabs(d.v[i]) > .04) {
        out.fault = 2;
        return out;
      }
    }
    memcpy(enc, tmp, sizeof enc);
    last = s.seq;
    ms = s.ms;
    pose.update(d, imu);
    map.mark(pose, tof);
    if (vision.range >= 0 && vision.range <= 260) {
      out.state = 2;
      return out;
    }
    out.state = 1;
    auto goal = Mecanum::inverse(planner.plan(vision, tof));
    for (int i = 0; i < 4; i++) {
      target.v[i] += limit(goal.v[i] - target.v[i], .03);
      out.pwm[i] =
          int(round(1000 * pid[i].run(target.v[i], d.v[i] / .02, .02)));
    }
    return out;
  }
};
