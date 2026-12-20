#include <opencv2/videoio.hpp>
#include <opencv2/imgproc.hpp>
#include <cstdio>
#include <chrono>
#include <iostream>
#include <arpa/inet.h>
#include <sys/socket.h>
#include <unistd.h>

int main(int argc,char **argv) {
  if(argc!=3)return 1;
  cv::VideoCapture cap(argv[1], cv::CAP_V4L2);
  if (!cap.isOpened()) {
    std::cerr << "CAMERA_OPEN_FAIL\n";
    return 2;
  }
  cap.set(cv::CAP_PROP_FRAME_WIDTH, 640);
  cap.set(cv::CAP_PROP_FRAME_HEIGHT, 480);
  cv::Mat bgr, mask;
  auto begin = std::chrono::steady_clock::now();
  int frames = 0, redPixels = 0;
  int fd = socket(AF_INET, SOCK_DGRAM, 0);
  sockaddr_in target{};
  target.sin_family = AF_INET;
  target.sin_port = htons(18630);
  if(fd<0 || inet_pton(AF_INET,argv[2],&target.sin_addr)!=1)return 4;
  while (frames < 30 && cap.read(bgr)) {
    cv::inRange(bgr, cv::Scalar(0, 0, 120), cv::Scalar(120, 160, 255), mask);
    int pixels = cv::countNonZero(mask);
    redPixels += pixels;
    cv::Moments m = cv::moments(mask, true);
    int cx = pixels ? static_cast<int>(m.m10 / m.m00) : -1;
    int cy = pixels ? static_cast<int>(m.m01 / m.m00) : -1;
    char packet[128];
    int n = snprintf(packet, sizeof(packet),
                     "{\"frame\":%d,\"red\":%d,\"cx\":%d,\"cy\":%d}",
                     frames + 1, pixels, cx, cy);
    if(sendto(fd,packet,n,0,reinterpret_cast<sockaddr*>(&target),sizeof target)!=n)return 5;
    ++frames;
  }
  close(fd);
  double seconds = std::chrono::duration<double>(
      std::chrono::steady_clock::now() - begin).count();
  std::cout << (frames==30?"CAMERA_OK":"CAMERA_INCOMPLETE") << " frames=" << frames
            << " size=" << bgr.cols << "x" << bgr.rows
            << " fps=" << (frames / seconds)
            << " avg_red=" << (frames ? redPixels / frames : 0) << '\n';
  return frames == 30 ? 0 : 3;
}
