"""Offline browser test of every exported map and navigation step."""
from pathlib import Path
import sys,time
from offline_view import check
page=Path(sys.argv[1]).resolve()
hook="""
try{
 let count=0;
 for(let j=0;j<runs.length;j++){
  pick.selectedIndex=j;pick.dispatchEvent(new Event('change'));
  if(step.value!==step.max||document.querySelectorAll('#board g').length!==90)throw Error('board');
  if(!document.querySelector('#title').textContent.includes(runs[j].map))throw Error('title');
  $('prev').click();if(+step.value!==+step.max-1)throw Error('prev');
  $('next').click();if(step.value!==step.max)throw Error('next');
  for(let k=0;k<r.history.length;k++){
   step.value=k;step.dispatchEvent(new Event('input'));
   if($('activity').textContent!==r.history[k][1])throw Error('action');
   if(document.querySelectorAll('#board g').length!==90)throw Error('grid');
   count++;
  }
  $('play').click();if(!timer||+step.value!==0)throw Error('play');
  $('last').click();if(timer||step.value!==step.max)throw Error('last');
 }
 document.body.innerHTML='MAP_VIEW_OK runs='+runs.length+' steps='+count;
}catch(e){document.body.innerHTML='VIEW_ERROR '+e.message;}
"""
test=Path('Logs')/('MapViewerCheck-'+str(time.time_ns())+'.html')
test.write_text(page.read_text(encoding='utf8').replace('</script>',hook+'</script>'),encoding='utf8')
check(test,"MAP_VIEW_OK")
