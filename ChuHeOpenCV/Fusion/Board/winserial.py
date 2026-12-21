"""Windows serial console, 8N1, no flow control, no third-party dependencies."""
import ctypes as ct
from ctypes import wintypes as w
import re
import time

class DCB(ct.Structure):
    _fields_ = [('length', w.DWORD), ('baud', w.DWORD), ('flags', w.DWORD),
                ('reserved', w.WORD), ('xon_limit', w.WORD), ('xoff_limit', w.WORD),
                ('bits', w.BYTE), ('parity', w.BYTE), ('stop', w.BYTE),
                ('chars', ct.c_char * 5), ('reserved1', w.WORD)]

def exchange(cfg, cmd, delay):
    k = ct.WinDLL('kernel32', use_last_error=True)
    k.CreateFileW.argtypes = [w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE]
    k.CreateFileW.restype = w.HANDLE
    port = cfg['port']
    for attempt in range(11):
        handle = k.CreateFileW('\\\\.\\'+port, 0xc0000000, 0, None, 3, 0, None)
        if handle != w.HANDLE(-1).value:
            break
        err = ct.get_last_error()
        if err == 5 and attempt < 10:
            time.sleep(.25)
            continue
        raise OSError(f'{port}: {ct.WinError(err)}. Check USB, board.local.json and other serial terminals.')
    h = w.HANDLE(handle)
    def call(fn, *args):
        if not fn(h, *args):
            raise ct.WinError(ct.get_last_error())
    def send(line):
        data = (line+'\r').encode('ascii')
        n = w.DWORD()
        call(k.WriteFile, data, len(data), ct.byref(n), None)
        if n.value != len(data):
            raise OSError(f'{port}: short write')
    def read():
        buf = ct.create_string_buffer(16384)
        n = w.DWORD()
        call(k.ReadFile, buf, len(buf), ct.byref(n), None)
        return buf.raw[:n.value].decode(errors='replace')
    try:
        d = DCB()
        d.length = ct.sizeof(d)
        call(k.GetCommState, ct.byref(d))
        d.baud, d.flags, d.bits, d.parity, d.stop = cfg['baud'], 1, 8, 0, 0
        call(k.SetCommState, ct.byref(d))
        limits = (w.DWORD*5)(0xffffffff,0,0,0,2000)
        call(k.SetCommTimeouts, ct.byref(limits))
        send('')
        prompt = re.compile(r'(?m)^[\w.-]+@'+re.escape(cfg['hostname'])+r'(?:[: ][^\r\n]*)?[#$] *\Z')
        answer = ''
        for _ in range(20):
            time.sleep(.06)
            answer += read()
            if prompt.search(answer):
                break
        else:
            raise RuntimeError(f'{port}: no matching shell prompt for {cfg["hostname"]}. Check board login and baud.')
        send(cmd)
        time.sleep(delay/1000)
        answer = read()
        for _ in range(10):
            if prompt.search(answer):
                break
            time.sleep(.04)
            answer += read()
        return answer
    finally:
        k.CloseHandle(h)
