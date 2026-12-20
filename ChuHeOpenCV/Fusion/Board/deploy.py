from pathlib import Path
import tarfile,base64,hashlib,io,socket,subprocess,time,zipfile
here=Path(__file__).resolve().parent
host='192.168.2.20'
def shell(cmd,delay=350):
    return subprocess.check_output(['pwsh.exe','-NoProfile','-File',str(here/'console.ps1'),cmd,str(delay)],timeout=10).decode(errors='replace')
def deploy():
    data=io.BytesIO()
    src=here.parent/'Vision'
    with zipfile.ZipFile(data,'w',zipfile.ZIP_DEFLATED) as z:
        for f in [*src.glob('*.hpp'),src/'vision.cpp',here/'socket.hpp',here/'servo.cpp',here.parents[2]/'src/control.hpp']:
            z.write(f,f.name)
        apk=src/'packages/opencv-dev-4.13.0-r1.apk'
        if hashlib.sha256(apk.read_bytes()).hexdigest()!='e8fb74d1c22f228694e7003c2226a706f12daa9e179e33c6abe3cf76b5c22175':
            raise ValueError('Unexpected OpenCV headers')
        with tarfile.open(apk,ignore_zeros=True) as archive:
            for item in archive:
                if not item.isfile() or not item.name.startswith('usr/include/opencv4/opencv2/'):continue
                name=item.name[20:]
                content=archive.extractfile(item).read()
                if name=='opencv2/core/types.hpp':
                    # 4.5.2 passes Size and Point indirectly on this LoongOS ABI.
                    for old,new in [(b'Size_(const Size_& sz) = default;',b'Size_(const Size_& sz):width(sz.width),height(sz.height) {}'),
                                    (b'Point_(const Point_& pt) = default;',b'Point_(const Point_& pt):x(pt.x),y(pt.y) {}')]:
                        if content.count(old)!=1:raise ValueError(old)
                        content=content.replace(old,new)
                z.writestr(zipfile.ZipInfo(name),content,zipfile.ZIP_DEFLATED)
    blob=data.getvalue()
    digest=hashlib.sha256(blob).hexdigest()
    path='/tmp/chuhe/full-'+digest[:14]
    state=shell(f'mkdir -p /tmp/chuhe && if test -f {path}/passed; then echo CACHE_OK; elif test -e {path} || test -e {path}.log; then echo INCOMPLETE; else echo NEW; fi').splitlines()
    if 'CACHE_OK' in state:return path
    if 'INCOMPLETE' in state:
        # Leave earlier build evidence intact, including compiler errors.
        path+='-'+str(time.time_ns())
    elif 'NEW' not in state:raise RuntimeError(state)
    code=f"""import socket,os,hashlib,io,zipfile
s=socket.socket()
s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
s.bind(('{host}',18631))
s.listen(1)
s.settimeout(15)
c,a=s.accept()
if a[0]!='192.168.2.10':raise ValueError(a)
c.settimeout(8)
b=c.makefile('rb').read({len(blob)})
if hashlib.sha256(b).hexdigest()!='{digest}':raise ValueError('digest')
os.mkdir('{path}')
os.chdir('{path}')
zipfile.ZipFile(io.BytesIO(b)).extractall()
c.sendall(b'OK')
"""
    flags='g++ -std=c++17 -O2 -ffp-contract=off -Wall -Wextra'
    build=f'{flags} servo.cpp -o servo && {flags} -DCHUHE_BOARD -I. vision.cpp -o vision -L/usr/lib64 -lopencv_imgproc -lopencv_core && ./vision --test && touch passed'
    cmd="""(python3 -c 'import base64;exec(base64.b64decode("%s"))' && cd %s && ( %s ); echo $? >%s/rc) >%s.log 2>&1 &"""%(base64.b64encode(code.encode()).decode(),path,build,path,path)
    print(path,flush=True)
    shell(cmd,600)
    with socket.create_connection((host,18631),6) as c:
        c.sendall(blob)
        if c.makefile('rb').read(2)!=b'OK':raise RuntimeError(path+'.log')
    for _ in range(60):
        time.sleep(2)
        msg=shell(f'if test -f {path}/rc; then cat {path}/rc; tail -10 {path}.log; fi',450)
        if '0' in msg.splitlines():return path
        if any(x.isdigit() for x in msg.splitlines()):raise RuntimeError(msg)
    raise TimeoutError(path)
if __name__=='__main__': print(deploy())
