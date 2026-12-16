#include "control.hpp"
#include "tests.hpp"
#ifndef _WIN32
#include <arpa/inet.h>
#include <poll.h>
#include <unistd.h>
struct SimHAL : HAL {
  int fd = socket(AF_INET, SOCK_DGRAM, 0);
  bool open() {
    sockaddr_in a{};
    a.sin_family = AF_INET;
    a.sin_port = htons(18622);
    inet_pton(AF_INET, "10.0.2.2", &a.sin_addr);
    return connect(fd, (sockaddr *)&a, sizeof a) == 0;
  }
  bool write(Command c) override {
    c.crc = Communication::crc(c);
    return send(fd, &c, sizeof c, 0) == sizeof c;
  }
  bool read(Sensors &s) override {
    pollfd p{fd, POLLIN, 0};
    return poll(&p, 1, 200) > 0 &&
           recv(fd, &s, sizeof s, MSG_TRUNC) == sizeof s;
  }
  ~SimHAL() { close(fd); }
};
int drive(HAL &io) {
  Mission m;
  Sensors s{};
  Command c;
  for (int i = 0; i < 50; i++) {
    io.write(c);
    if (io.read(s))
      break;
    if (i == 49)
      return 4;
  }
  while (true) {
    c = m.run(s);
    if (s.seq % 25 == 1 || c.state == 2 || c.fault)
      printf("frame=%d pose=%.3f %.3f yaw=%.3f range=%d pwm=%d %d %d %d "
             "state=%d fault=%d\n",
             s.seq, m.pose.x, m.pose.y, m.pose.yaw, s.range, c.pwm[0], c.pwm[1],
             c.pwm[2], c.pwm[3], c.state, c.fault);
    if (!io.write(c))
      return 4;
    if (c.fault || c.state == 2)
      return c.fault;
    if (!io.read(s)) {
      Command stop;
      stop.seq = m.last + 1;
      stop.fault = 4;
      io.write(stop);
      puts("RX_TIMEOUT STOP");
      return 4;
    }
  }
}
#endif
int main(int argc, char **) {
#ifndef _WIN32
  if (argc > 1) {
    SimHAL link;
    return link.open() ? drive(link) : 4;
  }
#endif
  return tests();
}
