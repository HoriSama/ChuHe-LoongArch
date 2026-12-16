"""Open a local navigation report in Edge and exercise its main controls."""
from pathlib import Path
import sys
from offline_view import check as browser
import nav_compare as c

def check():
    hook="""
    try {
      function assert(x,s){if(!x)throw Error(s)}
      const rows=()=>$('rows').querySelectorAll('tr[data-n]').length;
      assert(rows()===data.length,'seed count');
      $('group').value='fixed';group();assert(rows()===24,'fixed');
      $('filter').value='dark';render();assert(rows()>=2,'dark');
      $('number').value='161';render();assert(rows()===1&&selected===161,'search');
      assert($('dark').innerText.includes('1'),'dark count');
      assert($('grid').children.length===90,'map');
      assert($('event').innerText.includes('借道'),'transit');
      let v=+$('seek').value;$('back').click();assert(+$('seek').value===v-1,'back');
      $('next').click();assert(+$('seek').value===v,'next');
      $('number').value='';$('filter').value='all';$('sort').value='lost';render();
      $('rows').querySelector('button').click();
      assert(selected===+$('rows').firstElementChild.dataset.n,'select');
      $('group').value='extra';group();
      if(data.length===124){
        assert(rows()===100,'extra');
        $('number').value='317';render();
        assert(!$('film').hidden&&$('film').href.includes('-317/index.html#t=18.88'),'replay timestamp');
        assert($('split').querySelectorAll('.track').length===3,'stage bars');
        assert($('split').querySelector('.current').innerText.includes('连续探路'),'active policy');
        let pos=+$('seek').value;$('jump').click();assert(+$('seek').value>pos,'skip to next transit');
        assert($('film').hash==='#t=20.40','timestamp follows decision');
        $('number').value='';$('filter').value='fail';render();assert(rows()===1&&selected===385,'timeout');
        assert($('split').querySelector('.timeout')!==null,'timeout is not a finish');
        $('filter').value='dark';render();assert(rows()>=5,'dark filter');
        $('number').value='999';render();assert(rows()===0&&$('details').hidden,'empty filter');
      }
      document.body.textContent='NAV_VIEW_OK '+data.length+' maps';
    }catch(e){document.body.textContent='VIEW_ERROR '+e.message}
    """
    page=c.folder/'index.html'
    if '--preview' in sys.argv:
        new=c.runs('rules36-*.log')
        if len(new)<24:raise RuntimeError("Need all fixed seeds")
        old=c.initial()
        safe=c.runs('final36-*.log',False)
        c.folder=c.folder/'preview'
        c.folder.mkdir(exist_ok=True)
        c.export(old,new,safe)
        page=c.folder/'index.html'
    test=c.logs/'NavigationBrowserTest.html'
    test.write_text(c.txt(page).replace('</script>',hook+'</script>'),encoding='utf-8')
    browser(test,'NAV_VIEW_OK')
    if '--preview' not in sys.argv:
        variant=c.folder/'alternate.html'
        hook_alt="""
        try {
          if(selected!==377||!alternate||!$('event').innerText.includes('补看角落'))throw Error('corner decision');
          if(!$('switch').href.endsWith('index.html#377'))throw Error('corresponding map');
          if($('film').hidden||!$('film').href.includes('-377/index.html#t=4.12'))throw Error('corner replay');
          $('jump').click();
          if(!$('event').innerText.includes('借道'))throw Error('transit decision');
          document.body.textContent='CORNER_VIEW_OK '+selected;
        }catch(e){document.body.textContent='VIEW_ERROR '+e.message}
        """
        alt_test=c.logs/'NavigationAlternateTest.html'
        alt_test.write_text(c.txt(variant).replace('</script>',hook_alt+'</script>'),encoding='utf-8')
        browser(str(alt_test)+'#377','CORNER_VIEW_OK')
    shot=c.folder/'overview.png'
    browser(page,'V3.6',shot)
    assert shot.stat().st_size>5000
if __name__=='__main__':check()
