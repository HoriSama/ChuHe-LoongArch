"""Create reproducible set of private release assets from tracked files and explicit build products."""
from pathlib import Path
import csv,hashlib,json,os,re,sys,subprocess as sp,zipfile
os.chdir(Path(__file__).resolve().parents[1])
version=Path("VERSION").read_text().strip()
if not re.fullmatch(r'v\d+\.\d+\.\d+',version):raise ValueError(version)
dest=Path('dist')/version
dest.mkdir(parents=True,exist_ok=True)
secret=re.compile(rb'-----BEGIN (?:\w+ )?PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{35,}|github_pat_[\w]{40,}|(?-i:\bAKIA[A-Z0-9]{16}\b)|(?<!PublicKey)(?<!<map )(?:password|token|secret)\s*[:=]\s*["\x27][^"\x27]{12,}["\x27]',re.I)
def check(p):
    if p.is_symlink() or p.name.lower() in ('id_rsa','id_ed25519','.git-credentials','.npmrc') or p.name.startswith('.env') or p.suffix.lower() in {'.pem','.pfx','.key'}:raise ValueError(p)
    if p.suffix.lower() not in {'.dll','.exe','.apk','.png','.jpg','.lib','.pdb','.a','.obj','.so'} and p.stat().st_size<16000000 and secret.search(p.read_bytes()):raise ValueError('review '+str(p))
def files(root):
    root=Path(root)
    if root.is_file():return [root]
    if not root.is_dir():raise FileNotFoundError(root)
    return [p for p in root.rglob('*') if p.is_file() and '__pycache__' not in p.parts]
def pack(name,items):
    path=dest/('ChuHe-'+version+'-'+name+'.zip')
    if path.exists():raise FileExistsError(path)
    tmp=path.with_suffix('.'+str(os.getpid())+'.building')
    with zipfile.ZipFile(tmp,'x',zipfile.ZIP_DEFLATED,compresslevel=2) as z:
        for p in sorted(set(items)):
            if p.is_absolute() or '..' in p.parts or not p.resolve().is_relative_to(Path.cwd()):raise ValueError(p)
            check(p)
            z.write(p,p.as_posix())
    with zipfile.ZipFile(tmp) as z:
        bad=z.testzip()
        if bad:raise ValueError(bad)
        print(name,len(z.namelist()),tmp.stat().st_size,flush=True)
    tmp.rename(path)
def tracked():
    return [Path(s.decode()) for s in sp.check_output(['git','ls-files','-z']).split(b'\0') if s]
root=Path('ChuHeOpenCV')
logs=root/'Logs'
caps=root/'Build/Captures'
def evidence():
    paths=[root/'Fusion/Board/Results.md']
    benchmark=['Speed-1797422132235840100','Speed-1797422568179661400',
               'Speed-1797423428883881200','Speed-1797423428884622400',
               'Speed-1797423922158313700','Speed-1797423922158995100']
    for name in benchmark:
        paths+=files(logs/name)
    paths.append(logs/'cvbuild-1797422400646734500.txt')
    paths+=files(logs/'Performance-1797424449402560100')
    paths+=files(caps/'Replays/20261216-203318-8240494-42')
    for batch in ('20261216_204213_9833957','20261216_204248_8238026'):
        paths+=files(caps/'Batch'/batch)
    for test in ('unit-final','audit','crc','verify-report','legacy','raw'):
        paths.append(logs/'Perf315'/(test+'.log'))
    imaging=logs/'Imaging-1797418346945793500'
    paths+=files(imaging)
    paths.append(logs/'cvbuild-1797418290397462900.txt')
    for test in ('unit','before-dim','before-glare'):
        paths.append(logs/'Optics314'/(test+'.log'))
    for batch in ('20261216_183318_1429900','20261216_183540_7123736'):
        paths+=files(caps/'Batch'/batch)
    for name in ['MissionReport-1797424449657547200','MapReport-1797424917537990900',
                 'LoongPoseReport-1797424917838605000','PlanReport-1797424917292190400',
                 'Recovery-1797424449941624800','Pose-1797424883834712600',
                 'MissionReport-1797415181334607200','MapReport-1797415684501677600',
                 'LoongPoseReport-1797415684688365300','PlanReport-1797415684399609000',
                 'Recovery-1797415181436358100','Pose-1797415649223296300',
                 'MissionReport-1797397182415096100','MapReport-1797397182717558100','LoongPoseReport-1797397182888782400','PlanReport-1797397182560593500','Recovery-1797396861402744000','Pose-1797397132202639400','MapReport-1797394038619306800']:
        paths+=files(logs/name)
    paths+=files(caps/'Replays/20261216-130017-4420980-317')
    paths+=files(caps/'Replays/20261216-180819-6066484-317')
    paths+=[logs/'cvbuild-1797415098536610000.txt']
    stamps={'1797415691568519600','1797415671564569500','1797397210067575100','1797397161184491200','1797397179556998000'}
    paths+=files(caps/'Batch/20261216_185535_5376626')
    paths.append(logs/'Optics314/clean42.log')
    paths.append(logs/'Optics314/mixed42.log')
    paths+=files(caps/'Replays/20261216-185617-2180563-42')
    stamps.update(['1797424928528148100','1797424959155934800'])
    stamps.update(['1797424904244572700','1797418569947828600','1797424390730163300','1797424434694969500'])
    stamps.update(['1797418531185978400','1797417192725843200','1797417335592354800'])
    for name in [n+'/speed.csv' for n in benchmark]+[imaging.name+'/summary.csv',
                 'MissionReport-1797424449657547200/missions.csv','MissionReport-1797415181334607200/missions.csv',
                 'MissionReport-1797397182415096100/missions.csv','MapReport-1797394038619306800/boards.csv']:
        with (logs/name).open(encoding='utf-8-sig',newline='') as f:
            for r in csv.DictReader(f):
                stamps.add(r['stamp'])
                paths+=files(caps/'Batch'/r['batch'])
    stamps.update(['1797415724436580400','1797415738512331900','1797415764143903100'])
    for batch in ('20261216_180902_6528106','20261216_180929_1631551'):
        paths+=files(caps/'Batch'/batch)
    for test in ('unit','suite','demo','crc','raw','tiles','report-view','replay-view'):
        paths.append(logs/'RGB-1797405586785'/(test+'.log'))
    stress=logs/'Stress316'
    for name in ('suite','targeted','final','1797430383671044000','1797430449910962100','1797432896751634000'):
        run=stress/name
        summary=json.loads((run/'summary.json').read_text(encoding='utf8'))
        if not summary['complete'] or (name!='suite' and summary['failures']):
            raise ValueError('Incomplete stress evidence '+name)
        paths.extend(p for p in files(run) if p.suffix in {'.log','.html','.json','.csv','.txt','.ppm'})
        with (run/'results.csv').open(encoding='utf-8-sig',newline='') as fp:
            board=[r for r in csv.DictReader(fp) if r['layer']=='board']
        stamps.update(r['stamp'] for r in board)
        for batch in {r['batch'] for r in board}:
            if not re.fullmatch(r'[0-9]{8}_[0-9]{6}_[0-9]{7}',batch):raise ValueError(batch)
            paths+=files(caps/'Batch'/batch)
    paths.append(logs/'unit3161.log')
    paths.append(logs/'cvbuild-1797429177440820400.txt')
    for test in ('nav','king','guest','unit','view-board','view-geometry','view-before','view-final','capture2','longest'):
        paths.append(stress/(test+'.log'))
    for s in stamps:
        for tag in ('Loong','Unity'):paths+=files(logs/(tag+'-'+s+'.txt'))
    paths+=[logs/'cvbuild-1797396660589792600.txt']
    paths+=list((logs/'Mission-1797396549506').glob('*.log'))
    return paths
if __name__=='__main__':
    modes=sys.argv[1:] or ['Runtime','Development','Source']
    if 'Board' in modes:
        # Public hardware-in-loop bundle. Never include local captures or VM disks.
        keep=('ChuHeOpenCV/Fusion/Board/', 'ChuHeOpenCV/Fusion/RealCamera/',
              'ChuHeOpenCV/Fusion/Vision/', 'ChuHeOpenCV/Clients/')
        items=[p for p in tracked() if p.as_posix().startswith(keep) or
               (p.parent==root and (p.name.startswith('V4') or p.name in
                ['StartBoardRace.cmd','StartRealCamera.cmd']))]
        items += [Path('src/control.hpp'),Path('VERSION'),root/'Fusion/Vision/packages/opencv-dev-4.13.0-r1.apk']
        for name in ('ChuHe.exe','UnityPlayer.dll','UnityCrashHandler64.exe','ChuHe_Data','MonoBleedingEdge'):
            items+=files(root/'Build'/name)
        forbidden={'runs','captures','logs','board.local.json'}
        for f in items:
            if forbidden.intersection(x.lower() for x in f.parts) or f.suffix.lower() in ('.pdb','.log','.qcow2'):
                raise ValueError(f)
        pack('Board',items)
    if 'Runtime' in modes:
        items=[p for p in files(root/'Build') if 'Captures' not in p.parts]
        items+=[root/'Windows/ChassisMonitor.exe',root/'Fusion/servo']
        items+=[Path('vm')/n for n in ['base','vision.qcow2','linux']]
        pack('Runtime',items+evidence())
    if 'Development' in modes:
        items=files('tools/zig.zip')+[p for p in files('tools/py') if p.name!='Windows_TemporaryKey.pfx']+files('vm/repo')+files(root/'Fusion/Vision/packages')
        items+=[Path('vm')/n for n in ['data.qcow2','kernel.apk','root.gz','key','sign']]
        items+=files('ChuHeVision/Build')+[Path('ChuHeVision/Fusion/servo')]
        pack('Development',items)
    if 'Source' in modes:pack('Source',tracked())
    if 'check' in modes:
        for p in tracked():check(p)
        print('SOURCE_CHECK_OK',len(tracked()))
    if set(modes)>={'Runtime','Development','Source'} or 'hash' in modes:
        lines=[]
        for k in ['Source','Runtime','Development']:
            p=dest/f'ChuHe-{version}-{k}.zip'
            with p.open('rb') as f:lines.append(hashlib.file_digest(f,'sha256').hexdigest()+'  '+p.name)
        (dest/'SHA256SUMS.txt').write_text('\n'.join(lines)+'\n',encoding='ascii')
