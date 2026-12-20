#include "board_config.hpp"
#include "control.hpp"
#include <arpa/inet.h>
#include <string.h>
#include <poll.h>
#include <unistd.h>
#include <errno.h>
struct Request {
  int32_t magic, seq, ms, flags, forward, right, turn, count[4], gyro, tof;
  uint32_t crc;
};
static_assert(sizeof(Request) == 56);
// Optional bench envelope. A plain request keeps the original race protocol.
struct BenchRequest {
  Request base;
  int32_t kp, ki, kd, wheel[4]; // millionths, then millimetres/second
  uint32_t crc;
};
static_assert(sizeof(BenchRequest)==88);
struct Servo {
  PID pid[4];
  double ref[4] = {};
  int prev[4] = {};
  Localization pose;
  int last = 0;
  Command step(Request s, const BenchRequest *tune = nullptr) {
    Command c;
    c.seq = s.seq;
    if (s.magic != 0x32464843 || s.crc != Communication::crc(s) ||
        s.seq != last + 1 || s.ms != s.seq * 10LL || s.flags < 0 ||
        s.flags > 2) {
      c.fault = 1;
      return c;
    }
    if (tune && (tune->crc != Communication::crc(*tune) || s.flags>1)) {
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
    double kp=.55, ki=3, kd=.003;
    if (tune) {
      kp=tune->kp/1e6; ki=tune->ki/1e6; kd=tune->kd/1e6;
      if(kp<0 || kp>2 || ki<0 || ki>10 || kd<0 || kd>.02){
        c.fault=2;
        return c;
      }
      for(int i=0;i<4;i++){
        if(tune->wheel[i] < -1000 || tune->wheel[i] > 1000){
          c.fault=2;
          return c;
        }
        goal.v[i]=tune->wheel[i]*.001;
      }
      if (s.flags==1)
        printf("BENCH_PID %.3f %.3f %.4f\n",kp,ki,kd);
    }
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
      c.pwm[i] = int(round(1000 * pid[i].run(ref[i], delta.v[i] * 100, .01, kp, ki, kd)));
    }
    c.state = 1;
    return c;
  }
};
int main(int argc, char **argv) {
  int fd = socket(AF_INET, SOCK_DGRAM, 0);
  sockaddr_in local{};
  local.sin_family = AF_INET;
  local.sin_port = htons(18624);
  local.sin_addr.s_addr = htonl(INADDR_ANY);
  if (bind(fd, (sockaddr *)&local, sizeof local)) return 6;
  sockaddr_in a{};
  a.sin_family = AF_INET;
  a.sin_port = htons(argc>1 && !strcmp(argv[1],"panel") ? 18624 : 18623);
  inet_pton(AF_INET, PC_IP, &a.sin_addr);
  if (connect(fd,(sockaddr*)&a,sizeof a)) return 6;
  Servo ctrl;
  int handshakeMisses=0, duplicates=0;
  Request previous{};
  Command cached{};
  auto tx = [&](Command c) {
    c.crc = Communication::crc(c);
    auto n=sendto(fd, &c, sizeof c, 0, (sockaddr *)&a, sizeof a);
    return n == sizeof c;
  };
  tx({});
  for (;;) {
    pollfd p{fd, POLLIN, 0};
    BenchRequest packet{};
    auto &s=packet.base;
    auto ready = poll(&p,1,1500);
    auto n = (ready > 0 && (p.revents & POLLIN))
                 ? recvfrom(fd,&packet,sizeof packet,MSG_TRUNC,nullptr,nullptr) : -1;
    if (ready > 0 && !(p.revents & POLLIN)) {
      if(handshakeMisses++ < 5){ tx({}); continue; }
    }
    if (n != sizeof s && n != sizeof packet) {
      if(ctrl.last==0 && handshakeMisses++ < 5){ tx({}); continue; }
      Command stop;
      stop.seq = ctrl.last + 1;
      stop.fault = 4;
      tx(stop);
      puts("FUSION_TIMEOUT PWM=0");
      return 4;
    }
    handshakeMisses=0;
    if (n==sizeof s && s.flags == 3 && s.magic == 0x32464843 && s.seq == ctrl.last + 1 &&
        s.crc == Communication::crc(s))
      continue;
    // Re-send the last reply only for a byte-identical race request.
    // Bound duplicate traffic so it cannot keep a stopped session alive.
    if(n==sizeof s && ctrl.last>0 && s.seq==ctrl.last &&
       !memcmp(&s,&previous,sizeof s) && duplicates++<2){
      if(!tx(cached))return 4;
      continue;
    }
    auto c = ctrl.step(s, n==sizeof packet ? &packet : nullptr);
    duplicates=0;
    if(n==sizeof s && !c.fault){previous=s;cached=c;}
    if (c.seq % 100 == 0 || c.fault || c.state == 2)
      printf("BOARD step=%d pose=%.3f,%.3f target=%d,%d PWM=%d,%d,%d,%d "
             "state=%d fault=%d\n",
             c.seq, ctrl.pose.x, ctrl.pose.y, s.forward, s.right, c.pwm[0],
             c.pwm[1], c.pwm[2], c.pwm[3], c.state, c.fault);
    if (!tx(c))
      return 4;
    if (c.fault || c.state == 2)
      return c.fault;
  }
}
