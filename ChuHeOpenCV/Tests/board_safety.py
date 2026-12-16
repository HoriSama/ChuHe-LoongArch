"""Validate the guest servo on an isolated local simulation port."""
from pathlib import Path
import socket
import struct
import subprocess
import sys
import time
import zlib

ROOT = Path(__file__).resolve().parents[1]
REQUEST = struct.Struct("<13i")
COMMAND = struct.Struct("<8iI")

def packet(seq, flags=0, fwd=300, right=0, enc=0, gyro=0, tof=900):
    data = REQUEST.pack(0x32464843, seq, seq*10, flags, fwd, right, 0,
                        enc, 0, 0, 0, gyro, tof)
    return data + struct.pack("<I", zlib.crc32(data))

def tune(kp=550000, speed=600):
    payload = packet(3,1) + struct.pack("<7i",kp,3000000,3000,speed,0,0,0)
    return payload + struct.pack("<I", zlib.crc32(payload))

def receive(sock, expected_peer=None):
    data, peer = sock.recvfrom(128)
    magic, seq, *body, crc = COMMAND.unpack(data)
    if (magic != 0x31444d43 or zlib.crc32(data[:-4]) != crc
            or expected_peer is not None and expected_peer != peer):
        raise ValueError("Invalid simulation response")
    return peer, seq, body

def run_case(name, fault, request):
    log = ROOT / "Logs" / f"board-{name}-{time.time_ns()}.txt"
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock, log.open("wb") as output:
        sock.bind(("127.0.0.1", 18623))
        sock.settimeout(30)
        proc = subprocess.Popen([sys.executable, "Fusion/linux.py", "drivecar"],
                                cwd=ROOT, stdout=output, stderr=subprocess.STDOUT)
        try:
            peer, seq, _ = receive(sock)
            if seq != 0:
                raise ValueError("Missing initial handshake")
            sock.settimeout(5)
            for seq, command in enumerate((packet(1, 1, -300),packet(2, 1, 300, 300)),1):
                sock.sendto(command, peer)
                _, ack, values = receive(sock, peer)
                if ack != seq or values[4:] != [1,0]:
                    raise ValueError(values)
                if seq == 1 and not all(v < 0 for v in values[:4]):
                    raise ValueError(("reverse",values))
                if seq == 2 and not (values[0] == values[3] == 0 and values[1] == values[2] > 0):
                    raise ValueError(("diagonal",values))
            # The heartbeat must neither increment the sequence nor issue PWM.
            sock.sendto(packet(3, 3),peer)
            if request is not None:
                sock.sendto(request,peer)
            _, ack, result = receive(sock,peer)
            if ack != 3 or result != [0,0,0,0,0,fault]:
                raise ValueError((name,ack,result))
            print("PASS reverse diagonal heartbeat",name,"PWM",result[:4],"fault",fault,flush=True)
        finally:
            proc.wait(timeout=20)

if __name__ == "__main__":
    run_case("tof",2,packet(3,tof=-1))
    run_case("gyro",2,packet(3,gyro=8001))
    run_case("encoder",2,packet(3,enc=500))
    run_case("silence",4,None)
    run_case("gain",2,tune(kp=2000001))
    run_case("speed",2,tune(speed=1001))
    corrupted=bytearray(tune())
    corrupted[69] ^= 1
    run_case("bench-crc",1,corrupted)
