import subprocess as sp, hashlib,json,base64,zlib,concurrent.futures,os
from pathlib import Path
os.chdir(Path(__file__).resolve().parent)
Path('packages').mkdir(exist_ok=True)
items=json.loads(Path('packages.json').read_text())
assert sum(i[2] for i in items)<100000000
def package(item):
    branch,name,size,expected=item
    p=Path('packages',name)
    if not p.exists():
        url=f'https://dl-cdn.alpinelinux.org/alpine/v3.25/{branch}/loongarch64/{name}'
        data=sp.check_output(['curl.exe','-fsSL','--retry','3','--max-time','120','--max-filesize',str(size),url])
    else:
        data=p.read_bytes()
    assert len(data)==size,name
    raw=data
    for _ in range(2):
        d=zlib.decompressobj(31)
        d.decompress(raw)
        block=raw[:len(raw)-len(d.unused_data)]
        raw=d.unused_data
    assert 'Q1'+base64.b64encode(hashlib.sha1(block).digest()).decode()==expected,name
    if not p.exists():p.write_bytes(data)
    print('INDEX_OK',name,size,flush=True)
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as ex:
    list(ex.map(package,items))
