from pathlib import Path
import sys, subprocess
from PIL import Image,ImageFont,ImageDraw
import cv2
import imageio_ffmpeg

cv2.setNumThreads(2)
root=Path(sys.argv[1])
# Recordings predating the stepped capture have a 15 fps source with two holds.
rate_file=root/'fps.txt'
fps=int(rate_file.read_text()) if rate_file.exists() else 15
if fps not in (15,60):raise ValueError('Unsupported capture rate')
count=23*fps
cut=12*fps
names=['Pavel','Ivan','Alex','Max']
palette=['#44F5BC','#FFB545','#E8A6FF','#69CFFF']
bg='#071521'
font=ImageFont.truetype('segoeuib.ttf',28)
large=ImageFont.truetype('segoeuib.ttf',40)
def window(name,index):
    path=root/name/'frames'/f'{index}.jpg'
    src=cv2.imread(str(path))
    if src is None:raise IOError(path)
    h,w=src.shape[:2]
    h-=22
    scale=min(1260/w,778/h)
    resized=cv2.resize(src[:h],(round(w*scale),round(h*scale)),interpolation=cv2.INTER_CUBIC)
    return Image.fromarray(cv2.cvtColor(resized,cv2.COLOR_BGR2RGB))

def frame(i):
    if not 0<=i<count:raise ValueError(f'Frame index must be in 0..{count-1}')
    key=i*15/fps
    f=i if fps==60 or i<180 else min(299,max(179,i-30))
    img=Image.new('RGB',(2560,1760),bg)
    d=ImageDraw.Draw(img)
    d.text((24,37),'PavX',fill=palette[0],font=large,anchor='lm')
    label=('Live scene editing' if key<80 else 'Terrain sculpting & painting' if key<180 else 'Host migration' if key<234 else 'Shared Prefab Mode')
    d.text((160,38),label,fill='white',font=large,anchor='lm')
    d.text((2530,38),'AUTOMATED DEMO    /    UNITY EDITOR',fill='#C6DFEB',font=font,anchor='rm')
    for j,name in enumerate(names):
        x,y=(j%2)*1280+10,80+(j//2)*835
        gone=j==0 and i>=cut
        view=window(name,cut-1 if gone else f)
        if gone:view=Image.blend(view.convert('L').convert('RGB'),Image.new('RGB',view.size,bg),.78)
        img.paste(view,(x+(1260-view.width)//2,y+50))
        d.ellipse((x+14,y+16,x+31,y+33),fill=palette[j] if not gone else '#F67967')
        d.text((x+44,y+22),name,font=font,fill='white',anchor='lm')
        status='Offline' if gone else 'Host' if (j==0 or j==1 and i>=(cut if fps==60 else 210)) else 'Editor'
        d.text((x+1240,y+22),status,font=font,fill='#F67967' if gone else palette[j],anchor='rm')
        if gone:
            d.text((x+630,y+410),'Host disconnected',font=large,fill='white',anchor='mm')
            d.text((x+630,y+475),'Migrating…' if fps==15 and i<210 else 'Ivan took over   •   3 editors online',font=font,fill=palette[0],anchor='mm')
    return img
if len(sys.argv)>2:
    frame(int(sys.argv[2])).resize((1280,880)).save(root/'sample.jpg',quality=95)
else:
    target=root/('PavX-Editors-60fps.mp4' if fps==60 else 'PavX-Editors.mp4')
    cmd=[imageio_ffmpeg.get_ffmpeg_exe(),'-loglevel','error','-y','-f','rawvideo','-pix_fmt','rgb24','-s','2560x1760','-r',str(fps),'-i','-','-an','-vcodec','libx264','-threads','6','-preset','veryfast','-crf','15','-pix_fmt','yuv420p','-movflags','+faststart',str(target)]
    with subprocess.Popen(cmd,stdin=subprocess.PIPE) as proc:
        for i in range(count):
            proc.stdin.write(frame(i).tobytes())
    if proc.returncode:raise SystemExit(proc.returncode)
    print(target)
