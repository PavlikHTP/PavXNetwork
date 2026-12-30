from pathlib import Path
import sys
import subprocess
from PIL import Image, ImageDraw, ImageFont
import imageio_ffmpeg

root = Path(sys.argv[1])
names = ['Pavel', 'Ivan', 'Alex', 'Max']
colors = ['#42f2bd','#ffbb6c','#b69dff','#60d8ff']
bg = '#071521'
mint = colors[0]
white = '#f6faff'
def font(size, bold=True):
    return ImageFont.truetype('segoeuib.ttf' if bold else 'segoeui.ttf', size)
title, sub, tag, body = font(47), font(26), font(22), font(32)
def frame(i):
    f = i if i<288 else max(287,i-36)
    recovering = 288<=i<324
    out = Image.new('RGB',(1920,1080),bg)
    d = ImageDraw.Draw(out)
    def text(x,y,s,style=tag,col=white,anchor='lm'):
        d.text((x,y),s,font=style,fill=col,anchor=anchor)
    text(35,47,'PavX',title,mint)
    text(182,50,'Unity Editor   /   Real-time collaboration',body)
    text(1884,52,'AUTOMATED DEMO    •    EDIT MODE',tag,'#a5bfcb','rm')
    for j,name in enumerate(names):
        x,y=34+j%2*934,100+j//2*450
        inactive = j==0 and i>=288
        host = (j==0 and i<288) or (j==1 and i>=324)
        with Image.open(root/name/'frames'/f'{min(f,287) if inactive else f}.jpg') as src:
            view = src.crop((18,52,942,492))
        if inactive:
            view = Image.blend(view.convert('L').convert('RGB'),Image.new('RGB',view.size,bg),.8)
        out.paste(view,(x,y))
        d.rounded_rectangle((x+15,y+14,x+210,y+57),radius=10,fill=bg)
        color=colors[j] if not inactive else '#f77c77'
        d.ellipse((x+31,y+29,x+44,y+42),fill=color)
        text(x+55,y+34,name,tag)
        text(x+198,y+34,'OFF' if inactive else 'HOST' if host else 'EDIT',tag,color,'rm')
        if inactive:
            text(x+462,y+202,'Host disconnected',body,white,'mm')
            text(x+462,y+252,'Electing backup…' if recovering else 'Ivan took over   •   3 editors connected',sub,mint,'mm')
    action = ('Four editors, one island' if f<58 else 'Planting the forest and shaping the coast' if f<135 else
              'Building the village and pier' if f<209 else 'Raising the lighthouse' if i<288 else
              'Host process stopped   /   Migration' if recovering else 'New host, same scene   /   Building continues')
    text(35,1035,action,body)
    text(1880,1036,'github.com/PavlikHTP/PavXNetwork',sub,mint,'rm')
    d.rectangle((0,1074,1920*i//467,1079),fill=mint)
    return out

if len(sys.argv)>2:
    frame(int(sys.argv[2])).save(root/'preview.jpg',quality=95)
else:
    target=root/'PavX-Demo.mp4'
    cmd=[imageio_ffmpeg.get_ffmpeg_exe(),'-loglevel','error','-y','-f','rawvideo','-pix_fmt','rgb24','-s','1920x1080','-r','24','-i','-','-an','-vcodec','libx264','-threads','6','-preset','veryfast','-crf','16','-pix_fmt','yuv420p','-movflags','+faststart',str(target)]
    with subprocess.Popen(cmd, stdin=subprocess.PIPE) as proc:
        for i in range(468):
            proc.stdin.write(frame(i).tobytes())
    if proc.returncode:
        raise SystemExit(proc.returncode)
    print(target)
