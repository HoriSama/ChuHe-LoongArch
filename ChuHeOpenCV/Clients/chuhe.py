"""负责收 Unity 发来的画面和传感器数据，再把控制指令发回去。"""

import json
import socket
import struct


class Car:
    def __init__(self, port=9321, timeout=5):
        self.sock = socket.create_connection(("127.0.0.1", port), timeout)
        self.sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)

    def _read(self, length):
        data = bytearray(length)
        view = memoryview(data)
        # 数据可能分好几次到，收够指定长度才返回。
        while view:
            n = self.sock.recv_into(view)
            if not n:
                raise EOFError("simulator disconnected")
            view = view[n:]
        return data

    def recv(self):
        # 前 4 个字节表示 JSON 有多长，JSON 后面紧跟着 RGB 图片。
        (n,) = struct.unpack("<I", self._read(4))
        if not 1 <= n <= 65536:
            raise ValueError("invalid header length")
        sensors = json.loads(self._read(n))
        w, h = sensors["width"], sensors["height"]
        if not (0 < w <= 1280 and 0 < h <= 960 and sensors["format"] == "RGB8"):
            raise ValueError("unexpected resolution or pixel format")
        rgb = self._read(w * h * 3)
        return sensors, rgb

    def drive(self, right=0, forward=0, yaw=0):
        self.sock.sendall(f"drive {right:.6f} {forward:.6f} {yaw:.5f}\n".encode("ascii"))

    def drive_pan(self, right, forward, pan_rate, yaw=0):
        """同时设置小车速度和云台转速，转速单位是度每秒。"""
        self.sock.sendall(
            f"drivepan {right:.6f} {forward:.6f} {yaw:.5f} {pan_rate:.5f}\n".encode("ascii")
        )

    def wheel(self, fl, fr, rl, rr):
        self.sock.sendall(f"wheel {fl:.5f} {fr:.5f} {rl:.5f} {rr:.5f}\n".encode("ascii"))

    def stop(self):
        self.sock.sendall(b"stop\n")

    def __enter__(self):
        return self

    def __exit__(self, *_):
        try:
            self.stop()
        except OSError:
            pass
        self.sock.close()


if __name__ == "__main__":
    # 单独运行这个文件只采集数据，小车不会收到运动指令。
    with Car() as car:
        for _ in range(10):
            m, pixels = car.recv()
            print(m["frame"], m["time_s"], "IR", m["ir"], "ToF", m["tof_m"])
    with open("frame.ppm", "wb") as f:
        f.write(f"P6\n{m['width']} {m['height']}\n255\n".encode())
        f.write(pixels)
    with open("frame.json", "w", encoding="utf-8") as f:
        json.dump(m, f, indent=2)
