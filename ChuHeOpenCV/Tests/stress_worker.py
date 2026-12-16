"""Run a desktop plan in a console-free Python subprocess."""
import json
import sys
import time
from pathlib import Path
from stress import geometry, launch, report, ids_checked


def run(out):
    plan = json.loads((out/'manifest.json').read_text())
    ctl = out/'control'
    rows = []

    def stopped():
        while ctl.with_suffix('.pause').exists() and not ctl.with_suffix('.stop').exists():
            time.sleep(.1)
        return ctl.with_suffix('.stop').exists()

    def status(state, current=''):
        tmp = out/'progress.tmp'
        tmp.write_text(json.dumps([state, current, len(rows), sum(r['status']!='done' for r in rows)]))
        for _ in range(30):
            try:
                tmp.replace(out/'progress.json')
                return
            except PermissionError:
                time.sleep(.02)

    if plan['geometry']:
        status('geometry')
        rows.extend(dict(r,layer='geometry') for r in geometry(out,ids_checked(plan['geometry']),4,ctl))
        report(out,plan,rows)
    for x in ids_checked(plan['board']):
        if stopped():
            break
        status('board',x)
        result = launch(out,[x],preview=True)[0]
        rows.append(dict(result,layer='board'))
        report(out,plan,rows)
        if result['status']=='interrupted':
            break
    passed = report(out,plan,rows)
    complete = len(rows)==len(plan['geometry'])+len(plan['board'])
    status('done' if passed else 'stopped' if not complete and stopped() else 'review')
    return 0 if passed else 1


if __name__=='__main__':
    sys.exit(run(Path(sys.argv[1])))
