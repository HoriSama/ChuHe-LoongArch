#include "board_config.hpp"
#include <poll.h>
#include <unistd.h>
static int boardSocket(){
    int server=socket(AF_INET,SOCK_STREAM,0),one=1;
    sockaddr_in addr{};
    addr.sin_family=AF_INET;
    addr.sin_port=htons(18627);
    inet_pton(AF_INET,BOARD_IP,&addr.sin_addr);
    setsockopt(server,SOL_SOCKET,SO_REUSEADDR,&one,sizeof one);
    if(bind(server,(sockaddr*)&addr,sizeof addr)||listen(server,1))return -1;
    pollfd p{server,POLLIN,0};
    if(poll(&p,1,25000)<=0)return -1;
    socklen_t n=sizeof addr;
    int fd=accept(server,(sockaddr*)&addr,&n);
    close(server);
    if(fd<0 || addr.sin_addr.s_addr!=inet_addr(PC_IP))return -1;
    timeval tv{8,0};
    setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&tv,sizeof tv);
    setsockopt(fd,SOL_SOCKET,SO_SNDTIMEO,&tv,sizeof tv);
    return fd;
}
