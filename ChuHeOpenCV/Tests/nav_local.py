"""Score the separate Windows runs. No guest is used by these two local modes."""
import sys
from statistics import mean
label=sys.argv[1] if len(sys.argv)>1 else 'nav-rules'
import nav_compare as c
for mode in ["C#","OpenCV"]:
    def gather(labels):
        d={}
        for label in labels:
            for row in c.read(c.logs/(label+'-'+mode+'.csv')):
                seed=int(row['seed'])
                assert seed not in d
                d[seed]=row
        return d
    a=gather(['eval36-classic-43','eval36-classic-155'] if mode=='C#' else ['final12','v36py-classic-155'])
    b=gather([label+'-43',label+'-155'])
    assert len(a)==24 and a.keys()==b.keys()
    for title,z in [('classic',a),('v36',b)]:
        assert all(r['status']=='done' and r['presses']==r['beacons'] and
                   all(not int(r[x]) for x in ['T2','T3','T4']) for r in z.values())
        if title=='v36':
            for r in z.values():
                counts=list(map(int,r['dark_before'].split('|')))
                assert len(counts)==int(r['presses']) and not int(r['dark_pending'])
                assert sum(counts)==int(r['dark_total']) and max(counts)<=1
        print(mode,title,'PASS',len(z),'dark',sum(int(r['dark_total']) for r in z.values()) if title=='v36' else 'not logged')
        print(*(k+'='+str(round(mean(float(v[k]) for v in z.values()),3)) for k in ('elapsed_s','explore_s','collect_s','distance_m')))
    print('slower',[n for n in a if float(a[n]['elapsed_s'])<float(b[n]['elapsed_s'])])
