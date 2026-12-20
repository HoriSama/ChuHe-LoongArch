from pathlib import Path
import re,json

def check(out):
    u=(out/'unity.log').read_text(errors='replace')
    g=re.sub(r'\x1b\[[0-9;]*[a-zA-Z]','',(out/'guest.log').read_text(errors='replace'))
    def fields(txt,name):
        lines=[line for line in txt.splitlines() if line.startswith(name+' ')]
        if len(lines)!=1:raise ValueError((name,lines))
        return {k:float(v) for k,v in re.findall(r'(\w+)=([\d.]+)',lines[0])}
    def match(a,b,*keys):
        for key in keys:
            x,y=key.split('/') if '/' in key else (key,key)
            if a[x]!=b[y]: raise ValueError((key,a,b))
    audit=fields(u,'AUDIT_END')
    if 'AUDIT_END Done ' not in u or [audit[k] for k in ('visited','pressed','collisions','violations')]!=[6,6,0,0]:
        raise ValueError(audit)
    for tag in ('RGB','MISSION','POSE','PLAN','CV'):
        if tag+'_LINK ' not in u:raise ValueError(tag)
    if 'FUSION_STOP' in u or 'CV_STOP' in u or 'RGB_DIFF' in u:raise ValueError('link failure')
    rgb=fields(g,'RGB_EXIT')
    mission=fields(g,'MISSION_EXIT')
    plan=fields(g,'PLAN_EXIT')
    mapping=fields(g,'MAP_EXIT')
    pose=fields(g,'POSE_EXIT')
    vision=fields(g,'CV_EXIT')
    ui=fields(u,'RGB_STATS')
    match(rgb,ui,*rgb)
    match(pose,mission,'ticks')
    # While recovering, the scheduler can hold frames without a pose operation.
    if not 0<pose['images']<=mission['images']:raise ValueError(pose)
    match(vision,fields(u,'CV_STATS'),'digits/raw_digits','candidates')
    if rgb['frames']!=sum(rgb[k] for k in ('raw','rle','indexed','missing')) or rgb['bytes']>rgb['original']:
        raise ValueError('RGB byte or frame mismatch')
    match(mission,fields(u,'MISSION_STATS'),'ticks','plans','events')
    match(mapping,fields(u,'MAP_STATS'),'frames')
    match(plan,fields(u,'PLAN_STATS'),'steps')
    match(mission,plan,'plans/steps')
    match(mission,rgb,'images/frames')
    match(rgb,mapping,'candidates/tiles')
    if min(pose['ticks'],pose['images'],mapping['frames'],plan['decisions'],rgb['bytes'],vision['digits'])<1 or ui['mismatches'] or rgb['missing']:
        raise ValueError((pose,mapping,plan,ui,vision))
    if out.name.startswith('board'):
        if not re.search(r'^0 0\s*$',g,re.M) or 'state=2 fault=0' not in g:raise ValueError('board exit')
    elif 'CAR_EXIT=0' not in g:raise ValueError('QEMU exit')
    return dict(sim=round(audit['seconds'],2),frames=int(rgb['frames']),ticks=int(mission['ticks']),plans=int(plan['steps']),digits=int(vision['digits']),pose=int(pose['ticks']),mapFrames=int(mapping['frames']))
