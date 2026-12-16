import http.server as http,urllib.request as u,re,threading
from pathlib import Path
cache=Path('vm/repo')
cache.mkdir(exist_ok=True)
class Handler(http.BaseHTTPRequestHandler):
 def do_GET(self):
  if not re.fullmatch(r'/main/loongarch64/[a-zA-Z0-9+_.-]+\.(apk|tar.gz|adb)',self.path):return self.send_error(404)
  f=cache/self.path.split('/')[-1]
  try:
   if not f.exists():
    with u.urlopen('https://dl-cdn.alpinelinux.org/alpine/v3.25'+self.path,timeout=40) as r:
     data=r.read()
     with lock:
      if sum(i.stat().st_size for i in cache.iterdir())+len(data)>390000000:raise ValueError()
      f.write_bytes(data)
   self.send_response(200)
   self.send_header('Content-Length',str(f.stat().st_size))
   self.end_headers()
   self.wfile.write(f.read_bytes())
  except Exception as e:print(e,flush=True);self.send_error(502)
lock=threading.Lock()
server=http.ThreadingHTTPServer(('127.0.0.1',18621),Handler)
threading.Thread(target=server.serve_forever,daemon=True).start()
import vm
