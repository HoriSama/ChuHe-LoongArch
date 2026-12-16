"""Offline viewer smoke test. Use Edge with a test profile inside Logs."""
import os,sys,subprocess as sp
from pathlib import Path
os.chdir(Path(__file__).resolve().parents[1])
from offline_view import check as browser
page=Path(sys.argv[1]).resolve()
fragment='#t='+sys.argv[3] if len(sys.argv)>3 else ''
if len(sys.argv)>2:
    browser(str(page)+fragment,'信标过程',sys.argv[2])
else:
    src=page.read_text(encoding='utf-8')
    hook="""
    function test(){
      if(initial||loaded!==h.chunks||!$('cam').naturalWidth){setTimeout(test,100);return}
      const check=(v,s)=>{if(!v)throw Error(s)};
      try{
        check(frames.length===h.frames,'count');
        check(ticks.length>frames.length,'wheels');
        check(lamps.some(a=>a.runs.some(r=>r.end!=null)),'lamps');
        seek(frames.length-1);
        if(frames.at(-1).darkTotal!=null){
          const counts=[...$('lamps').rows].filter(r=>r.cells[4].innerText!=='—').map(r=>Number(r.cells[5].innerText));
          check(counts.length===frames.at(-1).pressed,'dark history');
          check(counts.reduce((a,b)=>a+b,0)===frames.at(-1).darkTotal,'dark total');
          const partial=frames.findIndex(f=>f.dark>0);
          if(partial>=0){
            seek(partial);check($('lamps').innerText.includes('1 *'),'pending dark count');
            seek(frames.length-1);
          }
        }
        let stamp=$('lamps').querySelector('button');
        stamp.click();check(Math.abs(frames[idx].t-Number(stamp.dataset.seconds))<.001,'lamp link');
        let output=null;
        const original=HTMLAnchorElement.prototype.click;
        HTMLAnchorElement.prototype.click=function(){output=this.download};
        $('export').click();check(output.endsWith('-replay.csv'),'export');
        HTMLAnchorElement.prototype.click=original;
        seek(0);$('next').click();check(idx===1,'step');$('prev').click();check(idx===0,'reverse');
        $('seek').value=30;$('seek').dispatchEvent(new Event('input'));check(idx===30,'seek');
        $('filter').value='lamp';$('filter').dispatchEvent(new Event('change'));
        $('log').firstChild.click();check(idx===events.find(e=>e.k==='lamp').i,'event');
        $('before').click();check(playing,'preroll');$('play').click();check(!playing,'pause');
        $('wheel').selectedIndex=2;$('wheel').dispatchEvent(new Event('change'));
        $('warning').click();
        seek(frames.length-1);check($('wheels').rows.length===4,'wheels');
        document.body.innerHTML='VIEW_OK frames='+frames.length+' events='+events.length+' ticks='+ticks.length+' lamps='+lamps.length+' end='+frames.at(-1).t;
      }catch(e){document.body.innerHTML='VIEW_ERROR '+e.message}
    }
    setTimeout(test,100);
    """
    test=Path('Logs/ReplayBrowserTest.html')
    test.write_text(src.replace('<html lang="zh-CN">','<html lang="zh-CN"><base href="'+page.parent.as_uri()+'/">').replace('</script>',hook+'</script>'),encoding='utf8')
    browser(test,'VIEW_OK')
