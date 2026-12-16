# Repaint the orthographic print assets. Run from the project root on Windows.
from PIL import Image,ImageDraw,ImageFont
import numpy as np
from pathlib import Path
res=Path('Assets/Resources')
res.mkdir(parents=True,exist_ok=True)

def brush(size): return ImageFont.truetype("C:/Windows/Fonts/simkai.ttf",size)
def center(draw,pos,char,font,col):
    a,b,c,d=draw.textbbox((0,0),char,font)
    draw.text((pos[0]-(a+c)*.5,pos[1]-(b+d)*.5),char,font=font,fill=col)
# The texture depicts the grid only. Physical line width is kept constant by the mesh.
ink=(235,241,235)
mat=(29,64,91)
im=Image.new("RGB",(1536,192),mat)
dr=ImageDraw.Draw(im)
for i,ch in enumerate("楚河汉界"):
    center(dr,([295,514,1020,1240][i],97),ch,brush(155),ink)
im.save(res/'river.png')
# New procedural materials in millimetres. No radial projections on the floor.
# The inner four physical 5050 packages are a hypothesis (fig. 5.1).
n=512
z,x=np.mgrid[100:-100:complex(n),-100:100:complex(n)]
r=np.hypot(x,z)/100.
base=np.array([247,247,239])*(1-.10*r**2-.17*r**24)[:,:,None]
base[(r>.945)&(r<.956)]*=.80
sources=[(12.5,12.0),(12.0,-12.5),(-12.5,-12.0),(-12.0,12.5)]
# A compact bright area above each package plus a wide, soft opal scatter.
d2=np.array([(x-a)**2+(z-b)**2 for a,b in sources])
core=np.exp(-d2/(2*5.1**2)).sum(0)
spread=np.exp(-d2/(2*9.3**2)).sum(0)
broad=np.exp(-d2/(2*25**2)).sum(0)
amount=np.minimum(.98,.42*spread+.082*broad+.50*core)
lit=base*(1-amount[:,:,None])+np.array([255,13,8])*amount[:,:,None]
lit+=core[:,:,None]**2*np.array([0,89,60])
for on,colors in enumerate((base,lit)):
    Image.fromarray(np.clip(colors,0,255).astype('uint8')).save(res/('dome%d.png'%on))
# 13 x 20 mm aperture, luminous character height 0.56 in = 14.224 mm.
# 40 texels/mm, bar centres at z = +/-6.30 mm.
for i,segments in enumerate(('abcdef','bc','abdeg','abcdg','bcfg','acdfg','acdefg','abc','abcdefg','abcdfg')):
    im=Image.new('RGB',(520,800),(27,23,25));d=ImageDraw.Draw(im)
    for seg,(cx,cy) in zip('adgbcef',[(65,37),(65,163),(65,100),(102,68.5),(102,131.5),(28,131.5),(28,68.5)]):
        horizontal=seg in 'adg'
        col=(255,42,19) if seg in segments else (54,34,32)
        w,h=(32,8.12) if horizontal else (8.12,26)
        d.rounded_rectangle((4*(cx-w),4*(cy-h),4*(cx+w)-1,4*(cy+h)-1),radius=22,fill=col)
    d.ellipse((427,626,479,678),fill=(53,34,32))
    im.save(res/('led%d.png'%i))
# A transparent soft contact shadow shared by the objects
y,x=np.mgrid[-1:1:128j,-1:1:128j]
a=np.zeros((128,128,4),np.uint8)
a[:,:,3]=np.clip(160*(1-(x*x+y*y)),0,140)
Image.fromarray(a).save(res/'shade.png')
