import urllib.request as u,hashlib,json,zipfile,concurrent.futures
from pathlib import Path
base='https://dl-cdn.alpinelinux.org/alpine/v3.25/'
def get(url,name,sha=None):
 p=Path(name)
 if not p.exists():p.write_bytes(u.urlopen(url,timeout=120).read())
 h=hashlib.sha256(p.read_bytes()).hexdigest()
 print(name,p.stat().st_size,h,flush=True)
 if sha and sha!=h:raise ValueError(name)
def root():
 url=base+'releases/loongarch64/alpine-minirootfs-3.25.0-loongarch64.tar.gz'
 get(url,'vm/root.gz',u.urlopen(url+'.sha256').read().decode().split()[0])
def zig():
 z=json.load(u.urlopen('https://ziglang.org/download/index.json'))['0.15.2']['x86_64-windows']
 get(z['tarball'],'tools/zig.zip',z['shasum'])
 zipfile.ZipFile('tools/zig.zip').extractall('tools')
def kernel():get(base+'main/loongarch64/linux-lts-7.3.9-r0.apk','vm/kernel.apk')
with concurrent.futures.ThreadPoolExecutor() as ex:
 for f in [ex.submit(fn) for fn in (root,kernel,zig)]:
  try:f.result()
  except Exception as e:print(repr(e))
