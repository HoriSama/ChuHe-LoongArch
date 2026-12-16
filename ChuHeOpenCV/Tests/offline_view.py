"""Local browser checks using the WebView2 SDK if available, otherwise Edge."""
from pathlib import Path
import os, subprocess as sp, sys
root=Path(__file__).resolve().parents[1]
os.chdir(root)
sdk=Path(os.environ.get('CHUHE_WEBVIEW_SDK','C:/Program Files/Microsoft Office/root/Office16/ADDINS/Microsoft Power Query for Excel Integrated/bin'))
csc=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
def check(page,token,image=None):
    if csc.exists() and (sdk/'Microsoft.Web.WebView2.WinForms.dll').exists():
        src=Path("Tests/OfflineViewer.cs")
        exe=Path("Logs/OfflineViewer.exe")
        if not exe.is_file() or exe.stat().st_mtime<src.stat().st_mtime:
            sp.run([csc,"/nologo","/platform:x64","/out:"+str(exe),
                    "/r:"+str(sdk/"Microsoft.Web.WebView2.Core.dll"),
                    "/r:"+str(sdk/"Microsoft.Web.WebView2.WinForms.dll"),src],check=True)
        sp.run([exe,sdk,page,token]+([image] if image else []),timeout=38,check=True,
               env=dict(os.environ,PATH=str(sdk)+os.pathsep+os.environ['PATH']))
    else:
        edge=Path("C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe")
        args=[edge,'--headless','--disable-gpu','--no-first-run','--no-default-browser-check',
              '--user-data-dir='+str(Path('Logs/ReplayBrowser').resolve()),
              '--window-size=1450,1170','--virtual-time-budget=4200']
        if image:args+=['--screenshot='+str(Path(image).resolve())]
        parts=str(page).split('#',1)
        r=sp.run(args+['--dump-dom',Path(parts[0]).resolve().as_uri()+('#'+parts[1] if len(parts)>1 else '')],
                 timeout=40,check=True,capture_output=True)
        if token not in r.stdout.decode(errors='replace'):raise RuntimeError(r.stderr[-300:])
        print(token)
if __name__=='__main__':check(*sys.argv[1:])
