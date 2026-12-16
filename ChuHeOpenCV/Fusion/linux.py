from pathlib import Path as P
import gzip,subprocess as sp,tarfile,zlib,hashlib,sys,os,stat
os.chdir(P(__file__).resolve().parents[2])
q=P('C:/Program Files/qemu')
def prepare():
 raw=P('vm/kernel.apk').read_bytes()
 def rest(b):
  d=zlib.decompressobj(31)
  d.decompress(b)
  return d.unused_data
 c=rest(raw)
 data=rest(c)
 k=tarfile.open('vm/kernel.apk',ignore_zeros=True)
 r=tarfile.open('vm/root.gz')
 sig=k.next().name
 P('vm/key').write_bytes(r.extractfile('./usr/share/apk/keys/'+sig.split('.RSA.')[1]).read())
 P('vm/sign').write_bytes(k.extractfile(sig).read())
 sp.run(['C:/Program Files/Git/usr/bin/openssl.exe','dgst','-sha1','-verify','vm/key','-signature','vm/sign'],input=c[:len(c)-len(data)],check=True)
 if b'datahash = '+hashlib.sha256(data).hexdigest().encode() not in k.extractfile('.PKGINFO').read():raise ValueError()
 P('vm/linux').write_bytes(k.extractfile('boot/vmlinuz-lts').read())
 prefix='lib/modules/7.3.9-0-lts/'
 deps={a:b.split() for a,b in (l.split(':') for l in k.extractfile(prefix+'modules.dep').read().decode().splitlines())}
 files={}
 def add(n):
  if n in files:return
  for dep in deps[n]:add(dep)
  files[n]=gzip.decompress(k.extractfile(prefix+n).read())
 for n in deps:
  if P(n).name in ['virtio_pci.ko.gz','virtio_net.ko.gz','virtio_blk.ko.gz','ext4.ko.gz','vfat.ko.gz','nls_cp437.ko.gz','nls_iso8859-1.ko.gz']:add(n)
 entries=[]
 for m in r:
  name=m.name.removeprefix('./')
  if name in ('','.'):continue
  entries.append((name,(stat.S_IFDIR if m.isdir() else stat.S_IFLNK if m.issym() else stat.S_IFREG)|m.mode,m.linkname.encode() if m.issym() else r.extractfile(m).read() if m.isfile() else b''))
 for n,b in files.items():entries.append((P(n).stem,0o100644,b))
 entries.append(('load',0o100755,''.join('insmod /'+P(n).stem+'\n' for n in files).encode()))
 
 P('vm/base').write_bytes(pack(entries))
def pack(entries):
 buf=bytearray()
 for i,(name,mode,b) in enumerate(entries,10000):
  n=name.encode()+b'\0'
  buf.extend(b'070701'+''.join('%08x'%v for v in [i,mode,0,0,1,0,len(b),0,0,0,0,len(n),0]).encode()+n)
  buf.extend(bytes(-len(buf)%4));buf.extend(b);buf.extend(bytes(-len(buf)%4))
 return buf
if not P('vm/base').exists():prepare()
vision=next((v for v in sys.argv[1:] if v in {'cvsetup','cvreplay','cvbuild','drivecar-cv','drivecar-cv-delay','drivecar-cv-plan','drivecar-cv-mission','drivecar-cv-pose','drivecar-cv-crc','cvtest'}),None)
cvroot=P("ChuHeOpenCV/Fusion/Vision")
extra=[]
disk=P("vm/vision.qcow2") if vision else P(os.getenv('CHUHE_COPY','vm/data.qcow2'))
if vision=='cvsetup':
 import json
 if not disk.exists():
  sp.run([q/'qemu-img.exe','convert','-O','qcow2','vm/data.qcow2',disk],check=True)
 bundle=cvroot/'bundle.tar'
 with tarfile.open(bundle,'w') as tar:
  for _,name,size,_ in json.loads((cvroot/'packages.json').read_text()):
   package=cvroot/'packages'/name
   if package.stat().st_size!=size:raise ValueError(name)
   tar.add(package,arcname=name)
 extra=['-drive',f'file={bundle.as_posix()},if=virtio,format=raw,readonly=on']
if disk.resolve().parent!=P('vm').resolve() or disk.suffix!='.qcow2':raise ValueError(disk)
fresh=not disk.exists()
if fresh:raise FileNotFoundError('Restore vm/data.qcow2 from a backup first')
panel='drivecar-panel' in sys.argv
ram='ChuHeOpenCV/Fusion/'+('panel-ram.gz' if panel else 'ram.gz')
init=P('init.sh').read_text()
if vision:
 ram='ChuHeOpenCV/Fusion/Vision/boot.gz'
 cases=' *'+vision+'*) chroot . sh /opt/chuhe/vision.sh '+vision+' ;;'
 init=init.replace(' *setupdev*)',cases+'\n *setupdev*)')
if panel:
 if 'chroot . /car drive' not in init:raise ValueError('missing guest drive entry')
 init=init.replace('chroot . /car drive','chroot . /car panel')
entries=[('init',0o100755,init.encode())]
entries.extend([('source',0o40755,b''),('source/src',0o40755,b'')])
for f in [P('CMakeLists.txt'),*P('src').glob('*.cpp'),*P('src').glob('*.hpp')]:
 entries.append(('source/'+f.as_posix(),0o100644,f.read_bytes()))
if vision:
 for src in ('vision.sh','vision.cpp','localization.hpp','mapping.hpp','planner.hpp','mission.hpp','frame.hpp'):
  entries.append(('source/'+src,0o100644,(cvroot/src).read_text(encoding='utf8').encode()))
if P('ChuHeOpenCV/Fusion/servo').exists():entries.append(('car',0o100755,P('ChuHeOpenCV/Fusion/servo').read_bytes()))
P(ram).write_bytes(gzip.compress(P('vm/base').read_bytes()+pack(entries+[('TRAILER!!!',0,b'')]),1))
sys.exit(sp.call([q/'qemu-system-loongarch64.exe','-M','virt-11.2','-cpu','la464','-m','1536','-smp','2','-bios',q/'share/edk2-loongarch64-code.fd','-kernel','vm/linux','-initrd',ram,'-append','console=ttyS0,115200 quiet rdinit=/init '+' '.join(sys.argv[1:]),'-drive',f'file={disk.as_posix()},if=virtio,format=qcow2'+('' if vision in ('cvsetup','cvbuild') else ',snapshot=on'),*extra,'-nic','user,model=virtio-net-pci','-nographic','-no-reboot']))

