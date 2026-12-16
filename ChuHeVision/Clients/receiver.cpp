// ChuHe Lab | Windows x64, C++17. Use x64 Native Tools Command Prompt.
// cl /EHsc /std:c++17 /O2 receiver.cpp ws2_32.lib
#include <winsock2.h>
#include <array>
#include <vector>
#include <string>
#include <cstdlib>
#include <cstdio>
#include <algorithm>
#include <stdexcept>
#include <cstdint>
#include <cmath>
#include <cstring>

void receive(SOCKET s, void *dst, int n) {
    char* p = static_cast<char*>(dst);
    while(n > 0) {
        int count = recv(s, p, n, 0);
        if(count <= 0) throw std::runtime_error("disconnected or timed out");
        p += count;
        n -= count;
    }
}
// Numeric fields in the simulator's compact header, including arrays.
double field(const std::string& json, const char *name, int index=0) {
    auto key = "\"" + std::string(name) + "\":";
    size_t p = json.find(key);
    if(p == std::string::npos) throw std::runtime_error("missing field");
    const char *start = json.c_str() + p + key.size();
    if(*start == '[') ++start;
    double result=0;
    for(int i=0; i<=index; ++i) {
        char *end=nullptr;
        result = std::strtod(start, &end);
        if(start==end || !std::isfinite(result)) throw std::runtime_error("bad numeric field");
        if(i<index && *end!=',') throw std::runtime_error("short array");
        start=end+1;
    }
    return result;
}
struct Input {
    int width=0,height=0;
    std::vector<uint8_t> rgb;
    std::array<double,8> ir{},tof{};
    std::array<double,4> encoder{};
    double yaw=0,gyro=0,time=0;
};
struct Velocity {double right,forward,yaw;};
Velocity camera_deal(const Input& m) {
    // Replace here. Default demonstration is limited to a single live beacon.
    static bool acquired=false;
    int n=0;
    double moment=0;
    for(int i=0;i<m.width*m.height;i++){
        int r=m.rgb[i*3],g=m.rgb[i*3+1],b=m.rgb[i*3+2];
        if(r>160 && r-std::max(g,b)>80){++n;moment+=i%m.width;}
    }
    double bearing=0;
    if(n>m.width*m.height*.003){
        bearing=moment/n/m.width*2.-1.;
        acquired=true;
    }
    if(!acquired || m.ir[0]<.06 || m.tof[0]<.06) return {0,0,0};
    return {std::clamp(.1*bearing,-.08,.08),.12,0};
}
int main(int argc,char **argv) {
    WSADATA ws{};
    if(WSAStartup(MAKEWORD(2,2),&ws)) return 1;
    SOCKET s=socket(AF_INET,SOCK_STREAM,IPPROTO_TCP);
    sockaddr_in addr{};
    addr.sin_family=AF_INET;
    addr.sin_port=htons(9321);
    addr.sin_addr.s_addr=htonl(INADDR_LOOPBACK);
    bool drive=argc>1 && !std::strcmp(argv[1],"--drive");
    int ret=0;
    try {
        if(connect(s,(sockaddr*)&addr,sizeof(addr))) throw std::runtime_error("start simulator first");
        DWORD timeout=4000;
        setsockopt(s,SOL_SOCKET,SO_RCVTIMEO,(const char*)&timeout,sizeof(timeout));
        Input m;
        for(int i=0;i<(drive?175:10);i++){
            uint32_t size=0;
            receive(s,&size,4);
            if(size==0 || size>65536) throw std::runtime_error("invalid header");
            std::string json(size,' ');
            receive(s,json.data(),static_cast<int>(size));
            m.width=(int)field(json,"width");m.height=(int)field(json,"height");
            if(m.width<=0 || m.width>1280 || m.height<=0 || m.height>960) throw std::runtime_error("invalid frame");
            m.rgb.resize(m.width*m.height*3);
            receive(s,m.rgb.data(),(int)m.rgb.size());
            for(int k=0;k<8;k++){
                m.ir[k]=field(json,"ir",k);m.tof[k]=field(json,"tof_m",k);
                if(k<4)m.encoder[k]=field(json,"enc",k);
            }
            m.yaw=field(json,"yaw_deg");m.gyro=field(json,"gyro_dps");m.time=field(json,"time_s");
            auto v=camera_deal(m);
            if(i%5==0) std::printf("%.2f s | %dx%d | IR %.4f | ToF %.3f m | FL %.0f\n",m.time,m.width,m.height,m.ir[0],m.tof[0],m.encoder[0]);
            if(drive){
                char cmd[128];
                int n=std::snprintf(cmd,sizeof cmd,"drive %.5f %.5f %.5f\n",v.right,v.forward,v.yaw);
                if(send(s,cmd,n,0)!=n)throw std::runtime_error("send failed");
            }
        }
    }catch(const std::exception& e){
        std::fprintf(stderr,"%s\n",e.what());ret=1;
    }
    if(drive)send(s,"stop\n",5,0);
    closesocket(s);WSACleanup();
    return ret;
}
