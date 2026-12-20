import json,re,ipaddress
from pathlib import Path

def parse(cfg):
    for key,pattern in {'port':r'COM[1-9][0-9]*','hostname':r'[A-Za-z0-9_.-]+','camera':r'/dev/video[0-9]+','opencv':r'loongos452|system'}.items():
        if not re.fullmatch(pattern,cfg[key]):raise ValueError(key)
    if type(cfg['baud'])!=int or not 0<cfg['baud']<=4000000:raise ValueError('baud')
    for k in ('board','pc'):
        a=ipaddress.IPv4Address(cfg[k])
        if str(a)!=cfg[k] or a.is_multicast or a.is_unspecified or a.is_loopback or not a.is_private:raise ValueError(k)
    if cfg['board']==cfg['pc']:raise ValueError('duplicate IPv4 address')
    return cfg

folder=Path(__file__).resolve().parent
local=folder/'board.local.json'
cfg=parse((json.loads((local if local.exists() else folder/'board.example.json').read_text(encoding='utf-8-sig'))))
pc,host=cfg['pc'],cfg['board']
