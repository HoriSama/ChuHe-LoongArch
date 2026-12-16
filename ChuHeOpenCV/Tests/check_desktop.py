"""Exercise the actual desktop controls without showing a window."""
import time
from stress_ui import Panel, plan, load


def check():
    app=Panel()
    app.withdraw()
    app.update()

    def wait(until,timeout=20):
        end=time.monotonic()+timeout
        while time.monotonic()<end:
            app.update()
            if until():
                return
            time.sleep(.05)
        raise TimeoutError(app.status.cget('text'))

    assert len(plan(0,2,316,12,1)['geometry'])==24
    assert plan(2,1,316,0,1)['board']==['A42490416']
    assert plan(1,0,316,1,0)['geometry']==['42490416']
    app.quick.delete(0,'end')
    app.quick.insert(0,'50')
    app.go.invoke()
    app.hold.invoke()
    wait(lambda:'暂停中' in app.status.cget('text'))
    assert app.progress['value']==0
    app.hold.invoke()
    wait(lambda:app.progress['value']>0)
    app.stop.invoke()
    wait(lambda:app.proc is None)
    assert app.stage=='stopped'
    old=app.out
    assert not load(old/'summary.json')['complete']
    app.table.selection_set(old.name)
    app.rerun(False)
    wait(lambda:app.proc is None,60)
    assert app.stage=='done' and app.out!=old
    assert load(old/'manifest.json')==load(app.out/'manifest.json')
    app.destroy()
    print('PASS desktop selection pause resume stop saved results and rerun')


if __name__=='__main__':
    check()
